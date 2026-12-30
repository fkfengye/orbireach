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
  public SelfTest(string path){report=path;ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;Location=new Point(-2000,-2000);Size=new Size(320,240);Opacity=0;Shown+=async(s,e)=>await Run();}
  void Check(bool ok,string title){if(!ok)throw new Exception(title);checks.Add("PASS "+title);}
  void ShowTest(MediaWindow w){w.ShowInTaskbar=false;w.StartPosition=FormStartPosition.Manual;w.Location=new Point(-1800,-1800);w.Size=new Size(680,480);w.Show();}
  sealed class Fixture {
   public Session Request;public SessionSafetyLease HostLease,ViewerLease;
   public bool HostReady,HostStop,ViewerStop;
   public string HostError,ViewerError;
   public readonly Queue<Tuple<HubApi,Dictionary<string,object>>> Outbound=new Queue<Tuple<HubApi,Dictionary<string,object>>>();
  }
  async Task<PollResult> PollGuard(HubApi api,SessionSafetyLease guard,MediaWindow window,bool push=true){
   var observed=SessionSafetyLease.NowTicks();var data=await api.Poll();
   var found=(data.sessions??new Session[0]).FirstOrDefault(x=>x.id==guard.SessionId);
   if(!guard.Observe(found,observed))throw new Exception("test signaling lease lost: "+guard.Failure);
   if(push)window.RefreshLease();return data;
  }
  async Task<Fixture> Establish(bool initial){
   long started=SessionSafetyLease.NowTicks();var request=await viewer.Request(host.Identity.device.id);
   var fixture=new Fixture(){Request=request,HostLease=new SessionSafetyLease(request,started),ViewerLease=new SessionSafetyLease(request,started)};
   if(initial)Check((await host.Poll()).events.Any(x=>x.type=="requested"),"native host sees explicit invitation");
   hb=new MediaWindow(fixture.HostLease,"synthetic viewer",true,host.Config.iceServers,true);
   va=new MediaWindow(fixture.ViewerLease,"synthetic host",false,viewer.Config.iceServers,true);
   hb.MediaEvent+=m=>{var kind=Convert.ToString(m["type"]);if(kind=="hostReady")fixture.HostReady=true;else if(kind=="answer")fixture.Outbound.Enqueue(Tuple.Create(host,m));else if(kind=="stopped")fixture.HostStop=true;else if(kind=="error")fixture.HostError=Convert.ToString(m.ContainsKey("message")?m["message"]:"error");};
   va.MediaEvent+=m=>{var kind=Convert.ToString(m["type"]);if(kind=="offer")fixture.Outbound.Enqueue(Tuple.Create(viewer,m));else if(kind=="stopped")fixture.ViewerStop=true;else if(kind=="error")fixture.ViewerError=Convert.ToString(m.ContainsKey("message")?m["message"]:"error");};
   ShowTest(hb);ShowTest(va);
   var ready=Task.WhenAll(hb.Ready,va.Ready);
   for(int i=0;i<60&&!ready.IsCompleted;i++){
    await PollGuard(host,fixture.HostLease,hb);await PollGuard(viewer,fixture.ViewerLease,va);await Task.Delay(300);
   }
   if(!ready.IsCompleted)throw new TimeoutException("WebView2 handshake");await ready;
   if(initial)Check(!hb.CapturePrepared,"native media windows do not capture before consent");
   await hb.Send("testCapture");bool accepted=false,startedMedia=false;
   for(int n=0;n<100;n++){
    if(fixture.HostError!=null||fixture.ViewerError!=null)throw new Exception("media error "+fixture.HostError+" "+fixture.ViewerError);
    if(fixture.HostReady&&!accepted){
     long t=SessionSafetyLease.NowTicks();var ss=await host.Decide(request.id,true);
     if(!fixture.HostLease.Observe(ss,t)||!fixture.HostLease.Accepted)throw new Exception("host consent lease failed");
     hb.RefreshLease();if(initial)Check(ss.state=="accepted"&&ss.scope=="view","synthetic test consent grants view only");accepted=true;
    }
    while(fixture.Outbound.Count>0){var entry=fixture.Outbound.Dequeue();await entry.Item1.Signal(request.id,Convert.ToString(entry.Item2["type"]),Convert.ToString(entry.Item2["sdp"]));}
    var vp=await PollGuard(viewer,fixture.ViewerLease,va);
    if(fixture.ViewerLease.Accepted&&!startedMedia){startedMedia=true;await va.Send("viewerStart");}
    foreach(var ev in vp.events??new HubEvent[0])if(ev.type=="answer")await va.Send("answer",ev.sdp);
    var hp=await PollGuard(host,fixture.HostLease,hb);
    foreach(var ev in hp.events??new HubEvent[0])if(ev.type=="offer")await hb.Send("offer",ev.sdp);
    if(va.Connected&&va.VideoSeen&&hb.Connected){if(initial)Check(true,"actual WebRTC synthetic video decoded in independent native session windows");return fixture;}
    await Task.Delay(300);
   }
   throw new Exception("live synthetic media did not establish");
  }
  void CloseMedia(){if(hb!=null){hb.EndFromOwner();hb=null;}if(va!=null){va.EndFromOwner();va=null;}}
  async Task Run(){
   try{
    hub=new LocalHub();await hub.Start();viewer=new HubApi(hub.Address);host=new HubApi(hub.Address);
    await viewer.Register(hub.Secret,"native-test-viewer",false);await host.Register(hub.Secret,"native-test-host",true);
    Check(viewer.Identity.device.id!=host.Identity.device.id,"native API registration and unique identity");
    var first=await Establish(true);
    Check(va.VideoSeen&&va.Connected&&hb.Connected,"live media connection");
    await hb.Send("stop");await host.End(first.Request.id);await va.Send("stop");
    for(int i=0;i<25&&(!first.HostStop||!first.ViewerStop);i++)await Task.Delay(100);
    Check(first.HostStop&&first.ViewerStop,"both embedded media adapters acknowledge stop");
    Check((await viewer.Poll()).sessions.Any(x=>x.id==first.Request.id&&x.state=="closed"),"native host end revokes session");
    CloseMedia();
    var second=await Establish(false);
    Check(va.VideoSeen&&va.Connected&&hb.Connected,"separate synthetic media connection established for silent loss test");
    // Keep host refreshed for a short head start, but stop sending viewer
    // lease messages while still observing real signaling. This isolates the
    // renderer watchdog from the native lease and real peer connectivity.
    long start=SessionSafetyLease.NowTicks();
    while(SessionSafetyLease.NowTicks()-start<1200){
     await PollGuard(host,second.HostLease,hb);await PollGuard(viewer,second.ViewerLease,va,false);await Task.Delay(200);
    }
    long silence=SessionSafetyLease.NowTicks();
    // Simulate a stalled host signaling path. Continue viewer polls without
    // forwarding renewals, so each independently expires by a different layer.
    for(int i=0;i<50;i++){
     await PollGuard(viewer,second.ViewerLease,va,false);
     if(hb.IsDisposed&&second.ViewerError!=null)break;
     await Task.Delay(200);
    }
    Check(second.ViewerError!=null&&second.ViewerError.Contains("\u6388\u6743")&&!va.Connected&&!va.VideoSeen&&second.ViewerLease.Remaining()>0,
     "renderer stops synthetic playback when native authorization refresh is lost despite fresh signaling");
    Check(hb.IsDisposed&&second.HostLease.Remaining()==0&&second.HostLease.Failure=="signaling lease expired",
     "native host suppresses media and closes when signaling is silent");
    Check(SessionSafetyLease.NowTicks()-silence<8500,"local silent-loss stop observed within bounded test window");
    Check(!second.HostLease.Observe(second.Request,SessionSafetyLease.NowTicks()),"late signaling cannot restore stopped native grant");
    await host.End(second.Request.id);CloseMedia();
    checks.Add("SUCCESS - source was a generated in-memory canvas; no user screen was captured.");
    Environment.ExitCode=0;
   }catch(Exception ex){checks.Add("FAIL "+ex.ToString());Environment.ExitCode=1;}
   finally{
    CloseMedia();if(viewer!=null)viewer.Dispose();if(host!=null)host.Dispose();if(hub!=null)hub.Dispose();
    File.WriteAllLines(report,checks.ToArray());Close();
   }
  }
 }
}
