using System;
using System.Drawing;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Collections.Generic;
using System.Windows.Forms;
using RemoteLink;
internal static class IdentityLoginProbe {
 static List<string> report=new List<string>();
 static void Check(bool ok,string title){if(!ok)throw new Exception(title);report.Add("PASS "+title);}
 static T Find<T>(Form f,string name)where T:Control{return (T)f.Controls.Find(name,true).Single();}
 static void Wait(Func<bool> test){for(int i=0;i<300;i++){Application.DoEvents();if(test())return;Thread.Sleep(50);}throw new Exception("UI wait timeout");}
 static void Show(Form f){f.ShowInTaskbar=false;f.StartPosition=FormStartPosition.Manual;f.Location=new Point(-1900,-1900);f.Opacity=0;f.Show();Application.DoEvents();}
 static void Capture(Form f,string path){using(var bmp=new Bitmap(f.Width,f.Height)){bmp.SetResolution(f.DeviceDpi,f.DeviceDpi);f.DrawToBitmap(bmp,new Rectangle(0,0,f.Width,f.Height));bmp.Save(path);}}
 // 模拟桌面辅助程序缺失。必须可定位失败且不泄露路径或公钥，不能保留可操作状态。
 static void CheckDirectoryFailure(ManagedDeviceProfile profile,ILocalIdentityStore store){
  var missing=new LocalIdentityLogin(Path.Combine(Path.GetTempPath(),"private-path-"+Guid.NewGuid().ToString("N")+".exe"),"test");
  string message=null;bool disabled=false;var timeout=Stopwatch.StartNew();
  using(var owner=new Form())
  using(var driver=new System.Windows.Forms.Timer(){Interval=100}){
   Show(owner);
   driver.Tick+=(s,e)=>{
    var dialog=Application.OpenForms.Cast<Form>().FirstOrDefault(x=>x.Controls.Find("directoryPeers",true).Length==1);
    if(dialog==null)return;
    var value=Find<Label>(dialog,"directoryResult").Text;
    if(value=="请稍候" && timeout.ElapsedMilliseconds<8000)return;
    message=value;
    disabled=!Find<Button>(dialog,"directoryInvite").Enabled;
    driver.Stop();dialog.Close();
   };
   driver.Start();
   ManagedDevicesWindow.Show(owner,profile,()=>System.Threading.Tasks.Task.FromResult(0),store,missing);
  }
  Check(disabled&&message!=null&&message.Contains("诊断号")&&!message.Contains(profile.fingerprint)
   &&!message.Contains("private-path"),"managed connection failure stops access and shows only a diagnostic reference");
 }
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
 static void CheckSelectionSafety(ILocalIdentityStore store,byte[] root,byte[] cert){
  byte[] selectedRoot=root,selectedCert=cert;int switches=0;
  using(var f=new IdentityLoginDialog(null,store,()=>{
   switches++;return System.Threading.Tasks.Task.FromResult(0);
  },null,null,()=>selectedRoot,()=>selectedCert)){
   Show(f);
   var name=Find<TextBox>(f,"identityLoginName");
   var route=Find<TextBox>(f,"identityLoginRoute");
   var consent=Find<CheckBox>(f,"identityLoginConsent");
   var start=Find<Button>(f,"identityLoginStart");
   var ca=Find<Button>(f,"identityLoginRoot");
   var leaf=Find<Button>(f,"identityLoginCert");
   name.Text="orbireach.test";ca.PerformClick();leaf.PerformClick();consent.Checked=true;
   Check(start.Enabled,"valid selection enables login only after consent");
   selectedRoot=null;selectedCert=null;ca.PerformClick();leaf.PerformClick();
   Check(consent.Checked&&start.Enabled,"canceling file selection preserves previous consent and inputs");
   route.Text="8.8.8.8";
   Check(!consent.Enabled&&!consent.Checked&&!start.Enabled,"nonprivate route rejected and consent reset");
   route.Text="127.0.0.1";consent.Checked=true;selectedRoot=new byte[0];ca.PerformClick();
   Check(!consent.Enabled&&!consent.Checked&&!start.Enabled&&Find<TextBox>(f,"identityLoginRootHash").Text=="",
    "invalid CA clears selection and consent");
   selectedRoot=root;ca.PerformClick();consent.Checked=true;
   selectedCert=new byte[]{1};leaf.PerformClick();
   Check(!consent.Enabled&&!consent.Checked&&!start.Enabled&&Find<TextBox>(f,"identityLoginCertHash").Text=="",
    "invalid certificate clears selection and consent");
   Check(switches==0&&!f.Busy&&!f.Connected,"selection and invalid inputs never start a connection");
   f.Close();
  }
 }
 sealed class TestIdentityStore:ILocalIdentityStore{
  internal LocalDeviceIdentity Identity;
  public LocalDeviceIdentity Read(){return Identity;}
  public LocalDeviceIdentity CreateExplicit(){throw new Exception("Unexpected identity creation");}
 }
 sealed class TestInspector:ICertificateInspector{
  internal CertificateInspection Value;
  public CertificateInspection Inspect(string mode,byte[] publicDer){return Value;}
 }
 static void CheckInputModel(){
  var id=new LocalDeviceIdentity(new byte[91]);
  var store=new TestIdentityStore{Identity=id};
  var now=new DateTimeOffset(2026,1,1,0,0,0,TimeSpan.Zero);
  var inspector=new TestInspector{Value=new CertificateInspection{identityFingerprint=id.Fingerprint,
   documentFingerprint=CertificateInspection.Digest(new byte[]{2}),Start=now,End=now.AddMinutes(1)}};
  var inputs=new IdentityLoginInputs(store,inspector,()=>now);
  var ca=new byte[]{1};var cert=new byte[]{2};
  inputs.SelectRoot(ca);inputs.SelectCertificate(cert);ca[0]=8;cert[0]=9;
  Check(inputs.Valid("127.0.0.1","8788","orbireach.test"),"input model admits bounded valid public inputs");
  var request=inputs.Prepare("127.0.0.1","8788","orbireach.test");
  var copy=request.Certificate();copy[0]=3;
  Check(request.Certificate()[0]==2&&request.Service.RootDER()[0]==1,"input and request own independent public byte snapshots");
  Check(!inputs.Valid("8.8.8.8","8788","orbireach.test")&&!inputs.Valid("127.0.0.1","65536","orbireach.test"),
   "input model denies public route and invalid port");
  store.Identity=null;bool rejected=false;
  try{inputs.Prepare("127.0.0.1","8788","orbireach.test");}catch(InvalidOperationException){rejected=true;}
  Check(rejected,"identity reread before login rejects removed local key");
  store.Identity=id;now=inspector.Value.End;
  Check(!inputs.Valid("127.0.0.1","8788","orbireach.test"),"certificate expires at exact boundary");
 }
 static void CheckLoginDiagnostics(ILocalIdentityStore store,byte[] root,byte[] cert){
  var records=new List<string>();
  var diagnostics=new ClientDiagnostics("identity_login",records.Add);
  using(var f=new IdentityLoginDialog(null,store,()=>{
   throw new InvalidOperationException("private-sentinel-not-for-logs");
  },null,null,()=>root,()=>cert,null,diagnostics)){
   Show(f);
   Find<TextBox>(f,"identityLoginName").Text="orbireach.test";
   Find<Button>(f,"identityLoginRoot").PerformClick();Find<Button>(f,"identityLoginCert").PerformClick();
   var consent=Find<CheckBox>(f,"identityLoginConsent");consent.Checked=true;
   Find<Button>(f,"identityLoginStart").PerformClick();Wait(()=>!f.Busy);
   string result=Find<Label>(f,"identityLoginResult").Text;
   Check(!f.Connected&&!consent.Checked&&!result.Contains("private-sentinel"),"failed login clears consent and hides exception detail");
   Check(records.Any(r=>r.Contains("connection_failed")&&r.Contains("InvalidOperationException")&&r.Contains(diagnostics.TraceId))
    &&records.All(r=>!r.Contains("private-sentinel")),"login diagnostic uses trace ID and exception type only");
   f.Close();
  }
 }
 [STAThread] static int Main(string[] args){
  Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
  string keyName="OrbiReach.statusdiag."+Guid.NewGuid().ToString("N");var provider=CngProvider.MicrosoftSoftwareKeyStorageProvider;
  try{
   var store=new WindowsCngIdentityStore(keyName);
   var identity=store.CreateExplicit();
   File.WriteAllBytes(args[3],store.CreateEnrollmentRequest(identity.Fingerprint));
   Wait(()=>File.Exists(args[4]));
   var root=File.ReadAllBytes(args[1]);var cert=File.ReadAllBytes(args[4]);int switches=0;
   var profileStore=new ManagedDeviceProfileStore(Path.Combine(Path.GetDirectoryName(args[0]),"fixture-profile.local.json"));
   var transport=new LocalIdentityLogin(Path.Combine(Path.GetDirectoryName(args[0]),"service-trust.exe"),keyName);
   CheckSelectionSafety(store,root,cert);
   CheckInputModel();
   CheckLoginDiagnostics(store,root,cert);
   using(var f=new IdentityLoginDialog(null,store,()=>{switches++;return System.Threading.Tasks.Task.FromResult(0);},transport,null,()=>root,()=>cert,p=>profileStore.SaveExplicit(p))){
    Show(f);var start=Find<Button>(f,"identityLoginStart");var consent=Find<CheckBox>(f,"identityLoginConsent");
    CaptureLayout(f,Path.Combine(Path.GetDirectoryName(args[0]),"identity-login-layout.txt"));
    Check(!f.Busy&&!start.Enabled&&!consent.Enabled&&switches==0,"opening secure login does not connect or switch preview");
    Find<TextBox>(f,"identityLoginPort").Text=args[2];Find<TextBox>(f,"identityLoginName").Text="wrong.test";
    Find<Button>(f,"identityLoginRoot").PerformClick();Find<Button>(f,"identityLoginCert").PerformClick();
    // 只记录选择阶段，避免让偶发的证书检查失败看起来像同意框逻辑出错。
    if(!consent.Enabled){
     bool rootReady=Find<TextBox>(f,"identityLoginRootHash").Text.Length>0;
     bool certReady=Find<TextBox>(f,"identityLoginCertHash").Text.Length>0;
     report.Add("Consent unavailable. CA displayed="+rootReady+", device certificate displayed="+certReady);
    }
    Check(!start.Enabled&&consent.Enabled,"public certificate and CA selection require separate explicit consent");
    Check(Find<TextBox>(f,"identityLoginFingerprint").Text.Replace(Environment.NewLine,"")==identity.Fingerprint,"persistent identity fingerprint matches supplied public certificate");
    consent.Checked=true;Check(start.Enabled,"checked consent permits explicit login");
    start.PerformClick();Wait(()=>!f.Busy);Check(!f.Connected&&!consent.Checked&&switches==1,"wrong service identity does not log in or fall back");
    Find<TextBox>(f,"identityLoginName").Text="orbireach.test";Check(!start.Enabled,"editing service details requires fresh consent");
    consent.Checked=true;start.PerformClick();Wait(()=>f.Connected&&f.Observations>=3);
    Check(switches==2&&f.Busy&&Find<Label>(f,"identityLoginResult").Text.Contains("TLS 1.3"),"actual native CNG session stays connected across fresh authenticated heartbeats");
    Check(f.Controls.Cast<Control>().All(c=>c.Left>=0&&c.Top>=0&&c.Right<=f.ClientSize.Width&&c.Bottom<=f.ClientSize.Height),"login fits at DPI "+f.DeviceDpi);
    Capture(f,Path.Combine(Path.GetDirectoryName(args[0]),"identity-login.png"));
    bool paired=false;int phase=0,ticks=0;Exception error=null;
    using(var driver=new System.Windows.Forms.Timer(){Interval=100}){
     driver.Tick+=(s,e)=>{
      var directory=Application.OpenForms.Cast<Form>().FirstOrDefault(x=>x.Controls.Find("directoryPeers",true).Length==1);
      if(directory==null)return;
      try{
       if(++ticks>200)throw new Exception("Directory UI timeout phase "+phase);
       var peers=Find<ListView>(directory,"directoryPeers");var requests=Find<ListView>(directory,"directoryProposals");
       if(phase==0&&peers.Items.Count==1){
        peers.Items[0].Selected=true;Check(Find<Button>(directory,"directoryInvite").Enabled,"actual directory contains second independently authenticated device");
        Find<Button>(directory,"directoryInvite").PerformClick();phase=1;
       }else if(phase==1&&requests.Items.Count==1){
        requests.Items[0].Selected=true;phase=2;
        Find<Button>(directory,"directoryReview").PerformClick();
       }else if(phase==2){
        var approval=Application.OpenForms.Cast<Form>().FirstOrDefault(x=>x.Controls.Find("pairFingerprintConfirmed",true).Length==1);
        if(approval!=null){
         var confirm=Find<CheckBox>(approval,"pairFingerprintConfirmed");var approve=Find<Button>(approval,"pairApprove");
         Check(!approve.Enabled,"actual pairing dialog requires independent fingerprint confirmation");
         confirm.Checked=true;Check(approve.Enabled,"explicit fingerprint confirmation enables approval");phase=3;approve.PerformClick();
        }
       }else if(phase==3&&peers.Items.Count==1&&peers.Items[0].SubItems[1].Text=="已配对"){
        paired=true;Check(requests.Items.Count==0,"both authenticated participants approved and directory displays paired");
        Capture(directory,Path.Combine(Path.GetDirectoryName(args[0]),"device-directory.png"));
        driver.Stop();directory.Close();
       }
      }catch(Exception ex){error=ex;driver.Stop();directory.Close();}
     };
     driver.Start();Find<Button>(f,"identityLoginDirectory").PerformClick();driver.Stop();
    }
    if(error!=null)throw error;
    Check(paired,"actual normal login opens device directory and explicit pairing succeeds");
    var save=Find<LinkLabel>(f,"identityLoginSaveDefault");
    Check(save.Enabled,"administrator can remember successfully authenticated service");
    typeof(LinkLabel).GetMethod("OnLinkClicked",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(save,new object[]{new LinkLabelLinkClickedEventArgs(save.Links[0])});
    var saved=profileStore.Load();Check(saved!=null&&saved.fingerprint==identity.Fingerprint&&saved.rootDigest==CertificateInspection.Digest(root),"explicit public profile saved and reloaded");


    Find<Button>(f,"identityLoginStop").PerformClick();Check(!f.Connected,"disconnect hides connected state immediately");Wait(()=>!f.Busy);
    Check(!f.Connected&&!consent.Checked&&!start.Enabled,"disconnect retires authorization and resets consent");
    f.Close();
   }

   var profile=profileStore.Load();int quick=0;bool opened=false;Exception quickError=null;int quickTicks=0;
   using(var owner=new Form()){Show(owner);
    using(var driver=new System.Windows.Forms.Timer(){Interval=100}){
     driver.Tick+=(s,e)=>{
      var directory=Application.OpenForms.Cast<Form>().FirstOrDefault(form=>form.Controls.Find("directoryPeers",true).Length==1);
      if(directory==null)return;
      try{
       if(++quickTicks>150)throw new Exception("Managed device window timeout");
       if(Find<ListView>(directory,"directoryPeers").Items.Count==1){
        Check(directory.Controls.Find("identityLoginRoot",true).Length==0&&directory.Controls.Find("identityLoginCert",true).Length==0,"ordinary My Devices has no certificate configuration");
        Check(Find<ListView>(directory,"directoryPeers").Items[0].SubItems[1].Text=="已配对","remembered identity opens paired devices without repeating administrator setup");
        opened=true;driver.Stop();directory.Close();
       }
      }catch(Exception ex){quickError=ex;driver.Stop();directory.Close();}
     };
     driver.Start();ManagedDevicesWindow.Show(owner,profile,()=>{quick++;return System.Threading.Tasks.Task.FromResult(0);},store,transport);driver.Stop();
    }
    owner.Close();
   }
   if(quickError!=null)throw quickError;
   Check(opened&&quick==1,"one-click managed device connection succeeds");
   CheckDirectoryFailure(profile,store);
   File.WriteAllLines(args[0],report);return 0;
  }catch(Exception e){report.Add("FAIL "+e);File.WriteAllLines(args[0],report);return 1;}
  finally{if(CngKey.Exists(keyName,provider,CngKeyOpenOptions.UserKey)){using(var key=CngKey.Open(keyName,provider,CngKeyOpenOptions.UserKey))key.Delete();}}
 }
}
