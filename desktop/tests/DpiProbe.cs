using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Collections.Generic;
using RemoteLink;
[assembly:TargetFramework(".NETFramework,Version=v4.8")]
class DpiProbe {
 [DllImport("user32.dll")]static extern uint GetDpiForWindow(IntPtr h);
 [DllImport("user32.dll")]static extern IntPtr GetWindowDpiAwarenessContext(IntPtr hwnd);
 [DllImport("user32.dll")]static extern bool AreDpiAwarenessContextsEqual(IntPtr a,IntPtr b);
 [DllImport("user32.dll")]static extern IntPtr MonitorFromWindow(IntPtr h,uint flags);
 [DllImport("shcore.dll")]static extern int GetScaleFactorForMonitor(IntPtr handle,out int factor);
 static readonly List<string> result=new List<string>();
 static void Trace(string v){File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"dpi-trace.txt"),DateTime.Now.ToString("HH:mm:ss.fff")+" "+v+Environment.NewLine);}
 [STAThread] static void Main(){
  Trace("entered Main");Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);Trace("visual styles enabled");Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);Application.ThreadException+=(s,e)=>{Trace(e.Exception.ToString());Environment.Exit(3);};
  var displays=Screen.AllScreens;Trace("before form");var f=new MainForm();Trace("after form");
  f.StartPosition=FormStartPosition.Manual;f.ShowInTaskbar=false;f.Opacity=0;
  var first=displays.FirstOrDefault(x=>x.Primary)??displays[0];
  f.Location=new Point(first.WorkingArea.X+30,first.WorkingArea.Y+30);
  f.Shown+=async(s,e)=>{Trace("shown");try{
   for(int i=0;i<35;i++){if(Walk(f).OfType<Label>().Any(x=>x.Text.Contains("已连接设备组")))break;await Task.Delay(150);}
   Check(Walk(f).OfType<Label>().Any(x=>x.Text.Contains("已连接设备组")),"native workbench registered");
   int index=0;
   foreach(var screen in displays.OrderByDescending(x=>x.Primary)){
    f.Location=new Point(screen.WorkingArea.X+40,screen.WorkingArea.Y+40);
    await Task.Delay(500);Application.DoEvents();
    uint dpi=GetDpiForWindow(f.Handle);int scale;GetScaleFactorForMonitor(MonitorFromWindow(f.Handle,2),out scale);
    bool pm2=AreDpiAwarenessContextsEqual(GetWindowDpiAwarenessContext(f.Handle),new IntPtr(-4));
    result.Add("monitor "+screen.Bounds.Width+"x"+screen.Bounds.Height+" scale="+scale+" nativeDpi="+dpi+" DeviceDpi="+f.DeviceDpi+" PerMonitorV2="+pm2+" bounds="+f.Width+"x"+f.Height+" logical="+Math.Round(f.Width*96.0/dpi)+"x"+Math.Round(f.Height*96.0/dpi));
    Check(pm2&&Math.Abs(dpi-scale*96/100.0)<1.0,"window awareness and native DPI match");
    result.Add("responsive widths "+String.Join(",",Walk(f).OfType<ListView>().Select(v=>v.Width.ToString())));
    using(var bmp=new Bitmap(f.Width,f.Height)){bmp.SetResolution(dpi,dpi);f.DrawToBitmap(bmp,new Rectangle(0,0,f.Width,f.Height));bmp.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"dpi-"+(++index)+"-"+scale+".png"));}
   }
   Environment.ExitCode=0;
  }catch(Exception ex){result.Add("FAIL "+ex.ToString());Environment.ExitCode=1;}
  finally{File.WriteAllLines(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"dpi-results.txt"),result);f.Close();}
  };Trace("run");Application.Run(f);Trace("closed");
 }
 static void Check(bool ok,string msg){if(!ok)throw new Exception(msg);result.Add("PASS "+msg);}
 static IEnumerable<Control> Walk(Control c){yield return c;foreach(Control child in c.Controls)foreach(var d in Walk(child))yield return d;}
}
