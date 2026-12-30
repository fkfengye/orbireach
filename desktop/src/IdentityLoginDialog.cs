using System;
using System.Diagnostics;
using System.Drawing;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RemoteLink {
 // The normal secure login, separate from temporary groups and self-check.
 // No trust-store changes, credential creation, pairing or sharing on login.
 internal sealed class IdentityLoginDialog:Form {
  readonly ILocalIdentityStore store;
  readonly ICertificateInspector inspector;
  readonly LocalIdentityLogin login;
  readonly Func<Task> beforeStart;
  readonly Func<byte[]> rootChooser,certChooser;
  readonly TextBox route=new TextBox(),port=new TextBox(),name=new TextBox(),rootHash=new TextBox(),certHash=new TextBox(),identityHash=new TextBox();
  readonly SoftButton rootButton=new SoftButton(),certButton=new SoftButton(),start=new SoftButton(),stop=new SoftButton(),directoryButton=new SoftButton();
  DirectoryResponse currentDirectory;DeviceDirectoryDialog directoryDialog;
  readonly LinkLabel saveDefault=new LinkLabel();
  readonly Action<ManagedDeviceProfile> saveProfile;TrustedServiceProfile currentService;
  readonly CheckBox consent=new CheckBox();
  readonly Label result=new Label(),detail=new Label();
  readonly System.Windows.Forms.Timer watchdog=new System.Windows.Forms.Timer(){Interval=200};
  byte[] root,certificate;
  CertificateInspection inspected;
  CancellationTokenSource running;
  long last;
  int observations;
  bool closeWhenDone;
  internal bool Busy{get{return running!=null;}}
  internal bool Connected{get;private set;}
  internal int Observations{get{return observations;}}
  internal IdentityLoginDialog(TrustedServiceProfile profile,ILocalIdentityStore store,Func<Task> beforeStart,LocalIdentityLogin login=null,ICertificateInspector inspector=null,Func<byte[]> rootChooser=null,Func<byte[]> certChooser=null,Action<ManagedDeviceProfile> saveProfile=null){
   this.store=store;this.beforeStart=beforeStart;this.saveProfile=saveProfile;this.login=login??new LocalIdentityLogin();this.inspector=inspector??new LocalCertificateInspector();
   this.rootChooser=rootChooser??(()=>SelectDer("选择已确认的服务 CA 根证书"));this.certChooser=certChooser??(()=>SelectDer("选择与本机身份匹配的设备证书"));
   SuspendLayout();AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
   Text="安全登录 · OrbiReach";ClientSize=new Size(610,572);FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;MinimizeBox=false;StartPosition=FormStartPosition.CenterParent;BackColor=Design.Surface;Font=Design.Font(10);
   At(new IconTile("shield",Design.AccentSoft,Design.Accent),24,18,46,46);
   At(Caption("安全身份登录",17,true,Design.Ink),84,17,502,30);
   At(Caption("持久身份服务 · TLS 1.3 · 本机 / 私有局域网",10,false,Design.Muted),84,48,502,24);
   At(Caption("服务 IP 地址",9.5f,true,Design.Ink),24,86,360,24);At(Caption("端口",9.5f,true,Design.Ink),449,86,130,24);
   Field(route,"identityLoginRoute");At(route,24,112,410,30);Field(port,"identityLoginPort");At(port,449,112,137,30);
   At(Caption("证书服务名称（必须与 SAN 匹配）",9.5f,true,Design.Ink),24,148,562,24);
   Field(name,"identityLoginName");At(name,24,174,562,30);
   At(Caption("可信服务 CA SHA-256 指纹",9.5f,true,Design.Ink),24,211,562,23);
   DigestField(rootHash,"identityLoginRootHash");At(rootHash,24,235,405,49);Style(rootButton,"选择 CA","shield",false,"identityLoginRoot");At(rootButton,441,235,145,49);
   At(Caption("设备证书 SHA-256 指纹",9.5f,true,Design.Ink),24,290,562,23);
   DigestField(certHash,"identityLoginCertHash");At(certHash,24,314,405,49);Style(certButton,"选择证书","shield",false,"identityLoginCert");At(certButton,441,314,145,49);
   At(Caption("匹配的本机身份公钥 SHA-256",9.5f,true,Design.Ink),24,369,562,23);
   DigestField(identityHash,"identityLoginFingerprint");At(identityHash,24,393,562,49);
   consent.Name="identityLoginConsent";consent.Text="我已核对以上完整指纹，同意退出临时组并使用本机身份登录";consent.ForeColor=Design.Ink;At(consent,24,447,562,30);
   result.Name="identityLoginResult";result.Font=Design.Font(11,true);result.ForeColor=Design.Muted;At(result,24,478,400,28);saveDefault.Text="保存为默认服务";saveDefault.Name="identityLoginSaveDefault";saveDefault.LinkColor=Design.Accent;saveDefault.Font=Design.Font(9);At(saveDefault,432,479,154,27);saveDefault.Visible=saveProfile!=null;saveDefault.Enabled=false;saveDefault.LinkClicked+=(s,e)=>{if(!Connected||currentService==null||this.saveProfile==null)return;try{this.saveProfile(ManagedDeviceProfile.Create(currentService,certificate,inspected.identityFingerprint));detail.Text="已保存，以后通过我的设备直接连接";}catch{detail.Text="保存失败";}};
   detail.Font=Design.Font(9);detail.ForeColor=Design.Muted;At(detail,24,507,562,23);
   Style(start,"安全登录","shield",true,"identityLoginStart");Style(stop,"关闭","",false,"identityLoginStop");At(start,24,533,180,34);At(stop,436,533,150,34);Style(directoryButton,"设备与配对","shield",false,"identityLoginDirectory");At(directoryButton,216,533,208,34);directoryButton.Enabled=false;
   route.Text=profile==null?"127.0.0.1":profile.Route;port.Text=profile==null?"8788":profile.Port.ToString();name.Text=profile==null?"":profile.ServiceName;
   if(profile!=null){root=profile.RootDER();Display(rootHash,CertificateInspection.Digest(root));}
   route.TextChanged+=(s,e)=>Reset();port.TextChanged+=(s,e)=>Reset();name.TextChanged+=(s,e)=>Reset();
   rootButton.Click+=(s,e)=>{if(Busy)return;try{var bytes=this.rootChooser();if(bytes==null)return;if(bytes.Length==0||bytes.Length>8192)throw new ArgumentException();root=(byte[])bytes.Clone();Display(rootHash,CertificateInspection.Digest(root));Reset();}catch{root=null;Display(rootHash,null);Reset();result.Text="CA 文件无效";}};
   certButton.Click+=(s,e)=>{if(Busy)return;try{var bytes=this.certChooser();if(bytes==null)return;var local=store.Read();var parsed=this.inspector.Inspect("certificate",bytes);if(local==null||local.Fingerprint!=parsed.identityFingerprint||DateTimeOffset.UtcNow<parsed.Start||DateTimeOffset.UtcNow>=parsed.End)throw new InvalidOperationException();certificate=(byte[])bytes.Clone();inspected=parsed;Display(certHash,parsed.documentFingerprint);Display(identityHash,parsed.identityFingerprint);Reset();}catch{certificate=null;inspected=null;Display(certHash,null);Display(identityHash,null);Reset();result.Text="设备证书无效、过期或与本机身份不匹配";}};
   consent.CheckedChanged+=(s,e)=>RefreshStart();
   directoryButton.Click+=(s,e)=>OpenDirectory();start.Click+=async(s,e)=>await Run();stop.Click+=(s,e)=>{if(Busy)Disconnect();else Close();};
   watchdog.Tick+=(s,e)=>{if(Connected&&(last<=0||(Stopwatch.GetTimestamp()-last)/(double)Stopwatch.Frequency>4)){Disconnect();result.Text="状态应答超时 · 已断开";}};
   FormClosing+=(s,e)=>{if(Busy){e.Cancel=true;closeWhenDone=true;Disconnect();}};FormClosed+=(s,e)=>watchdog.Dispose();
   Reset();ResumeLayout(true);watchdog.Start();
  }
  static Label Caption(string text,float size,bool bold,Color color){return new Label(){Text=text,Font=Design.Font(size,bold),ForeColor=color,TextAlign=ContentAlignment.MiddleLeft,BackColor=Color.Transparent};}
  void At(Control c,int x,int y,int w,int h){c.SetBounds(x,y,w,h);Controls.Add(c);}
  static void Field(TextBox b,string n){b.Name=n;b.Font=Design.Font(10);b.MaxLength=253;}
  static void DigestField(TextBox b,string n){Field(b,n);b.Multiline=true;b.ReadOnly=true;b.TabStop=false;b.WordWrap=false;b.Font=new Font("Consolas",10);}
  static void Display(TextBox b,string value){b.Text=value==null?"":value.Substring(0,32)+Environment.NewLine+value.Substring(32);}
  static void Style(SoftButton b,string text,string icon,bool primary,string name){b.Name=name;b.Text=text;b.IconName=icon;b.Primary=primary;b.FillColor=primary?Design.Accent:Design.Surface;b.TextColor=primary?Color.White:Design.Ink;b.BorderVisible=!primary;}
  byte[] SelectDer(string title){using(var f=new OpenFileDialog(){Title=title,Filter="DER (*.cer;*.der)|*.cer;*.der",CheckFileExists=true,RestoreDirectory=true,Multiselect=false})return f.ShowDialog(this)==DialogResult.OK?LocalCertificateInspector.ReadSelectedFile(f.FileName,"certificate"):null;}
  static bool PrivateIPv4(IPAddress ip){var a=ip.GetAddressBytes();return a.Length==4&&(a[0]==10||a[0]==172&&a[1]>=16&&a[1]<=31||a[0]==192&&a[1]==168);}
  TrustedServiceProfile Profile(){IPAddress ip;int p;if(!IPAddress.TryParse(route.Text.Trim(),out ip)||(!IPAddress.IsLoopback(ip)&&!PrivateIPv4(ip))||!Int32.TryParse(port.Text.Trim(),out p))throw new ArgumentException();return new TrustedServiceProfile(route.Text.Trim(),p,name.Text.Trim(),root);}
  bool Valid(){try{Profile();return certificate!=null&&inspected!=null&&DateTimeOffset.UtcNow>=inspected.Start&&DateTimeOffset.UtcNow<inspected.End;}catch{return false;}}
  void RefreshStart(){start.Enabled=!Busy&&consent.Checked&&Valid();}
  void Reset(){if(Busy)return;consent.Checked=false;consent.Enabled=Valid();result.Text="等待配置与明确同意";result.ForeColor=Design.Muted;detail.Text="只认证身份、设备目录和配对，不授予屏幕或控制权限。";RefreshStart();}
  void SetFields(bool enabled){route.Enabled=port.Enabled=name.Enabled=rootButton.Enabled=certButton.Enabled=enabled;consent.Enabled=enabled&&Valid();}
  void ClearDirectory(){currentDirectory=null;saveDefault.Enabled=false;directoryButton.Enabled=false;if(directoryDialog!=null)directoryDialog.UpdateDirectory(null);}
  void OpenDirectory(){if(!Connected||currentDirectory==null||directoryDialog!=null)return;using(var f=new DeviceDirectoryDialog(cmd=>Connected&&login.Queue(cmd),currentDirectory,Disconnect,last)){directoryDialog=f;try{f.ShowDialog(this);}finally{directoryDialog=null;}}}
  void Disconnect(){if(running==null)return;Connected=false;ClearDirectory();last=0;result.Text="正在断开 · 不再授权";result.ForeColor=Design.Muted;stop.Enabled=false;running.Cancel();}
  async Task Run(){
   if(Busy||!consent.Checked||!Valid())return;
   TrustedServiceProfile p;
   try{p=Profile();var current=store.Read();if(current==null||current.Fingerprint!=inspected.identityFingerprint)throw new InvalidOperationException();}catch{consent.Checked=false;result.Text="无法进入安全登录，请检查身份和当前会话";return;}
   currentService=p;var cancellation=new CancellationTokenSource();running=cancellation;Connected=false;observations=0;last=0;SetFields(false);start.Enabled=false;stop.Text="断开";result.Text="正在认证可信服务…";result.ForeColor=Design.Accent;
   try{await beforeStart();cancellation.Token.ThrowIfCancellationRequested();await login.Run(p,certificate,inspected.identityFingerprint,cancellation.Token,(receipt,tick)=>{
    try{BeginInvoke(new Action(()=>{if(running!=cancellation||cancellation.IsCancellationRequested||IsDisposed)return;var age=(Stopwatch.GetTimestamp()-tick)/(double)Stopwatch.Frequency;if(age<0||age>4){Disconnect();return;}last=tick;Connected=true;currentDirectory=receipt.directory;directoryButton.Enabled=true;saveDefault.Enabled=saveProfile!=null;if(directoryDialog!=null)directoryDialog.UpdateDirectory(currentDirectory,tick);observations++;result.Text="TLS 1.3 · 身份已认证（连接中）";result.ForeColor=Design.Green;detail.Text="持续状态确认 · "+observations+" 次 · 关闭窗口即断开";}));}catch(InvalidOperationException){}
   }).ConfigureAwait(false);}catch(Exception){}
   try{BeginInvoke(new Action(()=>Finish(cancellation)));}catch(InvalidOperationException){cancellation.Dispose();}
  }
  void Finish(CancellationTokenSource c){if(IsDisposed||Disposing){c.Dispose();return;}Connected=false;ClearDirectory();last=0;running=null;result.Text=c.IsCancellationRequested?"已断开":"连接结束或认证被拒绝";result.ForeColor=c.IsCancellationRequested?Design.Muted:Design.Danger;detail.Text="没有任何远控授权；不会自动连接临时组。";consent.Checked=false;SetFields(true);start.Enabled=false;stop.Text="关闭";stop.Enabled=true;c.Dispose();if(closeWhenDone)Close();}
 }
}
