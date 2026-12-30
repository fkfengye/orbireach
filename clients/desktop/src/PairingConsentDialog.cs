using System;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

namespace RemoteLink {
 internal static class PairingVerificationCode {
  // Short human comparison value, bound to both exact public identities and
  // this proposal. Never used as a credential or as a replacement for TLS.
  static bool Hex(string v,int n){return v!=null&&v.Length==n&&v.All(c=>c>='0'&&c<='9'||c>='a'&&c<='f');}
  internal static string Create(string id,string a,string b){
   if(!Hex(id,32)||!Hex(a,64)||!Hex(b,64)||a==b)throw new ArgumentException("Invalid proposal");
   if(String.CompareOrdinal(a,b)>0){var t=a;a=b;b=t;}
   using(var sha=SHA256.Create()){
    var digest=sha.ComputeHash(Encoding.UTF8.GetBytes("orbireach-pair-v1|"+id+"|"+a+"|"+b));ulong n=0;
    for(int i=0;i<8;i++)n=(n<<8)|digest[i];
    var s=(n%1000000000000UL).ToString("D12",CultureInfo.InvariantCulture);
    return s.Substring(0,4)+" "+s.Substring(4,4)+" "+s.Substring(8,4);
   }
  }
 }
 internal sealed class PairingConsentDialog:Form {
  readonly DateTimeOffset expires;
  readonly Func<DateTimeOffset> clock;
  readonly CheckBox confirmed=new CheckBox();
  readonly Label countdown=new Label();
  readonly SoftButton approve=new SoftButton(),reject=new SoftButton();
  readonly Timer timer=new Timer(){Interval=250};
  public string ProposalId{get;private set;}
  public bool Approved{get;private set;}
  bool invalidated;
  public PairingConsentDialog(string proposalId,string localFingerprint,string peerFingerprint,DateTimeOffset expires,Func<DateTimeOffset> clock=null){
   var code=PairingVerificationCode.Create(proposalId,localFingerprint,peerFingerprint);
   ProposalId=proposalId;this.expires=expires;this.clock=clock??(()=>DateTimeOffset.UtcNow);
   SuspendLayout();AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
   Text="添加设备 · OrbiReach";ClientSize=new Size(530,339);FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;MinimizeBox=false;StartPosition=FormStartPosition.CenterParent;BackColor=Design.Surface;Font=Design.Font(10);
   At(new IconTile("link",Design.AccentSoft,Design.Accent),24,20,46,46);
   At(Label("确认添加设备",17,true,Design.Ink),84,21,420,32);
   countdown.Font=Design.Font(10,true);countdown.ForeColor=Design.Accent;At(countdown,84,54,420,26);
   At(Label("请与对方核对下方配对码，两边一致后再确认。",10,false,Design.Ink),24,89,482,29);
   var card=new RoundedCard(){Surface=Design.AccentSoft,Outline=Design.Line,Radius=11};At(card,24,125,482,69);
   var display=Label(code,23,true,Design.Accent);display.Name="pairComparisonCode";display.Font=Design.Font(23,true);display.TextAlign=ContentAlignment.MiddleCenter;display.SetBounds(8,8,466,53);card.Controls.Add(display);
   At(Label("添加后仍需对方同意每次屏幕连接。",9.5f,false,Design.Muted),24,201,482,24);
   confirmed.Name="pairFingerprintConfirmed";confirmed.Text="我已与对方核对配对码一致";confirmed.ForeColor=Design.Ink;confirmed.Font=Design.Font(10,true);At(confirmed,24,231,482,29);
   var details=new LinkLabel(){Text="详细信息",Name="pairDetails",LinkColor=Design.Muted,Font=Design.Font(9)};At(details,24,270,105,32);
   details.LinkClicked+=(s,e)=>ShowDetails(localFingerprint,peerFingerprint);
   reject.Name="pairReject";reject.Text="取消";reject.DialogResult=DialogResult.Cancel;
   approve.Name="pairApprove";approve.Text="确认添加";approve.Primary=true;approve.FillColor=Design.Accent;approve.TextColor=Color.White;approve.BorderVisible=false;approve.Enabled=false;
   At(reject,210,278,140,39);At(approve,362,278,144,39);CancelButton=reject;
   confirmed.CheckedChanged+=(s,e)=>UpdateState();timer.Tick+=(s,e)=>UpdateState();
   approve.Click+=(s,e)=>{if(!confirmed.Checked||!Current())return;Approved=true;DialogResult=DialogResult.OK;Close();};
   reject.Click+=(s,e)=>{Approved=false;DialogResult=DialogResult.Cancel;Close();};
   FormClosing+=(s,e)=>{if(!Approved||!confirmed.Checked||!Current()){Approved=false;DialogResult=DialogResult.Cancel;}timer.Stop();};
   Shown+=(s,e)=>{reject.Focus();UpdateState();timer.Start();};
   ResumeLayout(true);UpdateState();
  }
  void ShowDetails(string local,string peer){
   using(var f=new Form(){Text="配对详细信息",ClientSize=new Size(530,255),StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,Font=Design.Font(10),BackColor=Design.Surface,AutoScaleDimensions=new SizeF(96,96),AutoScaleMode=AutoScaleMode.Dpi}){
    var a=Label("本机公钥指纹",10,true,Design.Ink);a.SetBounds(24,16,482,26);f.Controls.Add(a);
    var x=Fingerprint(local,"localPairFingerprint");x.SetBounds(24,44,482,63);f.Controls.Add(x);
    var b=Label("对方公钥指纹",10,true,Design.Ink);b.SetBounds(24,119,482,26);f.Controls.Add(b);
    var y=Fingerprint(peer,"peerPairFingerprint");y.SetBounds(24,147,482,63);f.Controls.Add(y);
    f.ShowDialog(this);
   }
  }
  bool Current(){if(invalidated)return false;var remaining=expires-clock();if(remaining<=TimeSpan.Zero||remaining>TimeSpan.FromSeconds(90)){invalidated=true;return false;}return true;}
  void UpdateState(){bool current=Current();approve.Enabled=current&&confirmed.Checked;if(!current){countdown.ForeColor=Design.Danger;countdown.Text="请求已失效，请重新邀请";confirmed.Enabled=false;return;}countdown.ForeColor=Design.Muted;countdown.Text="剩余 "+Math.Ceiling((expires-clock()).TotalSeconds)+" 秒";}
  static Label Label(string text,float size,bool bold,Color color){return new Label(){Text=text,Font=Design.Font(size,bold),ForeColor=color,BackColor=Color.Transparent,TextAlign=ContentAlignment.MiddleLeft};}
  static TextBox Fingerprint(string value,string name){return new TextBox(){Name=name,Text=value.Substring(0,32)+Environment.NewLine+value.Substring(32),ReadOnly=true,Multiline=true,WordWrap=false,TabStop=false,Font=new Font("Consolas",11),BackColor=Design.Canvas,ForeColor=Design.Ink};}
  void At(Control c,int x,int y,int w,int h){c.SetBounds(x,y,w,h);Controls.Add(c);}
  protected override void Dispose(bool disposing){if(disposing)timer.Dispose();base.Dispose(disposing);}
 }
}
