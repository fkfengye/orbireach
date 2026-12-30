using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Threading;
using System.Collections.Generic;
using System.Windows.Forms;
using RemoteLink;
internal static class StatusDiagnosticProbe {
 static List<string> report=new List<string>();
 static void Check(bool value,string label){if(!value)throw new Exception(label);report.Add("PASS "+label);}
 static T Find<T>(Form f,string name) where T:Control{return (T)f.Controls.Find(name,true).Single();}
 static void Wait(Func<bool> condition){for(int i=0;i<300;i++){Application.DoEvents();if(condition())return;Thread.Sleep(50);}throw new Exception("UI wait timeout");}
 static void Show(Form f){f.ShowInTaskbar=false;f.StartPosition=FormStartPosition.Manual;f.Location=new Point(-1900,-1900);f.Opacity=0;f.Show();Application.DoEvents();}
 static void Capture(Form f,string path){using(var bmp=new Bitmap(f.Width,f.Height)){bmp.SetResolution(f.DeviceDpi,f.DeviceDpi);f.DrawToBitmap(bmp,new Rectangle(0,0,f.Width,f.Height));bmp.Save(path);}}
 [STAThread] static int Main(string[] args){
  Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
  try{
   string helper=Path.Combine(Path.GetDirectoryName(args[0]),"enrollment-lab.exe");
   using(var f=new StatusDiagnosticDialog(new LocalStatusDiagnostic(helper))){
    Show(f);
    var begin=Find<Button>(f,"statusDiagnosticStart");var agree=Find<CheckBox>(f,"statusDiagnosticConsent");var result=Find<Label>(f,"statusDiagnosticResult");
    Check(!begin.Enabled&&!agree.Checked&&!f.Busy,"opening diagnostic performs no key creation or connection; explicit consent required");
    agree.Checked=true;Check(begin.Enabled,"checked consent enables start");
    begin.PerformClick();Wait(()=>!f.Busy);
    Check(f.Succeeded&&result.Text.Contains("TLS 1.2")&&!agree.Checked&&!begin.Enabled,"actual native disposable CNG handshake and status receipt; explicit consent resets");
    Check(f.Controls.Cast<Control>().All(c=>c.Left>=0&&c.Top>=0&&c.Right<=f.ClientSize.Width&&c.Bottom<=f.ClientSize.Height),"native diagnostic fits at DPI "+f.DeviceDpi);
    Capture(f,Path.Combine(Path.GetDirectoryName(args[0]),"status-diagnostic.png"));
    agree.Checked=true;begin.PerformClick();Find<Button>(f,"statusDiagnosticClose").PerformClick();Wait(()=>!f.Busy);
    Check(!f.Succeeded&&!agree.Checked,"cancelled diagnostic never leaves previous success visible");
    f.Close();
   }
   using(var f=new StatusDiagnosticDialog(new LocalStatusDiagnostic(Path.Combine(Path.GetDirectoryName(args[0]),"missing.exe")))){
    Show(f);Find<CheckBox>(f,"statusDiagnosticConsent").Checked=true;Find<Button>(f,"statusDiagnosticStart").PerformClick();Wait(()=>!f.Busy);
    Check(!f.Succeeded&&!Find<CheckBox>(f,"statusDiagnosticConsent").Checked,"missing helper fails closed without success");f.Close();
   }
   File.WriteAllLines(args[0],report);return 0;
  }catch(Exception e){report.Add("FAIL "+e);File.WriteAllLines(args[0],report);return 1;}
 }
}
