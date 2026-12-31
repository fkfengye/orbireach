using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace RemoteLink {
 internal sealed class LocalServiceTrust {
  readonly string helper;
  readonly ClientDiagnostics diagnostics;

  public LocalServiceTrust():this(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"service-trust.exe")){}
  internal LocalServiceTrust(string helper,ClientDiagnostics diagnostics=null){
   this.helper=Path.GetFullPath(helper);
   this.diagnostics=diagnostics??new ClientDiagnostics("local_service_trust");
  }

  public Task<ServiceTrustResult> Verify(TrustedServiceProfile profile,CancellationToken token){
   return Task.Run(()=>Execute(profile,token),token);
  }

  ServiceTrustResult Execute(TrustedServiceProfile profile,CancellationToken token){
   token.ThrowIfCancellationRequested();
   if(profile==null)throw new InvalidOperationException("Service profile unavailable");
   var receipt=DiagnosticHelperProcess.Run(helper,"",diagnostics,token,process=>Exchange(process,profile),8000);
   diagnostics.Report("verification",receipt.status);
   return receipt;
  }

  static ServiceTrustResult Exchange(LocalLabProcess process,TrustedServiceProfile profile){
   var parser=new JavaScriptSerializer(){MaxJsonLength=16384,RecursionLimit=8};
   var request=parser.Serialize(new{
    route=profile.Route,port=profile.Port,serviceName=profile.ServiceName,
    rootDER=Convert.ToBase64String(profile.RootDER())
   });
   DiagnosticHelperProcess.Send(process,request);
   string output=process.ReadOutput(4096,8500).GetAwaiter().GetResult();
   var result=parser.Deserialize<ServiceTrustResult>(output);
   if(result==null)throw new InvalidDataException("Missing service trust result");
   result.Validate(profile);
   return result;
  }
 }
}
