using System;
using System.Drawing;
using System.Windows.Forms;

namespace RemoteLink {
 // Future trusted local issuer supplies a current immutable proposal. A user
 // decision is bound to that proposal's exact public digests, not a signing
 // result or authority; nothing here can issue a certificate.
 internal sealed class EnrollmentApprovalDialog:Form {
  readonly DateTimeOffset expires;
  readonly Func<DateTimeOffset> clock;
  readonly CheckBox confirmed=new CheckBox();
  readonly Label countdown=new Label();
  readonly SoftButton approve=new SoftButton(),reject=new SoftButton();
  readonly Timer timer=new Timer(){Interval=200};
  DateTimeOffset lastObserved;
  bool invalidated;
  public string ProposalId{get;private set;}
  public string RequestDigest{get;private set;}
  public string IdentityFingerprint{get;private set;}
  public bool Approved{get;private set;}
  public EnrollmentApprovalDialog(string proposal,string digest,string fingerprint,DateTimeOffset expires,Func<DateTimeOffset> clock=null,bool lab=false){
   if(!CertificateInspection.Hex(proposal,32)||!CertificateInspection.Hex(digest,64)||!CertificateInspection.Hex(fingerprint,64))throw new ArgumentException("Invalid enrollment proposal");
   ProposalId=proposal;RequestDigest=digest;IdentityFingerprint=fingerprint;this.expires=expires;this.clock=clock??(()=>DateTimeOffset.UtcNow);
   SuspendLayout();AutoScaleDimensions=new SizeF(96F,96F);AutoScaleMode=AutoScaleMode.Dpi;
   Text="签发审批 · OrbiReach";ClientSize=new Size(530,444);FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;MinimizeBox=false;StartPosition=FormStartPosition.CenterParent;BackColor=Design.Surface;Font=Design.Font(10);
   At(new IconTile("shield",Design.AccentSoft,Design.Accent),24,20,46,46);
   At(Caption(lab?"确认实验证书签发":"确认设备证书签发",17,true,Design.Ink),84,20,420,32);
   countdown.TextAlign=ContentAlignment.MiddleLeft;countdown.Font=Design.Font(10,true);countdown.Name="enrollmentCountdown";At(countdown,84,54,420,26);
   At(Caption("设备公钥指纹（与申请者完整核对）",9.5f,true,Design.Muted),24,96,482,24);
   At(Fingerprint(fingerprint,"enrollmentIdentityFingerprint"),24,122,482,60);
   At(Caption("证书申请文件摘要（与本次申请核对）",9.5f,true,Design.Muted),24,190,482,24);
   At(Fingerprint(digest,"enrollmentRequestDigest"),24,216,482,60);
   At(Caption(lab?"仅用于一次性临时 CA 本地签发实验，不安装信任根，不授予登录、配对、观看或控制权限。":"此决定仅允许签发限定客户端认证证书，不授予设备配对、观看或控制权限。实际签发结果由本地签发器确认。",9.5f,false,Design.Muted),24,283,482,65);
   confirmed.Name="enrollmentConfirmed";confirmed.Text="我已独立核对完整设备指纹和申请摘要";confirmed.Checked=false;confirmed.Font=Design.Font(10,true);confirmed.ForeColor=Design.Ink;At(confirmed,24,350,482,28);
   reject.Name="enrollmentReject";reject.Text="拒绝 / 取消";reject.DialogResult=DialogResult.Cancel;At(reject,24,395,145,38);CancelButton=reject;
   approve.Name="enrollmentApprove";approve.Text=lab?"批准实验签发":"批准签发";approve.Primary=true;approve.FillColor=Design.Accent;approve.TextColor=Color.White;approve.BorderVisible=false;At(approve,358,395,148,38);
   confirmed.CheckedChanged+=(s,e)=>UpdateState();timer.Tick+=(s,e)=>UpdateState();
   approve.Click+=(s,e)=>{if(!confirmed.Checked||!Current())return;Approved=true;DialogResult=DialogResult.OK;Close();};
   reject.Click+=(s,e)=>{Approved=false;DialogResult=DialogResult.Cancel;Close();};
   FormClosing+=(s,e)=>{if(!Approved||!confirmed.Checked||!Current()){Approved=false;DialogResult=DialogResult.Cancel;}timer.Stop();};
   Shown+=(s,e)=>{reject.Focus();UpdateState();timer.Start();};
   ResumeLayout(true);UpdateState();
  }
  bool Current(){
   if(invalidated)return false;
   var now=clock();if(lastObserved!=default(DateTimeOffset)&&now<lastObserved){invalidated=true;return false;}lastObserved=now;
   var remaining=expires-now;if(remaining<=TimeSpan.Zero||remaining>TimeSpan.FromSeconds(90)){invalidated=true;return false;}return true;
  }
  void UpdateState(){bool valid=Current();approve.Enabled=valid&&confirmed.Checked;confirmed.Enabled=valid;
   countdown.ForeColor=valid?Design.Accent:Design.Danger;countdown.Text=valid?"审批有效期剩余 "+Math.Ceiling((expires-lastObserved).TotalSeconds)+" 秒":"审批已失效 · 请重新申请";
  }
  static Label Caption(string text,float size,bool bold,Color color){return new Label(){Text=text,Font=Design.Font(size,bold),ForeColor=color,BackColor=Color.Transparent,TextAlign=ContentAlignment.MiddleLeft};}
  static TextBox Fingerprint(string value,string name){return new TextBox(){Name=name,AccessibleName=name,Text=value.Substring(0,32)+Environment.NewLine+value.Substring(32),ReadOnly=true,Multiline=true,WordWrap=false,TabStop=false,Font=new Font("Consolas",11),BackColor=Design.Canvas,ForeColor=Design.Ink,BorderStyle=BorderStyle.FixedSingle};}
  void At(Control c,int x,int y,int w,int h){c.Location=new Point(x,y);c.Size=new Size(w,h);Controls.Add(c);}
  protected override void Dispose(bool disposing){if(disposing)timer.Dispose();base.Dispose(disposing);}
 }
}
