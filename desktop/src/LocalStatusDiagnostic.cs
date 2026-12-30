using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace RemoteLink {
 // Diagnostic only. Always creates its own disposable key; never opens the
 // application's identity, imports trust, or addresses another computer.
 internal sealed class LocalStatusDiagnostic {
  readonly string helper;
  static readonly CngProvider Provider=CngProvider.MicrosoftSoftwareKeyStorageProvider;
  sealed class Challenge {
   public string type{get;set;} public int port{get;set;}
   public string certificate{get;set;} public string serverCertificate{get;set;}
   public string requestDigest{get;set;} public string identityFingerprint{get;set;}
  }
  sealed class Receipt {
   public string type{get;set;} public string identityFingerprint{get;set;} public bool closed{get;set;}
  }
  public LocalStatusDiagnostic():this(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"enrollment-lab.exe")){}
  internal LocalStatusDiagnostic(string helper){this.helper=Path.GetFullPath(helper);}
  public Task<string> Run(CancellationToken token){return Task.Run(()=>Execute(token),token);}
  static string ReadLine(Process p,CancellationToken token){
   var task=p.StandardOutput.ReadLineAsync();
   if(!task.Wait(6000,token))throw new TimeoutException("Diagnostic reply timeout");
   var line=task.Result;
   if(String.IsNullOrEmpty(line)||line.Length>16384)throw new InvalidDataException("Invalid diagnostic response");
   return line;
  }
  static byte[] Der(string encoded){
   if(String.IsNullOrEmpty(encoded)||encoded.Length>11000)throw new InvalidDataException("Invalid DER");
   var der=Convert.FromBase64String(encoded);
   if(der.Length==0||der.Length>8192||X509Certificate2.GetCertContentType(der)!=X509ContentType.Cert)throw new InvalidDataException("Invalid certificate");
   return der;
  }
  // Exact certificate given by our owned helper. The controlled lab uses an
  // ephemeral name and key, not ambient trust or the real client credential.
  // Do not reuse this policy in a normal remote connection.
  static bool ValidateLabServer(X509Certificate cert,SslPolicyErrors errors,byte[] expected){
   if(cert==null||(errors&~SslPolicyErrors.RemoteCertificateChainErrors)!=0)return false;
   using(var leaf=new X509Certificate2(cert)){
    var actual=leaf.RawData;if(actual.Length!=expected.Length)return false;
    int diff=0;for(int i=0;i<actual.Length;i++)diff|=actual[i]^expected[i];
    if(diff!=0||DateTime.UtcNow<leaf.NotBefore.ToUniversalTime()||DateTime.UtcNow>=leaf.NotAfter.ToUniversalTime())return false;
    foreach(X509Extension extension in leaf.Extensions){
     var eku=extension as X509EnhancedKeyUsageExtension;if(eku==null)continue;
     foreach(Oid oid in eku.EnhancedKeyUsages)if(oid.Value=="1.3.6.1.5.5.7.3.1")return true;
    }
    return false;
   }
  }
  string Execute(CancellationToken token){
   token.ThrowIfCancellationRequested();
   if(!File.Exists(helper))throw new FileNotFoundException("Diagnostic helper unavailable");
   string keyName="OrbiReach.statusdiag."+Guid.NewGuid().ToString("N");
   var store=new WindowsCngIdentityStore(keyName);
   try{
    var identity=store.CreateExplicit();var csr=store.CreateEnrollmentRequest(identity.Fingerprint);
    token.ThrowIfCancellationRequested();
    var json=new JavaScriptSerializer(){MaxJsonLength=16384,RecursionLimit=8};
    var info=new ProcessStartInfo(helper,"--status-diagnostic"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=Path.GetDirectoryName(helper)};
    using(var process=Process.Start(info)){
     if(process==null)throw new IOException("Diagnostic helper unavailable");
     process.StandardError.ReadToEndAsync();
     try{
      process.StandardInput.WriteLine(json.Serialize(new{type="status-diagnostic",csr=Convert.ToBase64String(csr)}));
      process.StandardInput.Close();
      var challenge=json.Deserialize<Challenge>(ReadLine(process,token));
      if(challenge==null||challenge.type!="status-challenge"||challenge.port<1||challenge.port>65535||
         challenge.requestDigest!=CertificateInspection.Digest(csr)||challenge.identityFingerprint!=identity.Fingerprint)throw new InvalidDataException("Diagnostic challenge mismatch");
      var pin=Der(challenge.serverCertificate);var certificate=Der(challenge.certificate);
      string protocol;
      using(var client=store.OpenTlsCertificate(certificate,identity.Fingerprint))
      using(var tcp=new TcpClient(AddressFamily.InterNetwork))
      using(token.Register(()=>{try{tcp.Close();}catch{}})){
       var connect=tcp.ConnectAsync(IPAddress.Loopback,challenge.port);
       if(!connect.Wait(2500,token))throw new TimeoutException("Diagnostic connect timeout");
       tcp.ReceiveTimeout=5000;tcp.SendTimeout=5000;
       using(var ssl=new SslStream(tcp.GetStream(),false,(sender,server,chain,errors)=>ValidateLabServer(server,errors,pin),(sender,host,local,remote,issuers)=>client)){
        ssl.ReadTimeout=5000;ssl.WriteTimeout=5000;
        var certificates=new X509CertificateCollection();certificates.Add(client);
        ssl.AuthenticateAsClient("orbireach-status.test",certificates,SslProtocols.Tls12,false);
        if(!ssl.IsAuthenticated||!ssl.IsEncrypted||!ssl.IsSigned||!ssl.IsMutuallyAuthenticated||ssl.SslProtocol!=SslProtocols.Tls12)throw new AuthenticationException("Mutual TLS required");
        token.ThrowIfCancellationRequested();
        ssl.WriteByte(0x43);ssl.Flush();if(ssl.ReadByte()!=0x4f)throw new AuthenticationException("Readiness refused");
        ssl.WriteByte(0x51);ssl.Flush();if(ssl.ReadByte()!=0x50)throw new AuthenticationException("Status refused");
        protocol="TLS 1.2";
       }
      }
      token.ThrowIfCancellationRequested();
      var receipt=json.Deserialize<Receipt>(ReadLine(process,token));
      if(receipt==null||receipt.type!="status-complete"||!receipt.closed||receipt.identityFingerprint!=identity.Fingerprint||
         !process.WaitForExit(3000)||process.ExitCode!=0)throw new InvalidDataException("No verified close receipt");
      token.ThrowIfCancellationRequested();
      return protocol;
     }finally{
      try{process.StandardInput.Close();}catch{}
      try{if(!process.HasExited&&!process.WaitForExit(1000)){process.Kill();process.WaitForExit(1000);}}catch{}
     }
    }
   }finally{
    // Only our fresh random-name test key; never inspect or delete app keys.
    if(CngKey.Exists(keyName,Provider,CngKeyOpenOptions.UserKey)){
     using(var key=CngKey.Open(keyName,Provider,CngKeyOpenOptions.UserKey))key.Delete();
    }
    if(CngKey.Exists(keyName,Provider,CngKeyOpenOptions.UserKey))throw new CryptographicException("Diagnostic key cleanup failed");
   }
  }
 }
}
