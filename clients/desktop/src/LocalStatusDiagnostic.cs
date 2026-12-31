using System;
using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace RemoteLink {
 // 只使用自己的临时身份；不打开正式设备密钥、不修改系统信任。
 internal sealed class LocalStatusDiagnostic {
  readonly string helper;
  readonly ClientDiagnostics diagnostics;
  static readonly CngProvider Provider=CngProvider.MicrosoftSoftwareKeyStorageProvider;

  sealed class Challenge {
   public string type{get;set;} public int port{get;set;}
   public string certificate{get;set;} public string serverRoot{get;set;}
   public string requestDigest{get;set;} public string identityFingerprint{get;set;}
  }
  sealed class Receipt {
   public string type{get;set;} public string identityFingerprint{get;set;} public bool closed{get;set;}
  }
  sealed class AuthenticatedReceipt {
   public string protocol{get;set;} public string serviceName{get;set;}
   public string certificateId{get;set;} public string identityFingerprint{get;set;}
  }

  public LocalStatusDiagnostic():this(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"enrollment-lab.exe")){}
  internal LocalStatusDiagnostic(string helper,ClientDiagnostics diagnostics=null){
   this.helper=Path.GetFullPath(helper);
   this.diagnostics=diagnostics??new ClientDiagnostics("local_status_diagnostic");
  }

  public Task<string> Run(CancellationToken token){return Task.Run(()=>Execute(token),token);}

  static byte[] Der(string encoded){
   if(String.IsNullOrEmpty(encoded)||encoded.Length>11000)throw new InvalidDataException("Invalid DER");
   var der=Convert.FromBase64String(encoded);
   if(der.Length==0||der.Length>8192||X509Certificate2.GetCertContentType(der)!=X509ContentType.Cert)
    throw new InvalidDataException("Invalid certificate");
   return der;
  }

  string Authenticate(Challenge challenge,byte[] root,byte[] certificate,string keyName,string fingerprint,CancellationToken token){
   var exe=Path.Combine(Path.GetDirectoryName(helper),"service-trust.exe");
   return DiagnosticHelperProcess.Run(exe,"--authenticated-status-diagnostic",diagnostics,token,process=>{
    var parser=new JavaScriptSerializer(){MaxJsonLength=32768,RecursionLimit=8};
    var request=parser.Serialize(new{
     route="127.0.0.1",port=challenge.port,serviceName="orbireach-status.test",
     rootDER=Convert.ToBase64String(root),certificate=Convert.ToBase64String(certificate),keyName=keyName
    });
    DiagnosticHelperProcess.Send(process,request,32768);
    var receipt=parser.Deserialize<AuthenticatedReceipt>(process.ReadLine(6000).GetAwaiter().GetResult());
    if(receipt==null||receipt.protocol!="TLS 1.3"||receipt.serviceName!="orbireach-status.test"
     ||receipt.identityFingerprint!=fingerprint||receipt.certificateId!=CertificateInspection.Digest(certificate))
     throw new InvalidDataException("Authenticated status receipt mismatch");
    return receipt.protocol;
   });
  }

  static void ValidateChallenge(Challenge challenge,byte[] csr,string fingerprint){
   if(challenge==null||challenge.type!="status-challenge"||challenge.port<1||challenge.port>65535
    ||challenge.requestDigest!=CertificateInspection.Digest(csr)||challenge.identityFingerprint!=fingerprint)
    throw new InvalidDataException("Diagnostic challenge mismatch");
  }

  string Exchange(LocalLabProcess process,byte[] csr,string fingerprint,string keyName,CancellationToken token){
   var json=new JavaScriptSerializer(){MaxJsonLength=16384,RecursionLimit=8};
   DiagnosticHelperProcess.Send(process,json.Serialize(new{type="status-diagnostic",csr=Convert.ToBase64String(csr)}));
   var challenge=json.Deserialize<Challenge>(process.ReadLine(6000).GetAwaiter().GetResult());
   ValidateChallenge(challenge,csr,fingerprint);
   var root=Der(challenge.serverRoot);
   var certificate=Der(challenge.certificate);
   // 固定回环 TLS 客户端先核验服务身份，再使用临时 CNG 签名。
   string protocol=Authenticate(challenge,root,certificate,keyName,fingerprint,token);
   token.ThrowIfCancellationRequested();
   var receipt=json.Deserialize<Receipt>(process.ReadLine(6000).GetAwaiter().GetResult());
   if(receipt==null||receipt.type!="status-complete"||!receipt.closed||receipt.identityFingerprint!=fingerprint)
    throw new InvalidDataException("No verified close receipt");
   return protocol;
  }

  string Execute(CancellationToken token){
   token.ThrowIfCancellationRequested();
   if(!File.Exists(helper))throw new FileNotFoundException("Diagnostic helper unavailable");
   string keyName="OrbiReach.statusdiag."+Guid.NewGuid().ToString("N");
   var store=new WindowsCngIdentityStore(keyName);
   try{
    var identity=store.CreateExplicit();
    var csr=store.CreateEnrollmentRequest(identity.Fingerprint);
    token.ThrowIfCancellationRequested();
    return DiagnosticHelperProcess.Run(helper,"--status-diagnostic",diagnostics,token,
     process=>Exchange(process,csr,identity.Fingerprint,keyName,token));
   }finally{
    CleanupKey(keyName);
   }
  }

  void CleanupKey(string keyName){
   // 仅回收本次随机命名的临时密钥，不枚举、读取或删除设备正式密钥。
   try{
    if(CngKey.Exists(keyName,Provider,CngKeyOpenOptions.UserKey)){
     using(var key=CngKey.Open(keyName,Provider,CngKeyOpenOptions.UserKey))key.Delete();
    }
    if(CngKey.Exists(keyName,Provider,CngKeyOpenOptions.UserKey))throw new CryptographicException("Diagnostic key cleanup failed");
    diagnostics.Report("diagnostic","key_cleanup_confirmed");
   }catch(Exception error){
    diagnostics.Report("diagnostic","key_cleanup_failed",error);
    throw;
   }
  }
 }
}
