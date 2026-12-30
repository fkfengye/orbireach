using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RemoteLink {
 // Everyday users see a short settings page. Deployment/diagnostic tools are
 // deliberately not navigation or prerequisites for general assistance.
 internal sealed class ClientSettingsDialog:Form {
  readonly Func<Task> group;
  readonly Action login;
  public ClientSettingsDialog(Func<Task> group,Action login){
   this.group=group;this.login=login;
   SuspendLayout();AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
   Text="设置 · OrbiReach";ClientSize=new Size(490,260);FormBorderStyle=FormBorderStyle.FixedDialog;StartPosition=FormStartPosition.CenterParent;MaximizeBox=false;MinimizeBox=false;BackColor=Design.Surface;Font=Design.Font(10);
   At(Caption("设置",18,true),24,21,420,32);
   At(Caption("关于 OrbiReach",11,true),24,75,420,26);
   At(Caption("Windows 远程协助 · 开发体验版\n每次屏幕观看均需对方同意。",10,false),24,104,440,52);
   var advanced=Button("高级设置","settingsAdvanced");At(advanced,24,182,200,40);advanced.Click+=(s,e)=>{using(var f=new AdvancedToolsDialog(group,login))f.ShowDialog(this);};
   var close=Button("关闭","settingsClose");At(close,338,182,128,40);close.Click+=(s,e)=>Close();
   ResumeLayout(true);
  }
  static Label Caption(string v,float fs,bool bold){return new Label(){Text=v,Font=Design.Font(fs,bold),ForeColor=bold?Design.Ink:Design.Muted,TextAlign=ContentAlignment.MiddleLeft};}
  void At(Control c,int x,int y,int w,int h){c.SetBounds(x,y,w,h);Controls.Add(c);}
  internal static SoftButton Button(string label,string name){return new SoftButton(){Text=label,Name=name,FillColor=Design.Surface,TextColor=Design.Ink,BorderColor=Design.Line,BorderVisible=true};}
 }
 internal sealed class AdvancedToolsDialog:Form {
  public AdvancedToolsDialog(Func<Task> group,Action login){
   SuspendLayout();AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
   Text="高级设置 · 仅管理员和开发者";ClientSize=new Size(520,390);FormBorderStyle=FormBorderStyle.FixedDialog;StartPosition=FormStartPosition.CenterParent;MaximizeBox=false;MinimizeBox=false;BackColor=Design.Surface;Font=Design.Font(10);
   At(new Label(){Text="管理员工具",Font=Design.Font(17,true),ForeColor=Design.Ink},24,20,470,35);
   At(new Label(){Text="普通远程协助不需要修改以下配置。\n用于自建服务部署、身份管理及开发测试。",Font=Design.Font(10),ForeColor=Design.Muted},24,63,470,50);
   Add("本机身份","advancedIdentity",24,122,()=>{using(var f=new IdentityDialog(new WindowsCngIdentityStore()))f.ShowDialog(this);});
   Add("证书中心","advancedCertificate",270,122,()=>{using(var f=new CertificateCenterDialog(new WindowsCngIdentityStore()))f.ShowDialog(this);});
   Add("服务认证自检","advancedDiagnostic",24,184,()=>{using(var f=new StatusDiagnosticDialog())f.ShowDialog(this);});
   Add("设备服务登录 / 配置","advancedLogin",270,184,()=>{Close();login();});
   var preview=ClientSettingsDialog.Button("临时设备组 / 开发连接","advancedGroup");At(preview,24,246,470,45);preview.Click+=async(s,e)=>{Close();await group();};
   var close=ClientSettingsDialog.Button("关闭","advancedClose");At(close,344,322,150,40);close.Click+=(s,e)=>Close();
   ResumeLayout(true);
  }
  void At(Control c,int x,int y,int w,int h){c.SetBounds(x,y,w,h);Controls.Add(c);}
  void Add(string text,string name,int x,int y,Action click){var b=ClientSettingsDialog.Button(text,name);At(b,x,y,224,46);b.Click+=(s,e)=>click();}
 }
}
