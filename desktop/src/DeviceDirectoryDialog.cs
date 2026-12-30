using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace RemoteLink {
 // Only the live authenticated directory is visible. Device fingerprints bind
 // every command; the existing two-sided approval window is never automatic.
 internal sealed class DeviceDirectoryDialog:Form {
  readonly Func<DirectoryCommand,bool> send;
  readonly ListView peers=new ListView(),proposals=new ListView();
  readonly SoftButton invite=new SoftButton(),review=new SoftButton(),revoke=new SoftButton(),close=new SoftButton(),connect=new SoftButton(),acceptView=new SoftButton(),declineView=new SoftButton(),endView=new SoftButton();
 readonly CheckBox receive=new CheckBox();readonly Label viewState=new Label();readonly SecureViewController viewer;bool syncing;
  readonly Label status=new Label(),header=new Label();
  DirectorySnapshot snapshot;
  internal DeviceDirectoryDialog(Func<DirectoryCommand,bool> send,DirectoryResponse initial,Action abort=null,long initialTick=0){
   this.send=send;viewer=new SecureViewController(this,send,abort);SuspendLayout();AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
   Text="我的设备 · OrbiReach";ClientSize=new Size(680,615);FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;MinimizeBox=false;StartPosition=FormStartPosition.CenterParent;BackColor=Design.Surface;Font=Design.Font(10);
   At(new IconTile("shield",Design.AccentSoft,Design.Accent),24,18,46,46);At(Caption("我的设备",17,true,Design.Ink),84,18,570,30);At(header,84,49,570,24);header.Font=Design.Font(10);header.ForeColor=Design.Muted;
   At(Caption("在线设备",11,true,Design.Ink),24,85,350,26);receive.Name="directoryReceive";receive.Text="接收连接请求";receive.Font=Design.Font(10,true);At(receive,420,83,236,28);
   Configure(peers,"directoryPeers","设备码","连接关系",470,135);At(peers,24,115,632,135);
   Style(invite,"添加设备",true,"directoryInvite");Style(revoke,"移除设备",false,"directoryRevoke");Style(connect,"连接",true,"directoryConnect");At(connect,24,260,142,36);At(invite,178,260,142,36);At(revoke,332,260,142,36);
   At(Caption("待确认的添加请求",11,true,Design.Ink),24,307,632,26);
   Configure(proposals,"directoryProposals","对方设备码","审批状态",460,145);At(proposals,24,337,632,90);
   Style(review,"确认添加",true,"directoryReview");Style(close,"关闭",false,"directoryClose");At(review,24,438,158,36);At(close,536,553,120,36);
   status.Name="directoryResult";status.Font=Design.Font(9);status.ForeColor=Design.Muted;At(status,198,438,450,36);
 At(Caption("连接状态",11,true,Design.Ink),24,487,632,25);viewState.Name="directoryViewStatus";viewState.Font=Design.Font(10);viewState.ForeColor=Design.Muted;At(viewState,24,516,632,26);
 Style(acceptView,"同意观看",true,"directoryAcceptView");Style(declineView,"拒绝",false,"directoryDeclineView");Style(endView,"断开连接",false,"directoryEndView");At(acceptView,24,553,145,36);At(declineView,181,553,120,36);At(endView,313,553,142,36);
   viewer.Changed+=RefreshView;receive.CheckedChanged+=(s,e)=>{if(syncing)return;if(!viewer.SetReceive(receive.Checked))RefreshView();};connect.Click+=(s,e)=>viewer.Request(SelectedPeer());acceptView.Click+=(s,e)=>viewer.Accept();declineView.Click+=(s,e)=>viewer.Decline();endView.Click+=(s,e)=>viewer.End();FormClosed+=(s,e)=>viewer.Dispose();
 peers.SelectedIndexChanged+=(s,e)=>Buttons();proposals.SelectedIndexChanged+=(s,e)=>Buttons();
   invite.Click+=(s,e)=>Invite();review.Click+=(s,e)=>Review();proposals.DoubleClick+=(s,e)=>Review();revoke.Click+=(s,e)=>Revoke();close.Click+=(s,e)=>Close();
   Shown+=(s,e)=>{foreach(var list in new[]{peers,proposals}){list.Columns[1].Width=Design.Px(this,145);list.Columns[0].Width=Math.Max(100,list.ClientSize.Width-list.Columns[1].Width-Design.Px(this,8));}};
   ResumeLayout(true);UpdateDirectory(initial,initialTick);
  }
  static Label Caption(string text,float size,bool bold,Color color){return new Label(){Text=text,Font=Design.Font(size,bold),ForeColor=color,TextAlign=ContentAlignment.MiddleLeft,BackColor=Color.Transparent};}
  void At(Control c,int x,int y,int w,int h){c.SetBounds(x,y,w,h);Controls.Add(c);}
  static void Style(SoftButton b,string text,bool primary,string name){b.Name=name;b.Text=text;b.Primary=primary;b.FillColor=primary?Design.Accent:Design.Surface;b.TextColor=primary?Color.White:Design.Ink;b.BorderVisible=!primary;}
  static void Configure(ListView l,string name,string first,string last,int w1,int w2){l.Name=name;l.View=View.Details;l.FullRowSelect=true;l.MultiSelect=false;l.HideSelection=false;l.ShowItemToolTips=true;l.Columns.Add(first,w1);l.Columns.Add(last,w2);l.Font=Design.Font(9.5f);}
  static string Short(string fp){return fp.Substring(0,20)+"…"+fp.Substring(54);}
  DirectoryPeer SelectedPeer(){return snapshot==null||peers.SelectedItems.Count!=1?null:snapshot.peers.FirstOrDefault(p=>p.deviceId==(string)peers.SelectedItems[0].Tag);}
  DirectoryProposal SelectedProposal(){return snapshot==null||proposals.SelectedItems.Count!=1?null:snapshot.proposals.FirstOrDefault(p=>p.id==(string)proposals.SelectedItems[0].Tag);}
  void Buttons(){var p=SelectedPeer();var q=SelectedProposal();connect.Enabled=viewer.CanRequest(p);invite.Enabled=p!=null&&!p.paired&&!snapshot.proposals.Any(v=>v.peerFingerprint==p.fingerprint);revoke.Enabled=p!=null&&p.paired;review.Enabled=q!=null&&q.Deadline>DateTimeOffset.UtcNow;}
  internal void SetConnecting(){header.Text="正在连接设备服务…";status.Text="请稍候";}
  internal void SetDisconnected(string explanation){
   UpdateDirectory(null);
   status.Text=explanation;
  }
  void RefreshView(){if(IsDisposed||Disposing)return;syncing=true;receive.Checked=viewer.ReceiveEnabled;receive.Enabled=snapshot!=null;syncing=false;viewState.Text=viewer.Status;acceptView.Enabled=declineView.Enabled=viewer.Incoming;endView.Enabled=viewer.HasSession;Buttons();}
 internal void UpdateDirectory(DirectoryResponse response,long observedTick=0){
   if(IsDisposed||Disposing)return;
   string selection=peers.SelectedItems.Count==1?(string)peers.SelectedItems[0].Tag:null;string pending=proposals.SelectedItems.Count==1?(string)proposals.SelectedItems[0].Tag:null;
   var previous=snapshot;snapshot=response==null?null:response.snapshot;
   peers.BeginUpdate();proposals.BeginUpdate();
   try{
    peers.Items.Clear();proposals.Items.Clear();
    if(snapshot!=null){
     foreach(var p in snapshot.peers){var item=new ListViewItem(FriendlyDeviceCode.Format(p.code));item.Tag=p.deviceId;item.ToolTipText=FriendlyDeviceCode.Format(p.code);item.SubItems.Add(p.paired?"已配对":"未配对");peers.Items.Add(item);if(p.deviceId==selection)item.Selected=true;}
     foreach(var p in snapshot.proposals){var item=new ListViewItem(FriendlyDeviceCode.Format(snapshot.peers.First(x=>x.fingerprint==p.peerFingerprint).code));item.Tag=p.id;item.ToolTipText=FriendlyDeviceCode.Format(snapshot.peers.First(x=>x.fingerprint==p.peerFingerprint).code);item.SubItems.Add(p.localApproved?"等待对方":p.peerApproved?"对方已批准":"双方待确认");proposals.Items.Add(item);if(p.id==pending)item.Selected=true;}
    }
   }finally{peers.EndUpdate();proposals.EndUpdate();}
   header.Text=snapshot==null?"连接已失效":"本机 "+FriendlyDeviceCode.Format(snapshot.selfCode)+"  ·  "+snapshot.peers.Length+" 台设备在线";
   if(response==null)status.Text="已断开，操作不可用";else if(response.result=="rejected")status.Text="请求被拒绝或已失效";
   else if(previous!=null&&snapshot.peers.Any(p=>p.paired&&previous.peers.Any(q=>q.fingerprint==p.fingerprint&&!q.paired)))status.Text="双方已确认配对";
   else if(response.operation=="begin")status.Text="邀请已发出，等待双方确认";
   else if(response.operation=="approve")status.Text="已批准，等待对方";
   else if(response.operation=="reject")status.Text="配对已取消";
   else if(response.operation=="revoke")status.Text="配对信任已撤销";
   viewer.Observe(response,observedTick==0?System.Diagnostics.Stopwatch.GetTimestamp():observedTick);RefreshView();
  }
  void Queue(DirectoryCommand command){status.Text=send(command)?"已提交，等待服务确认":"未提交：连接失效或已有待处理请求";}
  void Invite(){var p=SelectedPeer();if(p==null||!invite.Enabled)return;Queue(new DirectoryCommand("begin",p.deviceId,p.fingerprint));}
  void Review(){
   var p=SelectedProposal();if(p==null||p.Deadline<=DateTimeOffset.UtcNow)return;
   string local=snapshot.selfFingerprint;bool accepted;
   using(var f=new PairingConsentDialog(p.id,local,p.peerFingerprint,p.Deadline))accepted=f.ShowDialog(this)==DialogResult.OK&&f.Approved;
   if(snapshot==null||snapshot.selfFingerprint!=local||!snapshot.proposals.Any(q=>q.id==p.id&&q.peerFingerprint==p.peerFingerprint&&q.Deadline>DateTimeOffset.UtcNow)){status.Text="审批已失效";return;}
   if(accepted&&p.localApproved){status.Text="已批准，请等待对方";return;}
   Queue(new DirectoryCommand(accepted?"approve":"reject",fp:p.peerFingerprint,proposal:p.id));
  }
  void Revoke(){var p=SelectedPeer();if(p==null||!p.paired)return;if(MessageBox.Show(this,"确认撤销与该设备的配对信任？\n"+FriendlyDeviceCode.Format(p.code),"移除设备",MessageBoxButtons.YesNo,MessageBoxIcon.Warning)!=DialogResult.Yes)return;
   if(snapshot==null||!snapshot.peers.Any(q=>q.fingerprint==p.fingerprint&&q.paired))return;Queue(new DirectoryCommand("revoke",fp:p.fingerprint));
  }
 }
}
