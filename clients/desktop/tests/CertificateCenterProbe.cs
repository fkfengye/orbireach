using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Forms;
using RemoteLink;
internal static class CertificateCenterProbe {
 sealed class Store:ILocalIdentityStore{
  public int Reads,Creates;public LocalDeviceIdentity Value;public bool Fail;
  public LocalDeviceIdentity Read(){Reads++;if(Fail)throw new Exception("test failure");return Value;}
  public LocalDeviceIdentity CreateExplicit(){Creates++;throw new Exception("inspection must never create a key");}
 }
 static readonly List<string> report=new List<string>();
 static void Check(bool ok,string caption){if(!ok)throw new Exception(caption);report.Add("PASS "+caption);}
 static T Get<T>(Form f,string name) where T:Control{return (T)f.Controls.Find(name,true).Single();}
 static void Show(Form f){f.ShowInTaskbar=false;f.StartPosition=FormStartPosition.Manual;f.Location=new Point(-1900,-1900);f.Opacity=0;f.Show();Application.DoEvents();}
 static void Wait(Func<bool> condition){for(int i=0;i<200;i++){Application.DoEvents();if(condition())return;Thread.Sleep(50);}throw new Exception("inspection UI timeout");}
 static void Click(Form f,string name){Get<Button>(f,name).PerformClick();Wait(()=>Get<Button>(f,"certificateOpenCsr").Enabled);}
 static string Unspl(TextBox box){return box.Text.Replace(Environment.NewLine,"");}
 static void Capture(Form f,string path){using(var bmp=new Bitmap(f.Width,f.Height)){bmp.SetResolution(f.DeviceDpi,f.DeviceDpi);f.DrawToBitmap(bmp,new Rectangle(0,0,f.Width,f.Height));bmp.Save(path);}}
 static void CaptureLayout(Form f,string path){
  var lines=new List<string>{f.ClientSize.ToString(),f.DeviceDpi.ToString(),f.Text};
  foreach(Control c in f.Controls){
   lines.Add(String.Join("|",c.GetType().Name,c.Name,c.Bounds.ToString(),c.Text,
    c.Font.Name,c.Font.Size.ToString(System.Globalization.CultureInfo.InvariantCulture),c.Font.Style.ToString(),
    c.ForeColor.ToArgb().ToString(),c.BackColor.ToArgb().ToString(),
    c.TabIndex.ToString(),c.TabStop.ToString(),c.Enabled.ToString(),c.Visible.ToString()));
  }
  File.WriteAllLines(path,lines.ToArray());
 }
 static void CheckDocumentState(string dir,string csr,LocalDeviceIdentity fixture,ICertificateInspector inspector){
  var store=new Store{Value=fixture};
  var now=DateTimeOffset.UtcNow;
  var state=new CertificateCenterState(store,inspector,()=>now,new ClientDiagnostics("certificate_state",_=>{}));
  byte[] input=File.ReadAllBytes(csr);string digest=CertificateInspection.Digest(input);
  var request=state.InspectAsync("csr",input).GetAwaiter().GetResult();
  input[0]^=1;var snapshot=request.PublicDer();snapshot[0]^=1;
  state.SetPublic(request);
  Check(CertificateInspection.Digest(request.PublicDer())==digest&&state.CanIssue&&!state.CanSave,
   "document state independently owns the validated CSR and grants no export");
  var mismatch=state.InspectAsync("certificate",File.ReadAllBytes(Path.Combine(dir,"mismatch.cer"))).GetAwaiter().GetResult();
  bool rejected=false;try{state.SetIssued(request,mismatch);}catch(InvalidOperationException){rejected=true;}
  Check(rejected&&state.Current==request&&state.CanIssue&&!state.CanSave,"mismatched issued result changes no state");
  var issued=state.InspectAsync("certificate",File.ReadAllBytes(Path.Combine(dir,"matching.cer"))).GetAwaiter().GetResult();
  state.SetIssued(request,issued);byte[] chosen=state.LabCertificate();chosen[0]^=1;
  Check(state.CanSave&&!state.CanIssue&&CertificateInspection.Digest(state.LabCertificate())==issued.DocumentFingerprint,
   "issued public export is an independent verified copy");
  state.Reset();rejected=false;try{state.SetIssued(request,issued);}catch(InvalidOperationException){rejected=true;}
  Check(rejected&&state.Current==null&&!state.CanSave,"cleared request rejects late lab result");
  state.SetPublic(issued);now=issued.End;
  Check(!state.CanSave&&state.TimeState()==CertificateTimeState.Expired,"ordinary certificate cannot export as lab and exact expiry is expired");
  using(var workflow=new CertificateLabWorkflow(state.InspectAsync)){
   workflow.Dispose();rejected=false;try{workflow.Run(request,session=>{throw new Exception("Must not prompt");}).GetAwaiter().GetResult();}
   catch(InvalidOperationException){rejected=true;}
   Check(rejected,"closed workflow refuses to start any lab");
  }
 }
 static LocalLabProcess StartFault(string dir,string mode,string fingerprint,ClientDiagnostics diagnostics,
  CancellationToken token,Action<int> started){
  var info=new System.Diagnostics.ProcessStartInfo(Path.Combine(dir,"LabFaultFixture.exe")){
   Arguments=mode+" "+fingerprint+" \""+Path.Combine(dir,"matching.cer")+"\"",
   UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,
   RedirectStandardError=true,WorkingDirectory=dir
  };
  var process=LocalLabProcess.Start(info,diagnostics,token);started(process.ProcessId);return process;
 }
 static bool Stopped(int id){
  if(id<=0)return false;
  try{using(var process=System.Diagnostics.Process.GetProcessById(id)){return process.HasExited;}}
  catch(ArgumentException){return true;}
 }
 static void ApproveWhenShown(System.Windows.Forms.Timer timer){
  var approval=Application.OpenForms.OfType<EnrollmentApprovalDialog>().FirstOrDefault();
  if(approval==null)return;
  timer.Stop();Get<CheckBox>(approval,"enrollmentConfirmed").Checked=true;
  Get<Button>(approval,"enrollmentApprove").PerformClick();
 }
 static void CheckHungResult(string dir,string csr,LocalDeviceIdentity fixture,ICertificateInspector inspector){
  var store=new Store(){Value=fixture};
  var records=new System.Collections.Concurrent.ConcurrentQueue<string>();
  var diagnostics=new ClientDiagnostics("lab_failure_probe",records.Enqueue);
  int pid=0,attempts=0,saves=0,ticks=0;
  Func<byte[],string,string,CancellationToken,System.Threading.Tasks.Task<LocalEnrollmentLabSession>> begin=
   (bytes,digest,fp,token)=>{
    if(++attempts>1)return LocalEnrollmentLabSession.Begin(bytes,digest,fp,diagnostics,token);
    return LocalEnrollmentLabSession.BeginWithProcess(bytes,digest,fp,
     ()=>StartFault(dir,"late-exit",fp,diagnostics,token,id=>pid=id),token);
   };
  using(var f=new CertificateCenterDialog(store,inspector,mode=>File.ReadAllBytes(csr),null,
    bytes=>{saves++;return true;},diagnostics,begin)){
   Show(f);Click(f,"certificateOpenCsr");
   using(var approvalTimer=new System.Windows.Forms.Timer(){Interval=50})
   using(var heartbeat=new System.Windows.Forms.Timer(){Interval=100}){
    approvalTimer.Tick+=(s,e)=>ApproveWhenShown(approvalTimer);
    heartbeat.Tick+=(s,e)=>ticks++;
    heartbeat.Start();approvalTimer.Start();Get<Button>(f,"certificateLabIssue").PerformClick();
    Wait(()=>!f.LabBusy);heartbeat.Stop();approvalTimer.Stop();
    Check(pid>0&&ticks>=10&&records.Any(r=>r.Contains("exit_timeout")),
     "valid reply without clean exit times out while UI stays responsive");
   }
   Check(!Get<Button>(f,"certificateLabSave").Enabled&&saves==0&&Get<Label>(f,"certificateHeading").Text.Contains("实验签发失败"),
    "valid reply from stuck local child never enables certificate export");
   Check(Stopped(pid)&&records.Any(r=>r.Contains("exit_confirmed"))
    &&records.All(r=>!r.Contains("exit_unconfirmed")&&!r.Contains("private-fixture-marker")&&!r.Contains(fixture.Fingerprint)),
    "exact fault child exit observed and stderr discarded without sensitive diagnostics");
   using(var approvalTimer=new System.Windows.Forms.Timer(){Interval=50}){
    approvalTimer.Tick+=(s,e)=>ApproveWhenShown(approvalTimer);
    approvalTimer.Start();Get<Button>(f,"certificateLabIssue").PerformClick();Wait(()=>!f.LabBusy);approvalTimer.Stop();
   }
   Check(attempts==2&&Get<Button>(f,"certificateLabSave").Enabled&&saves==0,
    "fresh explicitly approved real lab succeeds after failed child");
   f.Close();
  }
 }
 static void CheckCloseDuringBegin(string dir,string csr,LocalDeviceIdentity fixture,ICertificateInspector inspector){
  var records=new System.Collections.Concurrent.ConcurrentQueue<string>();
  var diagnostics=new ClientDiagnostics("lab_close_probe",records.Enqueue);
  int pid=0,saves=0;
  Func<byte[],string,string,CancellationToken,System.Threading.Tasks.Task<LocalEnrollmentLabSession>> begin=
   (bytes,digest,fp,token)=>LocalEnrollmentLabSession.BeginWithProcess(bytes,digest,fp,
    ()=>StartFault(dir,"stall-proposal",fp,diagnostics,token,id=>pid=id),token);
  using(var f=new CertificateCenterDialog(new Store(){Value=fixture},inspector,mode=>File.ReadAllBytes(csr),null,
   bytes=>{saves++;return true;},diagnostics,begin)){
   Show(f);Click(f,"certificateOpenCsr");Get<Button>(f,"certificateLabIssue").PerformClick();
   Check(pid>0&&f.LabBusy,"pending proposal starts only the disposable fixture");
   var watch=System.Diagnostics.Stopwatch.StartNew();f.Close();watch.Stop();
   Check(watch.ElapsedMilliseconds<2000,"closing pending lab does not block UI on child read");
   Wait(()=>Stopped(pid)&&records.Any(r=>r.Contains("exit_confirmed"))&&!f.LabBusy);
   Check(saves==0&&!Application.OpenForms.OfType<EnrollmentApprovalDialog>().Any(),
    "closing cancels pending Begin and exact child exits without approval or save");
  }
 }
 static void CheckOversizedReply(string dir,string csr,LocalDeviceIdentity fixture){
  var records=new System.Collections.Concurrent.ConcurrentQueue<string>();
  var diagnostics=new ClientDiagnostics("lab_line_probe",records.Enqueue);int pid=0;
  byte[] bytes=File.ReadAllBytes(csr);
  var task=LocalEnrollmentLabSession.BeginWithProcess(bytes,CertificateInspection.Digest(bytes),fixture.Fingerprint,
   ()=>StartFault(dir,"oversized",fixture.Fingerprint,diagnostics,CancellationToken.None,id=>pid=id),CancellationToken.None);
  Wait(()=>task.IsCompleted);
  Check(task.IsFaulted&&task.Exception.GetBaseException() is InvalidDataException&&Stopped(pid)
   &&records.Any(r=>r.Contains("exit_confirmed")),"oversized helper reply rejected before unbounded read and child exited");
 }
 [STAThread] static int Main(string[] args){
  Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
  try{
   var fixture=new LocalDeviceIdentity(File.ReadAllBytes(args[1]));
   string dir=Path.GetDirectoryName(args[1]);string csr=Path.Combine(dir,"test-enrollment.csr");
   var service=new LocalCertificateInspector(Path.Combine(dir,"certificate-inspect.exe"));var store=new Store(){Value=fixture};
   string selected=csr;
   var now=DateTimeOffset.UtcNow;
   var diagnosticRecords=new List<string>();var diagnostics=new ClientDiagnostics("certificate_center",diagnosticRecords.Add);
   CheckDocumentState(dir,csr,fixture,service);
   Func<string,byte[]> choose=mode=>selected==null?null:LocalCertificateInspector.ReadSelectedFile(selected,mode);
   using(var f=new CertificateCenterDialog(store,service,choose,()=>now,null,diagnostics)){
    Show(f);CaptureLayout(f,Path.Combine(dir,"certificate-center-layout.txt"));
    Check(store.Reads==0&&store.Creates==0&&!Get<Button>(f,"certificateCopyIdentity").Enabled,"opening center does not read/create device identity or enable copy");
    Click(f,"certificateOpenCsr");
    var identity=Get<TextBox>(f,"certificateIdentityFingerprint");var doc=Get<TextBox>(f,"certificateDocumentFingerprint");
    Check(identity.ReadOnly&&doc.ReadOnly&&Unspl(identity)==fixture.Fingerprint&&Unspl(doc)==CertificateInspection.Digest(File.ReadAllBytes(csr)),"real CNG CSR is parsed with both complete public fingerprints");
    Check(Get<Label>(f,"certificateHeading").Text.Contains("未签发")&&Get<Label>(f,"certificateScope").Text.Contains("不能用于登录"),"CSR UI does not claim issuance, trust or login");
    Check(Get<Label>(f,"certificateLocalMatch").Text.Contains("公钥匹配")&&store.Creates==0,"matches local fixture without creating identity");
    Check(f.Controls.Cast<Control>().All(c=>c.Left>=0&&c.Top>=0&&c.Right<=f.ClientSize.Width&&c.Bottom<=f.ClientSize.Height),"center controls fit at DPI "+f.DeviceDpi);
    Capture(f,Path.Combine(dir,"certificate-center-csr.png"));
    string old=doc.Text;selected=null;Click(f,"certificateOpenCert");Check(doc.Text==old,"cancelled file picker preserves previously inspected result");
    selected=Path.Combine(dir,"matching.cer");Click(f,"certificateOpenCert");
    Check(Unspl(identity)==fixture.Fingerprint&&Unspl(doc)==CertificateInspection.Digest(File.ReadAllBytes(selected))&&Get<Label>(f,"certificateHeading").Text.Contains("信任未验证"),"actual DER certificate parsed, distinct digest and unverified trust visible");
    Check(Get<Label>(f,"certificateValidity").Text.Contains("时间范围内"),"current certificate time range displayed");
    Capture(f,Path.Combine(dir,"certificate-center-cert.png"));
    now=now.AddHours(2);Thread.Sleep(1200);Application.DoEvents();
    Check(Get<Label>(f,"certificateValidity").Text.Contains("已过期"),"certificate time status updates automatically at expiry");
    now=DateTimeOffset.UtcNow;
    selected=Path.Combine(dir,"expired.cer");Click(f,"certificateOpenCert");
    Check(Get<Label>(f,"certificateValidity").Text.Contains("已过期"),"expired public certificate explicitly labelled");
    selected=Path.Combine(dir,"future.cer");Click(f,"certificateOpenCert");
    Check(Get<Label>(f,"certificateValidity").Text.Contains("尚未生效"),"future certificate explicitly labelled");
    selected=Path.Combine(dir,"mismatch.cer");Click(f,"certificateOpenCert");
    Check(Get<Label>(f,"certificateLocalMatch").Text.Contains("不匹配"),"certificate for a different identity explicitly labelled");
    selected=csr;Click(f,"certificateOpenCert");
    Check(!Get<Button>(f,"certificateCopyDocument").Enabled&&Get<Label>(f,"certificateHeading").Text.Contains("核验失败")&&doc.Text=="—","wrong file kind clears prior valid output and disables copy");
    selected=Path.Combine(dir,"missing-public.der");Click(f,"certificateOpenCert");
    Check(Get<Label>(f,"certificateHeading").Text.Contains("无法读取")&&doc.Text=="—"
     &&!Get<Button>(f,"certificateLabIssue").Enabled,"failed file read clears display and never enables lab");
    selected=Path.Combine(dir,"matching.cer");store.Value=null;Click(f,"certificateOpenCert");
    Check(Get<Label>(f,"certificateLocalMatch").Text.Contains("尚未创建")&&store.Creates==0,"empty local identity never auto-creates");
    store.Fail=true;Click(f,"certificateOpenCert");
    Check(Get<Label>(f,"certificateLocalMatch").Text.Contains("无法读取")&&store.Creates==0,"identity read failure not a match");
    Get<Button>(f,"certificateClear").PerformClick();Check(!Get<Button>(f,"certificateCopyIdentity").Enabled&&doc.Text=="—","clear removes inspected data");
    f.Close();
   }
   using(var f=new CertificateCenterDialog(store,new LocalCertificateInspector(Path.Combine(dir,"missing-inspector.exe")),mode=>File.ReadAllBytes(csr))){
    Show(f);Click(f,"certificateOpenCsr");Check(Get<Label>(f,"certificateHeading").Text.Contains("核验失败")&&!Get<Button>(f,"certificateCopyDocument").Enabled,"missing helper fails closed");f.Close();
   }

   // Real one-shot subprocess, native modal, actual disposable CNG CSR and
   // result validation. The test alone supplies a synthetic operator click.
   selected=csr;store.Fail=false;store.Value=fixture;byte[] exported=null;int saves=0;bool cancelSave=false,failSave=false;
   string csrDigest=CertificateInspection.Digest(File.ReadAllBytes(csr));
   using(var f=new CertificateCenterDialog(store,service,choose,null,bytes=>{if(failSave)throw new IOException("private-fixture-path");if(cancelSave)return false;saves++;exported=(byte[])bytes.Clone();return true;},diagnostics)){
    Show(f);Click(f,"certificateOpenCsr");
    Check(Get<Button>(f,"certificateLabIssue").Enabled&&!Get<Button>(f,"certificateLabSave").Enabled,"actual CSR enables lab approval, never automatic export");
    bool modalSeen=false,exact=false,defaultDenied=false;
    using(var t=new System.Windows.Forms.Timer(){Interval=100}){
     t.Tick+=(sender,eventArgs)=>{
      var a=Application.OpenForms.OfType<EnrollmentApprovalDialog>().FirstOrDefault();if(a==null)return;
      t.Stop();modalSeen=true;
      exact=a.IdentityFingerprint==fixture.Fingerprint&&a.RequestDigest==csrDigest&&a.ProposalId.Length==32;
      defaultDenied=!Get<Button>(a,"enrollmentApprove").Enabled&&!Get<CheckBox>(a,"enrollmentConfirmed").Checked;
      Capture(a,Path.Combine(dir,"actual-lab-approval.png"));
      if(exact&&defaultDenied){Get<CheckBox>(a,"enrollmentConfirmed").Checked=true;Get<Button>(a,"enrollmentApprove").PerformClick();}
      else Get<Button>(a,"enrollmentReject").PerformClick();
     };
     t.Start();Get<Button>(f,"certificateLabIssue").PerformClick();Wait(()=>!f.LabBusy);t.Stop();
    }
    Check(modalSeen&&exact&&defaultDenied,"actual lab proposal opened native dialog with exact original CSR digests and unchecked approval");
    Check(Get<Label>(f,"certificateHeading").Text.Contains("实验签发成功")&&Get<Button>(f,"certificateLabSave").Enabled&&saves==0,"explicit approval receives verified certificate without automatic save/login");
    Capture(f,Path.Combine(dir,"actual-lab-result.png"));
    cancelSave=true;Get<Button>(f,"certificateLabSave").PerformClick();
    Check(saves==0&&exported==null&&Get<Button>(f,"certificateLabSave").Enabled,"cancelled save keeps verified result without exporting");
    cancelSave=false;failSave=true;Get<Button>(f,"certificateLabSave").PerformClick();
    Check(saves==0&&exported==null&&Get<Label>(f,"certificateScope").Text.Contains("保存失败")
     &&!Get<Label>(f,"certificateScope").Text.Contains("private-fixture-path"),"failed save does not export or expose internal path");
    failSave=false;Get<Button>(f,"certificateLabSave").PerformClick();
    var inspected=service.Inspect("certificate",exported);
    Check(saves==1&&inspected.identityFingerprint==fixture.Fingerprint&&inspected.documentFingerprint==Unspl(Get<TextBox>(f,"certificateDocumentFingerprint")),"separate save action returns exact approved public certificate");
    Check(inspected.End-DateTimeOffset.UtcNow<TimeSpan.FromMinutes(11)&&Get<Label>(f,"certificateScope").Text.Contains("不可用于正式登录"),"ephemeral short-lived lab certificate explicitly not production login");
    Click(f,"certificateOpenCsr");bool rejected=false;
    using(var t=new System.Windows.Forms.Timer(){Interval=100}){
     t.Tick+=(sender,eventArgs)=>{var a=Application.OpenForms.OfType<EnrollmentApprovalDialog>().FirstOrDefault();if(a!=null){t.Stop();rejected=true;Get<Button>(a,"enrollmentReject").PerformClick();}};
     t.Start();Get<Button>(f,"certificateLabIssue").PerformClick();Wait(()=>!f.LabBusy);t.Stop();
    }
    Check(rejected&&!Get<Button>(f,"certificateLabSave").Enabled&&saves==1&&Get<Label>(f,"certificateHeading").Text.Contains("未签发"),"actual rejected lab proposal does not release or save certificate");
    bool closedApproval=false;
    using(var t=new System.Windows.Forms.Timer(){Interval=100}){
     t.Tick+=(sender,eventArgs)=>{var a=Application.OpenForms.OfType<EnrollmentApprovalDialog>().FirstOrDefault();if(a!=null){t.Stop();closedApproval=true;a.Close();}};
     t.Start();Get<Button>(f,"certificateLabIssue").PerformClick();Wait(()=>!f.LabBusy);t.Stop();
    }
    Check(closedApproval&&!Get<Button>(f,"certificateLabSave").Enabled&&saves==1,"closing actual approval window never issues certificate");

    Check(store.Creates==0&&f.Controls.Cast<Control>().All(c=>c.Left>=0&&c.Top>=0&&c.Right<=f.ClientSize.Width&&c.Bottom<=f.ClientSize.Height),"lab controls fit without creating any real identity");
    f.Close();
   }
   Check(diagnosticRecords.Any(r=>r.Contains("local_identity_read_failed"))
     &&diagnosticRecords.Any(r=>r.Contains("public_certificate_save_failed")&&r.Contains("IOException")&&r.Contains(diagnostics.TraceId))
     &&diagnosticRecords.All(r=>!r.Contains("private-fixture-path")&&!r.Contains(fixture.Fingerprint)),
     "certificate diagnostics record fixed reason and type without paths or fingerprints");
   CheckHungResult(dir,csr,fixture,service);
   CheckCloseDuringBegin(dir,csr,fixture,service);
   CheckOversizedReply(dir,csr,fixture);
   string fp=fixture.Fingerprint,digest=CertificateInspection.Digest(File.ReadAllBytes(csr)),proposal=new string('1',32);now=DateTimeOffset.UtcNow;
   using(var f=new EnrollmentApprovalDialog(proposal,digest,fp,now.AddSeconds(90),()=>now)){
    Show(f);var approve=Get<Button>(f,"enrollmentApprove");var check=Get<CheckBox>(f,"enrollmentConfirmed");
    Check(!approve.Enabled&&!check.Checked&&!f.Approved,"issuance approval requires explicit unchecked confirmation");
    Check(Unspl(Get<TextBox>(f,"enrollmentRequestDigest"))==digest&&Unspl(Get<TextBox>(f,"enrollmentIdentityFingerprint"))==fp,"approval view binds both complete public digests");
    Check(f.Controls.Cast<Control>().All(c=>c.Left>=0&&c.Top>=0&&c.Right<=f.ClientSize.Width&&c.Bottom<=f.ClientSize.Height),"issuance approval controls fit at DPI "+f.DeviceDpi);
    Capture(f,Path.Combine(dir,"enrollment-approval.png"));
    check.Checked=true;Check(approve.Enabled,"explicit checkbox enables approval");
    approve.PerformClick();Check(f.Approved&&f.DialogResult==DialogResult.OK&&f.ProposalId==proposal&&f.RequestDigest==digest&&f.IdentityFingerprint==fp,"approval result tied to exact proposal and both digests");
   }
   using(var f=new EnrollmentApprovalDialog(proposal,digest,fp,now.AddSeconds(90),()=>now)){
    Show(f);Get<Button>(f,"enrollmentReject").PerformClick();Check(!f.Approved&&f.DialogResult==DialogResult.Cancel,"explicit rejection denies issuance");
   }
   using(var f=new EnrollmentApprovalDialog(proposal,digest,fp,now.AddSeconds(1),()=>now)){
    Show(f);Get<CheckBox>(f,"enrollmentConfirmed").Checked=true;now=now.AddSeconds(2);
    Thread.Sleep(250);Application.DoEvents();Get<Button>(f,"enrollmentApprove").PerformClick();Check(!f.Approved&&!Get<Button>(f,"enrollmentApprove").Enabled,"expired approval denied");
    now=now.AddSeconds(-2);Thread.Sleep(250);Application.DoEvents();Check(!Get<Button>(f,"enrollmentApprove").Enabled,"rollback after expiry cannot resurrect proposal");f.Close();
   }
   using(var f=new EnrollmentApprovalDialog(proposal,digest,fp,now.AddSeconds(90),()=>now)){
    Show(f);Get<CheckBox>(f,"enrollmentConfirmed").Checked=true;now=now.AddSeconds(-1);Thread.Sleep(250);Application.DoEvents();Check(!Get<Button>(f,"enrollmentApprove").Enabled,"clock rollback during valid proposal latches rejection");f.Close();
   }
   return 0;
  }catch(Exception e){report.Add("FAIL "+e);return 1;}finally{File.WriteAllLines(args[0],report.ToArray());}
 }
}
