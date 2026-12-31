using System;
using System.Drawing;
using System.Windows.Forms;

namespace RemoteLink {
 internal sealed class PairingConsentView {
  internal readonly CheckBox Confirmed=new CheckBox();
  internal readonly Label Countdown=new Label();
  internal readonly SoftButton Approve=new SoftButton(),Reject=new SoftButton();
  readonly LinkLabel details=new LinkLabel();
  readonly Form owner;

  internal PairingConsentView(Form owner,string code,Action openDetails){
   this.owner=owner;
   ConfigureForm();
   AddHeader();
   AddComparison(code);
   AddConfirmation(openDetails);
   AddActions();
  }

  void ConfigureForm(){
   owner.AutoScaleDimensions=new SizeF(96,96);
   owner.AutoScaleMode=AutoScaleMode.Dpi;
   owner.Text="添加设备 · OrbiReach";
   owner.ClientSize=new Size(530,339);
   owner.FormBorderStyle=FormBorderStyle.FixedDialog;
   owner.MaximizeBox=false;
   owner.MinimizeBox=false;
   owner.StartPosition=FormStartPosition.CenterParent;
   owner.BackColor=Design.Surface;
   owner.Font=Design.Font(10);
  }

  void AddHeader(){
   At(new IconTile("link",Design.AccentSoft,Design.Accent),24,20,46,46);
   At(Caption("确认添加设备",17,true,Design.Ink),84,21,420,32);
   Countdown.Font=Design.Font(10,true);
   Countdown.ForeColor=Design.Accent;
   At(Countdown,84,54,420,26);
   At(Caption("请与对方核对下方配对码，两边一致后再确认。",10,false,Design.Ink),24,89,482,29);
  }

  void AddComparison(string code){
   var card=new RoundedCard(){Surface=Design.AccentSoft,Outline=Design.Line,Radius=11};
   At(card,24,125,482,69);
   var display=Caption(code,23,true,Design.Accent);
   display.Name="pairComparisonCode";
   display.Font=Design.Font(23,true);
   display.TextAlign=ContentAlignment.MiddleCenter;
   display.SetBounds(8,8,466,53);
   card.Controls.Add(display);
   At(Caption("添加后仍需对方同意每次屏幕连接。",9.5f,false,Design.Muted),24,201,482,24);
  }

  void AddConfirmation(Action openDetails){
   Confirmed.Name="pairFingerprintConfirmed";
   Confirmed.Text="我已与对方核对配对码一致";
   Confirmed.ForeColor=Design.Ink;
   Confirmed.Font=Design.Font(10,true);
   At(Confirmed,24,231,482,29);
   details.Text="详细信息";
   details.Name="pairDetails";
   details.LinkColor=Design.Muted;
   details.Font=Design.Font(9);
   At(details,24,270,105,32);
   details.LinkClicked+=(sender,args)=>openDetails();
  }

  void AddActions(){
   Reject.Name="pairReject";
   Reject.Text="取消";
   Reject.DialogResult=DialogResult.Cancel;
   Approve.Name="pairApprove";
   Approve.Text="确认添加";
   Approve.Primary=true;
   Approve.FillColor=Design.Accent;
   Approve.TextColor=Color.White;
   Approve.BorderVisible=false;
   Approve.Enabled=false;
   At(Reject,210,278,140,39);
   At(Approve,362,278,144,39);
   owner.CancelButton=Reject;
  }

  internal void Render(TimeSpan remaining){
   bool current=remaining>TimeSpan.Zero;
   Approve.Enabled=current&&Confirmed.Checked;
   Confirmed.Enabled=current;
   Countdown.ForeColor=current?Design.Muted:Design.Danger;
   Countdown.Text=current?"剩余 "+Math.Ceiling(remaining.TotalSeconds)+" 秒":"请求已失效，请重新邀请";
  }

  internal void ShowDetails(string local,string peer){
   using(var form=new Form()){
    form.Text="配对详细信息";
    form.ClientSize=new Size(530,255);
    form.StartPosition=FormStartPosition.CenterParent;
    form.FormBorderStyle=FormBorderStyle.FixedDialog;
    form.MaximizeBox=false;
    form.MinimizeBox=false;
    form.Font=Design.Font(10);
    form.BackColor=Design.Surface;
    form.AutoScaleDimensions=new SizeF(96,96);
    form.AutoScaleMode=AutoScaleMode.Dpi;
    AddFingerprint(form,"本机公钥指纹",local,"localPairFingerprint",16,44);
    AddFingerprint(form,"对方公钥指纹",peer,"peerPairFingerprint",119,147);
    form.ShowDialog(owner);
   }
  }

  static void AddFingerprint(Form form,string title,string value,string name,int captionY,int valueY){
   var caption=Caption(title,10,true,Design.Ink);
   caption.SetBounds(24,captionY,482,26);
   form.Controls.Add(caption);
   var fingerprint=new TextBox(){
    Name=name,Text=value.Substring(0,32)+Environment.NewLine+value.Substring(32),
    ReadOnly=true,Multiline=true,WordWrap=false,TabStop=false,
    Font=new Font("Consolas",11),BackColor=Design.Canvas,ForeColor=Design.Ink
   };
   fingerprint.SetBounds(24,valueY,482,63);
   form.Controls.Add(fingerprint);
  }

  static Label Caption(string text,float size,bool bold,Color color){
   return new Label(){Text=text,Font=Design.Font(size,bold),ForeColor=color,
    BackColor=Color.Transparent,TextAlign=ContentAlignment.MiddleLeft};
  }

  void At(Control control,int x,int y,int width,int height){
   control.SetBounds(x,y,width,height);
   owner.Controls.Add(control);
  }
 }
}
