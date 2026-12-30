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
 static void Wait(Func<bool> condition){for(int i=0;i<100;i++){Application.DoEvents();if(condition())return;Thread.Sleep(50);}throw new Exception("inspection UI timeout");}
 static void Click(Form f,string name){Get<Button>(f,name).PerformClick();Wait(()=>Get<Button>(f,"certificateOpenCsr").Enabled);}
 static string Unspl(TextBox box){return box.Text.Replace(Environment.NewLine,"");}
 static void Capture(Form f,string path){using(var bmp=new Bitmap(f.Width,f.Height)){bmp.SetResolution(f.DeviceDpi,f.DeviceDpi);f.DrawToBitmap(bmp,new Rectangle(0,0,f.Width,f.Height));bmp.Save(path);}}
 [STAThread] static int Main(string[] args){
  Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
  try{
   var fixture=new LocalDeviceIdentity(File.ReadAllBytes(args[1]));
   string dir=Path.GetDirectoryName(args[1]);string csr=Path.Combine(dir,"test-enrollment.csr");
   var service=new LocalCertificateInspector(Path.Combine(dir,"certificate-inspect.exe"));var store=new Store(){Value=fixture};
   string selected=csr;
   var now=DateTimeOffset.UtcNow;
   Func<string,byte[]> choose=mode=>selected==null?null:LocalCertificateInspector.ReadSelectedFile(selected,mode);
   using(var f=new CertificateCenterDialog(store,service,choose,()=>now)){
    Show(f);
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
