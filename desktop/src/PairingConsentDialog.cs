using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace RemoteLink {
 // A local consent-only view. Future adapters must populate it from an
 // independently verified, current pairing proposal, not from arbitrary
 // remote text. This view does not authenticate or persist a relationship.
 internal sealed class PairingConsentDialog:Form {
  readonly DateTimeOffset expires;
  readonly Func<DateTimeOffset> clock;
  readonly CheckBox confirmed=new CheckBox();
  readonly Label countdown=new Label();
  readonly SoftButton approve=new SoftButton(),reject=new SoftButton();
  readonly Timer timer=new Timer(){Interval=250};
  public string ProposalId {get;private set;}
  public bool Approved {get;private set;}
  bool invalidated;
  public PairingConsentDialog(string proposalId,string localFingerprint,string peerFingerprint,DateTimeOffset expires,Func<DateTimeOffset> clock=null){
   if(!IsLowerHex(proposalId,32)||!IsLowerHex(localFingerprint,64)||!IsLowerHex(peerFingerprint,64)||localFingerprint==peerFingerprint)
    throw new ArgumentException("Invalid pairing proposal");
   ProposalId=proposalId;this.expires=expires;this.clock=clock??(()=>DateTimeOffset.UtcNow);
   SuspendLayout();AutoScaleDimensions=new SizeF(96F,96F);AutoScaleMode=AutoScaleMode.Dpi;
   Text="确认设备配对 · OrbiReach";ClientSize=new Size(530,434);
   FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;MinimizeBox=false;StartPosition=FormStartPosition.CenterParent;
   BackColor=Design.Surface;Font=Design.Font(10);
   At(new IconTile("shield",Design.AccentSoft,Design.Accent),24,20,46,46);
   At(Label("确认设备身份",17,true,Design.Ink),84,21,420,32);
   countdown.Font=Design.Font(10,true);countdown.ForeColor=Design.Accent;countdown.TextAlign=ContentAlignment.MiddleLeft;
   At(countdown,84,54,420,26);
   At(Label("本机公钥指纹",9.5f,true,Design.Muted),24,98,480,23);
   At(Fingerprint(localFingerprint,"localPairFingerprint"),24,124,482,63);
   At(Label("对方公钥指纹（请与对方当面或独立渠道核对）",9.5f,true,Design.Muted),24,195,482,23);
   At(Fingerprint(peerFingerprint,"peerPairFingerprint"),24,221,482,63);
   At(Label("配对仅建立设备信任，不授权屏幕共享、键鼠操作或文件访问。\n每次观看仍需目标端明确确认。",9.5f,false,Design.Muted),24,291,482,52);
   confirmed.Name="pairFingerprintConfirmed";confirmed.Text="我已核对对方完整指纹";confirmed.Checked=false;confirmed.ForeColor=Design.Ink;confirmed.Font=Design.Font(10,true);
   At(confirmed,24,345,482,28);
   reject.Name="pairReject";reject.Text="拒绝 / 取消";reject.DialogResult=DialogResult.Cancel;
   approve.Name="pairApprove";approve.Text="确认配对";approve.Primary=true;approve.FillColor=Design.Accent;approve.TextColor=Color.White;approve.BorderVisible=false;approve.Enabled=false;
   At(reject,24,386,144,38);At(approve,358,386,148,38);
   CancelButton=reject;
   // Do not default Enter to approval; require explicit checkbox and click.
   confirmed.CheckedChanged+=(s,e)=>UpdateState();timer.Tick+=(s,e)=>UpdateState();
   approve.Click+=(s,e)=>{if(!confirmed.Checked||!Current())return;Approved=true;DialogResult=DialogResult.OK;Close();};
   reject.Click+=(s,e)=>{Approved=false;DialogResult=DialogResult.Cancel;Close();};
   FormClosing+=(s,e)=>{if(!Approved||!confirmed.Checked||!Current()){Approved=false;DialogResult=DialogResult.Cancel;}timer.Stop();};
   Shown+=(s,e)=>{reject.Focus();UpdateState();timer.Start();};
   ResumeLayout(true);UpdateState();
  }
  static bool IsLowerHex(string s,int n){return s!=null&&s.Length==n&&s.All(c=>c>='0'&&c<='9'||c>='a'&&c<='f');}
  bool Current(){
   if(invalidated)return false;
   var remaining=expires-clock();
   if(remaining<=TimeSpan.Zero||remaining>TimeSpan.FromSeconds(90)){invalidated=true;return false;}
   return true;
  }
  void UpdateState(){
   bool current=Current();approve.Enabled=current&&confirmed.Checked;
   if(!current){countdown.ForeColor=Design.Danger;countdown.Text="申请已失效 · 请重新发起";confirmed.Enabled=false;return;}
   countdown.ForeColor=Design.Accent;countdown.Text="有效期剩余 "+Math.Ceiling((expires-clock()).TotalSeconds)+" 秒";
  }
  static Label Label(string text,float size,bool bold,Color color){return new Label(){Text=text,Font=Design.Font(size,bold),ForeColor=color,BackColor=Color.Transparent,TextAlign=ContentAlignment.MiddleLeft};}
  static TextBox Fingerprint(string value,string name){return new TextBox(){Name=name,AccessibleName=name,Text=value.Substring(0,32)+Environment.NewLine+value.Substring(32),ReadOnly=true,Multiline=true,WordWrap=false,TabStop=false,Font=new Font("Consolas",11),BackColor=Design.Canvas,ForeColor=Design.Ink,BorderStyle=BorderStyle.FixedSingle};}
  void At(Control c,int x,int y,int w,int h){c.Location=new Point(x,y);c.Size=new Size(w,h);Controls.Add(c);}
  protected override void Dispose(bool disposing){if(disposing)timer.Dispose();base.Dispose(disposing);}
 }
}
