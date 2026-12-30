using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace RemoteLink {
 internal sealed class IdentityLoginReceipt {
  public string protocol{get;set;} public string serviceName{get;set;}
  public string certificateId{get;set;} public string identityFingerprint{get;set;}
  public DirectoryResponse directory{get;set;}
  internal void Validate(TrustedServiceProfile p,byte[] cert,string fingerprint){
   if(protocol!="TLS 1.3"||serviceName!=p.ServiceName||certificateId!=CertificateInspection.Digest(cert)||identityFingerprint!=fingerprint)
    throw new InvalidDataException("Unexpected authenticated login receipt");
   if(directory==null)throw new InvalidDataException("Missing authenticated directory");directory.Validate(fingerprint);
  }
 }
 // One explicitly requested foreground login. Owns its child process and
 // kept-open stdin pipe; cancellation or parent death terminates the lease.
 internal sealed class LocalIdentityLogin {
  readonly string helper,testKey;
  readonly object sync=new object();DirectoryCommand queued;bool live;
  internal bool Queue(DirectoryCommand command){lock(sync){if(!live||queued!=null||command==null||!command.Valid())return false;queued=command;return true;}}
  public LocalIdentityLogin():this(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"service-trust.exe"),null){}
  internal LocalIdentityLogin(string helper,string testKey){this.helper=Path.GetFullPath(helper);this.testKey=testKey;}
  public Task Run(TrustedServiceProfile profile,byte[] certificate,string fingerprint,CancellationToken token,Action<IdentityLoginReceipt,long> observed){
   var copy=(byte[])certificate.Clone();return Task.Run(()=>Execute(profile,copy,fingerprint,token,observed),token);
  }
  void Execute(TrustedServiceProfile profile,byte[] certificate,string fingerprint,CancellationToken token,Action<IdentityLoginReceipt,long> observed){
   token.ThrowIfCancellationRequested();
   if(profile==null||certificate.Length==0||certificate.Length>8192||!CertificateInspection.Hex(fingerprint,64)||observed==null||!File.Exists(helper))throw new InvalidDataException("Login configuration unavailable");
   var parser=new JavaScriptSerializer(){MaxJsonLength=270336,RecursionLimit=8};
   var info=new ProcessStartInfo(helper,testKey==null?"--authenticated-directory-login":"--authenticated-directory-login-test"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=Path.GetDirectoryName(helper)};
   using(var process=Process.Start(info)){
    if(process==null)throw new IOException("Login helper unavailable");
    process.StandardError.ReadToEndAsync();
    try{
     var values=new System.Collections.Generic.Dictionary<string,object>{{"route",profile.Route},{"port",profile.Port},{"serviceName",profile.ServiceName},{"rootDER",Convert.ToBase64String(profile.RootDER())},{"certificate",Convert.ToBase64String(certificate)},{"identityFingerprint",fingerprint}};
     if(testKey!=null)values.Add("keyName",testKey);
     process.StandardInput.WriteLine(parser.Serialize(values));process.StandardInput.Flush();
     bool first=true;
     while(true){
      token.ThrowIfCancellationRequested();
      long started=Stopwatch.GetTimestamp();var next=process.StandardOutput.ReadLineAsync();
      if(!next.Wait(first?6500:4000,token))throw new TimeoutException("Authenticated status timed out");
      var line=next.Result;
      if(String.IsNullOrEmpty(line)||line.Length>270336)throw new IOException("Authenticated connection ended");
      var receipt=parser.Deserialize<IdentityLoginReceipt>(line);
      if(receipt==null)throw new InvalidDataException("Missing status");
      receipt.Validate(profile,certificate,fingerprint);token.ThrowIfCancellationRequested();
      DirectoryCommand pending;
      lock(sync){live=true;pending=queued;queued=null;}
      observed(receipt,started);first=false;
      if(pending!=null){token.ThrowIfCancellationRequested();process.StandardInput.WriteLine(parser.Serialize(pending));process.StandardInput.Flush();}
     }
    }finally{
     lock(sync){live=false;queued=null;}
     try{process.StandardInput.Close();}catch{}
     try{if(!process.HasExited&&!process.WaitForExit(1500)){process.Kill();process.WaitForExit(1000);}}catch{}
    }
   }
  }
 }
}
