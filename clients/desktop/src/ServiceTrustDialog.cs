using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RemoteLink {
 // Explicit service configuration for the normal device-group workflow.
 // Verification is a server-only preflight; applying saves the public
 // configuration in the current client instance, not a credential or grant.
 internal sealed class ServiceTrustDialog:Form {
  readonly LocalServiceTrust verifier;
  readonly Func<byte[]> chooseRoot;
  readonly TextBox route=new TextBox(),port=new TextBox(),name=new TextBox(),digest=new TextBox();
  readonly SoftButton choose=new SoftButton(),verify=new SoftButton(),apply=new SoftButton(),close=new SoftButton();
  readonly Label result=new Label(),scope=new Label();
  byte[] root;
  TrustedServiceProfile checkedProfile;
  CancellationTokenSource running;
  internal bool Busy{get{return running!=null;}}
  internal TrustedServiceProfile SelectedProfile{get;private set;}
  public ServiceTrustDialog(TrustedServiceProfile initial=null,LocalServiceTrust verifier=null,Func<byte[]> chooser=null){
   this.verifier=verifier??new LocalServiceTrust();chooseRoot=chooser??SelectRoot;
   SuspendLayout();AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
   Text="可信服务配置 · OrbiReach";ClientSize=new Size(568,442);FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;MinimizeBox=false;StartPosition=FormStartPosition.CenterParent;BackColor=Design.Surface;Font=Design.Font(10);
   At(new IconTile("shield",Design.AccentSoft,Design.Accent),24,20,46,46);
   At(Caption("可信服务配置",17,true,Design.Ink),84,20,455,30);
   At(Caption("局域网 / VPN 私有地址 · 独立 TLS 服务身份",10,false,Design.Muted),84,51,455,25);
   At(Caption("实际连接 IP（私有地址）",10,true,Design.Ink),24,88,350,24);
   At(Caption("端口",10,true,Design.Ink),419,88,125,24);
   Setup(route,"serviceRoute");At(route,24,115,383,30);Setup(port,"servicePort");At(port,419,115,125,30);port.Text="443";
   At(Caption("证书服务名称 / 明确配置的 IP 身份",10,true,Design.Ink),24,154,520,24);
   Setup(name,"serviceName");At(name,24,181,520,30);
   At(Caption("可信 CA 公共证书（DER） · SHA-256",10,true,Design.Ink),24,220,520,24);
   Setup(digest,"serviceRootDigest");digest.Multiline=true;digest.ReadOnly=true;digest.TabStop=false;digest.WordWrap=false;At(digest,24,247,358,57);
   Style(choose,"选择 CA 证书","shield",false,"serviceChooseRoot");At(choose,394,248,150,56);
   result.Name="serviceTrustResult";result.Font=Design.Font(11,true);result.ForeColor=Design.Muted;At(result,24,314,520,28);
   scope.Name="serviceTrustScope";scope.Font=Design.Font(9.5f);scope.ForeColor=Design.Muted;At(scope,24,345,520,33);
   Style(verify,"验证服务身份","shield",true,"serviceVerify");At(verify,24,392,158,38);
   Style(apply,"应用配置","",false,"serviceApply");At(apply,194,392,146,38);
   Style(close,"关闭","",false,"serviceClose");At(close,398,392,146,38);
   if(initial!=null){route.Text=initial.Route;port.Text=initial.Port.ToString();name.Text=initial.ServiceName;root=initial.RootDER();DisplayRoot();}
   route.TextChanged+=(s,e)=>Reset();port.TextChanged+=(s,e)=>Reset();name.TextChanged+=(s,e)=>Reset();
   choose.Click+=(s,e)=>{if(Busy)return;try{var selected=chooseRoot();if(selected==null)return;root=(byte[])selected.Clone();DisplayRoot();Reset();}catch{root=null;DisplayRoot();Reset();result.Text="无法读取 CA 公共证书";result.ForeColor=Design.Danger;}};
   verify.Click+=async(s,e)=>await Run();
   apply.Click+=(s,e)=>{if(Busy||checkedProfile==null)return;SelectedProfile=checkedProfile;DialogResult=DialogResult.OK;Close();};
   close.Click+=(s,e)=>{if(Busy){running.Cancel();close.Enabled=false;}else Close();};
   FormClosing+=(s,e)=>{if(Busy){e.Cancel=true;running.Cancel();close.Enabled=false;}};
   ResumeLayout(true);Reset();
  }
  static Label Caption(string value,float size,bool bold,Color color){return new Label(){Text=value,Font=Design.Font(size,bold),ForeColor=color,BackColor=Color.Transparent,TextAlign=ContentAlignment.MiddleLeft};}
  void At(Control c,int x,int y,int w,int h){c.Location=new Point(x,y);c.Size=new Size(w,h);Controls.Add(c);}
  static void Setup(TextBox box,string controlName){box.Name=controlName;box.Font=new Font("Consolas",10);box.BorderStyle=BorderStyle.FixedSingle;box.BackColor=Design.Canvas;box.ForeColor=Design.Ink;}
  static void Style(SoftButton b,string title,string icon,bool primary,string controlName){b.Name=controlName;b.Text=title;b.IconName=icon;b.Primary=primary;b.FillColor=primary?Design.Accent:Design.Surface;b.TextColor=primary?Color.White:Design.Ink;b.BorderVisible=!primary;}
  void DisplayRoot(){
   if(root==null){digest.Text="";return;}
   var hash=CertificateInspection.Digest(root);digest.Text=hash.Substring(0,32)+Environment.NewLine+hash.Substring(32);
  }
  byte[] SelectRoot(){
   using(var dialog=new OpenFileDialog(){Title="选择已独立核验的 CA 公共证书",Filter="DER CA 证书 (*.cer;*.der)|*.cer;*.der",CheckFileExists=true,Multiselect=false,RestoreDirectory=true}){
    return dialog.ShowDialog(this)==DialogResult.OK?LocalCertificateInspector.ReadSelectedFile(dialog.FileName,"certificate"):null;
   }
  }
  TrustedServiceProfile ReadProfile(){
   int p;if(!Int32.TryParse(port.Text.Trim(),out p))throw new ArgumentException();
   return new TrustedServiceProfile(route.Text.Trim(),p,name.Text.Trim(),root);
  }
  void Reset(){
   if(Busy)return;
   checkedProfile=null;apply.Enabled=false;result.Text="等待验证服务名称与证书链";result.ForeColor=Design.Muted;
   scope.Text="仅验证服务端 TLS；请独立核验 CA 来源及指纹。未登录。";
   try{ReadProfile();verify.Enabled=true;}catch{verify.Enabled=false;}
  }
  async Task Run(){
   if(Busy)return;TrustedServiceProfile profile;
   try{profile=ReadProfile();}catch{Reset();return;}
   checkedProfile=null;apply.Enabled=false;var cancellation=new CancellationTokenSource();running=cancellation;
   route.Enabled=port.Enabled=name.Enabled=choose.Enabled=verify.Enabled=false;close.Text="取消";
   result.Text="正在验证服务端 TLS…";result.ForeColor=Design.Accent;
   ServiceTrustResult receipt=null;
   try{receipt=await verifier.Verify(profile,cancellation.Token).ConfigureAwait(false);}catch(Exception){}
   try{BeginInvoke(new Action(()=>Finish(profile,cancellation,receipt)));}catch(InvalidOperationException){cancellation.Dispose();}
  }
  void Finish(TrustedServiceProfile profile,CancellationTokenSource cancellation,ServiceTrustResult receipt){
   if(IsDisposed||Disposing){cancellation.Dispose();return;}
   checkedProfile=null;
   if(!cancellation.IsCancellationRequested&&receipt!=null&&receipt.Verified){
    checkedProfile=profile;result.Text=receipt.protocol+" · 服务身份验证通过";result.ForeColor=Design.Green;
    scope.Text="当前握手已验证；未发送设备身份、登记密钥或授权请求。";
   }else{
    result.ForeColor=Design.Danger;
    if(cancellation.IsCancellationRequested){result.Text="验证已取消";result.ForeColor=Design.Muted;}
    else if(receipt!=null&&receipt.status=="identity-rejected")result.Text="拒绝：服务名称、证书链或期限不匹配";
    else if(receipt!=null&&receipt.status=="unreachable")result.Text="连接地址不可达";
    else if(receipt!=null&&receipt.status=="invalid-profile")result.Text="配置无效：仅支持私有 IP 与有效 CA";
    else result.Text="TLS 验证失败";
    scope.Text="未建立登录，不会回退到临时设备组或旧令牌。";
   }
   route.Enabled=port.Enabled=name.Enabled=choose.Enabled=verify.Enabled=true;apply.Enabled=checkedProfile!=null;close.Text="关闭";close.Enabled=true;
   running=null;cancellation.Dispose();
  }
 }
}
