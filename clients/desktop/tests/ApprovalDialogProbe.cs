using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using RemoteLink;

internal static class ApprovalDialogProbe {
 static readonly List<string> report=new List<string>();
 static readonly string proposal=new string('1',32),local=new string('a',64),peer=new string('b',64);
 static readonly DateTimeOffset origin=new DateTimeOffset(2026,12,31,10,0,0,TimeSpan.Zero);

 static void Check(bool valid,string message){
  report.Add((valid?"PASS ":"FAIL ")+message);
 }
 static T Get<T>(Form f,string name) where T:Control{
  return (T)f.Controls.Find(name,true).Single();
 }
 static void Show(Form f){
  f.ShowInTaskbar=false;f.StartPosition=FormStartPosition.Manual;
  f.Location=new Point(-1900,-1900);f.Opacity=0;f.Show();Application.DoEvents();
 }
 static void AddControls(Control parent,List<string> layout){
  foreach(Control c in parent.Controls){
   layout.Add(String.Join("|",c.GetType().Name,c.Name,c.Bounds.ToString(),c.Text.Replace("\r","\\r").Replace("\n","\\n"),
    c.Font.Name,c.Font.Size.ToString(CultureInfo.InvariantCulture),c.Font.Style.ToString(),
    c.ForeColor.ToArgb().ToString(),c.BackColor.ToArgb().ToString(),c.TabIndex.ToString(),
    c.TabStop.ToString(),c.Enabled.ToString(),c.Visible.ToString()));
   AddControls(c,layout);
  }
 }
 static void Snapshot(Form f,string path){
  Show(f);
  var layout=new List<string>{f.ClientSize.ToString(),f.DeviceDpi.ToString(),f.Text};
  AddControls(f,layout);
  File.WriteAllLines(path,layout.ToArray());f.Close();
 }
 static void CheckLayout(string output){
  using(var f=new PairingConsentDialog(proposal,local,peer,origin.AddSeconds(90),()=>origin)){
   Snapshot(f,Path.Combine(output,"pair-layout.txt"));
  }
  using(var f=new EnrollmentApprovalDialog(proposal,peer,local,origin.AddSeconds(90),()=>origin)){
   Snapshot(f,Path.Combine(output,"enrollment-layout.txt"));
  }
  using(var f=new EnrollmentApprovalDialog(proposal,peer,local,origin.AddSeconds(90),()=>origin,true)){
   Snapshot(f,Path.Combine(output,"lab-layout.txt"));
  }
  Check(true,"captured three fixed synthetic initial layouts");
 }
 static void CheckPair(){
  var now=origin;
  using(var f=new PairingConsentDialog(proposal,local,peer,origin.AddSeconds(30),()=>now)){
   Show(f);var approve=Get<Button>(f,"pairApprove");var check=Get<CheckBox>(f,"pairFingerprintConfirmed");
   Check(!approve.Enabled&&!check.Checked&&!f.Approved,"pair defaults to explicit denial");
   check.Checked=true;Check(approve.Enabled,"pair enables only after explicit confirmation");
   now=origin.AddSeconds(1);check.Checked=false;check.Checked=true;
   now=origin.AddMilliseconds(500);approve.PerformClick();
   Check(!f.Approved&&f.DialogResult!=DialogResult.OK,"pair rejects rollback while proposal is still within 90 seconds");
   if(!f.IsDisposed){now=origin.AddSeconds(2);Thread.Sleep(300);Application.DoEvents();
    Check(!approve.Enabled&&!f.Approved,"pair rollback latches rejection even after clock catches up");f.Close();}
  }
  now=origin;
  using(var f=new PairingConsentDialog(proposal,local,peer,origin.AddSeconds(1),()=>now)){
   Show(f);var approve=Get<Button>(f,"pairApprove");Get<CheckBox>(f,"pairFingerprintConfirmed").Checked=true;
   now=origin.AddSeconds(1);approve.PerformClick();
   Check(!f.Approved&&f.DialogResult!=DialogResult.OK,"pair denies exact deadline before timer refresh");f.Close();
  }
 }
 static void CheckEnrollment(){
  var now=origin;
  using(var f=new EnrollmentApprovalDialog(proposal,peer,local,origin.AddSeconds(30),()=>now)){
   Show(f);var approve=Get<Button>(f,"enrollmentApprove");var check=Get<CheckBox>(f,"enrollmentConfirmed");
   Check(!approve.Enabled&&!check.Checked&&!f.Approved,"enrollment defaults to explicit denial");
   now=origin.AddSeconds(1);check.Checked=true;Check(approve.Enabled,"enrollment enables only after explicit confirmation");
   now=origin.AddMilliseconds(500);approve.PerformClick();
   Check(!f.Approved&&f.DialogResult!=DialogResult.OK,"enrollment denies in-window rollback before timer refresh");
   now=origin.AddSeconds(2);Thread.Sleep(300);Application.DoEvents();
   Check(!approve.Enabled&&!f.Approved,"enrollment rollback remains invalid");f.Close();
  }
 }
 static void CheckDeadline(){
  var limit=new ApprovalDeadline(origin.AddSeconds(90));
  Check(limit.Observe(origin)==TimeSpan.FromSeconds(90),"deadline includes exact 90 second maximum");
  Check(limit.Observe(origin.ToOffset(TimeSpan.FromHours(8)))==TimeSpan.FromSeconds(90),
   "same instant with a different offset is not rollback");
  Check(limit.Observe(origin.AddSeconds(89).AddMilliseconds(999))==TimeSpan.FromMilliseconds(1),
   "valid until the exact expiration boundary");
  Check(limit.Observe(origin.AddSeconds(90))==TimeSpan.Zero,"deadline rejects exact expiration");
  Check(limit.Observe(origin)==TimeSpan.Zero,"expired deadline cannot be revived");
  var tooLong=new ApprovalDeadline(origin.AddSeconds(90).AddTicks(1));
  Check(tooLong.Observe(origin)==TimeSpan.Zero,"deadline rejects above 90 seconds");
  Check(tooLong.Observe(origin.AddSeconds(1))==TimeSpan.Zero,"overlong deadline stays invalid");
  var rollback=new ApprovalDeadline(origin.AddSeconds(30));
  Check(rollback.Observe(origin.AddSeconds(1))==TimeSpan.FromSeconds(29),"deadline observes valid forward time");
  Check(rollback.Observe(origin.AddSeconds(1).AddTicks(-1))==TimeSpan.Zero,"one tick rollback invalidates");
  Check(rollback.Observe(origin.AddSeconds(2))==TimeSpan.Zero,"rollback cannot restore approval");
 }
 [STAThread] static int Main(string[] args){
  Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
  try{
   CheckLayout(args[0]);CheckPair();CheckEnrollment();
   CheckDeadline();
  }catch(Exception e){report.Add("FAIL "+e.GetType().Name+": "+e.Message);}
  finally{File.WriteAllLines(Path.Combine(args[0],"approval-results.txt"),report.ToArray());}
  return report.Any(x=>x.StartsWith("FAIL "))?1:0;
 }
}
