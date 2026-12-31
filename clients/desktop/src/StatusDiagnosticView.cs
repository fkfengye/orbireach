using System;
using System.Drawing;
using System.Windows.Forms;

namespace RemoteLink {
 internal sealed class StatusDiagnosticView {
  internal readonly CheckBox Consent=new CheckBox();
  internal readonly SoftButton Start=new SoftButton(),Close=new SoftButton();
  readonly Label result=new Label(),details=new Label();
  readonly Form owner;

  internal StatusDiagnosticView(Form owner){
   this.owner=owner;
   ConfigureForm();
   AddHeader();
   AddControls();
  }

  void ConfigureForm(){
   owner.AutoScaleDimensions=new SizeF(96,96);owner.AutoScaleMode=AutoScaleMode.Dpi;
   owner.Text="认证自检 · OrbiReach";owner.ClientSize=new Size(530,330);
   owner.FormBorderStyle=FormBorderStyle.FixedDialog;owner.MaximizeBox=false;owner.MinimizeBox=false;
   owner.StartPosition=FormStartPosition.CenterParent;owner.BackColor=Design.Surface;owner.Font=Design.Font(10);
  }

  void AddHeader(){
   At(new IconTile("shield",Design.AccentSoft,Design.Accent),24,20,48,48);
   At(Caption("认证连接自检",17,true,Design.Ink),84,19,420,32);
   At(Caption("本机回环实验 · 不连接其他设备",10,false,Design.Muted),84,51,420,25);
   At(Caption("检查临时 Windows CNG 身份、双向 TLS、状态应答及断连撤销。",10,false,Design.Ink),24,85,482,40);
   At(Caption("无屏幕采集，不修改系统信任，不使用正式设备身份。",9.5f,false,Design.Muted),24,123,482,30);
  }

  void AddControls(){
   Consent.Name="statusDiagnosticConsent";Consent.Text="我同意创建并清理一次性实验身份";
   Consent.ForeColor=Design.Ink;Consent.Font=Design.Font(10);At(Consent,24,159,482,32);
   result.Name="statusDiagnosticResult";result.Font=Design.Font(12,true);
   result.ForeColor=Design.Muted;result.Text="等待开始";At(result,24,202,482,30);
   details.Name="statusDiagnosticDetails";details.Font=Design.Font(9.5f);details.ForeColor=Design.Muted;
   details.Text="诊断结果不代表正式远程登录或跨网连接。";At(details,24,235,482,30);
   Style(Start,"开始自检","shield",true,"statusDiagnosticStart");
   Style(Close,"关闭","",false,"statusDiagnosticClose");
   At(Start,24,278,158,38);At(Close,354,278,152,38);Start.Enabled=false;
  }

  internal void Begin(){
   Start.Enabled=Consent.Enabled=false;Close.Text="取消自检";
   result.Text="正在验证本机认证连接…";result.ForeColor=Design.Accent;
   details.Text="等待真实状态应答与断连回执。";
  }

  internal void Finish(string protocol,bool succeeded,bool cancelled){
   if(succeeded){
    result.Text=protocol+" · 认证及状态应答通过";result.ForeColor=Design.Green;
    details.Text="已验证断连撤销，并清理临时身份。未建立正式登录。";
   }else{
    result.Text=cancelled?"自检已取消":"自检失败 · 未确认认证";
    result.ForeColor=cancelled?Design.Muted:Design.Danger;
    details.Text="未获得完整成功回执；不授予任何远程访问权限。";
   }
   Consent.Checked=false;Consent.Enabled=true;Start.Enabled=false;Close.Text="关闭";Close.Enabled=true;
  }

  static Label Caption(string text,float size,bool bold,Color color){
   return new Label(){Text=text,Font=Design.Font(size,bold),ForeColor=color,
    TextAlign=ContentAlignment.MiddleLeft,BackColor=Color.Transparent};
  }

  void At(Control control,int x,int y,int width,int height){
   control.Location=new Point(x,y);control.Size=new Size(width,height);owner.Controls.Add(control);
  }

  static void Style(SoftButton button,string text,string icon,bool primary,string name){
   button.Name=name;button.Text=text;button.IconName=icon;button.Primary=primary;
   button.FillColor=primary?Design.Accent:Design.Surface;
   button.TextColor=primary?Color.White:Design.Ink;button.BorderVisible=!primary;
  }
 }
}
