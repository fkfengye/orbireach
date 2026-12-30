using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RemoteLink {
 // UI-thread controller for a single consent-based viewing session. It never
 // carries credentials, captures before user consent, or sends input.
 internal sealed class SecureViewController:IDisposable {
  readonly Form owner;
  readonly Func<DirectoryCommand,bool> send;
  readonly Action abort;
  readonly bool synthetic;
  readonly HashSet<string> retired=new HashSet<string>();
  readonly Timer clock=new Timer(){Interval=200};
  DirectorySnapshot latest;
  Session active;
  SessionSafetyLease lease;
  MediaWindow media;
  string outgoingPeer,lastSignal;
  bool hostPrepared,disposed,requestPending,receiveRequested;
  internal event Action Changed;
  internal string Status{get;private set;}
  internal bool HasSession{get{return active!=null||requestPending;}}
  internal bool Incoming{get{return active!=null&&latest!=null&&active.host==latest.selfDeviceId&&active.state=="requested"&&media==null;}}
  internal bool ReceiveEnabled{get{return latest!=null&&latest.receiveEnabled;}}
  internal bool VideoSeen{get{return media!=null&&media.VideoSeen;}}
  internal bool Connected{get{return media!=null&&media.Connected;}}
  internal bool CanRequest(DirectoryPeer p){return !disposed&&latest!=null&&!HasSession&&p!=null&&p.paired&&p.canReceive;}
  internal SecureViewController(Form owner,Func<DirectoryCommand,bool> send,Action abort,bool synthetic=false){
   this.owner=owner;this.send=send;this.abort=abort;this.synthetic=synthetic;Status="等待连接";
   clock.Tick+=(s,e)=>{if(active!=null&&(lease==null||lease.Remaining()<=0))Stop("连接已停止",true);};clock.Start();
  }
  void State(string text){Status=text;if(Changed!=null)Changed();}
  bool Queue(DirectoryCommand command){if(disposed||latest==null)return false;return send(command);}
  internal bool SetReceive(bool enabled){
   if(!Queue(new DirectoryCommand(enabled?"view-ready":"view-pause")))return false;receiveRequested=enabled;
   if(!enabled&&active!=null&&active.host==latest.selfDeviceId)Stop("已暂停接收连接",false);
   return true;
  }
  internal void Request(DirectoryPeer peer){
   if(!CanRequest(peer))return;
   if(!Queue(new DirectoryCommand("view-request",peer.deviceId,peer.fingerprint))) {State("请稍后重试");return;}
   outgoingPeer=peer.deviceId;requestPending=true;State("正在请求连接…");
  }
  internal void Observe(DirectoryResponse response,long tick){
   if(disposed)return;
   if(response==null||response.snapshot==null){latest=null;Stop("已断开",false);return;}
   var fresh=(long)(tick*1000.0/Stopwatch.Frequency);
   latest=response.snapshot;var next=latest.view;
   if(response.operation=="view-request"&&response.result=="rejected"&&active==null){requestPending=false;outgoingPeer=null;State("连接请求未通过");}
   if(next==null){if(response.operation=="view-request"){requestPending=false;outgoingPeer=null;}if(active!=null)Stop("连接已结束",false);else if(Changed!=null)Changed();return;}
   if(retired.Contains(next.id)){if(active!=null)Stop("连接已停止",false);return;}
   if(active==null){
    if(next.state!="requested"){RejectUnexpected(next);return;}
    bool viewer=next.viewer==latest.selfDeviceId;
    bool host=next.host==latest.selfDeviceId;
    if(!(viewer&&requestPending&&outgoingPeer==next.host)&&!(host&&latest.receiveEnabled)){RejectUnexpected(next);return;}
    requestPending=false;active=next;hostPrepared=false;lastSignal=null;
    try{lease=new SessionSafetyLease(next,fresh);}catch{RejectUnexpected(next);return;}
    if(lease.Remaining()<=0){Stop("请求已失效",true);return;}
    var peer=latest.peers.FirstOrDefault(p=>p.deviceId==(viewer?next.host:next.viewer));
    State(viewer?"等待对方确认":FriendlyDeviceCode.Format(peer==null?null:peer.code)+" 请求观看屏幕");
   }else{
    if(active.id!=next.id||lease==null||!lease.Observe(next,fresh)){Stop("连接已停止",true);return;}
    string old=active.state;active=next;
    if(next.state=="accepted"&&old=="requested"){
     bool host=next.host==latest.selfDeviceId;
     if(host&&(!hostPrepared||media==null)){Stop("连接未获得本机同意",true);return;}
     State(host?"正在共享屏幕":"正在连接画面");
     if(!host&&media==null)OpenMedia(false);
    }
    if(media!=null)media.RefreshLease();
   }
   if(latest.signal!=null&&active!=null&&lease!=null&&lease.Accepted&&media!=null){
    var signal=latest.signal;
    if(signal.sessionId==active.id&&lastSignal!=signal.kind){lastSignal=signal.kind;Deliver(signal);}
   }
   if(Changed!=null)Changed();
  }
  void RejectUnexpected(Session next){retired.Add(next.id);if(!Queue(new DirectoryCommand("view-end",session:next.id))&&abort!=null)abort();Stop("连接未获确认",false);}
  internal void Accept(){if(!Incoming||lease==null||lease.Remaining()<=0)return;State("请选择要共享的画面");OpenMedia(true);}
  internal void Decline(){if(active==null)return;string id=active.id;Stop("已拒绝连接",false);if(!Queue(new DirectoryCommand("view-reject",session:id))&&abort!=null)abort();}
  internal void End(){Stop("已断开连接",true);}
  async void OpenMedia(bool host){
   var session=active;var guard=lease;if(session==null||guard==null||guard.Remaining()<=0||media!=null)return;
   MediaWindow w=null;
   try{
    var peer=latest.peers.FirstOrDefault(p=>p.deviceId==(host?session.viewer:session.host));
    w=new MediaWindow(guard,"设备 "+FriendlyDeviceCode.Format(peer==null?null:peer.code),host,new object[0],synthetic);media=w;
    w.MediaEvent+=msg=>{
     if(media!=w||active==null||active.id!=session.id||guard.Remaining()<=0)return;
     string kind=Convert.ToString(msg["type"]);
     if(kind=="hostReady"&&host&&active.state=="requested"&&!hostPrepared){hostPrepared=true;if(!Queue(new DirectoryCommand("view-accept",session:session.id)))Stop("连接未获确认",true);}
     else if((kind=="offer"&&!host)||(kind=="answer"&&host)){
      object value;if(!guard.Accepted||!msg.TryGetValue("sdp",out value)||!(value is string)||!Queue(new DirectoryCommand("view-signal",session:session.id,kind:kind,sdp:(string)value)))Stop("连接已停止",true);
     }else if(kind=="video"||kind=="connected"){State(host?"正在共享屏幕":"正在观看");}
     else if(kind=="ended"||kind=="error"||kind=="stopped"){Stop("连接已结束",true);}
    };
    w.LocalClosed+=()=>{if(media==w)Stop("已断开连接",true);};
    if(synthetic){w.ShowInTaskbar=false;w.StartPosition=FormStartPosition.Manual;w.Location=new System.Drawing.Point(-1900,-1900);w.Opacity=0;}
    w.Show(owner);
    var ready=await Task.WhenAny(w.Ready,Task.Delay(15000));
    if(ready!=w.Ready)throw new TimeoutException();await w.Ready;
    if(host&&synthetic&&media==w&&active!=null)await w.Send("testCapture");
    if(!host&&media==w&&active!=null&&guard.Accepted)await w.Send("viewerStart");
   }catch{if(media==w)Stop("画面连接未建立",true);}
  }
  async void Deliver(DirectorySignal signal){
   var w=media;try{if(w!=null&&lease!=null&&lease.Accepted)await w.Send(signal.kind,signal.sdp);}catch{if(media==w)Stop("画面连接未建立",true);}
  }
  void Stop(string note,bool notify){
   var s=active;active=null;requestPending=false;outgoingPeer=null;hostPrepared=false;lastSignal=null;
   var guard=lease;lease=null;var w=media;media=null;if(s!=null){retired.Add(s.id);if(retired.Count>1024&&abort!=null)abort();}
   if(guard!=null)guard.Stop(note);if(w!=null)w.EndFromOwner();State(note);
   if(notify&&s!=null&&!Queue(new DirectoryCommand("view-end",session:s.id))&&abort!=null)abort();
  }
  public void Dispose(){if(disposed)return;bool pause=receiveRequested||ReceiveEnabled;Stop("已断开",true);if(pause&&!Queue(new DirectoryCommand("view-pause"))&&abort!=null)abort();disposed=true;clock.Dispose();}
 }
}
