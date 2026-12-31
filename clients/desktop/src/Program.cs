using System;
using System.Windows.Forms;
namespace RemoteLink {
 internal static class Program {
  [STAThread] static void Main(string[] args){
   Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
   Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
   var diagnostics = new ClientDiagnostics("application");
   try
   {
    FriendlyDeviceCode.CheckRuntime();
    RustSessionBudget.CheckRuntime();
    RustSessionObservation.CheckRuntime();
   }
   catch (Exception failure)
   {
    diagnostics.Report("startup", "shared_core_unavailable", failure);
    MessageBox.Show("客户端组件缺失或不兼容，请重新解压完整安装包。诊断编号 "
        + diagnostics.TraceId.Substring(0, 8) + "。", "OrbiReach");
    Environment.ExitCode = 1;
    return;
   }
   Application.ThreadException += (s, e) => {
    diagnostics.Report("ui", "unhandled_exception", e.Exception);
    MessageBox.Show("客户端出现异常，请重试。（诊断号 " + diagnostics.TraceId.Substring(0, 8) + "）", "RemoteLink");
   };
   if(args.Length==2&&args[0]=="--self-test"){Application.Run(new SelfTest(args[1]));return;}
   Application.Run(new MainForm());
  }
 }
}