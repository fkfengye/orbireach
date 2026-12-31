using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using RemoteLink;

internal static class MediaStartupProbe {
 static readonly List<string> report=new List<string>();
 static void Check(bool ok,string message){report.Add((ok?"PASS ":"FAIL ")+message);}
 sealed class Fixture:IMediaBrowser {
  public readonly TaskCompletionSource<bool> EnvironmentGate=new TaskCompletionSource<bool>();
  public readonly TaskCompletionSource<bool> ControlGate=new TaskCompletionSource<bool>();
  public int EnvironmentCalls,ControlCalls,ConfigureCalls,NavigationCalls,DisposeCalls;
  public bool WrongThread;
  public readonly List<string> Posts=new List<string>();
  readonly int thread=Thread.CurrentThread.ManagedThreadId;
  readonly Panel surface=new Panel(){Dock=DockStyle.Fill};
  Action<string,string> receive;Action failed;Func<string,bool> capture;
  public Control Control{get{return surface;}}
  void CheckThread(){if(Thread.CurrentThread.ManagedThreadId!=thread)WrongThread=true;}
  public Task CreateEnvironmentAsync(string runtimeFolder){CheckThread();EnvironmentCalls++;return EnvironmentGate.Task;}
  public Task InitializeControlAsync(){CheckThread();ControlCalls++;return ControlGate.Task;}
  public void Configure(string folder,Func<string,bool> mayCapture,Action<string,string> onMessage,Action onFailed){
   CheckThread();ConfigureCalls++;capture=mayCapture;receive=onMessage;failed=onFailed;
  }
  public void Navigate(){CheckThread();NavigationCalls++;}
  public void Post(string json){CheckThread();Posts.Add(json);}
  public void Dispose(){CheckThread();DisposeCalls++;surface.Dispose();}
  public void Ready(){if(receive!=null)receive(MediaPageProtocol.PageUri.AbsoluteUri,"{\"type\":\"ready\"}");}
  public void Fault(){if(failed!=null)failed();}
  public bool AllowsCapture(){return capture!=null&&capture(MediaPageProtocol.PageUri.AbsoluteUri);}
 }
 sealed class Clock {
  public DateTimeOffset Wall=new DateTimeOffset(2026,12,31,10,0,0,TimeSpan.Zero);
  public long Tick=100000;
  public SessionSafetyLease Lease(string id,string state="accepted"){
   var s=new Session(){id=id,host="host",viewer="viewer",scope="view",state=state,expires=Wall.AddSeconds(60).ToString("o")};
   return new SessionSafetyLease(s,Tick,()=>Wall,()=>Tick);
  }
 }
 static void Pump(){for(int i=0;i<12;i++){Application.DoEvents();Thread.Sleep(10);}}
 static MediaWindow Open(Fixture browser,SessionSafetyLease lease){
  var w=new MediaWindow(lease,"synthetic",false,new object[0],true,browser);
  w.ShowInTaskbar=false;w.StartPosition=FormStartPosition.Manual;w.Location=new Point(-1900,-1900);w.Opacity=0;
  w.Show();Pump();return w;
 }
 static void CloseDuringStartup(bool duringControl,bool fail){
  var c=new Clock();var l=c.Lease(duringControl?"control":"environment");var b=new Fixture();
  int closed=0,events=0;
  using(var w=Open(b,l)){
   w.LocalClosed+=()=>closed++;w.MediaEvent+=m=>events++;
   Check(b.EnvironmentCalls==1,"environment starts once");
   if(duringControl){b.EnvironmentGate.SetResult(true);Pump();Check(b.ControlCalls==1,"control initialization started");}
   w.Close();Pump();
   if(duringControl){if(fail)b.ControlGate.SetException(new InvalidOperationException("fixture"));else b.ControlGate.SetResult(true);}
   else{if(fail)b.EnvironmentGate.SetException(new InvalidOperationException("fixture"));else b.EnvironmentGate.SetResult(true);}
   Pump();
   string label=duringControl?"control":"environment";
   Check(duringControl||b.ControlCalls==0,label+" close never starts next SDK phase");
   Check(b.ConfigureCalls==0&&b.NavigationCalls==0,label+" close never navigates");
   Check(w.Ready.IsCanceled&&!w.Connected&&!w.VideoSeen&&!w.CapturePrepared,label+" close leaves readiness terminal and no media");
   Check(events==0,label+" late completion/fault emits no event");
   Check(l.Remaining()==0&&closed==1&&b.DisposeCalls==1&&!b.WrongThread,label+" close revokes once and stays on UI thread");
   w.EndFromOwner();Check(b.DisposeCalls==1&&closed==1,label+" repeated end is idempotent");
  }
 }
 static void Fresh(){
  var c=new Clock();var l=c.Lease("fresh");var b=new Fixture();
  using(var w=Open(b,l)){
   int uiThread=Thread.CurrentThread.ManagedThreadId;
   var readyThread=w.Ready.ContinueWith(t=>Thread.CurrentThread.ManagedThreadId,
    CancellationToken.None,TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
   b.EnvironmentGate.SetResult(true);Pump();b.ControlGate.SetResult(true);Pump();b.Ready();Pump();
   Check(readyThread.IsCompleted&&readyThread.Result==uiThread,"ready callback retains existing UI completion semantics");
   Check(w.Ready.Status==TaskStatus.RanToCompletion&&b.NavigationCalls==1,"fresh fixture initializes and reaches ready");
   Check(!b.AllowsCapture(),"viewer never gains capture permission");
   w.EndFromOwner();b.Fault();b.Ready();Pump();
   Check(b.DisposeCalls==1&&l.Remaining()==0&&!w.Connected,"fresh fixture stops once");
  }
 }
 static void CheckProtocol(){
  var protocol=new MediaPageProtocol();string kind;
  var source=MediaPageProtocol.PageUri.AbsoluteUri;var session="fixture";
  Check(protocol.Decode("https://wrong.invalid/index.html","{\"type\":\"ready\"}",session,out kind)==null,
   "wrong origin cannot deliver ready");
  Check(protocol.Decode(source,new string('x',100001),session,out kind)==null,
   "oversized message rejected before parser");
  Check(protocol.Decode(source,"{}",session,out kind)==null,"missing message type rejected");
  Check(protocol.Decode(source,"{\"type\":\"ready\"}",session,out kind)!=null&&kind=="ready",
   "exact bundled source ready retains existing behavior");
  Check(protocol.Decode(source,"{\"type\":\"video\",\"sessionId\":\"other\"}",session,out kind)==null,
   "wrong session rejected");
  var encoded=protocol.Encode(new{type="video",sessionId=session});
  Check(protocol.Decode(source,encoded,session,out kind)!=null&&kind=="video",
   "existing encoded session message round trips");
 }
 static void ExpireDuringStartup(){
  var c=new Clock();var l=c.Lease("expired");var b=new Fixture();int closed=0;
  using(var w=Open(b,l)){
   w.LocalClosed+=()=>closed++;
   c.Tick+=5000;c.Wall=c.Wall.AddSeconds(5);
   b.EnvironmentGate.SetResult(true);Pump();
   Check(b.ControlCalls==0&&b.NavigationCalls==0,"expired startup never initializes control or navigates");
   Check(w.Ready.IsCanceled&&l.Remaining()==0&&closed==1&&b.DisposeCalls==1,
    "expired startup closes and revokes exactly once");
  }
 }
 [STAThread] static int Main(string[] args){
  Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
  try{
   CloseDuringStartup(false,false);CloseDuringStartup(true,false);
   CloseDuringStartup(false,true);CloseDuringStartup(true,true);ExpireDuringStartup();Fresh();CheckProtocol();
  }catch(Exception e){report.Add("FAIL "+e.GetType().Name+": "+e.Message);}
  finally{File.WriteAllLines(args[0],report.ToArray());}
  return report.Any(x=>x.StartsWith("FAIL "))?1:0;
 }
}
