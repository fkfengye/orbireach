using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RemoteLink {
 public sealed class MainForm:Form {
  static readonly Color Blue=Design.Accent, Ink=Design.Ink, Muted=Design.Muted, Pale=Design.Canvas, Border=Design.Line;
  readonly string joinAddress,joinKey,joinName;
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
  readonly Label myName=new Label(),myId=new Label(), hubNote=new Label(),count=new Label(),sessionState=new Label(),sessionNote=new Label(),status=new Label(),incomingTitle=new Label();
  readonly TextBox target=new TextBox(),searchBox=new TextBox();
  readonly DeviceList devices=new DeviceList();
  string listSignature="";
  readonly Label deviceEmpty=new Label();
  readonly StepStrip steps=new StepStrip();
  Control secureHint;
  readonly Button connect=new SoftButton(),end=new SoftButton(),accept=new SoftButton(),decline=new SoftButton(),groupButton=new SoftButton(),copyId=new SoftButton(),second=new SoftButton();
  Panel invitation;
  readonly Dictionary<string,Device> known=new Dictionary<string,Device>();
  public MainForm(string address=null,string key=null,string name=null){
   SuspendLayout();AutoScaleDimensions=new SizeF(96F,96F);AutoScaleMode=AutoScaleMode.Dpi;joinAddress=address;joinKey=key;joinName=name;
   Text="远程联接 · OrbiReach Windows";Size=new Size(1240,792);MinimumSize=new Size(1060,740);StartPosition=FormStartPosition.CenterScreen;BackColor=Pale;Font=new Font("Microsoft YaHei UI",9.5F);DoubleBuffered=true; try{Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);}catch{}
   Construct();ResumeLayout(true);poll.Tick+=async (s,e)=>await Tick();
   safetyClock.Tick+=(s,e)=>{if(active!=null&&(safety==null||safety.Remaining()<=0))CloseLater("会话授权已失效或信令失联，已停止本地画面",true);else if(active!=null&&safety!=null&&safety.AuthorizationSeconds<=15){sessionNote.Text=(safety.Phase=="accepted"? "当次观看授权剩余 ": "当前申请剩余 ")+safety.AuthorizationSeconds+" 秒，到期需重新申请。";}};safetyClock.Start();
   Shown+=async (s,e)=>{if(started)return;started=true;await StartClient();};
   FormClosing+=(s,e)=>CloseClient();
  }
  Label Caption(string value,float size=10,Color? color=null,bool bold=false){
   return new Label(){Text=value,AutoSize=false,ForeColor=color??Ink,Font=Design.Font(size,bold),BackColor=Color.Transparent,TextAlign=ContentAlignment.MiddleLeft};
  }
  void LabelAt(Panel p,Label l,string value,int x,int y,int w,int h,float size,Color color,bool bold=false){l.Text=value;l.Location=new Point(x,y);l.Size=new Size(w,h);l.ForeColor=color;l.Font=Design.Font(size,bold);l.BackColor=Color.Transparent;l.TextAlign=ContentAlignment.MiddleLeft;p.Controls.Add(l);}
  Button StyleButton(Button b,string text,bool primary=false){
   b.Text=text;b.Font=Design.Font(10,true);b.Cursor=Cursors.Hand;b.Height=38;
   var soft=b as SoftButton;
   if(soft!=null){soft.Primary=primary;soft.FillColor=primary?Blue:Color.White;soft.TextColor=primary?Color.White:Ink;soft.BorderVisible=!primary;soft.BorderColor=Border;soft.ForeColor=soft.TextColor;}
   else{b.FlatStyle=FlatStyle.Flat;b.FlatAppearance.BorderSize=primary?0:1;b.FlatAppearance.BorderColor=Border;b.BackColor=primary?Blue:Color.White;b.ForeColor=primary?Color.White:Ink;}
   return b;
  }
  void At(Control parent,Control c,int x,int y,int w,int h){c.Location=new Point(x,y);c.Size=new Size(w,h);parent.Controls.Add(c);}
  RoundedCard Card(){return new RoundedCard(){Surface=Color.White};}
  SoftButton Nav(string text,string icon,bool selected){
   var b=new SoftButton(){Text=text,IconName=icon,AlignLeft=true,Radius=10,BorderVisible=false,FillColor=selected?Design.AccentSoft:Design.Surface,TextColor=selected?Blue:Muted,Font=Design.Font(10.5f,selected)};
   b.ForeColor=b.TextColor;return b;
  }
  void Construct(){
   var rail=new Panel(){Width=200,BackColor=Color.White};
   rail.Paint+=(s,e)=>{using(var pen=new Pen(Border))e.Graphics.DrawLine(pen,rail.Width-1,0,rail.Width-1,rail.Height);};
   var logo=new IconTile("link",Blue,Color.White);At(rail,logo,20,23,42,42);
   At(rail,Caption("OrbiReach",13,Ink,true),70,21,120,27);
   At(rail,Caption("远 程 联 接",9,Muted),71,47,112,20);
   At(rail,Caption("工作空间",9,Muted,true),24,110,160,22);
   var nav=Nav("远程协助","monitor",true);nav.Name="navAssistance";At(rail,nav,12,143,176,44);
   var navDevices=Nav("我的设备","monitor",false);navDevices.Name="navMyDevices";At(rail,navDevices,12,194,176,44);navDevices.Click+=(s,e)=>OpenManagedDevices();
   var navSettings=Nav("设置","settings",false);navSettings.Name="navUserSettings";At(rail,navSettings,12,245,176,44);navSettings.Click+=(s,e)=>ShowSettings();
   var navHelp=Nav("使用帮助","help",false);At(rail,navHelp,12,296,176,44);navHelp.Click+=(s,e)=>MessageBox.Show(this,"1. 将本机设备码发给对方。\n2. 输入对方的九位设备码，点击连接。\n3. 对方确认同意并选择共享画面后开始。\n\n当前为本机局域体验版，暂只支持屏幕观看，尚未支持跨设备键鼠控制。","使用帮助");
   var localCard=new RoundedCard(){Surface=Color.FromArgb(248,249,253),Outline=Border,Radius=12};At(rail,localCard,12,580,176,80);
   var shield=new IconTile("shield",Design.GreenSoft,Design.Green);At(localCard,shield,12,15,35,35);
   At(localCard,Caption("连接需确认",9.5f,Ink,true),55,13,112,22);At(localCard,Caption("你可随时断开",8.5f,Muted),55,35,112,20);
   var brandBottom=Caption("Windows · 开发体验版",8.5f,Muted);brandBottom.TextAlign=ContentAlignment.MiddleCenter;At(rail,brandBottom,10,675,180,27);
   rail.Resize+=(s,e)=>{if(layoutReady){localCard.Top=Math.Max(Design.Px(this,305),rail.Height-Design.Px(this,119));brandBottom.Top=rail.Height-Design.Px(this,32);}};

   var content=new Panel(){BackColor=Pale};
   var head=new Panel(){BackColor=Pale};
   At(head,Caption("远程协助",24,Ink,true),0,0,310,43);
   At(head,Caption("只需设备码，对方确认即可连接。",10.5f,Muted),1,48,510,25);
   online.Text="正在初始化";online.ForeColor=Muted;online.Chip=Color.FromArgb(232,236,244);online.Dot=Muted;At(head,online,0,12,181,34);

   var hero=new HeroCard();var heroHeading=Caption("连接对方设备",19,Color.White,true);At(hero,heroHeading,24,22,300,37);
   At(hero,Caption("输入对方提供的 9 位设备码",10,Color.FromArgb(195,207,247)),25,64,335,24);
   At(hero,Caption("对方设备码",9.5f,Color.FromArgb(218,226,255),true),25,99,230,20);
   var inputShell=new RoundedCard(){Surface=Color.White,Outline=Color.FromArgb(217,224,251),Radius=9};At(hero,inputShell,25,124,340,45);
   target.BorderStyle=BorderStyle.None;target.BackColor=Color.White;target.ForeColor=Ink;target.Font=new Font("Consolas",12);At(inputShell,target,13,13,300,23);target.AccessibleName="对方设备码";target.MaxLength=16;target.TextChanged+=(s,e)=>ReadyUi();target.KeyDown+=async(s,e)=>{if(e.KeyCode==Keys.Enter&&connect.Enabled){e.SuppressKeyPress=true;await Request();}};
   StyleButton(connect,"连接",true);var primary=(SoftButton)connect;primary.FillColor=Color.FromArgb(239,241,255);primary.TextColor=Color.FromArgb(52,61,166);primary.Primary=false;primary.IconName="arrow";primary.BorderVisible=false;At(hero,connect,25,182,152,42);connect.Enabled=false;connect.Click+=async(s,e)=>await Request();
   var m=Caption("对方同意后观看",9,Color.FromArgb(195,209,255),true);At(hero,m,191,182,152,42);

   var own=Card();var ownIcon=new IconTile("monitor",Design.AccentSoft,Blue);At(own,ownIcon,22,23,42,42);
   At(own,Caption("本机设备",14.5f,Ink,true),75,21,230,28);
   LabelAt(own,myName,"正在登记设备…",75,49,230,25,9.5f,Muted);
   At(own,Caption("我的设备码",10,Muted,true),22,91,200,25);
   var codeCard=new RoundedCard(){Surface=Color.FromArgb(246,247,251),Outline=Border,Radius=9};At(own,codeCard,22,119,300,50);
   LabelAt(codeCard,myId,"—",12,8,275,34,11,Ink,true);Font idFont=null;int idDpi=0;bool idCompact=false;myId.AutoEllipsis=true;FormClosed+=(s,e)=>{if(idFont!=null)idFont.Dispose();};
   StyleButton(copyId,"复制设备码");((SoftButton)copyId).IconName="copy";At(own,copyId,22,181,136,41);copyId.Enabled=false;copyId.Click+=(s,e)=>{if(api!=null&&api.Identity!=null&&FriendlyDeviceCode.Valid(api.Identity.device.code)){Clipboard.SetText(FriendlyDeviceCode.Format(api.Identity.device.code));SetStatus("已复制设备码，发给对方即可");}};
   StyleButton(groupButton,"我的设备");At(own,groupButton,170,181,124,41);groupButton.Click+=(s,e)=>OpenManagedDevices();groupButton.Visible=false;
   LabelAt(own,hubNote,"",270,181,105,41,8.5f,Muted);

   At(own,Caption("发给对方即可",10,Muted),170,181,190,41);hubNote.Visible=false;
   var dev=Card();At(dev,Caption("我的设备",16,Ink,true),24,18,210,34);
   LabelAt(dev,count,"0 台设备在线",25,53,240,26,9.5f,Muted);
   var searchShell=new RoundedCard(){Surface=Color.FromArgb(247,249,252),Outline=Border,Radius=9};At(dev,searchShell,0,28,204,40);
   var searchIcon=new IconTile("search",Color.FromArgb(247,249,252),Muted);At(searchShell,searchIcon,8,8,24,24);
   searchBox.BorderStyle=BorderStyle.None;searchBox.Font=Design.Font(10);searchBox.BackColor=Color.FromArgb(247,249,252);searchBox.ForeColor=Ink;searchBox.AccessibleName="搜索设备";At(searchShell,searchBox,37,12,153,22);
   var placeholder=Caption("搜索设备",9.5f,Muted);At(searchShell,placeholder,38,9,145,24);placeholder.Click+=(s,e)=>searchBox.Focus();searchBox.GotFocus+=(s,e)=>placeholder.Hide();searchBox.LostFocus+=(s,e)=>placeholder.Visible=String.IsNullOrEmpty(searchBox.Text);searchBox.TextChanged+=(s,e)=>{placeholder.Visible=String.IsNullOrEmpty(searchBox.Text)&&!searchBox.Focused;RefreshDeviceList();};
   devices.ShowItemToolTips=true;devices.Columns.Add("设备名称",220);devices.Columns.Add("状态",102);devices.Columns.Add("能力",160);
   At(dev,devices,23,88,430,155);devices.SelectedIndexChanged+=(s,e)=>{if(devices.SelectedItems.Count==1){var item=devices.SelectedItems[0];if(item.Tag is Device){var d=(Device)item.Tag;if(api!=null&&api.Identity!=null&&d.id!=api.Identity.device.id)target.Text=FriendlyDeviceCode.Format(d.code);}}};
   devices.DoubleClick+=async(s,e)=>{if(connect.Enabled&&devices.SelectedItems.Count==1)await Request();};
   LabelAt(dev,deviceEmpty,"",35,157,400,54,10,Muted);deviceEmpty.TextAlign=ContentAlignment.MiddleCenter;deviceEmpty.Visible=false;
   StyleButton(second,"打开体验设备");((SoftButton)second).IconName="plus";At(dev,second,24,242,182,40);second.Click+=(s,e)=>{if(api!=null&&!String.IsNullOrEmpty(groupKey)){var f=new MainForm(api.BaseUri.AbsoluteUri,groupKey,"本机测试端-"+DateTime.Now.ToString("HHmmss"));f.Show(this);}};
   var devFooter=Caption("本地体验设备",9,Muted);devFooter.TextAlign=ContentAlignment.MiddleRight;At(dev,devFooter,215,244,225,40);

   var pane=Card();
   At(pane,Caption("连接状态",15,Ink,true),23,18,230,34);
   var securityIcon=new IconTile("shield",Design.GreenSoft,Design.Green);At(pane,securityIcon,255,20,42,42);
   LabelAt(pane,sessionState,"等待连接",24,77,280,35,17,Blue,true);
   LabelAt(pane,sessionNote,"输入对方设备码或选择在线设备。",25,116,280,55,10,Muted);
   invitation=new RoundedCard(){Surface=Design.AccentSoft,Outline=Color.FromArgb(216,222,255),Radius=11};At(pane,invitation,23,177,285,92);invitation.Visible=false;
   LabelAt(invitation,incomingTitle,"收到共享邀请",12,7,260,30,10,Ink,true);
   StyleButton(accept,"允许观看",true);At(invitation,accept,12,45,115,34);accept.Click+=async(s,e)=>await Accept();
   StyleButton(decline,"拒绝");At(invitation,decline,137,45,90,34);decline.Click+=async(s,e)=>{if(active!=null){var request=active;var current=api;await End("已拒绝请求",false);try{if(current!=null)await current.Decide(request.id,false);}catch{}}};
   StyleButton(end,"结束会话");var stop=(SoftButton)end;stop.IconName="stop";stop.TextColor=Design.Danger;stop.BorderColor=Color.FromArgb(246,215,222);At(pane,end,23,285,142,40);end.Enabled=false;end.Click+=async(s,e)=>await End("会话已结束");
   At(pane,steps,23,167,270,57);
   secureHint=Caption("对方同意后才能开始观看",8.5f,Muted);At(pane,secureHint,23,330,260,26);

   status.Text="准备本机服务…";status.Font=Design.Font(9);status.ForeColor=Muted;status.BackColor=Color.Transparent;status.AutoSize=false;
   content.Controls.AddRange(new Control[]{head,hero,own,dev,pane,status});Controls.Add(content);Controls.Add(rail);
   bool arranging=false;Action arrange=()=>{
    if(!layoutReady||arranging)return;arranging=true;try{
    Func<int,int> d=n=>Design.Px(this,n);
    int side=d(200);rail.SetBounds(0,0,side,ClientSize.Height);content.SetBounds(side,0,Math.Max(0,ClientSize.Width-side),ClientSize.Height);int w=content.ClientSize.Width,h=content.ClientSize.Height;
    if(w<d(500)||h<d(400))return;
    localCard.Top=Math.Max(d(305),rail.Height-d(119));brandBottom.Top=rail.Height-d(32);
    int mrg=d(24),gap=d(14),avail=w-mrg*2,tw=(int)((avail-gap)*.58),rw=avail-gap-tw;
    head.SetBounds(mrg,d(19),avail,d(86));online.Left=Math.Max(d(340),head.Width-online.Width-d(4));
    own.SetBounds(mrg,d(108),rw,d(244));hero.SetBounds(own.Right+gap,d(108),tw,d(244));
    inputShell.Width=Math.Max(d(205),Math.Min(d(340),hero.Width-(hero.Width>d(470)?d(197):d(48))));target.Width=inputShell.Width-d(28);
    heroHeading.Width=Math.Max(d(190),hero.Width-d(160));
    codeCard.Width=Math.Max(d(200),own.Width-d(44));myId.Width=codeCard.Width-d(25);
    bool compact=codeCard.Width<d(330);if(idFont==null||idDpi!=DeviceDpi||idCompact!=compact){var oldFont=idFont;idDpi=DeviceDpi;idCompact=compact;idFont=Design.PixelFont(this,compact?17f:22f,true,"Consolas");myId.Font=idFont;if(oldFont!=null)oldFont.Dispose();}myName.Width=Math.Max(d(150),own.Width-d(93));hubNote.Visible=false;
    int bottomY=d(366), bottomH=Math.Max(d(270),h-bottomY-d(42));int dw=(int)((avail-gap)*.64),sw=avail-gap-dw;
    dev.SetBounds(mrg,bottomY,dw,bottomH);pane.SetBounds(dev.Right+gap,bottomY,sw,bottomH);
    searchShell.Left=Math.Max(d(245),dev.Width-d(226));
    devices.SetBounds(d(23),d(88),Math.Max(d(120),dev.Width-d(46)),Math.Max(d(70),dev.Height-d(148)));devices.Columns[0].Width=Math.Max(d(150),(int)((devices.Width-d(5))*.51));devices.Columns[1].Width=d(94);devices.Columns[2].Width=Math.Max(d(100),devices.Width-devices.Columns[0].Width-d(98));
    deviceEmpty.Width=Math.Max(d(100),dev.Width-d(70));second.Top=dev.Height-d(49);devFooter.SetBounds(d(218),dev.Height-d(49),Math.Max(0,dev.Width-d(242)),d(40));
    securityIcon.Left=pane.Width-d(66);sessionState.Width=pane.Width-d(48);sessionNote.Width=pane.Width-d(48);invitation.Width=pane.Width-d(46);incomingTitle.Width=invitation.Width-d(24);
    end.Top=pane.Height-d(78);secureHint.Top=pane.Height-d(37);steps.Width=pane.Width-d(46);steps.Top=Math.Min(d(171),end.Top-d(59));
    status.SetBounds(mrg,h-d(34),avail,d(25));
   }finally{arranging=false;}
   };
   Resize+=(s,e)=>arrange();content.Resize+=(s,e)=>arrange();
   Shown+=(s,e)=>{layoutReady=true;arrange();};
   DpiChanged+=(s,e)=>{if(IsHandleCreated)BeginInvoke(new Action(()=>arrange()));};
  }
  void SetStatus(string msg){status.Text=msg;}
  void ReadyUi(){bool ok=api!=null&&api.Identity!=null;copyId.Enabled=ok&&FriendlyDeviceCode.Valid(api.Identity.device.code);connect.Enabled=ok&&FriendlyDeviceCode.Valid(FriendlyDeviceCode.Normalize(target.Text))&&FriendlyDeviceCode.Normalize(target.Text)!=api.Identity.device.code&&active==null&&!ending&&!requesting&&retiredSessions.Count<1024;second.Enabled=ok;groupButton.Enabled=true;front();}
  void front(){bool up=api!=null&&api.Identity!=null;online.Text=up?"本地体验 · 在线":"未连接";online.ForeColor=up?Design.Green:Muted;online.Dot=online.ForeColor;online.Chip=up?Design.GreenSoft:Color.FromArgb(232,236,244);online.Invalidate();}
  async Task StartClient(){
   try{
    if(joinAddress!=null){api=new HubApi(joinAddress);groupKey=joinKey;await api.Register(groupKey,joinName??Environment.MachineName,true);}
    else{owned=new LocalHub();await owned.Start();api=new HubApi(owned.Address);groupKey=owned.Secret;await api.Register(groupKey,Environment.MachineName,true);}
    myName.Text=api.Identity.device.name+" · Windows";myId.Text=FriendlyDeviceCode.Format(api.Identity.device.code);hubNote.Text="本地体验";SetStatus("可输入对方设备码，或打开体验设备");poll.Start();ReadyUi();await Tick();
   }catch(Exception ex){if(owned!=null){owned.Dispose();owned=null;}System.Diagnostics.Debug.WriteLine(ex.Message);SetStatus("本机连接暂不可用，请重启客户端再试");groupButton.Enabled=true;}finally{startupComplete=true;}
  }
  void DrawDevices(Device[] list){known.Clear();foreach(var d in list??new Device[0])known[d.id]=d;RefreshDeviceList();count.Text=known.Count+" 台设备在线";}
  void RefreshDeviceList(){
   if(api==null||api.Identity==null)return;
   var q=searchBox.Text.Trim();var rows=known.Values.Where(d=>String.IsNullOrEmpty(q)||d.name.IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0||(d.code??"").IndexOf(FriendlyDeviceCode.Normalize(q),StringComparison.OrdinalIgnoreCase)>=0).OrderByDescending(x=>x.id==api.Identity.device.id).ThenBy(x=>x.name).ToArray();
   deviceEmpty.Visible=rows.Length==0||(rows.Length==1&&rows[0].id==api.Identity.device.id&&String.IsNullOrEmpty(q));
   deviceEmpty.Top=Design.Px(this,rows.Length==0?123:160);
   deviceEmpty.Text=rows.Length==0?"没有匹配的设备，请尝试其他关键字。":"更多设备会出现在这里。可打开第二测试端体验连接。";
   if(deviceEmpty.Visible)deviceEmpty.BringToFront();
   string signature=String.Join("|",rows.Select(d=>d.id+":"+d.name+":"+d.canShare));if(signature==listSignature)return;listSignature=signature;
   string selection=devices.SelectedItems.Count>0?((Device)devices.SelectedItems[0].Tag).id:"";
   devices.BeginUpdate();devices.Items.Clear();foreach(var d in rows){var item=new ListViewItem(d.name+(d.id==api.Identity.device.id?"（本机）":""));item.SubItems.Add("在线");item.SubItems.Add(d.canShare?"可共享邀请":"仅观看端");item.Tag=d;item.ToolTipText=d.name+" · "+FriendlyDeviceCode.Format(d.code);devices.Items.Add(item);if(d.id==selection)item.Selected=true;}devices.EndUpdate();
  }
  string PeerName(string id){Device d;return known.TryGetValue(id,out d)?d.name:id.Substring(0,Math.Min(8,id.Length));}
  void SetSession(string title,string note){sessionState.Text=title;sessionNote.Text=note;invitation.Visible=false;end.Visible=true;secureHint.Visible=true;steps.Visible=true;steps.Stage=active==null?0:active.state=="requested"?1:2;end.Enabled=active!=null;connect.Enabled=api!=null&&api.Identity!=null&&FriendlyDeviceCode.Valid(FriendlyDeviceCode.Normalize(target.Text))&&active==null&&!ending&&retiredSessions.Count<1024;}
  bool BeginSafety(Session s,long started){
   if(s==null||retiredSessions.Contains(s.id)||retiredSessions.Count>=1024)return false;
   try{var candidate=new SessionSafetyLease(s,started);if(candidate.Remaining()<=0){retiredSessions.Add(s.id);return false;}safety=candidate;return true;}catch(Exception){return false;}
  }
  void Adopt(Session s){active=s;SetSession(s.state=="requested"?"等待授权":"会话已授权",s.state=="requested"?"等待对方确认，尚无共享画面。":"只读观看 · 可随时结束");}
  void Incoming(Session s,long started){if(!BeginSafety(s,started))return;active=s;SetSession("收到观看邀请","目标设备提出一次只读观看请求。");incomingTitle.Text=PeerName(s.viewer)+" 请求观看你的画面";invitation.Visible=true;steps.Visible=false;end.Visible=false;secureHint.Visible=false;accept.Enabled=true;}
  async Task Request(){
   if(api==null||api.Identity==null||active!=null||ending||requesting||retiredSessions.Count>=1024)return;string id=FriendlyDeviceCode.Normalize(target.Text.Trim());
   if(!FriendlyDeviceCode.Valid(id)||id==api.Identity.device.code){SetStatus("请输入有效的 9 位设备码");return;}
   requesting=true;connect.Enabled=false;
   try{var current=api;long started=SessionSafetyLease.NowTicks();var request=await current.Request(id);if(closing||api!=current||active!=null||!BeginSafety(request,started))throw new InvalidOperationException("会话授权已失效");Adopt(request);SetStatus("观看邀请已发送");}catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex.Message);SetStatus("连接失败，请确认对方在线且设备码正确");}finally{requesting=false;if(!closing)ReadyUi();}
  }
  async Task Accept(){
   if(active==null||api==null||api.Identity==null||safety==null||safety.Remaining()<=0||api.Identity.device.id!=active.host||media!=null||active.state!="requested")return;
   accept.Enabled=false;invitation.Visible=false;SetSession("等待本地授权","请在独立会话窗口选择共享画面，未选择前不会采集。");
   string id=active.id;try{await OpenMedia(true);}catch(Exception ex){if(active!=null&&active.id==id)CloseLater("媒体初始化失败："+ex.Message);}
  }
  async Task OpenMedia(bool host){
   if(active==null||safety==null||safety.Remaining()<=0)return;
   var s=active;var guard=safety;var currentApi=api;var w=new MediaWindow(guard,PeerName(host?s.viewer:s.host),host,currentApi.Config.iceServers);
   media=w;w.MediaEvent+=async msg=>{
    if(media!=w||active==null||active.id!=s.id)return;
    string kind=Convert.ToString(msg["type"]);
    try{
     if(kind=="hostReady"&&host&&active.state=="requested"){long started=SessionSafetyLease.NowTicks();var accepted=await currentApi.Decide(s.id,true);if(media==w&&active!=null&&safety==guard){if(!guard.Observe(accepted,started)||!guard.Accepted){await End("会话授权失效");return;}w.RefreshLease();Adopt(accepted);SetSession("正在共享画面","只读会话 · 目标端可随时停止");}}
     else if((kind=="offer"&&!host)||(kind=="answer"&&host)){object value;if(!msg.TryGetValue("sdp",out value)||!(value is string))throw new InvalidOperationException("缺少 SDP");if(!guard.Accepted){await End("会话授权失效");return;}await currentApi.Signal(s.id,kind,(string)value);}
     else if(kind=="connected"||kind=="video"){SetSession(host?"共享中":"已连接", "加密媒体会话 · 仅观看");}
     else if(kind=="error"||kind=="ended"){object message;msg.TryGetValue("message",out message);await End(kind=="ended"?"共享已停止":"媒体错误："+Convert.ToString(message));}
    }catch(Exception ex){if(media==w&&active!=null&&active.id==s.id)CloseLater("会话失败："+ex.Message);}
   };
   w.LocalClosed+=async()=>{if(media==w){media=null;await End(w.StopReason??"会话已结束");}};
   w.Show(this);
   var done=await Task.WhenAny(w.Ready,Task.Delay(15000));if(done!=w.Ready)throw new TimeoutException("媒体组件未就绪");await w.Ready;
   if(!host&&media==w&&active!=null&&active.id==s.id)await w.Send("viewerStart");
  }
  async void StartViewer(string id){
   try{if(active!=null&&active.id==id&&media==null&&safety!=null&&safety.Accepted)await OpenMedia(false);}
   catch(Exception ex){if(active!=null&&active.id==id)CloseLater("媒体初始化失败："+ex.Message);}
  }
  async Task Tick(){
   if(ticking||closing||api==null||api.Identity==null)return;ticking=true;
   var current=api;long observed=SessionSafetyLease.NowTicks();
   try{
    var data=await current.Poll();if(closing||api!=current)return;DrawDevices(data.devices);
    var sessions=data.sessions??new Session[0];
    if(active!=null&&safety!=null&&!safety.IsOlder(observed)){
     var found=sessions.FirstOrDefault(x=>x!=null&&x.id==active.id);
     if(!safety.Observe(found,observed)){await End("会话授权已失效，本地画面已停止",false);}
     else{
      if(media!=null)media.RefreshLease();
      if(active!=null&&found!=null&&found.state=="accepted"&&active.state=="requested"){
       Adopt(found);if(found.viewer==current.Identity.device.id&&media==null)StartViewer(found.id);
      }
     }
    }else if(active!=null&&safety==null){await End("会话授权不可用",false);}
    foreach(var ev in data.events??new HubEvent[0]){
     if(closing||api!=current||ev==null||ev.session==null||retiredSessions.Contains(ev.session.id))continue;
     var ss=ev.session;
     if(active!=null&&ss.id==active.id&&safety!=null&&!safety.IsOlder(observed)){
      if((ev.type=="offer"||ev.type=="answer")&&media!=null&&safety.Accepted){await media.Send(ev.type,ev.sdp);}
      else if(ev.type=="closed"){await End("会话已结束："+ss.reason,false);}
     }
    }
    if(active==null&&!ending){var pending=sessions.FirstOrDefault(x=>x!=null&&x.host==current.Identity.device.id&&x.state=="requested"&&!retiredSessions.Contains(x.id));if(pending!=null)Incoming(pending,observed);}
    front();
   }catch(Exception ex){if(api==current){if(active!=null)CloseLater("连接异常，已停止本地画面",false);SetStatus("设备连接异常："+ex.Message);online.Text="连接异常";online.ForeColor=Design.Danger;online.Dot=Design.Danger;online.Chip=Color.FromArgb(253,235,239);online.Invalidate();}}
   finally{ticking=false;}
  }
  async void CloseLater(string note,bool notify=true){await End(note,notify);}
  async Task End(string note,bool notify=true){
   if(ending)return;ending=true;
   var s=active;active=null;var w=media;media=null;var guard=safety;safety=null;if(s!=null)retiredSessions.Add(s.id);if(guard!=null)guard.Stop("local session ended");
   if(w!=null)w.EndFromOwner();SetSession("等待连接",note);SetStatus(note);
   try{if(notify&&s!=null&&api!=null&&api.Identity!=null)await api.End(s.id);}catch{SetStatus("本地会话已关闭；远端确认未收到。");}finally{ending=false;if(!closing)ReadyUi();}
  }
  void ShowSettings(){using(var f=new ClientSettingsDialog(GroupDialog,OpenIdentityLogin))f.ShowDialog(this);}
  void OpenManagedDevices(){
   if(!startupComplete||active!=null||ending||requesting||closing){SetStatus("请先结束当前连接");return;}
   try{
    var profile=new ManagedDeviceProfileStore().Load();
    if(profile!=null){ManagedDevicesWindow.Show(this,profile,LeavePreviewForLogin,new WindowsCngIdentityStore());if(api==null)SetStatus("已断开");return;}
   }catch{SetStatus("设备服务暂不可用，请联系管理员");return;}
   if(api!=null&&api.Identity!=null){devices.Focus();SetStatus("选择一台设备，或打开体验设备即可试用");}else SetStatus("设备服务暂不可用");
  }
  void OpenIdentityLogin(){
   if(!startupComplete||active!=null||ending||requesting||closing){SetStatus("请先等待启动或结束当前会话");return;}
   using(var dialog=new IdentityLoginDialog(trustedService,new WindowsCngIdentityStore(),LeavePreviewForLogin,saveProfile:p=>{if(MessageBox.Show(this,"将当前设备服务保存为默认？","保存设备服务",MessageBoxButtons.YesNo)!=DialogResult.Yes)throw new OperationCanceledException();new ManagedDeviceProfileStore().SaveExplicit(p);}))dialog.ShowDialog(this);
   if(api==null)SetStatus("安全登录已断开，未自动加入临时组");
  }
  async Task LeavePreviewForLogin(){
   if(active!=null||ending||requesting||closing||!startupComplete)throw new InvalidOperationException();
   poll.Stop();var previous=api;api=null;groupKey=null;
   var local=owned;owned=null;
   known.Clear();devices.Items.Clear();deviceEmpty.Visible=false;target.Clear();listSignature="";count.Text="0 台设备";myId.Text="—";myName.Text="未连接";hubNote.Text="安全登录";
   SetStatus("已退出临时组，安全登录状态见登录窗口");ReadyUi();groupButton.Enabled=true;
   try{if(previous!=null)await previous.Logout();}
   finally{if(previous!=null)previous.Dispose();if(local!=null)local.Dispose();}
  }
  async Task GroupDialog(){
   using(var f=new Form(){Text="设备组连接与授权",Size=new Size(560,450),StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,Font=Font,BackColor=Color.White}){
    f.SuspendLayout();f.AutoScaleDimensions=new SizeF(96F,96F);f.AutoScaleMode=AutoScaleMode.Dpi;
    At(f,Caption("本次设备组地址",11,Ink,true),24,18,480,28);
    var current=new TextBox(){ReadOnly=true,Text=api!=null?api.BaseUri.AbsoluteUri:"未连接",Font=new Font("Consolas",10)};At(f,current,24,48,510,30);
    At(f,Caption("临时组密钥（仅向你信任的设备提供）",10,Muted),24,83,490,28);
    var ck=new TextBox(){ReadOnly=true,Text=groupKey??"",UseSystemPasswordChar=true};At(f,ck,24,111,335,30);
    var reveal=StyleButton(new SoftButton(),"显示");At(f,reveal,366,108,78,34);reveal.Click+=(s,e)=>{ck.UseSystemPasswordChar=!ck.UseSystemPasswordChar;reveal.Text=ck.UseSystemPasswordChar?"显示":"隐藏";};
    var copy=StyleButton(new SoftButton(),"复制");At(f,copy,454,108,78,34);copy.Click+=(s,e)=>{if(!String.IsNullOrEmpty(groupKey))Clipboard.SetText(groupKey);};
    At(f,Caption("加入其他设备组",15,Ink,true),24,165,490,34);
    At(f,Caption("地址：本机 HTTP 或可信 HTTPS",10,Muted),24,205,490,22);
    var address=new TextBox(){Text=api!=null?api.BaseUri.AbsoluteUri:"https://",Font=new Font("Consolas",10)};At(f,address,24,230,510,30);
    At(f,Caption("登记密钥",10,Muted),24,265,490,24);
    var input=new TextBox(){UseSystemPasswordChar=true};At(f,input,24,292,510,30);
    var secureConfig=StyleButton(new SoftButton(),trustedService==null?"可信服务配置":"已配置可信服务");secureConfig.Name="groupServiceTrust";At(f,secureConfig,24,338,176,42);
    secureConfig.Click+=(s,e)=>{using(var dialog=new ServiceTrustDialog(trustedService)){if(dialog.ShowDialog(f)==DialogResult.OK&&dialog.SelectedProfile!=null){trustedService=dialog.SelectedProfile;secureConfig.Text="已配置可信服务";}}};
    var join=StyleButton(new SoftButton(),"加入临时设备组",true);At(f,join,362,338,172,42);join.DialogResult=DialogResult.OK;f.AcceptButton=join;
    f.ResumeLayout(true);if(f.ShowDialog(this)!=DialogResult.OK)return;
    if(active!=null){MessageBox.Show(this,"请先结束当前会话。");return;}
    string addr=address.Text.Trim(),key=input.Text;
    if(api!=null&&api.BaseUri.AbsoluteUri==addr){MessageBox.Show(this,"当前已在这个设备组内。");return;}
    HubApi candidate=null;try{candidate=new HubApi(addr);await candidate.Register(key,Environment.MachineName,true);poll.Stop();var old=api;api=candidate;candidate=null;if(old!=null){try{await old.Logout();}catch{}old.Dispose();}if(owned!=null){owned.Dispose();owned=null;}groupKey=key;myName.Text=api.Identity.device.name+" · Windows";myId.Text=FriendlyDeviceCode.Format(api.Identity.device.code);hubNote.Text="已加入设备组";ReadyUi();poll.Start();await Tick();}
    catch(Exception ex){if(candidate!=null)candidate.Dispose();MessageBox.Show(this,"加入失败："+ex.Message);}
   }
  }
  void CloseClient(){
   closing=true;poll.Stop();safetyClock.Stop();safetyClock.Dispose();if(safety!=null)safety.Stop("client closing");safety=null;var w=media;media=null;active=null;if(w!=null)w.EndFromOwner();
   if(api!=null){try{api.Logout().Wait(500);}catch{}api.Dispose();api=null;}
   if(owned!=null){owned.Dispose();owned=null;}
  }
 }
}
