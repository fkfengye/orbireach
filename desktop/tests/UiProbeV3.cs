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
    await Wait(()=>Walk(f).OfType<Label>().Any(x=>x.Text.Contains("本地体验"))&&Walk(f).OfType<ListView>().First().Items.Count==1,"online native workstation");
    Capture(f,"01-overview.png");Check(true,"default window rendered");
    Check(Walk(f).OfType<Button>().Any(x=>x.Name=="navAssistance")&&Walk(f).OfType<Button>().Any(x=>x.Name=="navMyDevices")&&Walk(f).OfType<Button>().Any(x=>x.Name=="navUserSettings"),"ordinary navigation contains only product actions");
    Check(!Walk(f).OfType<Button>().Any(x=>x.Name=="navStatusDiagnostic"||x.Name=="navIdentityLogin"||x.Text=="证书中心"||x.Text=="本机身份"),"ordinary navigation hides deployment tools");
    bool settingsOpened=false,advancedOpened=false;
    using(var driver=new System.Windows.Forms.Timer(){Interval=100}){
     driver.Tick+=(sender,eventArgs)=>{
      var advanced=Application.OpenForms.Cast<Form>().FirstOrDefault(x=>Walk(x).Any(y=>y.Name=="advancedCertificate"));
      if(advanced!=null){advancedOpened=Walk(advanced).Any(x=>x.Name=="advancedLogin")&&Walk(advanced).Any(x=>x.Name=="advancedDiagnostic");advanced.Close();return;}
      var settings=Application.OpenForms.Cast<Form>().FirstOrDefault(x=>Walk(x).Any(y=>y.Name=="settingsAdvanced"));
      if(settings!=null){if(!settingsOpened){settingsOpened=true;Walk(settings).OfType<Button>().Single(x=>x.Name=="settingsAdvanced").PerformClick();}else{driver.Stop();settings.Close();}}
     };
     driver.Start();Walk(f).OfType<Button>().Single(x=>x.Name=="navUserSettings").PerformClick();driver.Stop();
    }
    Check(settingsOpened&&advancedOpened,"administrator tools are reachable only through advanced settings");
    var type=f.GetType();var flag=BindingFlags.Instance|BindingFlags.NonPublic;
    // Only the dedicated, disposable probe instance's in-memory group is accessed.
    var owner=(HubApi)type.GetField("api",flag).GetValue(f);
    string key=(string)type.GetField("groupKey",flag).GetValue(f);
    Check(FriendlyDeviceCode.Valid(owner.Identity.device.code)&&((Label)type.GetField("myId",flag).GetValue(f)).Text==FriendlyDeviceCode.Format(owner.Identity.device.code),"nine-digit device code displayed in native home");
    test=new HubApi(owner.BaseUri.AbsoluteUri);await test.Register(key,"测试设备 · Windows",true);
    var list=Walk(f).OfType<ListView>().First();
    await Wait(()=>list.Items.Count==2,"second synthetic test device discovered");
    var search=Walk(f).OfType<TextBox>().First(x=>x.AccessibleName=="搜索设备");
    search.Text="测试设备";await Wait(()=>list.Items.Count==1&&list.Items[0].Text.Contains("测试设备"),"device search filters actual discovery list");
    search.Text="no-match-7f5";await Wait(()=>list.Items.Count==0,"empty search returns no device");
    search.Text="";await Wait(()=>list.Items.Count==2,"clearing search restores list");
    list.Items[1].Selected=true;var target=Walk(f).OfType<TextBox>().First(x=>x.AccessibleName=="对方设备码");
    Check(FriendlyDeviceCode.Normalize(target.Text)==test.Identity.device.code,"device selection populates friendly code");
    Capture(f,"02-two-test-devices.png");f.Size=f.MinimumSize;await Task.Delay(250);
    Capture(f,"03-minimum-window.png");Check(true,"minimum window rendered");
        var connect=(Button)type.GetField("connect",flag).GetValue(f);
    target.Text="123";Check(!connect.Enabled,"incomplete device code disables connect");
    target.Text=FriendlyDeviceCode.Format(owner.Identity.device.code);Check(!connect.Enabled,"self code disables connect");
    target.Text=FriendlyDeviceCode.Format(test.Identity.device.code);Check(connect.Enabled,"valid peer code enables a single connection action");
    connect.PerformClick();
    await Wait(()=>type.GetField("active",flag).GetValue(f)!=null,"actual nine-digit connection request created");
    var outbound=(Session)type.GetField("active",flag).GetValue(f);
    Check(outbound.host==test.Identity.device.id&&outbound.state=="requested","friendly code maps to exact peer and waits for consent");
    await test.Decide(outbound.id,false);
    await Wait(()=>type.GetField("active",flag).GetValue(f)==null,"peer decline ends pending connection");
    var request=await test.Request(owner.Identity.device.code);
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