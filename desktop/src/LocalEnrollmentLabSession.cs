using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace RemoteLink {
 // Owns one foreground lab process. No endpoints or server trust changes.
 internal sealed class LocalEnrollmentLabSession:IDisposable {
  sealed class Proposal {
   public string type{get;set;} public string mode{get;set;} public string id{get;set;}
   public string requestDigest{get;set;} public string identityFingerprint{get;set;} public string expires{get;set;}
  }
  sealed class Result {
   public string type{get;set;} public string mode{get;set;} public string certificate{get;set;}
   public string certificateId{get;set;} public string identityFingerprint{get;set;} public string requestDigest{get;set;}
  }
  readonly Process process;
  readonly JavaScriptSerializer json=new JavaScriptSerializer(){MaxJsonLength=16384,RecursionLimit=8};
  bool disposed,decided;
  public string ProposalId{get;private set;}
  public string RequestDigest{get;private set;}
  public string IdentityFingerprint{get;private set;}
  public DateTimeOffset Expires{get;private set;}
  private LocalEnrollmentLabSession(Process process){this.process=process;process.StandardInput.AutoFlush=true;process.StandardError.ReadToEndAsync();}
  public static async Task<LocalEnrollmentLabSession> Begin(byte[] csr,string expectedDigest,string expectedFingerprint){
   if(csr==null||csr.Length==0||csr.Length>4096||!CertificateInspection.Hex(expectedDigest,64)||!CertificateInspection.Hex(expectedFingerprint,64)||CertificateInspection.Digest(csr)!=expectedDigest)
    throw new InvalidDataException("Invalid local public CSR");
   var exe=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"enrollment-lab.exe");
   var info=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=Path.GetDirectoryName(exe)};
   var child=Process.Start(info);if(child==null)throw new IOException("Local lab unavailable");
   var session=new LocalEnrollmentLabSession(child);
   try{
    await session.WriteLine(session.json.Serialize(new{type="begin",csr=Convert.ToBase64String(csr)}));
    var p=session.json.Deserialize<Proposal>(await session.ReadLine());
    DateTimeOffset deadline;
    if(p==null||p.type!="proposal"||p.mode!="local-lab"||!CertificateInspection.Hex(p.id,32)||
       p.requestDigest!=expectedDigest||p.identityFingerprint!=expectedFingerprint||
       !DateTimeOffset.TryParse(p.expires,CultureInfo.InvariantCulture,DateTimeStyles.None,out deadline)||
       deadline<=DateTimeOffset.UtcNow||deadline-DateTimeOffset.UtcNow>TimeSpan.FromSeconds(90))throw new InvalidDataException("Invalid or expired local proposal");
    session.ProposalId=p.id;session.RequestDigest=p.requestDigest;session.IdentityFingerprint=p.identityFingerprint;session.Expires=deadline;return session;
   }catch{session.Dispose();throw;}
  }
  async Task WriteLine(string value){
   var task=Task.Run(()=>process.StandardInput.WriteLine(value));
   if(await Task.WhenAny(task,Task.Delay(5000))!=task)throw new TimeoutException("Local lab input timeout");await task;
  }
  async Task<string> ReadLine(){
   var task=process.StandardOutput.ReadLineAsync();
   if(await Task.WhenAny(task,Task.Delay(5000))!=task)throw new TimeoutException("Local lab reply timeout");
   string value=await task;if(String.IsNullOrEmpty(value)||value.Length>16384)throw new InvalidDataException("Invalid lab response");
   return value;
  }
  public async Task<byte[]> Decide(bool approve){
   if(disposed||decided)throw new InvalidOperationException("Proposal already consumed");
   decided=true;
   try{
    if(approve&&DateTimeOffset.UtcNow>=Expires)throw new InvalidOperationException("Proposal expired");
    await WriteLine(json.Serialize(new{type="decide",id=ProposalId,requestDigest=RequestDigest,identityFingerprint=IdentityFingerprint,approve=approve}));
    process.StandardInput.Close();
    var result=json.Deserialize<Result>(await ReadLine());
    bool exited=await Task.Run(()=>process.WaitForExit(3000));
    if(!exited||process.ExitCode!=0||result==null||result.mode!="local-lab")throw new InvalidDataException("Local lab failed");
    if(!approve){if(result.type!="declined"||!String.IsNullOrEmpty(result.certificate))throw new InvalidDataException("Unexpected decision result");return null;}
    if(result.type!="issued"||result.identityFingerprint!=IdentityFingerprint||result.requestDigest!=RequestDigest||!CertificateInspection.Hex(result.certificateId,64))throw new InvalidDataException("Certificate result mismatch");
    var der=Convert.FromBase64String(result.certificate);
    if(der.Length==0||der.Length>8192||CertificateInspection.Digest(der)!=result.certificateId)throw new InvalidDataException("Certificate digest mismatch");
    return der;
   }finally{Dispose();}
  }
  public void Dispose(){
   if(disposed)return;disposed=true;
   try{process.StandardInput.Close();}catch{}
   try{if(!process.HasExited){process.Kill();process.WaitForExit(1000);}}catch{}
   process.Dispose();
  }
 }
}
