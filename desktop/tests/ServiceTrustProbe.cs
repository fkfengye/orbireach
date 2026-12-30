using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Threading;
using System.Collections.Generic;
using System.Windows.Forms;
using RemoteLink;
internal static class ServiceTrustProbe {
 static readonly List<string> report=new List<string>();
 static void Check(bool ok,string title){if(!ok)throw new Exception(title);report.Add("PASS "+title);}
 static T Find<T>(Form f,string name)where T:Control{return (T)f.Controls.Find(name,true).Single();}
 static void Wait(Func<bool> condition){for(int i=0;i<200;i++){Application.DoEvents();if(condition())return;Thread.Sleep(50);}throw new Exception("UI wait timeout");}
 static void Show(Form f){f.ShowInTaskbar=false;f.StartPosition=FormStartPosition.Manual;f.Location=new Point(-1900,-1900);f.Opacity=0;f.Show();Application.DoEvents();}
 static void Capture(Form f,string path){using(var bmp=new Bitmap(f.Width,f.Height)){bmp.SetResolution(f.DeviceDpi,f.DeviceDpi);f.DrawToBitmap(bmp,new Rectangle(0,0,f.Width,f.Height));bmp.Save(path);}}
 [STAThread] static int Main(string[] args){
  Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
  try{
   byte[] root=File.ReadAllBytes(args[1]);
   using(var f=new ServiceTrustDialog(null,new LocalServiceTrust(),()=>root)){
    Show(f);
    var verify=Find<Button>(f,"serviceVerify");var apply=Find<Button>(f,"serviceApply");var result=Find<Label>(f,"serviceTrustResult");
    Check(!verify.Enabled&&!apply.Enabled&&f.SelectedProfile==null,"opening config does not connect or apply without profile");
    Find<TextBox>(f,"serviceRoute").Text="127.0.0.1";Find<TextBox>(f,"servicePort").Text=args[2];Find<TextBox>(f,"serviceName").Text="orbireach.test";
    Find<Button>(f,"serviceChooseRoot").PerformClick();
    Check(verify.Enabled&&!apply.Enabled&&Find<TextBox>(f,"serviceRootDigest").Text.Replace(Environment.NewLine,"")==CertificateInspection.Digest(root),"explicit CA and distinct route/name populate digest");
    verify.PerformClick();Wait(()=>!f.Busy);
    Check(apply.Enabled&&f.SelectedProfile==null&&result.Text.Contains("TLS"),"real TLS verification permits apply but does not auto-save");
    Check(f.Controls.Cast<Control>().All(c=>c.Left>=0&&c.Top>=0&&c.Right<=f.ClientSize.Width&&c.Bottom<=f.ClientSize.Height),"configuration fits at DPI "+f.DeviceDpi);
    Capture(f,Path.Combine(Path.GetDirectoryName(args[0]),"service-trust.png"));
    Find<TextBox>(f,"serviceName").Text="wrong.test";
    Check(!apply.Enabled,"editing service name clears previous verification");
    verify.PerformClick();Wait(()=>!f.Busy);
    Check(!apply.Enabled&&f.SelectedProfile==null&&result.Text.Contains("\u62d2\u7edd"),"name mismatch stops verification without legacy fallback");
    Find<TextBox>(f,"serviceName").Text="orbireach.test";
    verify.PerformClick();Wait(()=>!f.Busy);Check(apply.Enabled,"rechecking correct configured name succeeds independently");
    apply.PerformClick();
    Check(f.SelectedProfile!=null&&f.SelectedProfile.Route=="127.0.0.1"&&f.SelectedProfile.ServiceName=="orbireach.test"&&f.SelectedProfile.RootDigest==CertificateInspection.Digest(root),"applied profile contains only explicit public trust fields");
   }
   File.WriteAllLines(args[0],report);return 0;
  }catch(Exception e){report.Add("FAIL "+e);File.WriteAllLines(args[0],report);return 1;}
 }
}
