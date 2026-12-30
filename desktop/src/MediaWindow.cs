using System;
using System.IO;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using System.Collections.Generic;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace RemoteLink {
 public sealed class MediaWindow:Form {
  static readonly Uri PageUri=new Uri("https://remotehub-media.local/index.html");
  readonly JavaScriptSerializer json=new JavaScriptSerializer(){MaxJsonLength=131072};
  readonly WebView2 view=new WebView2(){Dock=DockStyle.Fill};
  readonly Label status=new Label(){AutoSize=true,ForeColor=Color.White,Font=new Font("Microsoft YaHei UI",11F)};
  readonly string role;readonly string sessionId;readonly object[] ice;readonly bool synthetic;
  readonly SessionSafetyLease lease;
  readonly Timer safetyTimer=new Timer(){Interval=200};
  long leaseSequence;
  public string StopReason{get;private set;}
  readonly TaskCompletionSource<bool> ready=new TaskCompletionSource<bool>();
  bool closeFromOwner=false,initialized=false,allowCapture=false,stopped=false;
  public event Action<Dictionary<string,object>> MediaEvent;
  public event Action LocalClosed;
  public bool Connected{get;private set;}
  public bool VideoSeen{get;private set;}
  public bool CapturePrepared{get;private set;}
  internal MediaWindow(SessionSafetyLease lease,string peerName,bool host,object[] iceServers,bool testOnly=false){
   if(lease==null||lease.Remaining()<=0)throw new InvalidOperationException("Session authorization unavailable");
   this.lease=lease;string id=lease.SessionId;
   SuspendLayout();AutoScaleDimensions=new SizeF(96F,96F);AutoScaleMode=AutoScaleMode.Dpi;sessionId=id;role=host?"host":"viewer";ice=iceServers??new object[0];synthetic=testOnly;
   Text="远程联接 · "+(host?"正在共享":"远程查看")+" — "+peerName;
   StartPosition=FormStartPosition.CenterParent;Size=new Size(1000,675);MinimumSize=new Size(640,420);
   BackColor=Color.FromArgb(15,20,32);
   var top=new Panel(){Dock=DockStyle.Top,Height=72,BackColor=Color.FromArgb(25,32,49)};
   var icon=new IconTile(host?"monitor":"link",Color.FromArgb(55,67,103),Color.White);icon.Location=new Point(19,15);icon.Size=new Size(42,42);top.Controls.Add(icon);
   var heading=new Label(){Text=peerName,ForeColor=Color.White,Font=Design.Font(11.5f,true),TextAlign=ContentAlignment.MiddleLeft,Location=new Point(75,10),Size=new Size(450,25),AutoEllipsis=true};top.Controls.Add(heading);
   status.AutoSize=false;status.Font=Design.Font(9);status.ForeColor=Color.FromArgb(163,176,205);status.Text=host?"等待您选择共享画面 · 仅观看":"正在建立只读连接";status.Location=new Point(75,36);status.Size=new Size(470,24);top.Controls.Add(status);
   var pill=new DotChip(){Text="只读已授权",ForeColor=Color.FromArgb(203,217,255),Chip=Color.FromArgb(52,64,105),Dot=Color.FromArgb(144,170,255),Size=new Size(132,31)};top.Controls.Add(pill);
   var end=new SoftButton(){Text=host?"停止共享":"断开连接",Size=new Size(138,39),FillColor=Color.FromArgb(159,45,65),TextColor=Color.White,BorderVisible=false,IconName="stop",Radius=9,Primary=true};end.Click+=(s,e)=>Close();top.Controls.Add(end);
   Action arrange=()=>{Func<int,int> d=n=>Design.Px(this,n);end.Location=new Point(top.ClientSize.Width-d(158),d(16));pill.Location=new Point(end.Left-d(147),d(20));status.Width=Math.Max(d(180),pill.Left-d(85));heading.Width=status.Width;pill.Visible=top.ClientSize.Width>d(740);}; bool readyLayout=false;top.Resize+=(s,e)=>{if(readyLayout)arrange();};Shown+=(s,e)=>{readyLayout=true;arrange();};DpiChanged+=(s,e)=>{if(IsHandleCreated)BeginInvoke(new Action(()=>arrange()));};
   Controls.Add(view);Controls.Add(top);ResumeLayout(true);
   Shown+=async (s,e)=>{try{await Init();}catch(Exception ex){ready.TrySetException(ex);Emit(new Dictionary<string,object>{{"type","error"},{"message","媒体组件初始化失败："+ex.Message}});}};
   FormClosing+=(s,e)=>{StopNow();if(!closeFromOwner&&LocalClosed!=null)LocalClosed();};
   safetyTimer.Tick+=(s,e)=>{if(lease.Remaining()<=0)SafetyStop();else if(lease.Accepted&&lease.AuthorizationSeconds<=15)status.Text="授权剩余 "+lease.AuthorizationSeconds+" 秒，到期自动停止";};Shown+=(s,e)=>safetyTimer.Start();
  }
  public Task Ready{get{return ready.Task;}}
  async Task Init(){
   if(initialized||stopped)return;initialized=true;
   var baseDir=AppDomain.CurrentDomain.BaseDirectory;
   var folder=Path.Combine(baseDir,"media");
   if(!File.Exists(Path.Combine(folder,"index.html")))throw new FileNotFoundException("缺少媒体适配器文件");
   var data=Path.Combine(baseDir,".runtime","wv-"+Guid.NewGuid().ToString("N"));
   var environment=await CoreWebView2Environment.CreateAsync(null,data);
   await view.EnsureCoreWebView2Async(environment);
   if(stopped||lease.Remaining()<=0){SafetyStop();return;}
   var core=view.CoreWebView2;
   core.SetVirtualHostNameToFolderMapping("remotehub-media.local",folder,CoreWebView2HostResourceAccessKind.DenyCors);
   core.Settings.AreDevToolsEnabled=false;core.Settings.AreDefaultContextMenusEnabled=false;core.Settings.IsStatusBarEnabled=false;
   core.Settings.AreHostObjectsAllowed=false;core.Settings.IsWebMessageEnabled=true;
   core.NavigationStarting+=(s,a)=>{if(!String.Equals(a.Uri,PageUri.AbsoluteUri,StringComparison.Ordinal))a.Cancel=true;};
   core.NewWindowRequested+=(s,a)=>a.Handled=true;
   core.PermissionRequested+=(s,a)=>{a.State=CoreWebView2PermissionState.Deny;};
   core.ScreenCaptureStarting+=(s,a)=>{if(role!="host"||!allowCapture||stopped||lease.Remaining()<=0||!String.Equals(core.Source,PageUri.AbsoluteUri,StringComparison.Ordinal)){a.Cancel=true;}};
   core.WebMessageReceived+=(s,a)=>{if(stopped||!String.Equals(a.Source,PageUri.AbsoluteUri,StringComparison.Ordinal))return;try{
    if(a.WebMessageAsJson.Length>100000)return;var msg=json.Deserialize<Dictionary<string,object>>(a.WebMessageAsJson);
    if(msg==null||!msg.ContainsKey("type"))return;string kind=Convert.ToString(msg["type"]);
    if(kind=="ready"){if(ready.Task.IsCompleted)return;int ms=lease.Remaining();if(ms<=0){SafetyStop();return;}allowCapture=role=="host";Post(new {type="configure",role=role,sessionId=sessionId,iceServers=ice,test=synthetic,leaseMs=ms,leaseUntil=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()+ms,leaseSequence=++leaseSequence,accepted=lease.Accepted});ready.TrySetResult(true);return;}
    if(!msg.ContainsKey("sessionId")||Convert.ToString(msg["sessionId"])!=sessionId)return;
    if(kind=="hostReady"&&role=="host"){CapturePrepared=true;allowCapture=false;status.Text="共享画面已选定 · 等待会话授权";}
    if(kind=="connected"){if(!lease.Accepted){SafetyStop();return;}Connected=true;status.Text=role=="host"?"正在共享 · 可随时停止":"已连接 · 只读观看";}
    if(kind=="video"){if(!lease.Accepted){SafetyStop();return;}VideoSeen=true;}
    if(kind=="error"){status.Text="媒体错误 · 已停止";}
    if(kind=="stopped"||kind=="error"||kind=="ended"){Connected=false;VideoSeen=false;CapturePrepared=false;}
    if(kind=="hostReady"||kind=="offer"||kind=="answer"||kind=="connected"||kind=="video"||kind=="error"||kind=="ended"||kind=="stopped")Emit(msg);
   }catch(Exception ex){Emit(new Dictionary<string,object>{{"type","error"},{"message",ex.Message},{"sessionId",sessionId}});}};
   core.ProcessFailed+=(s,a)=>{if(!stopped)Emit(new Dictionary<string,object>{{"type","error"},{"message","媒体进程已停止"},{"sessionId",sessionId}});};
   core.Navigate(PageUri.AbsoluteUri);
  }
  void Emit(Dictionary<string,object> m){if(MediaEvent!=null)MediaEvent(m);}
  void Post(object message){
   if(stopped||view.CoreWebView2==null||view.CoreWebView2.Source!=PageUri.AbsoluteUri)return;
   view.CoreWebView2.PostWebMessageAsJson(json.Serialize(message));
  }
  internal void RefreshLease(){
   if(stopped)return;
   int ms=lease.Remaining();if(ms<=0){SafetyStop();return;}
   if(!ready.Task.IsCompleted||ready.Task.IsCanceled||ready.Task.IsFaulted)return;
   Post(new{type="lease",sessionId=sessionId,leaseMs=ms,leaseUntil=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()+ms,leaseSequence=++leaseSequence,accepted=lease.Accepted});
  }
  public async Task Send(string type,string sdp=null){
   await Ready;if(stopped)return;
   if(type!="stop"&&lease.Remaining()<=0){SafetyStop();return;}
   if((type=="viewerStart"||type=="offer"||type=="answer")&&!lease.Accepted){SafetyStop();return;}
   Post(new {type=type,sessionId=sessionId,sdp=sdp});
  }
  void SafetyStop(){
   if(stopped)return;StopReason="会话授权已失效或信令失联，已立即停止本地画面";
   StopNow();if(!IsDisposed)Close();
  }
  void StopNow(){
   if(stopped)return;allowCapture=false;safetyTimer.Stop();Connected=false;VideoSeen=false;CapturePrepared=false;lease.Stop("local media closed");
   try{Post(new{type="stop",sessionId=sessionId});}catch{}
   stopped=true;ready.TrySetCanceled();try{view.Dispose();}catch{}
  }
  public void EndFromOwner(){closeFromOwner=true;StopNow();if(!IsDisposed)Close();}
  protected override void Dispose(bool disposing){if(disposing)safetyTimer.Dispose();base.Dispose(disposing);}
 }
}
