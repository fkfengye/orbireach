using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RemoteLink {
 // 服务预检仅保存明确应用的公共配置，不是登录或会话许可。
 internal sealed class ServiceTrustDialog:Form {
  readonly Func<TrustedServiceProfile,CancellationToken,Task<ServiceTrustResult>> execute;
  readonly ClientDiagnostics diagnostics;
  readonly Func<byte[]> chooseRoot;
  readonly ServiceTrustView view;
  byte[] root;
  TrustedServiceProfile checkedProfile;
  CancellationTokenSource running;

  internal bool Busy{get{return running!=null;}}
  internal TrustedServiceProfile SelectedProfile{get;private set;}

  public ServiceTrustDialog(TrustedServiceProfile initial=null,LocalServiceTrust verifier=null,
   Func<byte[]> chooser=null,Func<TrustedServiceProfile,CancellationToken,Task<ServiceTrustResult>> testRun=null,
   ClientDiagnostics diagnostics=null){
   execute=testRun??(verifier??new LocalServiceTrust()).Verify;
   chooseRoot=chooser??SelectRoot;
   this.diagnostics=diagnostics??new ClientDiagnostics("service_dialog");
   SuspendLayout();
   view=new ServiceTrustView(this);
   if(initial!=null){
    view.SetProfile(initial);root=initial.RootDER();view.DisplayRoot(root);
   }
   BindEvents();
   ResumeLayout(true);Reset();
  }

  void BindEvents(){
   view.Route.TextChanged+=(s,e)=>Reset();
   view.Port.TextChanged+=(s,e)=>Reset();
   view.Name.TextChanged+=(s,e)=>Reset();
   view.Choose.Click+=(s,e)=>ChooseRoot();
   view.Verify.Click+=async(s,e)=>await Run();
   view.Apply.Click+=(s,e)=>Apply();
   view.Close.Click+=(s,e)=>{if(Busy)Cancel();else Close();};
   FormClosing+=(s,e)=>{if(Busy){e.Cancel=true;Cancel();}};
  }

  void ChooseRoot(){
   if(Busy)return;
   try{
    var selected=chooseRoot();
    if(selected==null)return;
    root=(byte[])selected.Clone();
    view.DisplayRoot(root);
    Reset();
   }catch(Exception error){
    diagnostics.Report("profile","root_read_failed",error);
    root=null;view.DisplayRoot(root);Reset();view.RootFailed();
   }
  }

  byte[] SelectRoot(){
   using(var dialog=new OpenFileDialog(){
    Title="选择已独立核验的 CA 公共证书",Filter="DER CA 证书 (*.cer;*.der)|*.cer;*.der",
    CheckFileExists=true,Multiselect=false,RestoreDirectory=true
   }){
    return dialog.ShowDialog(this)==DialogResult.OK
     ?LocalCertificateInspector.ReadSelectedFile(dialog.FileName,"certificate"):null;
   }
  }

  bool TryReadProfile(out TrustedServiceProfile profile){
   profile=null;
   int port;
   if(!Int32.TryParse(view.Port.Text.Trim(),out port))return false;
   try{
    profile=new TrustedServiceProfile(view.Route.Text.Trim(),port,view.Name.Text.Trim(),root);
    return true;
   }catch(ArgumentException){
    // 输入尚未填完整是正常 UI 状态，不记录公共配置或逐键诊断。
    return false;
   }
  }

  void Reset(){
   if(Busy)return;
   checkedProfile=null;
   TrustedServiceProfile unused;
   view.Reset(TryReadProfile(out unused));
  }

  void Cancel(){
   running.Cancel();
   view.Close.Enabled=false;
  }

  void Apply(){
   if(Busy||checkedProfile==null)return;
   SelectedProfile=checkedProfile;DialogResult=DialogResult.OK;Close();
  }

  async Task Run(){
   if(Busy)return;
   TrustedServiceProfile profile;
   if(!TryReadProfile(out profile)){Reset();return;}
   checkedProfile=null;
   var cancellation=new CancellationTokenSource();
   running=cancellation;
   view.Begin();
   var receipt=await DiagnosticOperation.Run(t=>execute(profile,t),cancellation.Token,diagnostics).ConfigureAwait(false);
   try{BeginInvoke(new Action(()=>Finish(profile,cancellation,receipt)));}
   catch(InvalidOperationException error){
    diagnostics.Report("diagnostic","ui_completion_failed",error);
    cancellation.Dispose();
   }
  }

  void Finish(TrustedServiceProfile profile,CancellationTokenSource cancellation,ServiceTrustResult receipt){
   if(IsDisposed||Disposing){cancellation.Dispose();return;}
   checkedProfile=null;
   if(!cancellation.IsCancellationRequested&&receipt!=null&&receipt.Verified)checkedProfile=profile;
   view.Finish(receipt,checkedProfile!=null,cancellation.IsCancellationRequested);
   running=null;
   cancellation.Dispose();
  }
 }
}
