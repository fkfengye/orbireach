using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading.Tasks;
namespace RemoteLink {
 public sealed class LocalHub:IDisposable {
  Process proc;
  public string Address{get;private set;}
  public string Secret{get;private set;}
  public async Task Start(){
   var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();
   int port=((IPEndPoint)listener.LocalEndpoint).Port;listener.Stop();
   Address="http://127.0.0.1:"+port+"/";
   var bytes=new byte[24];using(var rng=RandomNumberGenerator.Create())rng.GetBytes(bytes);
   Secret=BitConverter.ToString(bytes).Replace("-","").ToLowerInvariant();
   var root=AppDomain.CurrentDomain.BaseDirectory;
   var exe=Path.Combine(root,"remote-hub.exe");
   if(!File.Exists(exe))throw new FileNotFoundException("缺少本机服务组件，请保留整个客户端目录。");
   var psi=new ProcessStartInfo(exe,"-listen 127.0.0.1:"+port+" -desktop=false"){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=root,RedirectStandardOutput=true,RedirectStandardError=true};
   psi.EnvironmentVariables["REMOTE_OWNER_SECRET"]=Secret;
   proc=Process.Start(psi);
   proc.OutputDataReceived+=(s,e)=>{};proc.ErrorDataReceived+=(s,e)=>{};proc.BeginOutputReadLine();proc.BeginErrorReadLine();
   using(var wc=new WebClient()){wc.Proxy=null;
    for(int i=0;i<35;i++){
     if(proc.HasExited)throw new InvalidOperationException("本机服务启动失败 ("+proc.ExitCode+")");
     try{string config=await wc.DownloadStringTaskAsync(new Uri(Address+"api/config"));if(config.Contains("\"scope\":\"view\""))return;}catch(WebException){}
     await Task.Delay(150);
    }
   }
   throw new InvalidOperationException("本机服务未就绪。");
  }
  public void Dispose(){if(proc!=null){try{if(!proc.HasExited){proc.Kill();proc.WaitForExit(2000);}}catch{}proc.Dispose();proc=null;}Secret=null;}
 }
}