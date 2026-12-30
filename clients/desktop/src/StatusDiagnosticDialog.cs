using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RemoteLink {
 internal sealed class StatusDiagnosticDialog:Form {
  readonly LocalStatusDiagnostic diagnostic;
  readonly CheckBox consent=new CheckBox();
  readonly SoftButton start=new SoftButton(),close=new SoftButton();
  readonly Label result=new Label(),details=new Label();
  CancellationTokenSource running;
  internal bool Busy{get{return running!=null;}}
  internal bool Succeeded{get;private set;}
  public StatusDiagnosticDialog(LocalStatusDiagnostic diagnostic=null){
   this.diagnostic=diagnostic??new LocalStatusDiagnostic();
   SuspendLayout();AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
   Text="认证自检 · OrbiReach";ClientSize=new Size(530,330);FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;MinimizeBox=false;StartPosition=FormStartPosition.CenterParent;BackColor=Design.Surface;Font=Design.Font(10);
   At(new IconTile("shield",Design.AccentSoft,Design.Accent),24,20,48,48);
   At(Caption("认证连接自检",17,true,Design.Ink),84,19,420,32);
   At(Caption("本机回环实验 · 不连接其他设备",10,false,Design.Muted),84,51,420,25);
   At(Caption("检查临时 Windows CNG 身份、双向 TLS、状态应答及断连撤销。",10,false,Design.Ink),24,85,482,40);
   At(Caption("无屏幕采集，不修改系统信任，不使用正式设备身份。",9.5f,false,Design.Muted),24,123,482,30);
   consent.Name="statusDiagnosticConsent";consent.Text="我同意创建并清理一次性实验身份";consent.ForeColor=Design.Ink;consent.Font=Design.Font(10);At(consent,24,159,482,32);
   result.Name="statusDiagnosticResult";result.Font=Design.Font(12,true);result.ForeColor=Design.Muted;result.Text="等待开始";At(result,24,202,482,30);
   details.Name="statusDiagnosticDetails";details.Font=Design.Font(9.5f);details.ForeColor=Design.Muted;details.Text="诊断结果不代表正式远程登录或跨网连接。";At(details,24,235,482,30);
   Style(start,"开始自检","shield",true,"statusDiagnosticStart");Style(close,"关闭","",false,"statusDiagnosticClose");
   At(start,24,278,158,38);At(close,354,278,152,38);start.Enabled=false;
   consent.CheckedChanged+=(s,e)=>start.Enabled=consent.Checked&&!Busy;
   start.Click+=async(s,e)=>await Run();close.Click+=(s,e)=>{if(Busy){running.Cancel();close.Enabled=false;}else Close();};
   FormClosing+=(s,e)=>{if(Busy){e.Cancel=true;running.Cancel();close.Enabled=false;}};
   ResumeLayout(true);
  }
  static Label Caption(string value,float size,bool bold,Color color){return new Label(){Text=value,Font=Design.Font(size,bold),ForeColor=color,TextAlign=ContentAlignment.MiddleLeft,BackColor=Color.Transparent};}
  void At(Control control,int x,int y,int width,int height){control.Location=new Point(x,y);control.Size=new Size(width,height);Controls.Add(control);}
  static void Style(SoftButton button,string text,string icon,bool primary,string name){button.Name=name;button.Text=text;button.IconName=icon;button.Primary=primary;button.FillColor=primary?Design.Accent:Design.Surface;button.TextColor=primary?Color.White:Design.Ink;button.BorderVisible=!primary;}
  async Task Run(){
   if(Busy||!consent.Checked)return;
   var cancellation=new CancellationTokenSource();running=cancellation;Succeeded=false;
   start.Enabled=consent.Enabled=false;close.Text="取消自检";
   result.Text="正在验证本机认证连接…";result.ForeColor=Design.Accent;details.Text="等待真实状态应答与断连回执。";
   string protocol=null;
   try{protocol=await diagnostic.Run(cancellation.Token).ConfigureAwait(false);}
   catch(Exception){}
   // Completion can run without a WinForms synchronization context (e.g.
   // cancellation during a nested message loop). Marshal one final update
   // to the owning UI thread; mark Busy false only after controls are stable.
   try{BeginInvoke(new Action(()=>Finish(cancellation,protocol)));}
   catch(InvalidOperationException){cancellation.Dispose();}
  }
  void Finish(CancellationTokenSource cancellation,string protocol){
   if(IsDisposed||Disposing){cancellation.Dispose();return;}
   Succeeded=protocol!=null&&!cancellation.IsCancellationRequested;
   if(Succeeded){
    result.Text=protocol+" · 认证及状态应答通过";result.ForeColor=Design.Green;
    details.Text="已验证断连撤销，并清理临时身份。未建立正式登录。";
   }else{
    result.Text=cancellation.IsCancellationRequested?"自检已取消":"自检失败 · 未确认认证";
    result.ForeColor=cancellation.IsCancellationRequested?Design.Muted:Design.Danger;
    details.Text="未获得完整成功回执；不授予任何远程访问权限。";
   }
   consent.Checked=false;consent.Enabled=true;start.Enabled=false;close.Text="关闭";close.Enabled=true;
   running=null;cancellation.Dispose();
  }
 }
}
