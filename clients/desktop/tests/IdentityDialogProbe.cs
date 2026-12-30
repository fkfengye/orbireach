using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using RemoteLink;
internal static class IdentityDialogProbe {
 sealed class Store:ILocalIdentityStore,IEnrollmentRequestSource {
  public int Reads,Creates,Requests;
  public byte[] RequestFixture;public string RequestedFingerprint;
  public bool FailRead,FailCreate,FailRequest;
  public LocalDeviceIdentity Value,Fixture;
  public LocalDeviceIdentity Read(){Reads++;if(FailRead)throw new Exception("test");return Value;}
  public LocalDeviceIdentity CreateExplicit(){Creates++;if(FailCreate)throw new Exception("test");return Value=Fixture;}
  public byte[] CreateEnrollmentRequest(string fp){Requests++;RequestedFingerprint=fp;if(FailRequest)throw new Exception("test");return RequestFixture;}
 }
 static readonly List<string> report=new List<string>();
 static void Check(bool ok,string message){if(!ok)throw new Exception(message);report.Add("PASS "+message);}
 static T Get<T>(Form f,string name) where T:Control {return (T)f.Controls.Find(name,true).Single();}
 static void Show(Form f){f.ShowInTaskbar=false;f.StartPosition=FormStartPosition.Manual;f.Location=new Point(-1800,-1800);f.Opacity=0;f.Show();Application.DoEvents();}
 [STAThread] static int Main(string[] args){
  Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
  try{
   var fixture=new LocalDeviceIdentity(File.ReadAllBytes(args[1]));
   var csr=File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(args[1]),"test-enrollment.csr"));
   var store=new Store(){Fixture=fixture,RequestFixture=csr};
   int saved=0;
   using(var f=new IdentityDialog(store,bytes=>{if(!bytes.SequenceEqual(csr))throw new Exception("bad CSR");saved++;return true;})){
    Show(f);
    var create=Get<Button>(f,"identityCreate");var copy=Get<Button>(f,"identityCopy");var fp=Get<TextBox>(f,"identityFingerprint");var export=Get<Button>(f,"identityExportRequest");
    Check(store.Reads==1&&store.Creates==0&&create.Enabled&&!copy.Enabled&&!export.Enabled&&store.Requests==0,"opening dialog reads without creating an identity or CSR");
    create.PerformClick();Application.DoEvents();
    Check(store.Creates==1&&!create.Enabled&&copy.Enabled&&export.Enabled&&store.Requests==0,"only explicit Create enables public fingerprint and export");
    Check(fp.ReadOnly&&fp.Text.Replace(Environment.NewLine,"")==fixture.Fingerprint,"complete fingerprint is visible and read only");
    Check(Get<Label>(f,"identityState").Text.Contains("未绑定"),"identity is clearly not paired");
    export.PerformClick();Application.DoEvents();
    Check(store.Requests==1&&store.RequestedFingerprint==fixture.Fingerprint&&saved==1,"explicit export signs only displayed identity and calls selected local writer");
    Check(Get<Label>(f,"identityState").Text.Contains("未绑定")&&Get<Label>(f,"identityRequestNote").Text.Contains("尚未"),"export does not claim certificate issuance or pairing");
    Check(f.Controls.Cast<Control>().All(c=>c.Left>=0&&c.Top>=0&&c.Right<=f.ClientSize.Width&&c.Bottom<=f.ClientSize.Height),"all dialog controls fit at current DPI "+f.DeviceDpi);
    using(var bmp=new Bitmap(f.Width,f.Height)){bmp.SetResolution(f.DeviceDpi,f.DeviceDpi);f.DrawToBitmap(bmp,new Rectangle(0,0,f.Width,f.Height));bmp.Save(args[2]);}
    f.Close();
   }
   using(var f=new IdentityDialog(store)){Show(f);Check(store.Creates==1&&!Get<Button>(f,"identityCreate").Enabled&&Get<Button>(f,"identityCopy").Enabled,"reopening keeps identity without recreation");f.Close();}
   using(var f=new IdentityDialog(store,bytes=>false)){Show(f);Get<Button>(f,"identityExportRequest").PerformClick();Check(Get<Label>(f,"identityRequestNote").Text.Contains("取消"),"cancelled local file selection remains unpaired");f.Close();}
   var failing=new Store(){Fixture=fixture,Value=fixture,FailRequest=true};
   using(var f=new IdentityDialog(failing,bytes=>{throw new Exception("writer must not be reached");})){Show(f);Get<Button>(f,"identityExportRequest").PerformClick();Check(failing.Requests==1&&!Get<Button>(f,"identityExportRequest").Enabled&&!Get<Button>(f,"identityCopy").Enabled,"failed proof disables export and requires recheck");f.Close();}
   var unreadable=new Store(){Fixture=fixture,FailRead=true};
   using(var f=new IdentityDialog(unreadable)){Show(f);Check(unreadable.Creates==0&&!Get<Button>(f,"identityCreate").Enabled&&!Get<Button>(f,"identityCopy").Enabled,"storage read failure disables creation and copy");f.Close();}
   var unwritable=new Store(){Fixture=fixture,FailCreate=true};
   using(var f=new IdentityDialog(unwritable)){Show(f);Get<Button>(f,"identityCreate").PerformClick();Check(unwritable.Creates==1&&!Get<Button>(f,"identityCreate").Enabled&&!Get<Button>(f,"identityCopy").Enabled,"creation failure fails closed");f.Close();}
   // Only synthetic public fingerprints. No live pairing or remote adapter.
   var local=fixture.Fingerprint;
   var peer=new string('a',64);if(peer==local)peer=new string('b',64);
   var proposal=new string('1',32);var now=DateTimeOffset.UtcNow;
   using(var f=new PairingConsentDialog(proposal,local,peer,now.AddSeconds(90),()=>now)){
    Show(f);
    var approve=Get<Button>(f,"pairApprove");var check=Get<CheckBox>(f,"pairFingerprintConfirmed");
    Check(!f.Approved&&!check.Checked&&!approve.Enabled,"pair approval is disabled until explicit fingerprint confirmation");
    Check(Get<Label>(f,"pairComparisonCode").Text==PairingVerificationCode.Create(proposal,peer,local)&&PairingVerificationCode.Create(proposal,local,peer)!=PairingVerificationCode.Create(new string('2',32),local,peer),"comparison code identical on both sides and bound to proposal");
    Check(f.Controls.Cast<Control>().All(c=>c.Left>=0&&c.Top>=0&&c.Right<=f.ClientSize.Width&&c.Bottom<=f.ClientSize.Height),"pair consent dialog fits at current DPI "+f.DeviceDpi);
    using(var bmp=new Bitmap(f.Width,f.Height)){bmp.SetResolution(f.DeviceDpi,f.DeviceDpi);f.DrawToBitmap(bmp,new Rectangle(0,0,f.Width,f.Height));bmp.Save(Path.Combine(Path.GetDirectoryName(args[2]),"pair-consent-probe.png"));}
    check.Checked=true;Check(approve.Enabled,"explicit independent fingerprint confirmation enables approval");
    approve.PerformClick();Check(f.Approved&&f.DialogResult==DialogResult.OK&&f.ProposalId==proposal,"approval tied to exact proposal ID");
   }
   using(var f=new PairingConsentDialog(proposal,local,peer,now.AddSeconds(90),()=>now)){Show(f);Get<Button>(f,"pairReject").PerformClick();Check(!f.Approved&&f.DialogResult==DialogResult.Cancel,"explicit reject denies pairing");}
   using(var f=new PairingConsentDialog(proposal,local,peer,now.AddSeconds(90),()=>now)){Show(f);f.Close();Check(!f.Approved&&f.DialogResult==DialogResult.Cancel,"window close denies pairing");}
   using(var f=new PairingConsentDialog(proposal,local,peer,now.AddSeconds(1),()=>now)){
    Show(f);Get<CheckBox>(f,"pairFingerprintConfirmed").Checked=true;now=now.AddSeconds(2);
    System.Threading.Thread.Sleep(350);Application.DoEvents();
    Get<Button>(f,"pairApprove").PerformClick();Check(!Get<Button>(f,"pairApprove").Enabled&&!f.Approved,"expired proposal fails closed");
    now=now.AddSeconds(-2);System.Threading.Thread.Sleep(350);Application.DoEvents();
    Check(!Get<Button>(f,"pairApprove").Enabled&&!f.Approved,"clock rollback cannot reactivate expired prompt");
    f.Close();
   }
   return 0;
  }catch(Exception e){report.Add("FAIL "+e);return 1;}
  finally{File.WriteAllLines(args[0],report.ToArray());}
 }
}
