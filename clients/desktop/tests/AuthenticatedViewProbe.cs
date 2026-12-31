using System;
using System.IO;
using System.Drawing;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Diagnostics;
using System.Collections.Generic;
using RemoteLink;

internal static class AuthenticatedViewProbe {
 static readonly List<string> report=new List<string>();
 static void Check(bool ok,string label){if(!ok)throw new Exception(label);report.Add("PASS "+label);}
 static void Wait(Func<bool> condition,int seconds=30){var watch=Stopwatch.StartNew();while(watch.Elapsed.TotalSeconds<seconds){Application.DoEvents();if(condition())return;Thread.Sleep(40);}throw new Exception("Media wait timeout");}
 static Form Owner(){var f=new Form(){ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=new Point(-1900,-1900),Opacity=0};f.Show();return f;}
 [STAThread] static int Main(string[] args){
  Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
  Trace.Listeners.Add(new TextWriterTraceListener(Path.Combine(Path.GetDirectoryName(args[0]),"media-trace.txt")));
  Trace.AutoFlush=true;
  var keyA="OrbiReach.statusdiag."+Guid.NewGuid().ToString("N");var keyB="OrbiReach.statusdiag."+Guid.NewGuid().ToString("N");var provider=CngProvider.MicrosoftSoftwareKeyStorageProvider;
  var stop=new CancellationTokenSource();Task runA=null,runB=null;
  try{
   var storeA=new WindowsCngIdentityStore(keyA);var storeB=new WindowsCngIdentityStore(keyB);
   var idA=storeA.CreateExplicit();var idB=storeB.CreateExplicit();
   File.WriteAllBytes(args[3],storeA.CreateEnrollmentRequest(idA.Fingerprint));File.WriteAllBytes(args[5],storeB.CreateEnrollmentRequest(idB.Fingerprint));
   Wait(()=>File.Exists(args[4])&&File.Exists(args[6]),20);
   var profile=new TrustedServiceProfile("127.0.0.1",Int32.Parse(args[2]),"orbireach.test",File.ReadAllBytes(args[1]));
   var loginA=new LocalIdentityLogin(Path.Combine(Path.GetDirectoryName(args[0]),"service-trust.exe"),keyA);var loginB=new LocalIdentityLogin(Path.Combine(Path.GetDirectoryName(args[0]),"service-trust.exe"),keyB);
   DirectorySnapshot snapA=null,snapB=null;
   using(var formA=Owner())using(var formB=Owner())
   using(var a=new SecureViewController(formA,loginA.Queue,()=>stop.Cancel(),true))
   using(var b=new SecureViewController(formB,loginB.Queue,()=>stop.Cancel(),true)){
    runA=loginA.Run(profile,File.ReadAllBytes(args[4]),idA.Fingerprint,stop.Token,(receipt,tick)=>{try{formA.BeginInvoke(new Action(()=>{snapA=receipt.directory.snapshot;a.Observe(receipt.directory,tick);}));}catch{}});
    runB=loginB.Run(profile,File.ReadAllBytes(args[6]),idB.Fingerprint,stop.Token,(receipt,tick)=>{try{formB.BeginInvoke(new Action(()=>{snapB=receipt.directory.snapshot;b.Observe(receipt.directory,tick);}));}catch{}});
    Wait(()=>snapA!=null&&snapB!=null&&snapA.peers.Any(p=>p.fingerprint==idB.Fingerprint&&p.paired)&&snapB.peers.Any(p=>p.fingerprint==idA.Fingerprint&&p.paired));
    Check(!a.CanRequest(snapA.peers.Single())&&!b.ReceiveEnabled,"paired identity cannot grant screen viewing automatically");
    Check(b.SetReceive(true),"host explicitly enables receipt of connection requests");
    Wait(()=>b.ReceiveEnabled&&a.CanRequest(snapA.peers.Single()));
    a.Request(snapA.peers.Single());Wait(()=>b.Incoming);
    Check(!a.Connected&&!b.Connected&&!a.VideoSeen&&!b.VideoSeen,"no media connection or video before independent host confirmation");
    b.Accept();try{Wait(()=>a.VideoSeen&&a.Connected&&b.Connected,40);}catch{report.Add("DEBUG viewer "+a.Status+" / host "+b.Status+" / "+a.Connected+" "+b.Connected+" "+a.VideoSeen);throw;}
    Check(true,"actual native WebRTC synthetic video decoded over authenticated TLS signaling");
    Check(a.HasSession&&b.HasSession,"both controllers track one live authorized view");
    b.End();Check(!b.Connected&&!b.HasSession,"host stops its media immediately");
    Wait(()=>!a.HasSession&&!a.VideoSeen&&!a.Connected);
    Check(true,"viewer stops on authoritative authenticated state removal");
    a.Request(snapA.peers.Single());Wait(()=>b.Incoming);b.Decline();Wait(()=>!a.HasSession&&!a.VideoSeen);
    Check(true,"new viewing request requires fresh approval; decline opens no media");
    stop.Cancel();try{Task.WaitAll(new[]{runA,runB},4000);}catch{}
    formA.Close();formB.Close();
   }
   File.WriteAllLines(args[0],report);return 0;
  }catch(Exception e){report.Add("FAIL "+e);File.WriteAllLines(args[0],report);return 1;}
  finally{
   stop.Cancel();try{if(runA!=null&&runB!=null)Task.WaitAll(new[]{runA,runB},4000);}catch{}stop.Dispose();
   foreach(var key in new[]{keyA,keyB})if(CngKey.Exists(key,provider,CngKeyOpenOptions.UserKey)){using(var handle=CngKey.Open(key,provider,CngKeyOpenOptions.UserKey))handle.Delete();}
  }
 }
}
