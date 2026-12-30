using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RemoteLink {
 public sealed partial class MainForm:Form {
  static readonly Color Blue=Design.Accent, Ink=Design.Ink, Muted=Design.Muted, Pale=Design.Canvas, Border=Design.Line;
  readonly string joinAddress,joinKey,joinName;
  readonly ClientDiagnostics diagnostics=new ClientDiagnostics("main-window");
  LocalHub owned;
  HubApi api;
  string groupKey;
  TrustedServiceProfile trustedService;
  Session active;
  SessionSafetyLease safety;
  readonly HashSet<string> retiredSessions=new HashSet<string>();
  readonly Timer safetyClock=new Timer(){Interval=200};
  MediaWindow media;
  readonly Timer poll=new Timer(){Interval=850};
  bool ticking=false,ending=false,closing=false,started=false,layoutReady=false,startupComplete=false,requesting=false;
  readonly DotChip online=new DotChip();
  readonly Label myName=new Label(),myId=new Label(),hubNote=new Label();
  readonly Label count=new Label(),sessionState=new Label(),sessionNote=new Label();
  readonly Label status=new Label(),incomingTitle=new Label();
  readonly TextBox target=new TextBox(),searchBox=new TextBox();
  readonly DeviceList devices=new DeviceList();
  string listSignature="";
  readonly Label deviceEmpty=new Label();
  readonly StepStrip steps=new StepStrip();
  Control secureHint;
  readonly Button connect=new SoftButton(),end=new SoftButton(),accept=new SoftButton();
  readonly Button decline=new SoftButton(),groupButton=new SoftButton(),copyId=new SoftButton();
  readonly Button second=new SoftButton();
  Panel invitation;
  readonly Dictionary<string,Device> known=new Dictionary<string,Device>();
  public MainForm(string address = null, string key = null, string name = null) {
   joinAddress=address;
   joinKey=key;
   joinName=name;
   SuspendLayout();
   ConfigureWindow();
   Construct();
   ResumeLayout(true);
   BindWindowLifecycle();
  }

  private void ConfigureWindow() {
   AutoScaleDimensions=new SizeF(96F,96F);
   AutoScaleMode=AutoScaleMode.Dpi;
   Text="远程联接 · OrbiReach Windows";
   Size=new Size(1240,792);
   MinimumSize=new Size(1060,740);
   StartPosition=FormStartPosition.CenterScreen;
   BackColor=Pale;
   Font=new Font("Microsoft YaHei UI",9.5F);
   DoubleBuffered=true;
   try { Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
   catch(Exception error) { diagnostics.Report("window","icon_unavailable",error); }
  }

  private void BindWindowLifecycle() {
   poll.Tick+=async (sender,args)=>await Tick();
   safetyClock.Tick+=(sender,args)=>CheckPreviewSafety();
   safetyClock.Start();
   Shown+=async (sender,args)=>{
    if(started)return;
    started=true;
    await StartClient();
   };
   FormClosing+=(sender,args)=>CloseClient();
  }

  private void CheckPreviewSafety() {
   if(active==null)return;
   if(safety==null||safety.Remaining()<=0) {
    CloseLater("会话授权已失效或信令失联，已停止本地画面",true);
    return;
   }
   if(safety.AuthorizationSeconds<=15) {
    string title=safety.Phase=="accepted"?"当次观看授权剩余 ":"当前申请剩余 ";
    sessionNote.Text=title+safety.AuthorizationSeconds+" 秒，到期需重新申请。";
   }
  }

  private async Task DeclinePreview() {
   if(active==null)return;
   var request=active;
   var current=api;
   await End("已拒绝请求",false);
   try { if(current!=null)await current.Decide(request.id,false); }
   catch(Exception error) { diagnostics.Report("preview-decline","notify_failed",error); }
  }

  private void SetStatus(string message) {
   status.Text=message;
  }

  private bool HasPreviewIdentity {
   get { return api!=null&&api.Identity!=null; }
  }

  private void ReadyUi() {
   bool onlineNow=HasPreviewIdentity;
   string code=FriendlyDeviceCode.Normalize(target.Text);
   copyId.Enabled=onlineNow&&FriendlyDeviceCode.Valid(api.Identity.device.code);
   connect.Enabled=onlineNow&&FriendlyDeviceCode.Valid(code)&&code!=api.Identity.device.code
    &&active==null&&!ending&&!requesting&&retiredSessions.Count<1024;
   second.Enabled=onlineNow;
   groupButton.Enabled=true;
   UpdateOnlineIndicator();
  }

  private void UpdateOnlineIndicator() {
   bool onlineNow=HasPreviewIdentity;
   online.Text=onlineNow?"本地体验 · 在线":"未连接";
   online.ForeColor=onlineNow?Design.Green:Muted;
   online.Dot=online.ForeColor;
   online.Chip=onlineNow?Design.GreenSoft:Color.FromArgb(232,236,244);
   online.Invalidate();
  }

  private async Task StartClient() {
   try {
    await RegisterPreviewClient();
    ShowPreviewIdentity("本地体验");
    SetStatus("可输入对方设备码，或打开体验设备");
    poll.Start();
    ReadyUi();
    await Tick();
   } catch(Exception error) {
    if(owned!=null) {
     owned.Dispose();
     owned=null;
    }
    diagnostics.Report("preview-login","failed",error);
    SetStatus("本机连接暂不可用，请重启客户端再试");
    groupButton.Enabled=true;
   } finally {
    startupComplete=true;
   }
  }

  private async Task RegisterPreviewClient() {
   if(joinAddress!=null) {
    api=new HubApi(joinAddress);
    groupKey=joinKey;
    await api.Register(groupKey,joinName??Environment.MachineName,true);
    return;
   }
   owned=new LocalHub();
   await owned.Start();
   api=new HubApi(owned.Address);
   groupKey=owned.Secret;
   await api.Register(groupKey,Environment.MachineName,true);
  }

  private void ShowPreviewIdentity(string note) {
   myName.Text=api.Identity.device.name+" · Windows";
   myId.Text=FriendlyDeviceCode.Format(api.Identity.device.code);
   hubNote.Text=note;
  }

  private void DrawDevices(Device[] list) {
   known.Clear();
   foreach(var device in list??new Device[0]) {
    if(device!=null&&!String.IsNullOrEmpty(device.id))known[device.id]=device;
   }
   RefreshDeviceList();
   count.Text=known.Count+" 台设备在线";
  }

  private void RefreshDeviceList() {
   if(!HasPreviewIdentity)return;
   string query=searchBox.Text.Trim();
   string localId=api.Identity.device.id;
   string normalizedCode=FriendlyDeviceCode.Normalize(query);
   var rows=known.Values.Where(device=>String.IsNullOrEmpty(query)
    ||(device.name??"").IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0
    ||(device.code??"").IndexOf(normalizedCode,StringComparison.OrdinalIgnoreCase)>=0)
    .OrderByDescending(device=>device.id==localId).ThenBy(device=>device.name).ToArray();

   UpdateEmptyDeviceState(rows,localId,query);
   string signature=String.Join("|",rows.Select(device=>device.id+":"+device.name+":"+device.canShare));
   if(signature==listSignature)return;
   listSignature=signature;
   ReplaceDeviceRows(rows,localId);
  }

  private void UpdateEmptyDeviceState(Device[] rows,string localId,string query) {
   deviceEmpty.Visible=rows.Length==0||(rows.Length==1&&rows[0].id==localId&&String.IsNullOrEmpty(query));
   deviceEmpty.Top=Design.Px(this,rows.Length==0?123:160);
   deviceEmpty.Text=rows.Length==0?"没有匹配的设备，请尝试其他关键字。":"更多设备会出现在这里。可打开第二测试端体验连接。";
   if(deviceEmpty.Visible)deviceEmpty.BringToFront();
  }

  private void ReplaceDeviceRows(Device[] rows,string localId) {
   var selected=devices.SelectedItems.Count>0?devices.SelectedItems[0].Tag as Device:null;
   string selectedId=selected==null?"":selected.id;
   devices.BeginUpdate();
   try {
    devices.Items.Clear();
    foreach(var device in rows) {
     var item=CreateDeviceRow(device,localId);
     devices.Items.Add(item);
     if(device.id==selectedId)item.Selected=true;
    }
   } finally {
    // 即使填充列表失败，也必须恢复控件重绘。
    devices.EndUpdate();
   }
  }

  private static ListViewItem CreateDeviceRow(Device device,string localId) {
   var item=new ListViewItem(device.name+(device.id==localId?"（本机）":""));
   item.SubItems.Add("在线");
   item.SubItems.Add(device.canShare?"可共享邀请":"仅观看端");
   item.Tag=device;
   item.ToolTipText=device.name+" · "+FriendlyDeviceCode.Format(device.code);
   return item;
  }
  private string PeerName(string id) {
   if(String.IsNullOrEmpty(id))return "";
   Device device;
   return known.TryGetValue(id,out device)?device.name:id.Substring(0,Math.Min(8,id.Length));
  }

  private void SetSession(string title,string note) {
   sessionState.Text=title;
   sessionNote.Text=note;
   invitation.Visible=false;
   end.Visible=true;
   secureHint.Visible=true;
   steps.Visible=true;
   steps.Stage=active==null?0:active.state=="requested"?1:2;
   end.Enabled=active!=null;
   connect.Enabled=HasPreviewIdentity&&FriendlyDeviceCode.Valid(FriendlyDeviceCode.Normalize(target.Text))
    &&active==null&&!ending&&retiredSessions.Count<1024;
  }

  private bool BeginSafety(Session session,long requestStarted) {
   if(session==null||retiredSessions.Contains(session.id)||retiredSessions.Count>=1024)return false;
   try {
    var candidate=new SessionSafetyLease(session,requestStarted);
    if(candidate.Remaining()<=0) {
     retiredSessions.Add(session.id);
     return false;
    }
    safety=candidate;
    return true;
   } catch(Exception error) {
    diagnostics.Report("preview-authorization","invalid_lease",error);
    return false;
   }
  }

  private void Adopt(Session session) {
   active=session;
   bool requested=session.state=="requested";
   SetSession(requested?"等待授权":"会话已授权",
    requested?"等待对方确认，尚无共享画面。":"只读观看 · 可随时结束");
  }

  private void Incoming(Session session,long requestStarted) {
   if(!BeginSafety(session,requestStarted))return;
   active=session;
   SetSession("收到观看邀请","目标设备提出一次只读观看请求。");
   incomingTitle.Text=PeerName(session.viewer)+" 请求观看你的画面";
   invitation.Visible=true;
   steps.Visible=false;
   end.Visible=false;
   secureHint.Visible=false;
   accept.Enabled=true;
  }

  private async Task Request() {
   if(!HasPreviewIdentity||active!=null||ending||requesting||retiredSessions.Count>=1024)return;
   string code=FriendlyDeviceCode.Normalize(target.Text.Trim());
   if(!FriendlyDeviceCode.Valid(code)||code==api.Identity.device.code) {
    SetStatus("请输入有效的 9 位设备码");
    return;
   }
   requesting=true;
   connect.Enabled=false;
   try {
    var current=api;
    long requestStarted=SessionSafetyLease.NowTicks();
    var request=await current.Request(code);
    if(closing||api!=current||active!=null||!BeginSafety(request,requestStarted))
     throw new InvalidOperationException("会话授权已失效");
    Adopt(request);
    SetStatus("观看邀请已发送");
   } catch(Exception error) {
    diagnostics.Report("preview-request","failed",error);
    SetStatus("连接失败，请确认对方在线且设备码正确");
   } finally {
    requesting=false;
    if(!closing)ReadyUi();
   }
  }

  private async Task Accept() {
   if(active==null||!HasPreviewIdentity||safety==null||safety.Remaining()<=0
    ||api.Identity.device.id!=active.host||media!=null||active.state!="requested")return;
   accept.Enabled=false;
   invitation.Visible=false;
   SetSession("等待本地授权","请在独立会话窗口选择共享画面，未选择前不会采集。");
   string sessionId=active.id;
   try { await OpenMedia(true); }
   catch(Exception error) {
    diagnostics.Report("preview-media","open_failed",error);
    if(active!=null&&active.id==sessionId)CloseLater("媒体初始化失败");
   }
  }

  private async Task OpenMedia(bool host) {
   if(active==null||safety==null||safety.Remaining()<=0)return;
   var session=active;
   var guard=safety;
   var currentApi=api;
   var window=new MediaWindow(guard,PeerName(host?session.viewer:session.host),host,currentApi.Config.iceServers);
   media=window;
   BindPreviewMedia(window,session,guard,currentApi,host);
   window.Show(this);
   var completed=await Task.WhenAny(window.Ready,Task.Delay(15000));
   if(completed!=window.Ready)throw new TimeoutException("媒体组件未就绪");
   await window.Ready;
   if(!host&&IsCurrentMedia(window,session.id))await window.Send("viewerStart");
  }

  private bool IsCurrentMedia(MediaWindow window,string sessionId) {
   return media==window&&active!=null&&active.id==sessionId;
  }

  private void BindPreviewMedia(MediaWindow window,Session session,SessionSafetyLease guard,HubApi currentApi,bool host) {
   window.MediaEvent+=async message=>await HandlePreviewMedia(window,session,guard,currentApi,host,message);
   window.LocalClosed+=async()=>{
    if(media!=window)return;
    media=null;
    await End(window.StopReason??"会话已结束");
   };
  }

  private async Task HandlePreviewMedia(MediaWindow window,Session session,SessionSafetyLease guard,
   HubApi currentApi,bool host,Dictionary<string,object> message) {
   if(!IsCurrentMedia(window,session.id))return;
   string kind=Convert.ToString(message["type"]);
   try {
    if(kind=="hostReady"&&host&&active.state=="requested")
     await ConfirmPreviewCapture(window,session,guard,currentApi);
    else if((kind=="offer"&&!host)||(kind=="answer"&&host))
     await ForwardPreviewSignal(session,guard,currentApi,kind,message);
    else if(kind=="connected"||kind=="video")
     SetSession(host?"共享中":"已连接","加密媒体会话 · 仅观看");
    else if(kind=="error"||kind=="ended")
     await End(kind=="ended"?"共享已停止":"媒体连接异常，已停止");
   } catch(Exception error) {
    diagnostics.Report("preview-media","event_failed",error);
    if(IsCurrentMedia(window,session.id))CloseLater("会话失败，已停止");
   }
  }

  private async Task ConfirmPreviewCapture(MediaWindow window,Session session,SessionSafetyLease guard,HubApi currentApi) {
   long requestStarted=SessionSafetyLease.NowTicks();
   var accepted=await currentApi.Decide(session.id,true);
   if(media!=window||active==null||safety!=guard)return;
   if(!guard.Observe(accepted,requestStarted)||!guard.Accepted) {
    await End("会话授权失效");
    return;
   }
   window.RefreshLease();
   Adopt(accepted);
   SetSession("正在共享画面","只读会话 · 目标端可随时停止");
  }

  private async Task ForwardPreviewSignal(Session session,SessionSafetyLease guard,HubApi currentApi,
   string kind,Dictionary<string,object> message) {
   object value;
   if(!message.TryGetValue("sdp",out value)||!(value is string))throw new InvalidOperationException("缺少 SDP");
   if(!guard.Accepted) {
    await End("会话授权失效");
    return;
   }
   await currentApi.Signal(session.id,kind,(string)value);
  }

  private async void StartViewer(string sessionId) {
   try {
    if(active!=null&&active.id==sessionId&&media==null&&safety!=null&&safety.Accepted)await OpenMedia(false);
   } catch(Exception error) {
    diagnostics.Report("preview-media","viewer_open_failed",error);
    if(active!=null&&active.id==sessionId)CloseLater("媒体初始化失败");
   }
  }

  private async Task Tick() {
   if(ticking||closing||!HasPreviewIdentity)return;
   ticking=true;
   var current=api;
   long observed=SessionSafetyLease.NowTicks();
   try {
    var data=await current.Poll();
    if(closing||api!=current)return;
    DrawDevices(data.devices);
    var sessions=data.sessions??new Session[0];
    await ApplyPreviewSnapshot(sessions,current,observed);
    await ProcessPreviewEvents(data.events??new HubEvent[0],current,observed);
    FindIncomingPreview(sessions,current,observed);
    UpdateOnlineIndicator();
   } catch(Exception error) {
    diagnostics.Report("preview-poll","failed",error);
    if(api==current) {
     if(active!=null)CloseLater("连接异常，已停止本地画面",false);
     SetStatus("设备连接异常，请检查设备服务");
     online.Text="连接异常";
     online.ForeColor=Design.Danger;
     online.Dot=Design.Danger;
     online.Chip=Color.FromArgb(253,235,239);
     online.Invalidate();
    }
   } finally {
    ticking=false;
   }
  }

  private async Task ApplyPreviewSnapshot(Session[] sessions,HubApi current,long observed) {
   if(active==null)return;
   if(safety==null) {
    await End("会话授权不可用",false);
    return;
   }
   if(safety.IsOlder(observed))return;
   var found=sessions.FirstOrDefault(session=>session!=null&&session.id==active.id);
   if(!safety.Observe(found,observed)) {
    await End("会话授权已失效，本地画面已停止",false);
    return;
   }
   if(media!=null)media.RefreshLease();
   if(active!=null&&found!=null&&found.state=="accepted"&&active.state=="requested") {
    Adopt(found);
    if(found.viewer==current.Identity.device.id&&media==null)StartViewer(found.id);
   }
  }

  private async Task ProcessPreviewEvents(HubEvent[] events,HubApi current,long observed) {
   foreach(var item in events) {
    if(closing||api!=current||item==null||item.session==null||retiredSessions.Contains(item.session.id))continue;
    if(active==null||item.session.id!=active.id||safety==null||safety.IsOlder(observed))continue;
    if((item.type=="offer"||item.type=="answer")&&media!=null&&safety.Accepted)await media.Send(item.type,item.sdp);
    else if(item.type=="closed")await End("会话已结束："+item.session.reason,false);
   }
  }

  private void FindIncomingPreview(Session[] sessions,HubApi current,long observed) {
   if(active!=null||ending)return;
   var pending=sessions.FirstOrDefault(session=>session!=null&&session.host==current.Identity.device.id
    &&session.state=="requested"&&!retiredSessions.Contains(session.id));
   if(pending!=null)Incoming(pending,observed);
  }

  private async void CloseLater(string note,bool notify=true) {
   await End(note,notify);
  }

  private async Task End(string note,bool notify=true) {
   if(ending)return;
   ending=true;
   var session=active;
   active=null;
   var window=media;
   media=null;
   var guard=safety;
   safety=null;
   if(session!=null)retiredSessions.Add(session.id);
   if(guard!=null)guard.Stop("local session ended");
   if(window!=null)window.EndFromOwner();
   SetSession("等待连接",note);
   SetStatus(note);
   try {
    if(notify&&session!=null&&HasPreviewIdentity)await api.End(session.id);
   } catch(Exception error) {
    diagnostics.Report("preview-end","notify_failed",error);
    SetStatus("本地会话已关闭；远端确认未收到。");
   } finally {
    ending=false;
    if(!closing)ReadyUi();
   }
  }
  private void ShowSettings() {
   using(var dialog=new ClientSettingsDialog(GroupDialog,OpenIdentityLogin))dialog.ShowDialog(this);
  }

  private bool CanSwitchIdentity() {
   return startupComplete&&active==null&&!ending&&!requesting&&!closing;
  }

  private void OpenManagedDevices() {
   if(!CanSwitchIdentity()) {
    SetStatus("请先结束当前连接");
    return;
   }
   try {
    var profile=new ManagedDeviceProfileStore().Load();
    if(profile!=null) {
     ManagedDevicesWindow.Show(this,profile,LeavePreviewForLogin,new WindowsCngIdentityStore());
     if(api==null)SetStatus("已断开");
     return;
    }
   } catch(Exception error) {
    diagnostics.Report("managed-device","open_failed",error);
    SetStatus("设备服务暂不可用，请联系管理员");
    return;
   }
   if(HasPreviewIdentity) {
    devices.Focus();
    SetStatus("选择一台设备，或打开体验设备即可试用");
   } else SetStatus("设备服务暂不可用");
  }

  private void OpenIdentityLogin() {
   if(!CanSwitchIdentity()) {
    SetStatus("请先等待启动或结束当前会话");
    return;
   }
   using(var dialog=new IdentityLoginDialog(trustedService,new WindowsCngIdentityStore(),
    LeavePreviewForLogin,saveProfile:SaveManagedProfile))dialog.ShowDialog(this);
   if(api==null)SetStatus("安全登录已断开，未自动加入临时组");
  }

  private void SaveManagedProfile(ManagedDeviceProfile profile) {
   if(MessageBox.Show(this,"将当前设备服务保存为默认？","保存设备服务",MessageBoxButtons.YesNo)!=DialogResult.Yes)
    throw new OperationCanceledException();
   new ManagedDeviceProfileStore().SaveExplicit(profile);
  }

  private async Task LeavePreviewForLogin() {
   if(!CanSwitchIdentity())throw new InvalidOperationException();
   poll.Stop();
   var previous=api;
   var localHub=owned;
   api=null;
   groupKey=null;
   owned=null;
   ClearPreviewPresentation();
   SetStatus("已退出临时组，安全登录状态见登录窗口");
   ReadyUi();
   groupButton.Enabled=true;
   try { if(previous!=null)await previous.Logout(); }
   finally {
    if(previous!=null)previous.Dispose();
    if(localHub!=null)localHub.Dispose();
   }
  }

  private void ClearPreviewPresentation() {
   known.Clear();
   devices.Items.Clear();
   deviceEmpty.Visible=false;
   target.Clear();
   listSignature="";
   count.Text="0 台设备";
   myId.Text="—";
   myName.Text="未连接";
   hubNote.Text="安全登录";
  }

  private async Task GroupDialog() {
   TextBox address,input;
   using(var dialog=CreateGroupDialog(out address,out input)) {
    if(dialog.ShowDialog(this)!=DialogResult.OK)return;
    if(active!=null) {
     MessageBox.Show(this,"请先结束当前会话。");
     return;
    }
    string targetAddress=address.Text.Trim();
    if(api!=null&&api.BaseUri.AbsoluteUri==targetAddress) {
     MessageBox.Show(this,"当前已在这个设备组内。");
     return;
    }
    await JoinPreviewGroup(targetAddress,input.Text);
   }
  }

  private async Task JoinPreviewGroup(string address,string key) {
   HubApi candidate=null;
   try {
    candidate=new HubApi(address);
    await candidate.Register(key,Environment.MachineName,true);
    poll.Stop();
    var previous=api;
    api=candidate;
    candidate=null;
    if(previous!=null) {
     try { await previous.Logout(); }
     catch(Exception error) { diagnostics.Report("preview-group","previous_logout_failed",error); }
     previous.Dispose();
    }
    if(owned!=null) {
     owned.Dispose();
     owned=null;
    }
    groupKey=key;
    ShowPreviewIdentity("已加入设备组");
    ReadyUi();
    poll.Start();
    await Tick();
   } catch(Exception error) {
    if(candidate!=null)candidate.Dispose();
    diagnostics.Report("preview-group","join_failed",error);
    MessageBox.Show(this,"加入失败，请检查服务地址和连接信息。");
   }
  }

  private void CloseClient() {
   closing=true;
   poll.Stop();
   safetyClock.Stop();
   safetyClock.Dispose();
   if(safety!=null)safety.Stop("client closing");
   safety=null;
   var window=media;
   media=null;
   active=null;
   if(window!=null)window.EndFromOwner();
   if(api!=null) {
    try {
     if(!api.Logout().Wait(500))diagnostics.Report("preview-close","logout_timeout");
    } catch(Exception error) {
     diagnostics.Report("preview-close","logout_failed",error);
    }
    api.Dispose();
    api=null;
   }
   if(owned!=null) {
    owned.Dispose();
    owned=null;
   }
  }
 }
}
