using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
namespace RemoteLink {
 internal sealed class SelfTest:Form {
  readonly string report;readonly List<string> checks=new List<string>();LocalHub hub;HubApi viewer,host;MediaWindow va,hb;
  public SelfTest(string path){report=path;ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;Location=new Point(-2000,-2000);Size=new Size(320,240);Opacity=0;Shown+=async (s,e)=>await Run();}
  void Check(bool ok,string title){if(!ok)throw new Exception(title);checks.Add("PASS "+title);}
  void ShowTest(MediaWindow w){w.ShowInTaskbar=false;w.StartPosition=FormStartPosition.Manual;w.Location=new Point(-1800,-1800);w.Size=new Size(680,480);w.Show();}
  async Task Timeout(Task t,string name){if(await Task.WhenAny(t,Task.Delay(22000))!=t)throw new TimeoutException(name);await t;}
  async Task Run(){
   try{
    hub=new LocalHub();await hub.Start();
    viewer=new HubApi(hub.Address);host=new HubApi(hub.Address);
    await viewer.Register(hub.Secret,"native-test-viewer",false);await host.Register(hub.Secret,"native-test-host",true);
    Check(viewer.Identity.device.id!=host.Identity.device.id,"native API registration and unique identity");
    var request=await viewer.Request(host.Identity.device.id);
    Check((await host.Poll()).events.Any(x=>x.type=="requested"),"native host sees explicit invitation");
    bool hostReady=false,hostStop=false,viewerStop=false;string fail=null;
    var outbound=new Queue<Tuple<HubApi,Dictionary<string,object>>>();
    hb=new MediaWindow(request.id,"synthetic viewer",true,host.Config.iceServers,true);
    va=new MediaWindow(request.id,"synthetic host",false,viewer.Config.iceServers,true);
    hb.MediaEvent+=m=>{var kind=Convert.ToString(m["type"]);if(kind=="hostReady")hostReady=true;else if(kind=="answer")outbound.Enqueue(Tuple.Create(host,m));else if(kind=="stopped")hostStop=true;else if(kind=="error")fail="host "+(m.ContainsKey("message")?m["message"]:"error");};
    va.MediaEvent+=m=>{var kind=Convert.ToString(m["type"]);if(kind=="offer")outbound.Enqueue(Tuple.Create(viewer,m));else if(kind=="stopped")viewerStop=true;else if(kind=="error")fail="viewer "+(m.ContainsKey("message")?m["message"]:"error");};
    ShowTest(hb);ShowTest(va);
    await Timeout(Task.WhenAll(hb.Ready,va.Ready),"WebView2 handshake");
    Check(!hb.CapturePrepared,"native media windows do not capture before consent");
    await hb.Send("testCapture");
    bool accepted=false,started=false;
    for(int n=0;n<100;n++){
     if(fail!=null)throw new Exception(fail);
     if(hostReady&&!accepted){var ss=await host.Decide(request.id,true);Check(ss.state=="accepted"&&ss.scope=="view","synthetic test consent grants view only");accepted=true;}
     while(outbound.Count>0){var entry=outbound.Dequeue();await entry.Item1.Signal(request.id,Convert.ToString(entry.Item2["type"]),Convert.ToString(entry.Item2["sdp"]));}
     foreach(var ev in (await viewer.Poll()).events){if(ev.type=="accepted"&&!started){started=true;await va.Send("viewerStart");}else if(ev.type=="answer"){await va.Send("answer",ev.sdp);}}
     foreach(var ev in (await host.Poll()).events){if(ev.type=="offer")await hb.Send("offer",ev.sdp);}
     if(va.Connected&&va.VideoSeen&&hb.Connected){Check(true,"actual WebRTC synthetic video decoded in independent native session windows");break;}
     await Task.Delay(300);
    }
    Check(va.VideoSeen&&va.Connected&&hb.Connected,"live media connection");
    await hb.Send("stop");await host.End(request.id);await va.Send("stop");
    for(int i=0;i<25&&(!hostStop||!viewerStop);i++)await Task.Delay(100);
    Check(hostStop&&viewerStop,"both embedded media adapters acknowledge stop");
    Check((await viewer.Poll()).sessions.Any(x=>x.id==request.id&&x.state=="closed"),"native host end revokes session");
    checks.Add("SUCCESS - source was a generated in-memory canvas; no user screen was captured.");
    Environment.ExitCode=0;
   }catch(Exception ex){checks.Add("FAIL "+ex.ToString());Environment.ExitCode=1;}
   finally{
    if(hb!=null)hb.EndFromOwner();if(va!=null)va.EndFromOwner();
    if(viewer!=null)viewer.Dispose();if(host!=null)host.Dispose();if(hub!=null)hub.Dispose();
    File.WriteAllLines(report,checks.ToArray());Close();
   }
  }
 }
}