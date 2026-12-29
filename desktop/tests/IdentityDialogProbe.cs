using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using RemoteLink;
internal static class IdentityDialogProbe {
 sealed class Store:ILocalIdentityStore {
  public int Reads,Creates;
  public bool FailRead,FailCreate;
  public LocalDeviceIdentity Value,Fixture;
  public LocalDeviceIdentity Read(){Reads++;if(FailRead)throw new Exception("test");return Value;}
  public LocalDeviceIdentity CreateExplicit(){Creates++;if(FailCreate)throw new Exception("test");return Value=Fixture;}
 }
 static readonly List<string> report=new List<string>();
 static void Check(bool ok,string message){if(!ok)throw new Exception(message);report.Add("PASS "+message);}
 static T Get<T>(IdentityDialog f,string name) where T:Control {return (T)f.Controls.Find(name,true).Single();}
 static void Show(IdentityDialog f){f.ShowInTaskbar=false;f.StartPosition=FormStartPosition.Manual;f.Location=new Point(-1800,-1800);f.Opacity=0;f.Show();Application.DoEvents();}
 [STAThread] static int Main(string[] args){
  Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
  try{
   var fixture=new LocalDeviceIdentity(File.ReadAllBytes(args[1]));
   var store=new Store(){Fixture=fixture};
   using(var f=new IdentityDialog(store)){
    Show(f);
    var create=Get<Button>(f,"identityCreate");var copy=Get<Button>(f,"identityCopy");var fp=Get<TextBox>(f,"identityFingerprint");
    Check(store.Reads==1&&store.Creates==0&&create.Enabled&&!copy.Enabled,"opening dialog reads without creating an identity");
    create.PerformClick();Application.DoEvents();
    Check(store.Creates==1&&!create.Enabled&&copy.Enabled,"only explicit Create enables public fingerprint copy");
    Check(fp.ReadOnly&&fp.Text.Replace(Environment.NewLine,"")==fixture.Fingerprint,"complete fingerprint is visible and read only");
    Check(Get<Label>(f,"identityState").Text.Contains("未绑定"),"identity is clearly not paired");
    Check(f.Controls.Cast<Control>().All(c=>c.Left>=0&&c.Top>=0&&c.Right<=f.ClientSize.Width&&c.Bottom<=f.ClientSize.Height),"all dialog controls fit at current DPI "+f.DeviceDpi);
    using(var bmp=new Bitmap(f.Width,f.Height)){bmp.SetResolution(f.DeviceDpi,f.DeviceDpi);f.DrawToBitmap(bmp,new Rectangle(0,0,f.Width,f.Height));bmp.Save(args[2]);}
    f.Close();
   }
   using(var f=new IdentityDialog(store)){Show(f);Check(store.Creates==1&&!Get<Button>(f,"identityCreate").Enabled&&Get<Button>(f,"identityCopy").Enabled,"reopening keeps identity without recreation");f.Close();}
   var unreadable=new Store(){Fixture=fixture,FailRead=true};
   using(var f=new IdentityDialog(unreadable)){Show(f);Check(unreadable.Creates==0&&!Get<Button>(f,"identityCreate").Enabled&&!Get<Button>(f,"identityCopy").Enabled,"storage read failure disables creation and copy");f.Close();}
   var unwritable=new Store(){Fixture=fixture,FailCreate=true};
   using(var f=new IdentityDialog(unwritable)){Show(f);Get<Button>(f,"identityCreate").PerformClick();Check(unwritable.Creates==1&&!Get<Button>(f,"identityCreate").Enabled&&!Get<Button>(f,"identityCopy").Enabled,"creation failure fails closed");f.Close();}
   return 0;
  }catch(Exception e){report.Add("FAIL "+e);return 1;}
  finally{File.WriteAllLines(args[0],report.ToArray());}
 }
}
