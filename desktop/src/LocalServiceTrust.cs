using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace RemoteLink {
 // Public, operator-selected trust profile. The reference TLS service name is
 // deliberately independent of the route. A successful check is not a login.
 internal sealed class TrustedServiceProfile {
  readonly byte[] root;
  public string Route{get;private set;}
  public int Port{get;private set;}
  public string ServiceName{get;private set;}
  public string RootDigest{get;private set;}
  public TrustedServiceProfile(string route,int port,string serviceName,byte[] rootDer){
   if(String.IsNullOrWhiteSpace(route)||route.Length>64||port<1||port>65535||String.IsNullOrWhiteSpace(serviceName)||serviceName.Length>253||rootDer==null||rootDer.Length==0||rootDer.Length>8192)throw new ArgumentException("Invalid service profile");
   Route=route;Port=port;ServiceName=serviceName;root=(byte[])rootDer.Clone();RootDigest=CertificateInspection.Digest(root);
  }
  public byte[] RootDER(){return (byte[])root.Clone();}
 }
 internal sealed class ServiceTrustResult {
  public string status{get;set;} public string route{get;set;} public int port{get;set;}
  public string serviceName{get;set;} public string rootDigest{get;set;} public string leafDigest{get;set;} public string protocol{get;set;}
  public bool Verified{get{return status=="verified";}}
  internal void Validate(TrustedServiceProfile profile){
   if(route!=profile.Route||port!=profile.Port||serviceName!=profile.ServiceName)throw new InvalidDataException("Service profile mismatch");
   if(status=="invalid-profile"){if(!String.IsNullOrEmpty(leafDigest)||!String.IsNullOrEmpty(protocol))throw new InvalidDataException("Invalid service profile receipt");return;}
   if(rootDigest!=profile.RootDigest)throw new InvalidDataException("Trust root mismatch");
   if(Verified){if(!CertificateInspection.Hex(leafDigest,64)||(protocol!="TLS 1.2"&&protocol!="TLS 1.3"))throw new InvalidDataException("Invalid service trust receipt");}
   else if((status!="unreachable"&&status!="identity-rejected"&&status!="tls-failed")||!String.IsNullOrEmpty(leafDigest)||!String.IsNullOrEmpty(protocol))throw new InvalidDataException("Invalid service trust status");
  }
 }
 internal sealed class LocalServiceTrust {
  readonly string helper;
  public LocalServiceTrust():this(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"service-trust.exe")){}
  internal LocalServiceTrust(string helper){this.helper=Path.GetFullPath(helper);}
  public Task<ServiceTrustResult> Verify(TrustedServiceProfile profile,CancellationToken token){return Task.Run(()=>Execute(profile,token),token);}
  ServiceTrustResult Execute(TrustedServiceProfile profile,CancellationToken token){
   token.ThrowIfCancellationRequested();
   if(profile==null||!File.Exists(helper))throw new InvalidOperationException("Service trust helper unavailable");
   var parser=new JavaScriptSerializer(){MaxJsonLength=16384,RecursionLimit=8};
   var command=new ProcessStartInfo(helper){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=Path.GetDirectoryName(helper)};
   using(var process=Process.Start(command)){
    if(process==null)throw new IOException("Service trust helper unavailable");
    var output=process.StandardOutput.ReadToEndAsync();var error=process.StandardError.ReadToEndAsync();
    try{
     process.StandardInput.WriteLine(parser.Serialize(new{route=profile.Route,port=profile.Port,serviceName=profile.ServiceName,rootDER=Convert.ToBase64String(profile.RootDER())}));
     process.StandardInput.Close();
     var wait=Task.Run(()=>process.WaitForExit(8000));
     if(!wait.Wait(8500,token)||!wait.Result)throw new TimeoutException("Service verification timed out");
     if(!Task.WaitAll(new Task[]{output,error},1000)||process.ExitCode!=0||output.Result.Length>4096)throw new InvalidDataException("Service verification failed");
     var result=parser.Deserialize<ServiceTrustResult>(output.Result);
     if(result==null)throw new InvalidDataException("Missing service trust result");
     result.Validate(profile);token.ThrowIfCancellationRequested();return result;
    }finally{
     try{process.StandardInput.Close();}catch{}
     try{if(!process.HasExited){process.Kill();process.WaitForExit(1000);}}catch{}
    }
   }
  }
 }
}
