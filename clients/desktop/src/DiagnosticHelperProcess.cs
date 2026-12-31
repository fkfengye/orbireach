using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace RemoteLink
{
    // 诊断调用在已有后台工作线程执行；复用有界 I/O 和唯一子进程回收。
    internal static class DiagnosticHelperProcess
    {
        internal static T Run<T>(string helper, string arguments, ClientDiagnostics diagnostics,
            CancellationToken token, Func<LocalLabProcess, T> exchange, int exitLimit = 3000)
        {
            token.ThrowIfCancellationRequested();
            if (!File.Exists(helper)) throw new FileNotFoundException("Diagnostic helper unavailable");
            var info = new ProcessStartInfo(helper, arguments)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                WorkingDirectory = Path.GetDirectoryName(helper)
            };
            var process = LocalLabProcess.Start(info, diagnostics, token);
            bool completed = false;
            T result;
            try
            {
                result = exchange(process);
                process.RequireCleanExit(exitLimit).GetAwaiter().GetResult();
                token.ThrowIfCancellationRequested();
                completed = true;
            }
            finally
            {
                bool clean = process.CloseAsync().GetAwaiter().GetResult();
                if (completed && !clean) throw new IOException("Diagnostic cleanup unconfirmed");
            }
            token.ThrowIfCancellationRequested();
            return result;
        }

        internal static void Send(LocalLabProcess process, string request, int lengthLimit = 16384)
        {
            process.WriteLine(request, lengthLimit).GetAwaiter().GetResult();
            process.CloseInput().GetAwaiter().GetResult();
        }
    }
}
