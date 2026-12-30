using System;
using System.Diagnostics;
using System.IO;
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
   public string certificate{get;set;} public string serverRoot{get;set;}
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
  sealed class AuthenticatedReceipt {
   public string protocol{get;set;} public string serviceName{get;set;}
   public string certificateId{get;set;} public string identityFingerprint{get;set;}
  }
  string Authenticate(Challenge challenge,byte[] root,byte[] certificate,string keyName,string fingerprint,CancellationToken token){
   var exe=Path.Combine(Path.GetDirectoryName(helper),"service-trust.exe");
   if(!File.Exists(exe))throw new FileNotFoundException("Authenticated status helper unavailable");
   var parser=new JavaScriptSerializer(){MaxJsonLength=32768,RecursionLimit=8};
   var info=new ProcessStartInfo(exe,"--authenticated-status-diagnostic"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=Path.GetDirectoryName(exe)};
   using(var process=Process.Start(info)){
    if(process==null)throw new IOException("Authenticated status helper unavailable");
    process.StandardError.ReadToEndAsync();
    try{
     process.StandardInput.WriteLine(parser.Serialize(new{route="127.0.0.1",port=challenge.port,serviceName="orbireach-status.test",rootDER=Convert.ToBase64String(root),certificate=Convert.ToBase64String(certificate),keyName=keyName}));
     process.StandardInput.Close();
     var receipt=parser.Deserialize<AuthenticatedReceipt>(ReadLine(process,token));
     if(receipt==null||receipt.protocol!="TLS 1.3"||receipt.serviceName!="orbireach-status.test"||receipt.identityFingerprint!=fingerprint||
        receipt.certificateId!=CertificateInspection.Digest(certificate)||!process.WaitForExit(3000)||process.ExitCode!=0)throw new InvalidDataException("Authenticated status receipt mismatch");
     token.ThrowIfCancellationRequested();return receipt.protocol;
    }finally{
     try{process.StandardInput.Close();}catch{}
     try{if(!process.HasExited&&!process.WaitForExit(1000)){process.Kill();process.WaitForExit(1000);}}catch{}
    }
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
      var root=Der(challenge.serverRoot);var certificate=Der(challenge.certificate);
      // The Go TLS 1.3 client validates the name and CA on the same transport
      // before opening the disposable CNG signer. No lab pin callback.
      string protocol=Authenticate(challenge,root,certificate,keyName,identity.Fingerprint,token);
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
