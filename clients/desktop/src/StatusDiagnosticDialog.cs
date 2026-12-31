using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RemoteLink {
 internal sealed class StatusDiagnosticDialog:Form {
  readonly Func<CancellationToken,Task<string>> execute;
  readonly ClientDiagnostics diagnostics;
  readonly StatusDiagnosticView view;
  CancellationTokenSource running;

  internal bool Busy{get{return running!=null;}}
  internal bool Succeeded{get;private set;}

  public StatusDiagnosticDialog(LocalStatusDiagnostic diagnostic=null,
   Func<CancellationToken,Task<string>> testRun=null,ClientDiagnostics diagnostics=null){
   execute=testRun??(diagnostic??new LocalStatusDiagnostic()).Run;
   this.diagnostics=diagnostics??new ClientDiagnostics("status_dialog");
   SuspendLayout();
   view=new StatusDiagnosticView(this);
   BindEvents();
   ResumeLayout(true);
  }

  void BindEvents(){
   view.Consent.CheckedChanged+=(s,e)=>view.Start.Enabled=view.Consent.Checked&&!Busy;
   view.Start.Click+=async(s,e)=>await Run();
   view.Close.Click+=(s,e)=>{if(Busy)Cancel();else Close();};
   FormClosing+=(s,e)=>{if(Busy){e.Cancel=true;Cancel();}};
  }

  void Cancel(){
   running.Cancel();
   view.Close.Enabled=false;
  }

  async Task Run(){
   if(Busy||!view.Consent.Checked)return;
   var cancellation=new CancellationTokenSource();
   running=cancellation;Succeeded=false;
   view.Begin();
   string protocol=await DiagnosticOperation.Run(execute,cancellation.Token,diagnostics).ConfigureAwait(false);
   // 完成必须回到 UI 线程；不能因内层异步调度或日志异常停在 Busy 状态。
   try{BeginInvoke(new Action(()=>Finish(cancellation,protocol)));}
   catch(InvalidOperationException error){
    diagnostics.Report("diagnostic","ui_completion_failed",error);
    cancellation.Dispose();
   }
  }

  void Finish(CancellationTokenSource cancellation,string protocol){
   if(IsDisposed||Disposing){cancellation.Dispose();return;}
   Succeeded=protocol=="TLS 1.3"&&!cancellation.IsCancellationRequested;
   view.Finish(protocol,Succeeded,cancellation.IsCancellationRequested);
   running=null;
   cancellation.Dispose();
  }
 }
}
