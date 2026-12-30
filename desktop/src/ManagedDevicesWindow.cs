using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RemoteLink {
 internal static class ManagedDevicesWindow {
  // User has opened My Devices. No configuration dialogs, silent key creation,
  // signing-server trust changes, fallback or automatic screen permissions.
  internal static void Show(Form owner,ManagedDeviceProfile profile,Func<Task> leavePreview,ILocalIdentityStore store,LocalIdentityLogin login=null,ICertificateInspector inspector=null){
   login=login??new LocalIdentityLogin();inspector=inspector??new LocalCertificateInspector();
   var c=new CancellationTokenSource();var token=c.Token;
   bool connected=false;long last=0;Task running=null;
   using(var f=new DeviceDirectoryDialog(cmd=>connected&&!token.IsCancellationRequested&&login.Queue(cmd),null,()=>{connected=false;c.Cancel();}))
   using(var watchdog=new System.Windows.Forms.Timer(){Interval=200}){
    f.SetConnecting();
    watchdog.Tick+=(s,e)=>{if(connected&&(Stopwatch.GetTimestamp()-last)/(double)Stopwatch.Frequency>4){connected=false;f.UpdateDirectory(null);c.Cancel();}};
    f.FormClosing+=(s,e)=>{connected=false;c.Cancel();watchdog.Stop();};
    Func<Task> execute=async()=>{
     try{
      var trust=profile.Service();var cert=profile.Certificate();
      await Task.Run(()=>{
       var local=store.Read();var parsed=inspector.Inspect("certificate",cert);
       if(local==null||local.Fingerprint!=profile.fingerprint||parsed.identityFingerprint!=profile.fingerprint||DateTimeOffset.UtcNow<parsed.Start||DateTimeOffset.UtcNow>=parsed.End)throw new InvalidOperationException();
      },token);
      token.ThrowIfCancellationRequested();await leavePreview();token.ThrowIfCancellationRequested();
      await login.Run(trust,cert,profile.fingerprint,token,(receipt,tick)=>{
       try{f.BeginInvoke(new Action(()=>{if(token.IsCancellationRequested||f.IsDisposed)return;var age=(Stopwatch.GetTimestamp()-tick)/(double)Stopwatch.Frequency;if(age<0||age>4){c.Cancel();return;}connected=true;last=tick;f.UpdateDirectory(receipt.directory,tick);}));}catch(InvalidOperationException){}
      }).ConfigureAwait(false);
     }catch(Exception){}
     try{f.BeginInvoke(new Action(()=>{if(f.IsDisposed)return;connected=false;f.UpdateDirectory(null);}));}catch(InvalidOperationException){}
    };
    f.Shown+=(s,e)=>running=execute();
    watchdog.Start();f.ShowDialog(owner);c.Cancel();
    if(running!=null)running.ContinueWith(t=>c.Dispose());else c.Dispose();
   }
  }
 }
}
