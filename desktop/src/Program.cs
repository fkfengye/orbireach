using System;
using System.Windows.Forms;
namespace RemoteLink {
 internal static class Program {
  [STAThread] static void Main(string[] args){
   Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
   Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
   Application.ThreadException+=(s,e)=>MessageBox.Show("客户端错误："+e.Exception.Message,"RemoteLink");
   if(args.Length==2&&args[0]=="--self-test"){Application.Run(new SelfTest(args[1]));return;}
   Application.Run(new MainForm());
  }
 }
}