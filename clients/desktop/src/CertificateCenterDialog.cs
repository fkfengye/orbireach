using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RemoteLink {
 // Public-file inspection is intentionally separate from certificate issuance,
 // root trust, local identity creation, and remote session authorization.
 internal sealed class CertificateCenterDialog:Form {
  readonly ILocalIdentityStore identityStore;
  readonly ICertificateInspector inspector;
  readonly Func<string,byte[]> selectFile;
  readonly Func<DateTimeOffset> clock;
  readonly Func<byte[],bool> labWriter;
  LocalEnrollmentLabSession labSession;
  byte[] currentDer,labCertificate;
  readonly TextBox identity=new TextBox(),document=new TextBox();
  readonly Label heading=new Label(),localMatch=new Label(),validity=new Label(),scope=new Label();
  readonly SoftButton openCsr=new SoftButton(),openCert=new SoftButton(),copyId=new SoftButton(),copyDoc=new SoftButton(),clear=new SoftButton(),close=new SoftButton(),lab=new SoftButton(),saveLab=new SoftButton();
  readonly Timer timer=new Timer(){Interval=1000};
  CertificateInspection current;
  bool busy;
  internal bool LabBusy{get{return busy;}}
  public CertificateCenterDialog(ILocalIdentityStore store,ICertificateInspector service=null,Func<string,byte[]> chooser=null,Func<DateTimeOffset> clock=null,Func<byte[],bool> labWriter=null){
   if(store==null)throw new ArgumentNullException("store");
   identityStore=store;inspector=service??new LocalCertificateInspector();selectFile=chooser??SelectFile;this.clock=clock??(()=>DateTimeOffset.UtcNow);this.labWriter=labWriter??SaveLabCertificate;
   SuspendLayout();AutoScaleDimensions=new SizeF(96F,96F);AutoScaleMode=AutoScaleMode.Dpi;
   Text="证书中心 · OrbiReach";ClientSize=new Size(560,521);FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;MinimizeBox=false;
   StartPosition=FormStartPosition.CenterParent;BackColor=Design.Surface;Font=Design.Font(10);
   At(new IconTile("shield",Design.AccentSoft,Design.Accent),24,20,46,46);
   At(Caption("证书中心",17,true,Design.Ink),84,20,450,32);
   At(Caption("本地公开文件核验 · 不发送、不导入系统证书库",10,false,Design.Muted),84,52,450,26);
   Button(openCsr,"打开证书申请 (.csr)","plus",true,"certificateOpenCsr");At(openCsr,24,88,246,40);
   Button(openCert,"打开设备证书 (.cer / .der)","shield",false,"certificateOpenCert");At(openCert,282,88,254,40);
   heading.Name="certificateHeading";heading.Font=Design.Font(11,true);heading.TextAlign=ContentAlignment.MiddleLeft;At(heading,24,138,512,30);
   At(Caption("设备公钥指纹 · SHA-256",9.5f,true,Design.Muted),24,174,512,22);
   SetupFingerprint(identity,"certificateIdentityFingerprint");At(identity,24,198,512,60);
   At(Caption("当前文件指纹 · SHA-256（申请 / 证书各不相同）",9.5f,true,Design.Muted),24,264,512,22);
   SetupFingerprint(document,"certificateDocumentFingerprint");At(document,24,288,512,60);
   localMatch.Name="certificateLocalMatch";localMatch.Font=Design.Font(10,true);localMatch.TextAlign=ContentAlignment.MiddleLeft;At(localMatch,24,354,512,23);
   validity.Name="certificateValidity";validity.Font=Design.Font(9.5f);validity.TextAlign=ContentAlignment.MiddleLeft;At(validity,24,379,512,25);
   scope.Name="certificateScope";scope.Font=Design.Font(9f);scope.ForeColor=Design.Muted;scope.TextAlign=ContentAlignment.MiddleLeft;
   At(scope,24,405,512,24);
   Button(lab,"实验签发","shield",false,"certificateLabIssue");At(lab,24,435,142,34);
   Button(saveLab,"保存实验 .cer","copy",false,"certificateLabSave");At(saveLab,178,435,146,34);
   At(Caption("临时 CA · 不用于登录",9f,false,Design.Muted),333,433,203,38);
   Button(copyId,"复制设备指纹","copy",false,"certificateCopyIdentity");At(copyId,24,481,146,30);
   Button(copyDoc,"复制文件指纹","copy",false,"certificateCopyDocument");At(copyDoc,178,481,146,30);
   Button(clear,"清空","",false,"certificateClear");At(clear,333,481,90,30);
   Button(close,"关闭","",false,"certificateClose");At(close,435,481,101,30);close.DialogResult=DialogResult.Cancel;CancelButton=close;
   openCsr.Click+=async(s,e)=>await Open("csr");openCert.Click+=async(s,e)=>await Open("certificate");
   copyId.Click+=(s,e)=>Copy(current==null?null:current.identityFingerprint);copyDoc.Click+=(s,e)=>Copy(current==null?null:current.documentFingerprint);
   lab.Click+=async(s,e)=>await RunLab();saveLab.Click+=(s,e)=>SaveLab();
   clear.Click+=(s,e)=>Reset("请选择一个公开 DER 文件",false);
   timer.Tick+=(s,e)=>UpdateValidity();Shown+=(s,e)=>timer.Start();FormClosing+=(s,e)=>{timer.Stop();if(labSession!=null){labSession.Dispose();labSession=null;}};
   ResumeLayout(true);Reset("请选择一个公开 DER 文件",false);
  }
  static Label Caption(string text,float size,bool bold,Color color){return new Label(){Text=text,Font=Design.Font(size,bold),ForeColor=color,BackColor=Color.Transparent,TextAlign=ContentAlignment.MiddleLeft};}
  void At(Control c,int x,int y,int w,int h){c.Location=new Point(x,y);c.Size=new Size(w,h);Controls.Add(c);}
  static void Button(SoftButton b,string title,string icon,bool primary,string name){b.Text=title;b.Name=name;b.IconName=icon;b.Primary=primary;b.FillColor=primary?Design.Accent:Design.Surface;b.TextColor=primary?Color.White:Design.Ink;b.BorderVisible=!primary;}
  static void SetupFingerprint(TextBox b,string name){b.Name=name;b.AccessibleName=name;b.ReadOnly=true;b.Multiline=true;b.WordWrap=false;b.TabStop=false;b.Font=new Font("Consolas",11);b.BackColor=Design.Canvas;b.ForeColor=Design.Ink;b.BorderStyle=BorderStyle.FixedSingle;}
  static string Split(string value){return value.Substring(0,32)+Environment.NewLine+value.Substring(32);}
  void Reset(string message,bool failed){
   current=null;currentDer=null;labCertificate=null;identity.Text=document.Text="—";heading.Text=message;heading.ForeColor=failed?Design.Danger:Design.Muted;
   localMatch.Text="本机身份：未核对";localMatch.ForeColor=Design.Muted;validity.Text="文件有效期：—";validity.ForeColor=Design.Muted;
   scope.Text="尚未配置正式签发、信任链及撤销校验，不能用于登录。";
   copyId.Enabled=copyDoc.Enabled=clear.Enabled=lab.Enabled=saveLab.Enabled=false;
  }
  async Task Open(string mode){
   if(busy)return;
   byte[] der;
   try{der=selectFile(mode);}catch(Exception){Reset("无法读取文件 · 仅支持有界公开 DER",true);return;}
   if(der==null)return; // cancellation never changes existing displayed result
   Reset("正在核验公开文件…",false);
   busy=true;openCsr.Enabled=openCert.Enabled=false;
   try{
    var result=await Task.Run(()=>inspector.Inspect(mode,der));
    if(IsDisposed||Disposing)return;
    if(result==null)throw new InvalidOperationException();
    result.Validate(mode,der);
    current=result;currentDer=(byte[])der.Clone();identity.Text=Split(result.identityFingerprint);document.Text=Split(result.documentFingerprint);
    heading.ForeColor=Design.Accent;heading.Text=mode=="csr"?"申请格式与签名有效 · 未签发":"证书格式与用途有效 · 信任未验证";
    ShowLocalMatch(result);
    UpdateValidity();copyId.Enabled=copyDoc.Enabled=clear.Enabled=true;lab.Enabled=result.kind=="csr";saveLab.Enabled=false;
   }catch(Exception){if(!IsDisposed&&!Disposing)Reset("核验失败 · 文件格式、用途或组件不可用",true);}
   finally{busy=false;if(!IsDisposed&&!Disposing)openCsr.Enabled=openCert.Enabled=true;}
  }
  async Task RunLab(){
   if(busy||current==null||current.kind!="csr"||currentDer==null)return;
   var request=current;var csr=(byte[])currentDer.Clone();
   busy=true;openCsr.Enabled=openCert.Enabled=copyId.Enabled=copyDoc.Enabled=clear.Enabled=lab.Enabled=saveLab.Enabled=false;
   heading.Text="准备本地一次性实验审批…";heading.ForeColor=Design.Muted;
   LocalEnrollmentLabSession session=null;
   try{
    session=await LocalEnrollmentLabSession.Begin(csr,request.documentFingerprint,request.identityFingerprint);
    if(IsDisposed||Disposing)return;
    labSession=session;
    bool approved;
    using(var approval=new EnrollmentApprovalDialog(session.ProposalId,session.RequestDigest,session.IdentityFingerprint,session.Expires,null,true)){
     approved=approval.ShowDialog(this)==DialogResult.OK&&approval.Approved&&approval.ProposalId==session.ProposalId&&approval.RequestDigest==session.RequestDigest&&approval.IdentityFingerprint==session.IdentityFingerprint;
    }
    if(IsDisposed||Disposing)return;
    var certificate=await session.Decide(approved);
    if(IsDisposed||Disposing)return;
    if(!approved){heading.Text="已取消或拒绝 · 未签发";heading.ForeColor=Design.Muted;return;}
    if(certificate==null)throw new InvalidOperationException();
    var result=await Task.Run(()=>inspector.Inspect("certificate",certificate));
    if(IsDisposed||Disposing)return;
    result.Validate("certificate",certificate);
    if(result.identityFingerprint!=request.identityFingerprint)throw new InvalidOperationException("Certificate key mismatch");
    current=result;currentDer=(byte[])certificate.Clone();labCertificate=(byte[])certificate.Clone();
    identity.Text=Split(result.identityFingerprint);document.Text=Split(result.documentFingerprint);
    heading.Text="实验签发成功 · 不可用于正式登录";heading.ForeColor=Design.Accent;
    scope.Text="临时 CA 已关闭；不安装信任根，不授予登录或配对权限。";
    ShowLocalMatch(result);UpdateValidity();
   }catch(Exception){if(!IsDisposed&&!Disposing){labCertificate=null;heading.Text="实验签发失败 · 未发放证书";heading.ForeColor=Design.Danger;}}
   finally{
    if(session!=null)session.Dispose();labSession=null;
    // A modal dialog temporarily disables its owner. Apply the final button
    // state on the owner's message queue after modal unwind has completed.
    if(!IsDisposed&&!Disposing&&IsHandleCreated)BeginInvoke(new Action(FinishLab));
    else busy=false;
   }
  }
  void FinishLab(){
   if(IsDisposed||Disposing){busy=false;return;}
   copyId.Enabled=copyDoc.Enabled=clear.Enabled=current!=null;
   lab.Enabled=current!=null&&current.kind=="csr";
   saveLab.Enabled=labCertificate!=null;
   openCsr.Enabled=openCert.Enabled=true;busy=false;
  }
  void SaveLab(){
   if(busy||labCertificate==null)return;
   try{if(labWriter((byte[])labCertificate.Clone())){scope.Text="已保存公开实验证书；不可用于正式登录。";}}
   catch(Exception){scope.Text="保存失败，请选择新文件；未覆盖原有文件。";}
  }
  bool SaveLabCertificate(byte[] der){
   using(var dialog=new SaveFileDialog(){Title="保存公开实验证书",Filter="DER 证书 (*.cer)|*.cer",DefaultExt="cer",FileName="orbireach-lab-only.cer",AddExtension=true,CheckPathExists=true,OverwritePrompt=true}){
    if(dialog.ShowDialog(this)!=DialogResult.OK)return false;
    using(var file=new System.IO.FileStream(dialog.FileName,System.IO.FileMode.CreateNew,System.IO.FileAccess.Write,System.IO.FileShare.None)){file.Write(der,0,der.Length);}
    return true;
   }
  }
  void ShowLocalMatch(CertificateInspection result){
   try{
    var local=identityStore.Read();
    if(local==null){localMatch.Text="本机身份：尚未创建，不自动生成";localMatch.ForeColor=Design.Muted;}
    else if(local.Fingerprint==result.identityFingerprint){localMatch.Text="本机身份：公钥匹配（不代表信任或已登录）";localMatch.ForeColor=Design.Accent;}
    else{localMatch.Text="本机身份：公钥不匹配";localMatch.ForeColor=Design.Danger;}
   }catch(Exception){localMatch.Text="本机身份：无法读取，未验证";localMatch.ForeColor=Design.Danger;}
  }
  void UpdateValidity(){
   if(current==null)return;
   if(current.kind=="csr"){validity.Text="申请不是证书，不存在登录有效期。";validity.ForeColor=Design.Muted;return;}
   var now=clock();
   string date=current.End.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss");
   if(now<current.Start){validity.Text="时间状态：尚未生效 · 到期 "+date;validity.ForeColor=Design.Danger;}
   else if(now>=current.End){validity.Text="时间状态：已过期 · "+date;validity.ForeColor=Design.Danger;}
   else{validity.Text="时间范围内 · 到期 "+date+"（本地时间）";validity.ForeColor=Design.Accent;}
  }
  byte[] SelectFile(string mode){
   bool csr=mode=="csr";
   using(var dialog=new OpenFileDialog(){Title=csr?"选择公开证书申请":"选择公开设备证书",Filter=csr?"DER 证书申请 (*.csr)|*.csr":"公开 DER 证书 (*.cer;*.der)|*.cer;*.der",CheckFileExists=true,Multiselect=false,RestoreDirectory=true}){
    if(dialog.ShowDialog(this)!=DialogResult.OK)return null;
    return LocalCertificateInspector.ReadSelectedFile(dialog.FileName,mode);
   }
  }
  void Copy(string value){if(value==null)return;try{Clipboard.SetText(value);}catch(Exception){MessageBox.Show(this,"无法复制，请选择指纹文本手动复制。","证书中心");}}
  protected override void Dispose(bool disposing){if(disposing)timer.Dispose();base.Dispose(disposing);}
 }
}
