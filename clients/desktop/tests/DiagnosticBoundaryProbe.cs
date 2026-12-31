using System;
using System.Collections.Generic;
using System.Drawing;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using RemoteLink;

internal static class DiagnosticBoundaryProbe {
 static readonly List<string> report=new List<string>();
 const string Marker="private-fixture-sentinel";
 static void Check(bool ok,string text){report.Add((ok?"PASS ":"FAIL ")+text);}
 static T Get<T>(Form f,string name) where T:Control{return (T)f.Controls.Find(name,true).Single();}
 static void Show(Form f){f.ShowInTaskbar=false;f.StartPosition=FormStartPosition.Manual;f.Location=new Point(-1900,-1900);f.Opacity=0;f.Show();Application.DoEvents();}
 static void Wait(Func<bool> done){for(int i=0;i<200;i++){Application.DoEvents();if(done())return;Thread.Sleep(25);}throw new Exception("UI timeout");}
 static IEnumerable<Control> All(Control c){foreach(Control child in c.Controls){yield return child;foreach(var d in All(child))yield return d;}}
 static void Snapshot(Form f,string path){
  Show(f);
  var lines=new List<string>{f.ClientSize.ToString(),f.DeviceDpi.ToString(),f.Text};
  foreach(var c in All(f))lines.Add(String.Join("|",c.GetType().Name,c.Name,c.Bounds.ToString(),c.Text.Replace("\r","\\r").Replace("\n","\\n"),
   c.Font.Name,c.Font.Size.ToString(CultureInfo.InvariantCulture),c.Font.Style.ToString(),c.ForeColor.ToArgb(),c.BackColor.ToArgb(),c.TabIndex,c.TabStop,c.Enabled,c.Visible));
  File.WriteAllLines(path,lines.ToArray());f.Close();
 }
 static Task<T> Failed<T>(){var t=new TaskCompletionSource<T>();t.SetException(new IOException(Marker));return t.Task;}
 static Task<T> Pending<T>(CancellationToken token){var t=new TaskCompletionSource<T>();token.Register(()=>t.TrySetCanceled());return t.Task;}
 static TrustedServiceProfile Profile(){return new TrustedServiceProfile("127.0.0.1",443,"fixture.test",new byte[]{1,2,3});}
 static void StatusFailure(){
  var records=new List<string>();var d=new ClientDiagnostics("status_dialog",records.Add);
  using(var f=new StatusDiagnosticDialog(null,t=>Failed<string>(),d)){
   Show(f);Get<CheckBox>(f,"statusDiagnosticConsent").Checked=true;Get<Button>(f,"statusDiagnosticStart").PerformClick();Wait(()=>!f.Busy);
   Check(!f.Succeeded&&Get<Button>(f,"statusDiagnosticClose").Enabled,"status failure leaves Busy and denies success");
   Check(records.Any(x=>x.Contains("helper_failed")&&x.Contains("IOException")&&x.Contains(d.TraceId)),"status failure is classified and traceable");
   Check(records.All(x=>!x.Contains(Marker))&&All(f).All(x=>!x.Text.Contains(Marker)),"status failure does not disclose raw exception");
   f.Close();
  }
 }
 static void StatusCancel(){
  var records=new List<string>();var d=new ClientDiagnostics("status_dialog",records.Add);
  using(var f=new StatusDiagnosticDialog(null,t=>Pending<string>(t),d)){
   Show(f);Get<CheckBox>(f,"statusDiagnosticConsent").Checked=true;Get<Button>(f,"statusDiagnosticStart").PerformClick();
   Get<Button>(f,"statusDiagnosticClose").PerformClick();Wait(()=>!f.Busy);
   Check(!f.Succeeded&&Get<Button>(f,"statusDiagnosticClose").Enabled,"status cancel leaves Busy and denies success");
   Check(records.Any(x=>x.Contains("cancelled"))&&records.All(x=>!x.Contains("helper_failed")),"status cancel distinct from unexpected helper failure");
   f.Close();
  }
 }
 static void ServiceFailure(){
  var records=new List<string>();var d=new ClientDiagnostics("service_dialog",records.Add);
  using(var f=new ServiceTrustDialog(Profile(),null,null,(p,t)=>Failed<ServiceTrustResult>(),d)){
   Show(f);Get<Button>(f,"serviceVerify").PerformClick();Wait(()=>!f.Busy);
   Check(!Get<Button>(f,"serviceApply").Enabled&&f.SelectedProfile==null&&Get<Button>(f,"serviceClose").Enabled,"trust failure leaves Busy and cannot apply");
   Check(records.Any(x=>x.Contains("helper_failed")&&x.Contains("IOException")&&x.Contains(d.TraceId)),"trust failure is classified and traceable");
   Check(records.All(x=>!x.Contains(Marker))&&All(f).All(x=>!x.Text.Contains(Marker)),"trust failure excludes raw exception");
   f.Close();
  }
 }
 static void ServiceCancel(){
  var records=new List<string>();var d=new ClientDiagnostics("service_dialog",records.Add);
  using(var f=new ServiceTrustDialog(Profile(),null,null,(p,t)=>Pending<ServiceTrustResult>(t),d)){
   Show(f);Get<Button>(f,"serviceVerify").PerformClick();Get<Button>(f,"serviceClose").PerformClick();Wait(()=>!f.Busy);
   Check(f.SelectedProfile==null&&!Get<Button>(f,"serviceApply").Enabled&&Get<Button>(f,"serviceClose").Enabled,"trust cancel leaves Busy and cannot apply");
   Check(records.Any(x=>x.Contains("cancelled"))&&records.All(x=>!x.Contains("helper_failed")),"trust cancel distinct from helper failure");
   f.Close();
  }
 }
 static void SinkFailure(){
  var d=new ClientDiagnostics("status_dialog",_=>{throw new IOException(Marker);});
  using(var f=new StatusDiagnosticDialog(null,t=>Failed<string>(),d)){
   Show(f);Get<CheckBox>(f,"statusDiagnosticConsent").Checked=true;Get<Button>(f,"statusDiagnosticStart").PerformClick();Wait(()=>!f.Busy);
   Check(!f.Succeeded&&Get<Button>(f,"statusDiagnosticClose").Enabled&&d.LastSinkFailure=="IOException","throwing diagnostic sink cannot prevent status completion");
   f.Close();
  }
  var trust=new ClientDiagnostics("service_dialog",_=>{throw new IOException(Marker);});
  using(var f=new ServiceTrustDialog(Profile(),null,null,(p,t)=>Failed<ServiceTrustResult>(),trust)){
   Show(f);Get<Button>(f,"serviceVerify").PerformClick();Wait(()=>!f.Busy);
   Check(!Get<Button>(f,"serviceApply").Enabled&&Get<Button>(f,"serviceClose").Enabled&&trust.LastSinkFailure=="IOException","throwing diagnostic sink cannot prevent trust completion");
   f.Close();
  }
 }
 static bool ExactChildExited(string dir){
  int pid=Int32.Parse(File.ReadAllText(Path.Combine(dir,"fixture-pid.txt")));
  try{using(var process=Process.GetProcessById(pid))return process.HasExited;}
  catch(ArgumentException){return true;}
 }
 static void CheckProcessFaults(string dir){
  string helper=Path.Combine(dir,"DiagnosticHelperFaultFixture.exe");
  var records=new List<string>();var sync=new object();
  var d=new ClientDiagnostics("diagnostic_fixture",line=>{lock(sync)records.Add(line);});
  var watch=Stopwatch.StartNew();bool rejected=false;
  try{new LocalServiceTrust(helper,d).Verify(Profile(),CancellationToken.None).GetAwaiter().GetResult();}
  catch(InvalidDataException){rejected=true;}
  Check(rejected&&watch.ElapsedMilliseconds<5000&&ExactChildExited(dir),"service oversized unterminated output fails promptly and exact helper exits");
  Check(records.Any(x=>x.Contains("exit_confirmed"))&&records.All(x=>!x.Contains(Marker)),"service helper stderr and payload never leak to diagnostics");
  records.Clear();watch.Restart();rejected=false;
  try{new LocalStatusDiagnostic(helper,d).Run(CancellationToken.None).GetAwaiter().GetResult();}
  catch(InvalidDataException){rejected=true;}
  Check(rejected&&watch.ElapsedMilliseconds<5000&&ExactChildExited(dir),"status oversized unterminated reply fails promptly and exact helper exits");
  Check(records.Any(x=>x.Contains("key_cleanup_confirmed"))&&records.Any(x=>x.Contains("exit_confirmed"))
   &&records.All(x=>!x.Contains(Marker)),"status failure confirms disposable key and helper cleanup without payload");
  records.Clear();
  using(var cancellation=new CancellationTokenSource()){
   string previous=File.ReadAllText(Path.Combine(dir,"fixture-pid.txt"));
   var task=Task.Run(()=>DiagnosticHelperProcess.Run(helper,"--stall",d,cancellation.Token,process=>{
    DiagnosticHelperProcess.Send(process,"fixture");
    return process.ReadLine(6000).GetAwaiter().GetResult();
   }));
   Wait(()=>File.Exists(Path.Combine(dir,"fixture-pid.txt"))&&File.ReadAllText(Path.Combine(dir,"fixture-pid.txt"))!=previous);
   Thread.Sleep(350);cancellation.Cancel();bool cancelled=false;
   try{task.GetAwaiter().GetResult();}catch(OperationCanceledException){cancelled=true;}
   Check(cancelled&&ExactChildExited(dir)&&records.Any(x=>x.Contains("exit_confirmed")),"cancelled blocked child terminates and reports no success");
  }
 }
 static bool Invalid(ServiceTrustResult receipt,TrustedServiceProfile profile){
  try{receipt.Validate(profile);return false;}catch(InvalidDataException){return true;}
 }
 static ServiceTrustResult Receipt(TrustedServiceProfile p,string status,string proof=null,string protocol=null){
  return new ServiceTrustResult(){route=p.Route,port=p.Port,serviceName=p.ServiceName,rootDigest=p.RootDigest,
   status=status,leafDigest=proof,protocol=protocol};
 }
 static void CheckContract(){
  var p=Profile();var verified=Receipt(p,"verified",new string('a',64),"TLS 1.3");
  verified.Validate(p);Check(verified.Verified,"valid TLS receipt matches public configuration");
  var copied=p.RootDER();copied[0]^=1;
  Check(CertificateInspection.Digest(p.RootDER())==p.RootDigest,"public profile snapshots CA bytes");
  var wrong=Receipt(p,"verified",new string('a',64),"TLS 1.3");wrong.serviceName="other.test";
  Check(Invalid(wrong,p),"receipt rejects mismatched reference service name");
  wrong=Receipt(p,"verified",new string('a',64),"TLS 1.3");wrong.rootDigest=new string('0',64);
  Check(Invalid(wrong,p),"receipt rejects mismatched root digest");
  Check(Invalid(Receipt(p,"verified",new string('a',64),"TLS 1.0"),p),"receipt rejects unsupported TLS version");
  Check(Invalid(Receipt(p,"identity-rejected",new string('a',64),"TLS 1.3"),p),"negative receipt cannot carry verified proof");
  var unavailable=Receipt(p,"unreachable");unavailable.Validate(p);
  Check(!unavailable.Verified,"unreachable result cannot be treated as verified");
 }
 [STAThread] static int Main(string[] args){
  Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
  try{
   using(var f=new StatusDiagnosticDialog())Snapshot(f,Path.Combine(args[0],"status-layout.txt"));
   using(var f=new ServiceTrustDialog())Snapshot(f,Path.Combine(args[0],"trust-layout.txt"));
   using(var f=new ServiceTrustDialog(Profile()))Snapshot(f,Path.Combine(args[0],"trust-configured-layout.txt"));
   StatusFailure();StatusCancel();ServiceFailure();ServiceCancel();SinkFailure();CheckContract();CheckProcessFaults(args[0]);
  }catch(Exception e){report.Add("FAIL "+e.GetType().Name+": "+e.Message);}
  finally{File.WriteAllLines(Path.Combine(args[0],"diagnostic-results.txt"),report);}
  return report.Any(x=>x.StartsWith("FAIL "))?1:0;
 }
}
