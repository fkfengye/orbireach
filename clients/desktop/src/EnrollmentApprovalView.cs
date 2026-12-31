using System;
using System.Drawing;
using System.Windows.Forms;

namespace RemoteLink {
 internal sealed class EnrollmentApprovalView {
  internal readonly CheckBox Confirmed=new CheckBox();
  internal readonly Label Countdown=new Label();
  internal readonly SoftButton Approve=new SoftButton(),Reject=new SoftButton();
  readonly Form owner;

  internal EnrollmentApprovalView(Form owner,string digest,string fingerprint,bool lab){
   this.owner=owner;
   ConfigureForm();
   AddHeader(lab);
   AddFingerprints(digest,fingerprint);
   AddConfirmation(lab);
   AddActions(lab);
  }

  void ConfigureForm(){
   owner.AutoScaleDimensions=new SizeF(96F,96F);
   owner.AutoScaleMode=AutoScaleMode.Dpi;
   owner.Text="签发审批 · OrbiReach";
   owner.ClientSize=new Size(530,444);
   owner.FormBorderStyle=FormBorderStyle.FixedDialog;
   owner.MaximizeBox=false;
   owner.MinimizeBox=false;
   owner.StartPosition=FormStartPosition.CenterParent;
   owner.BackColor=Design.Surface;
   owner.Font=Design.Font(10);
  }

  void AddHeader(bool lab){
   At(new IconTile("shield",Design.AccentSoft,Design.Accent),24,20,46,46);
   At(Caption(lab?"确认实验证书签发":"确认设备证书签发",17,true,Design.Ink),84,20,420,32);
   Countdown.TextAlign=ContentAlignment.MiddleLeft;
   Countdown.Font=Design.Font(10,true);
   Countdown.Name="enrollmentCountdown";
   At(Countdown,84,54,420,26);
  }

  void AddFingerprints(string digest,string fingerprint){
   At(Caption("设备公钥指纹（与申请者完整核对）",9.5f,true,Design.Muted),24,96,482,24);
   At(Fingerprint(fingerprint,"enrollmentIdentityFingerprint"),24,122,482,60);
   At(Caption("证书申请文件摘要（与本次申请核对）",9.5f,true,Design.Muted),24,190,482,24);
   At(Fingerprint(digest,"enrollmentRequestDigest"),24,216,482,60);
  }

  void AddConfirmation(bool lab){
   string scope=lab
    ?"仅用于一次性临时 CA 本地签发实验，不安装信任根，不授予登录、配对、观看或控制权限。"
    :"此决定仅允许签发限定客户端认证证书，不授予设备配对、观看或控制权限。实际签发结果由本地签发器确认。";
   At(Caption(scope,9.5f,false,Design.Muted),24,283,482,65);
   Confirmed.Name="enrollmentConfirmed";
   Confirmed.Text="我已独立核对完整设备指纹和申请摘要";
   Confirmed.Checked=false;
   Confirmed.Font=Design.Font(10,true);
   Confirmed.ForeColor=Design.Ink;
   At(Confirmed,24,350,482,28);
  }

  void AddActions(bool lab){
   Reject.Name="enrollmentReject";
   Reject.Text="拒绝 / 取消";
   Reject.DialogResult=DialogResult.Cancel;
   At(Reject,24,395,145,38);
   owner.CancelButton=Reject;
   Approve.Name="enrollmentApprove";
   Approve.Text=lab?"批准实验签发":"批准签发";
   Approve.Primary=true;
   Approve.FillColor=Design.Accent;
   Approve.TextColor=Color.White;
   Approve.BorderVisible=false;
   At(Approve,358,395,148,38);
  }

  internal void Render(TimeSpan remaining){
   bool valid=remaining>TimeSpan.Zero;
   Approve.Enabled=valid&&Confirmed.Checked;
   Confirmed.Enabled=valid;
   Countdown.ForeColor=valid?Design.Accent:Design.Danger;
   Countdown.Text=valid?"审批有效期剩余 "+Math.Ceiling(remaining.TotalSeconds)+" 秒":"审批已失效 · 请重新申请";
  }

  static Label Caption(string text,float size,bool bold,Color color){
   return new Label(){Text=text,Font=Design.Font(size,bold),ForeColor=color,
    BackColor=Color.Transparent,TextAlign=ContentAlignment.MiddleLeft};
  }

  static TextBox Fingerprint(string value,string name){
   return new TextBox(){
    Name=name,AccessibleName=name,Text=value.Substring(0,32)+Environment.NewLine+value.Substring(32),
    ReadOnly=true,Multiline=true,WordWrap=false,TabStop=false,Font=new Font("Consolas",11),
    BackColor=Design.Canvas,ForeColor=Design.Ink,BorderStyle=BorderStyle.FixedSingle
   };
  }

  void At(Control control,int x,int y,int width,int height){
   control.Location=new Point(x,y);
   control.Size=new Size(width,height);
   owner.Controls.Add(control);
  }
 }
}
