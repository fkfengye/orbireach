using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Collections.Generic;
using RemoteLink;
[assembly:TargetFramework(".NETFramework,Version=v4.8")]
class PaintProbe {
 [DllImport("user32.dll")]static extern uint GetDpiForWindow(IntPtr h);
 static readonly List<string> report=new List<string>();static int total=0, failures=0;
 [STAThread] static void Main(string[] args){
  Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
  bool baseline=args.Contains("--baseline");
  var f=new MainForm(){StartPosition=FormStartPosition.Manual,ShowInTaskbar=false,Opacity=0};
  var screens=Screen.AllScreens.OrderByDescending(x=>x.Primary).ToArray();
  f.Location=new Point(screens[0].WorkingArea.X+30,screens[0].WorkingArea.Y+30);
  f.Shown+=async(s,e)=>{try{
    for(int i=0;i<30;i++){if(Walk(f).OfType<ListView>().Any(x=>x.Items.Count>0))break;await Task.Delay(150);}
    foreach(var screen in screens){
      f.Location=new Point(screen.WorkingArea.X+40,screen.WorkingArea.Y+40);await Task.Delay(350);
      uint dpi=GetDpiForWindow(f.Handle);
      var buttons=Walk(f).Where(x=>x.GetType().Name=="SoftButton").ToArray();
      if(buttons.Length<8)throw new Exception("missing custom buttons");
      report.Add("Display DPI "+dpi+"; custom buttons="+buttons.Length);
      foreach(var button in buttons){
       CheckPaint(button,dpi,"normal");
       Invoke(button,"OnMouseEnter",EventArgs.Empty);CheckPaint(button,dpi,"hover");
       Invoke(button,"OnMouseDown",new MouseEventArgs(MouseButtons.Left,1,2,2,0));CheckPaint(button,dpi,"pressed");
       Invoke(button,"OnMouseUp",new MouseEventArgs(MouseButtons.Left,1,2,2,0));Invoke(button,"OnMouseLeave",EventArgs.Empty);
       bool enabled=button.Enabled;button.Enabled=false;CheckPaint(button,dpi,"disabled");button.Enabled=enabled;
      }
      if(!baseline){using(var bmp=new Bitmap(f.Width,f.Height)){bmp.SetResolution(dpi,dpi);f.DrawToBitmap(bmp,new Rectangle(0,0,f.Width,f.Height));bmp.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"fixed-"+dpi+".png"));}}
    }
    report.Add("Paint states checked="+total+"; uncleared-corner failures="+failures);
    Environment.ExitCode=(baseline?failures>0:failures==0)?0:1;
  }catch(Exception ex){report.Add(ex.ToString());Environment.ExitCode=2;}
  finally{File.WriteAllLines(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,baseline?"paint-baseline.txt":"paint-regression.txt"),report.ToArray());f.Close();}};
  Application.Run(f);
 }
 static void Invoke(Control c,string name,EventArgs arg){var method=c.GetType().GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic);if(method!=null)method.Invoke(c,new object[]{arg});}
 static void CheckPaint(Control c,uint dpi,string state){
  if(c.Width<8||c.Height<8)return;
  total++;
  using(var bmp=new Bitmap(c.Width,c.Height)){
   bmp.SetResolution(dpi,dpi);
   using(var g=Graphics.FromImage(bmp)){
    // Seed every pixel black: the paint event must clear all of it, independent of how the OS allocates its surface.
    g.Clear(Color.Black);
    Invoke(c,"OnPaint",new PaintEventArgs(g,c.ClientRectangle));
   }
   var corners=new[]{bmp.GetPixel(0,0),bmp.GetPixel(c.Width-1,0),bmp.GetPixel(0,c.Height-1),bmp.GetPixel(c.Width-1,c.Height-1)};
   if(corners.Any(x=>x.R<8&&x.G<8&&x.B<8)){failures++;report.Add("FAIL uncleared "+c.Text+" / "+state+" @"+dpi);}
  }
 }
 static IEnumerable<Control> Walk(Control c){yield return c;foreach(Control child in c.Controls)foreach(var d in Walk(child))yield return d;}
}