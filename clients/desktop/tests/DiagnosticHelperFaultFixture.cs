using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

internal static class DiagnosticHelperFaultFixture {
 static int Main(string[] args){
  File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"fixture-pid.txt"),
   Process.GetCurrentProcess().Id.ToString());
  Console.ReadLine();
  for(int i=0;i<512;i++)Console.Error.WriteLine("private-fixture-sentinel:"+new string('x',512));
  Console.Error.Flush();
  if(args.Length==0||args[0]=="--status-diagnostic"){
   Console.Write(new string('x',17000));
   Console.Out.Flush();
  }
  Thread.Sleep(15000);return 2;
 }
}
