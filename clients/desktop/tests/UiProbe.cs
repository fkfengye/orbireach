using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Collections.Generic;
using RemoteLink;
class UiProbe {
 [STAThread] static void Main(){
  Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
  var f=new MainForm();f.ShowInTaskbar=false;f.StartPosition=FormStartPosition.Manual;f.Location=new Point(-2000,-2000);
  int ticks=0;var timer=new Timer(){Interval=500};
  timer.Tick+=(s,e)=>{
   ticks++;
   var labels=Walk(f).OfType<Label>().Select(x=>x.Text).ToArray();
   if(!labels.Any(x=>x.Contains("已连接设备组"))&&ticks<20)return;
   timer.Stop();var p=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ui-probe.png");
   using(var bmp=new Bitmap(f.Width,f.Height)){f.DrawToBitmap(bmp,new Rectangle(0,0,f.Width,f.Height));bmp.Save(p);}
   File.WriteAllLines(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ui-probe.txt"),labels);
   Environment.ExitCode=labels.Any(x=>x.Contains("已连接设备组"))?0:1;f.Close();
  };
  f.Shown+=(s,e)=>timer.Start();Application.Run(f);
 }
 static IEnumerable<Control> Walk(Control c){yield return c;foreach(Control child in c.Controls)foreach(var d in Walk(child))yield return d;}
}