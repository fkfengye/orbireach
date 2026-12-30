using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Forms;
using RemoteLink;
class UiProbeV3 {
 static readonly List<string> report=new List<string>();
 [STAThread] static void Main(){
  Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
  var f=new MainForm();f.ShowInTaskbar=false;f.StartPosition=FormStartPosition.Manual;f.Location=new Point(-2000,-2000);
  f.Shown+=async(s,e)=>{HubApi test=null;
   try{
    await Wait(()=>Walk(f).OfType<Label>().Any(x=>x.Text.Contains("已连接设备组"))&&Walk(f).OfType<ListView>().First().Items.Count==1,"online native workstation");
    Capture(f,"01-overview.png");Check(true,"default window rendered");
    Check(Walk(f).OfType<Button>().Any(x=>x.Text=="本机身份"),"native local identity navigation is visible");
    Check(Walk(f).OfType<Button>().Any(x=>x.Text=="证书中心"),"native certificate center navigation is visible");
    bool centerOpened=false;
    using(var dialogTimer=new System.Windows.Forms.Timer(){Interval=100}){
     dialogTimer.Tick+=(sender,eventArgs)=>{
      var center=Application.OpenForms.Cast<Form>().FirstOrDefault(x=>x.Text=="证书中心 · OrbiReach");
      if(center!=null){centerOpened=Walk(center).Any(x=>x.Name=="certificateOpenCsr")&&Walk(center).Any(x=>x.Name=="certificateOpenCert");dialogTimer.Stop();center.Close();}
     };
     dialogTimer.Start();Walk(f).OfType<Button>().Single(x=>x.Text=="证书中心").PerformClick();dialogTimer.Stop();
    }
    Check(centerOpened,"actual native sidebar opens certificate center");

    bool statusOpened=false;
    using(var diagnosticTimer=new System.Windows.Forms.Timer(){Interval=100}){
     diagnosticTimer.Tick+=(sender,eventArgs)=>{
      var dialog=Application.OpenForms.Cast<Form>().FirstOrDefault(x=>Walk(x).Any(y=>y.Name=="statusDiagnosticStart"));
      if(dialog!=null){statusOpened=Walk(dialog).OfType<Button>().Any(x=>x.Name=="statusDiagnosticStart"&&!x.Enabled);diagnosticTimer.Stop();dialog.Close();}
     };
     diagnosticTimer.Start();Walk(f).OfType<Button>().Single(x=>x.Name=="navStatusDiagnostic").PerformClick();diagnosticTimer.Stop();
    }
    Check(statusOpened,"actual native sidebar opens consent-gated status diagnostic without starting it");

    bool secureLoginOpened=false;
    using(var loginTimer=new System.Windows.Forms.Timer(){Interval=100}){
     loginTimer.Tick+=(sender,eventArgs)=>{
      var login=Application.OpenForms.Cast<Form>().FirstOrDefault(x=>Walk(x).Any(y=>y.Name=="identityLoginStart"));
      if(login!=null){secureLoginOpened=Walk(login).OfType<Button>().Any(x=>x.Name=="identityLoginStart"&&!x.Enabled);loginTimer.Stop();login.Close();}
     };
     loginTimer.Start();Walk(f).OfType<Button>().Single(x=>x.Name=="navIdentityLogin").PerformClick();loginTimer.Stop();
    }
    Check(secureLoginOpened,"normal sidebar opens safe login without selecting or using local credentials");

    bool trustConfigOpened=false;
    using(var groupTimer=new System.Windows.Forms.Timer(){Interval=100}){
     groupTimer.Tick+=(sender,eventArgs)=>{
      var group=Application.OpenForms.Cast<Form>().FirstOrDefault(x=>Walk(x).Any(y=>y.Name=="groupServiceTrust"));
      if(group==null)return;
      groupTimer.Stop();
      using(var trustTimer=new System.Windows.Forms.Timer(){Interval=100}){
       trustTimer.Tick+=(ss,ee)=>{
        var trust=Application.OpenForms.Cast<Form>().FirstOrDefault(x=>Walk(x).Any(y=>y.Name=="serviceVerify"));
        if(trust!=null){trustConfigOpened=Walk(trust).OfType<Button>().Any(x=>x.Name=="serviceVerify"&&!x.Enabled);trustTimer.Stop();trust.Close();}
       };
       trustTimer.Start();Walk(group).OfType<Button>().Single(x=>x.Name=="groupServiceTrust").PerformClick();trustTimer.Stop();
      }
      group.Close();
     };
     groupTimer.Start();Walk(f).OfType<Button>().Single(x=>x.Text=="设备组 / 设置").PerformClick();groupTimer.Stop();
    }
    Check(trustConfigOpened,"actual group settings opens service configuration without automatic verification");

    var type=f.GetType();var flag=BindingFlags.Instance|BindingFlags.NonPublic;
    // Only the dedicated, disposable probe instance's in-memory group is accessed.
    var owner=(HubApi)type.GetField("api",flag).GetValue(f);
    string key=(string)type.GetField("groupKey",flag).GetValue(f);
    test=new HubApi(owner.BaseUri.AbsoluteUri);await test.Register(key,"测试设备 · Windows",true);
    var list=Walk(f).OfType<ListView>().First();
    await Wait(()=>list.Items.Count==2,"second synthetic test device discovered");
    var search=Walk(f).OfType<TextBox>().First(x=>x.AccessibleName=="搜索设备");
    search.Text="测试设备";await Wait(()=>list.Items.Count==1&&list.Items[0].Text.Contains("测试设备"),"device search filters actual discovery list");
    search.Text="no-match-7f5";await Wait(()=>list.Items.Count==0,"empty search returns no device");
    search.Text="";await Wait(()=>list.Items.Count==2,"clearing search restores list");
    list.Items[1].Selected=true;var target=Walk(f).OfType<TextBox>().First(x=>x.AccessibleName=="远程设备识别码");
    Check(target.Text==test.Identity.device.id,"device selection populates full ID");
    Capture(f,"02-two-test-devices.png");f.Size=f.MinimumSize;await Task.Delay(250);
    Capture(f,"03-minimum-window.png");Check(true,"minimum window rendered");
    var request=await test.Request(owner.Identity.device.id);
    await Wait(()=>{var current=(Session)type.GetField("active",flag).GetValue(f);return current!=null&&current.id==request.id;},"native invitation visible with local authorization lease");
    Walk(f).OfType<Button>().Single(x=>x.Text=="拒绝").PerformClick();
    await Wait(()=>type.GetField("active",flag).GetValue(f)==null,"local decline clears invitation immediately");
    bool ended=false;
    for(int n=0;n<20&&!ended;n++){
     ended=(await test.Poll()).sessions.Any(x=>x.id==request.id&&x.state=="closed");if(!ended)await Task.Delay(150);
    }
    Check(ended,"local decline closes the exact test request");
    await Task.Delay(1200);Check(type.GetField("active",flag).GetValue(f)==null,"closed invitation does not reappear on later polls");

    await (Task)type.GetMethod("LeavePreviewForLogin",flag).Invoke(f,null);
    Check(type.GetField("api",flag).GetValue(f)==null&&type.GetField("groupKey",flag).GetValue(f)==null&&list.Items.Count==0,"secure login transition releases preview without automatic fallback");
    await Task.Delay(1000);
    Check(type.GetField("api",flag).GetValue(f)==null&&list.Items.Count==0,"temporary group remains disconnected after explicit transition");

    Environment.ExitCode=0;
   }catch(Exception ex){report.Add("FAIL "+ex.ToString());Environment.ExitCode=1;}
   finally{if(test!=null)test.Dispose();File.WriteAllLines(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ui-v3-results.txt"),report.ToArray());f.Close();}
  };Application.Run(f);
 }
 static void Capture(Form f,string file){using(var bmp=new Bitmap(f.Width,f.Height)){f.DrawToBitmap(bmp,new Rectangle(0,0,f.Width,f.Height));bmp.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,file));}}
 static void Check(bool b,string text){if(!b)throw new Exception(text);report.Add("PASS "+text);}
 static async Task Wait(Func<bool> p,string text){for(int i=0;i<30;i++){if(p()){Check(true,text);return;}await Task.Delay(200);}throw new Exception(text);}
 static IEnumerable<Control> Walk(Control c){yield return c;foreach(Control child in c.Controls)foreach(var d in Walk(child))yield return d;}
}