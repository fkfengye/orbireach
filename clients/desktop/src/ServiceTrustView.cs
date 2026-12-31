using System;
using System.Drawing;
using System.Windows.Forms;

namespace RemoteLink {
 internal sealed class ServiceTrustView {
  internal readonly TextBox Route=new TextBox(),Port=new TextBox(),Name=new TextBox(),Digest=new TextBox();
  internal readonly SoftButton Choose=new SoftButton(),Verify=new SoftButton(),Apply=new SoftButton(),Close=new SoftButton();
  readonly Label result=new Label(),scope=new Label();
  readonly Form owner;

  internal ServiceTrustView(Form owner){
   this.owner=owner;
   ConfigureForm();
   AddHeader();
   AddInputs();
   AddActions();
  }

  void ConfigureForm(){
   owner.AutoScaleDimensions=new SizeF(96,96);owner.AutoScaleMode=AutoScaleMode.Dpi;
   owner.Text="可信服务配置 · OrbiReach";owner.ClientSize=new Size(568,442);
   owner.FormBorderStyle=FormBorderStyle.FixedDialog;owner.MaximizeBox=false;owner.MinimizeBox=false;
   owner.StartPosition=FormStartPosition.CenterParent;owner.BackColor=Design.Surface;owner.Font=Design.Font(10);
  }

  void AddHeader(){
   At(new IconTile("shield",Design.AccentSoft,Design.Accent),24,20,46,46);
   At(Caption("可信服务配置",17,true,Design.Ink),84,20,455,30);
   At(Caption("局域网 / VPN 私有地址 · 独立 TLS 服务身份",10,false,Design.Muted),84,51,455,25);
  }

  void AddInputs(){
   At(Caption("实际连接 IP（私有地址）",10,true,Design.Ink),24,88,350,24);
   At(Caption("端口",10,true,Design.Ink),419,88,125,24);
   Setup(Route,"serviceRoute");At(Route,24,115,383,30);
   Setup(Port,"servicePort");At(Port,419,115,125,30);Port.Text="443";
   At(Caption("证书服务名称 / 明确配置的 IP 身份",10,true,Design.Ink),24,154,520,24);
   Setup(Name,"serviceName");At(Name,24,181,520,30);
   At(Caption("可信 CA 公共证书（DER） · SHA-256",10,true,Design.Ink),24,220,520,24);
   Setup(Digest,"serviceRootDigest");Digest.Multiline=true;Digest.ReadOnly=true;
   Digest.TabStop=false;Digest.WordWrap=false;At(Digest,24,247,358,57);
   Style(Choose,"选择 CA 证书","shield",false,"serviceChooseRoot");At(Choose,394,248,150,56);
  }

  void AddActions(){
   result.Name="serviceTrustResult";result.Font=Design.Font(11,true);
   result.ForeColor=Design.Muted;At(result,24,314,520,28);
   scope.Name="serviceTrustScope";scope.Font=Design.Font(9.5f);
   scope.ForeColor=Design.Muted;At(scope,24,345,520,33);
   Style(Verify,"验证服务身份","shield",true,"serviceVerify");At(Verify,24,392,158,38);
   Style(Apply,"应用配置","",false,"serviceApply");At(Apply,194,392,146,38);
   Style(Close,"关闭","",false,"serviceClose");At(Close,398,392,146,38);
  }

  internal void SetProfile(TrustedServiceProfile profile){
   Route.Text=profile.Route;Port.Text=profile.Port.ToString();Name.Text=profile.ServiceName;
  }

  internal void DisplayRoot(byte[] root){
   if(root==null){Digest.Text="";return;}
   string hash=CertificateInspection.Digest(root);
   Digest.Text=hash.Substring(0,32)+Environment.NewLine+hash.Substring(32);
  }

  internal void Reset(bool valid){
   Apply.Enabled=false;result.Text="等待验证服务名称与证书链";result.ForeColor=Design.Muted;
   scope.Text="仅验证服务端 TLS；请独立核验 CA 来源及指纹。未登录。";
   Verify.Enabled=valid;
  }

  internal void RootFailed(){
   result.Text="无法读取 CA 公共证书";result.ForeColor=Design.Danger;
  }

  internal void Begin(){
   Apply.Enabled=false;
   Route.Enabled=Port.Enabled=Name.Enabled=Choose.Enabled=Verify.Enabled=false;Close.Text="取消";
   result.Text="正在验证服务端 TLS…";result.ForeColor=Design.Accent;
  }

  internal void Finish(ServiceTrustResult receipt,bool verified,bool cancelled){
   if(verified){
    result.Text=receipt.protocol+" · 服务身份验证通过";result.ForeColor=Design.Green;
    scope.Text="当前握手已验证；未发送设备身份、登记密钥或授权请求。";
   }else{
    result.ForeColor=cancelled?Design.Muted:Design.Danger;
    result.Text=FailureText(receipt,cancelled);
    scope.Text="未建立登录，不会回退到临时设备组或旧令牌。";
   }
   Route.Enabled=Port.Enabled=Name.Enabled=Choose.Enabled=Verify.Enabled=true;
   Apply.Enabled=verified;Close.Text="关闭";Close.Enabled=true;
  }

  static string FailureText(ServiceTrustResult receipt,bool cancelled){
   if(cancelled)return "验证已取消";
   if(receipt==null)return "TLS 验证失败";
   switch(receipt.status){
    case "identity-rejected":return "拒绝：服务名称、证书链或期限不匹配";
    case "unreachable":return "连接地址不可达";
    case "invalid-profile":return "配置无效：仅支持私有 IP 与有效 CA";
    default:return "TLS 验证失败";
   }
  }

  static Label Caption(string text,float size,bool bold,Color color){
   return new Label(){Text=text,Font=Design.Font(size,bold),ForeColor=color,
    BackColor=Color.Transparent,TextAlign=ContentAlignment.MiddleLeft};
  }

  void At(Control control,int x,int y,int width,int height){
   control.Location=new Point(x,y);control.Size=new Size(width,height);owner.Controls.Add(control);
  }

  static void Setup(TextBox box,string name){
   box.Name=name;box.Font=new Font("Consolas",10);box.BorderStyle=BorderStyle.FixedSingle;
   box.BackColor=Design.Canvas;box.ForeColor=Design.Ink;
  }

  static void Style(SoftButton button,string title,string icon,bool primary,string name){
   button.Name=name;button.Text=title;button.IconName=icon;button.Primary=primary;
   button.FillColor=primary?Design.Accent:Design.Surface;
   button.TextColor=primary?Color.White:Design.Ink;button.BorderVisible=!primary;
  }
 }
}
