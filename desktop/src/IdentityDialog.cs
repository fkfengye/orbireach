using System;
using System.Drawing;
using System.Windows.Forms;

namespace RemoteLink {
 // This dialog manages only this local profile's public fingerprint. It
 // deliberately never joins a device group or creates a pair/session grant.
 internal sealed class IdentityDialog:Form {
  readonly ILocalIdentityStore store;
  readonly IEnrollmentRequestSource requestSource;
  readonly Func<byte[],bool> requestWriter;
  readonly Label state=new Label(),requestNote=new Label();
  readonly TextBox fingerprint=new TextBox();
  readonly SoftButton create=new SoftButton(),copy=new SoftButton(),close=new SoftButton(),export=new SoftButton();
  LocalDeviceIdentity identity;
  public IdentityDialog(ILocalIdentityStore store,Func<byte[],bool> writer=null){
   if(store==null)throw new ArgumentNullException("store");
   this.store=store;requestSource=store as IEnrollmentRequestSource;requestWriter=writer??SaveEnrollmentRequest;
   SuspendLayout();
   AutoScaleDimensions=new SizeF(96F,96F);AutoScaleMode=AutoScaleMode.Dpi;
   Text="本机身份 · OrbiReach";ClientSize=new Size(530,405);
   FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;MinimizeBox=false;
   StartPosition=FormStartPosition.CenterParent;BackColor=Design.Surface;Font=Design.Font(10);
   var icon=new IconTile("shield",Design.GreenSoft,Design.Green);At(icon,24,22,46,46);
   At(Label("本机安全身份",17,true,Design.Ink),84,21,420,32);
   At(Label("独立于临时设备组的长期公钥指纹",10,false,Design.Muted),84,54,420,26);
   state.Name="identityState";state.Font=Design.Font(10.5f,true);state.ForeColor=Design.Accent;state.TextAlign=ContentAlignment.MiddleLeft;
   At(state,24,92,482,28);
   At(Label("ECDSA P-256 / SHA-256 公钥指纹",9.5f,true,Design.Muted),24,130,482,22);
   fingerprint.Name="identityFingerprint";fingerprint.AccessibleName="本机公钥指纹";fingerprint.Font=new Font("Consolas",11);
   fingerprint.ReadOnly=true;fingerprint.Multiline=true;fingerprint.WordWrap=false;fingerprint.TabStop=false;fingerprint.BackColor=Design.Canvas;fingerprint.ForeColor=Design.Ink;fingerprint.BorderStyle=BorderStyle.FixedSingle;
   At(fingerprint,24,158,482,65);
   At(Label("私钥保留在当前 Windows 用户的密钥存储中。\n此身份尚未绑定远端设备，不会自动登录或共享屏幕。",9.5f,false,Design.Muted),24,234,482,54);
   create.Name="identityCreate";create.Text="创建本机身份";create.Primary=true;create.FillColor=Design.Accent;create.TextColor=Color.White;create.IconName="plus";create.BorderVisible=false;
   copy.Name="identityCopy";copy.Text="复制指纹";copy.IconName="copy";
   close.Name="identityClose";close.Text="关闭";close.DialogResult=DialogResult.Cancel;
   export.Name="identityExportRequest";export.Text="导出证书申请";export.IconName="copy";export.Enabled=false;
   requestNote.Name="identityRequestNote";requestNote.Font=Design.Font(9f);requestNote.ForeColor=Design.Muted;
   requestNote.Text="公开证书申请，不是登录凭证，不会发送至远端。";
   At(export,24,296,160,38);At(requestNote,194,291,312,50);
   At(create,24,352,160,38);At(copy,194,352,140,38);At(close,410,352,96,38);CancelButton=close;
   create.Click+=(s,e)=>CreateIdentity();copy.Click+=(s,e)=>CopyFingerprint();export.Click+=(s,e)=>ExportEnrollmentRequest();
   ResumeLayout(true);RefreshIdentity();
  }
  static Label Label(string text,float size,bool bold,Color color){return new Label(){Text=text,Font=Design.Font(size,bold),ForeColor=color,BackColor=Color.Transparent,TextAlign=ContentAlignment.MiddleLeft};}
  void At(Control c,int x,int y,int w,int h){c.Location=new Point(x,y);c.Size=new Size(w,h);Controls.Add(c);}
  void PaintIdentity(LocalDeviceIdentity value){
   identity=value;
   create.Enabled=value==null;copy.Enabled=value!=null;export.Enabled=value!=null&&requestSource!=null;
   state.ForeColor=value==null?Design.Accent:Design.Green;
   state.Text=value==null?"尚未创建 · 仅在你点击创建后生成":"已创建 · 未绑定远端设备";
   fingerprint.Text=value==null?"—":value.Fingerprint.Substring(0,32)+Environment.NewLine+value.Fingerprint.Substring(32);
  }
  void FailClosed(){
   identity=null;create.Enabled=false;copy.Enabled=false;export.Enabled=false;
   state.ForeColor=Design.Danger;state.Text="读取或创建失败 · 请检查当前用户密钥存储";
   fingerprint.Text="—";
  }
  void RefreshIdentity(){try{PaintIdentity(store.Read());}catch(Exception){FailClosed();}}
  void CreateIdentity(){
   if(identity!=null||!create.Enabled)return;
   create.Enabled=false;try{var value=store.CreateExplicit();if(value==null)throw new InvalidOperationException();PaintIdentity(value);}catch(Exception){FailClosed();}
  }
  void ExportEnrollmentRequest(){
   if(identity==null||requestSource==null||!export.Enabled)return;
   byte[] csr;
   try{csr=requestSource.CreateEnrollmentRequest(identity.Fingerprint);if(csr==null||csr.Length==0||csr.Length>4096)throw new InvalidOperationException();}
   catch(Exception){FailClosed();requestNote.ForeColor=Design.Danger;requestNote.Text="申请验证失败，请重新检查本机身份。";return;}
   try{
    requestNote.ForeColor=Design.Muted;
    requestNote.Text=requestWriter(csr)?"已保存申请 · 尚未签发证书或配对。":"已取消保存 · 没有发送申请。";
   }catch(Exception){requestNote.ForeColor=Design.Danger;requestNote.Text="未保存申请，请选择新文件名重试。";}
  }
  bool SaveEnrollmentRequest(byte[] csr){
   using(var dialog=new SaveFileDialog(){Title="保存本机公开证书申请",Filter="DER 证书申请 (*.csr)|*.csr",FileName="orbireach-enrollment.csr",DefaultExt="csr",AddExtension=true,CheckPathExists=true,OverwritePrompt=true}){
    if(dialog.ShowDialog(this)!=DialogResult.OK)return false;
    // Explicit local file selection; never overwrite an existing request.
    using(var file=new System.IO.FileStream(dialog.FileName,System.IO.FileMode.CreateNew,System.IO.FileAccess.Write,System.IO.FileShare.None)){
     file.Write(csr,0,csr.Length);
    }
    return true;
   }
  }
  void CopyFingerprint(){
   if(identity==null)return;
   try{Clipboard.SetText(identity.Fingerprint);}catch(Exception){MessageBox.Show(this,"无法复制，请从指纹框中选择文本。","本机身份");}
  }
 }
}
