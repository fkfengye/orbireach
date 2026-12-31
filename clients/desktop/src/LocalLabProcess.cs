using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace RemoteLink
{
    // 仅拥有调用方启动的本地实验子进程，所有阻塞 I/O、等待及回收均在后台进行。
    internal sealed class LocalLabProcess : IDisposable
    {
        private const int IoLimit = 5000;
        private const int ExitLimit = 3000;
        private const int CleanupLimit = 1000;
        private const int LineLimit = 16384;
        private readonly Process child;
        private readonly StreamWriter input;
        private readonly StreamReader output;
        private readonly StreamReader error;
        private readonly ClientDiagnostics diagnostics;
        private readonly CancellationTokenSource lifetime;
        private readonly CancellationToken token;
        private readonly object sync = new object();
        private readonly List<Task> pending = new List<Task>();
        private Task<bool> cleanup;

        private LocalLabProcess(Process child, ClientDiagnostics diagnostics, CancellationToken cancellation)
        {
            this.child = child;
            this.diagnostics = diagnostics;
            lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            token = lifetime.Token;
            input = child.StandardInput;
            input.AutoFlush = true;
            output = child.StandardOutput;
            error = child.StandardError;
            Track(Task.Run(() => Drain(error)), "stderr_drain");
        }

        internal static LocalLabProcess Start(ProcessStartInfo info, ClientDiagnostics diagnostics,
            CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            var process = Process.Start(info);
            if (process == null) throw new IOException("Local lab unavailable");
            try { return new LocalLabProcess(process, diagnostics, cancellation); }
            catch (Exception failure)
            {
                diagnostics.Report("lab_process", "start_failed", failure);
                ConfirmExit(process, diagnostics);
                Release(process, diagnostics);
                throw;
            }
        }

        private static void Drain(StreamReader stream)
        {
            // 固定缓冲、丢弃原文；避免子进程因 stderr 管道满而阻塞。
            var buffer = new char[512];
            while (stream.Read(buffer, 0, buffer.Length) != 0) { }
        }

        private void Track(Task task, string reason)
        {
            pending.Add(task);
            task.ContinueWith(failed => diagnostics.Report("lab_io", reason, failed.Exception.GetBaseException()),
                CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        }

        private async Task<T> Timed<T>(Func<T> action, int limit, string reason)
        {
            Task<T> work;
            lock (sync)
            {
                token.ThrowIfCancellationRequested();
                if (cleanup != null) throw new ObjectDisposedException("Local lab process");
                work = Task.Run(action);
                Track(work, reason);
            }

            Task completed = await Task.WhenAny(work, Task.Delay(limit, token)).ConfigureAwait(false);
            if (completed != work)
            {
                token.ThrowIfCancellationRequested();
                diagnostics.Report("lab_io", reason + "_timeout");
                throw new TimeoutException("Local lab operation timed out");
            }

            T result = await work.ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return result;
        }

        internal Task WriteLine(string value, int maxLength = LineLimit)
        {
            if (maxLength <= 0 || maxLength > 32768) throw new ArgumentOutOfRangeException("maxLength");
            if (String.IsNullOrEmpty(value) || value.Length > maxLength)
                throw new InvalidDataException("Invalid lab request");
            return Timed(() => { input.WriteLine(value); return true; }, IoLimit, "write");
        }

        internal Task CloseInput()
        {
            return Timed(() => { input.Close(); return true; }, IoLimit, "close_input");
        }

        private string ReadBoundedLine()
        {
            var line = new StringBuilder(512);
            int value;
            while ((value = output.Read()) != -1 && value != '\n')
            {
                if (line.Length >= LineLimit) throw new InvalidDataException("Lab reply too large");
                line.Append((char)value);
            }
            if (line.Length > 0 && line[line.Length - 1] == '\r') line.Length--;
            if (line.Length == 0) throw new InvalidDataException("Empty lab reply");
            return line.ToString();
        }

        internal Task<string> ReadLine(int timeout = IoLimit)
        {
            return Timed(ReadBoundedLine, timeout, "read");
        }

        private string ReadBoundedOutput(int limit)
        {
            var value = new StringBuilder(512);
            int next;
            while ((next = output.Read()) != -1)
            {
                if (value.Length >= limit) throw new InvalidDataException("Helper output too large");
                value.Append((char)next);
            }
            if (value.Length == 0) throw new InvalidDataException("Empty helper output");
            return value.ToString();
        }

        internal Task<string> ReadOutput(int limit, int timeout)
        {
            if (limit <= 0 || limit > LineLimit) throw new ArgumentOutOfRangeException("limit");
            return Timed(() => ReadBoundedOutput(limit), timeout, "read_output");
        }

        internal async Task RequireCleanExit(int exitLimit = ExitLimit)
        {
            int code = await Timed(() =>
            {
                if (!child.WaitForExit(exitLimit))
                {
                    diagnostics.Report("lab_process", "exit_timeout");
                    throw new TimeoutException("Local lab did not exit");
                }
                return child.ExitCode;
            }, exitLimit + CleanupLimit, "wait_exit").ConfigureAwait(false);
            if (code != 0) throw new InvalidDataException("Local lab failed");
        }

        internal int ProcessId { get { return child.Id; } }

        internal Task<bool> CloseAsync()
        {
            lock (sync)
            {
                if (cleanup != null) return cleanup;
                lifetime.Cancel();
                Task[] operations = pending.ToArray();
                cleanup = Task.Run(() => Cleanup(operations));
                return cleanup;
            }
        }

        private bool Cleanup(Task[] operations)
        {
            bool exited = ConfirmExit(child, diagnostics);
            bool completed = AwaitOperations(operations);
            bool clean = completed && operations.All(task => task.Status == TaskStatus.RanToCompletion);
            // 确认退出与 I/O 完成后关闭已访问的管道句柄，不在 UI 线程阻塞。
            if (completed && exited)
            {
                clean = Release(input, diagnostics) && clean;
                clean = Release(output, diagnostics) && clean;
                clean = Release(error, diagnostics) && clean;
            }
            bool released = Release(child, diagnostics);
            lifetime.Dispose();
            return exited && clean && released;
        }

        private bool AwaitOperations(Task[] operations)
        {
            try
            {
                if (Task.WaitAll(operations, CleanupLimit)) return true;
                diagnostics.Report("lab_process", "io_completion_unconfirmed");
                return false;
            }
            catch (AggregateException failure)
            {
                diagnostics.Report("lab_process", "io_ended_with_failure", failure);
                bool allCompleted = operations.All(task => task.IsCompleted);
                if (!allCompleted) diagnostics.Report("lab_process", "io_completion_unconfirmed");
                return allCompleted;
            }
        }

        private static bool ConfirmExit(Process process, ClientDiagnostics diagnostics)
        {
            try
            {
                if (!process.HasExited) process.Kill();
            }
            catch (Exception failure) { diagnostics.Report("lab_process", "terminate_failed", failure); }

            bool exited = false;
            try { exited = process.WaitForExit(CleanupLimit); }
            catch (Exception failure) { diagnostics.Report("lab_process", "exit_check_failed", failure); }
            diagnostics.Report("lab_process", exited ? "exit_confirmed" : "exit_unconfirmed");
            return exited;
        }

        private static bool Release(IDisposable resource, ClientDiagnostics diagnostics)
        {
            try { resource.Dispose(); return true; }
            catch (Exception failure)
            {
                diagnostics.Report("lab_process", "release_failed", failure);
                return false;
            }
        }

        public void Dispose()
        {
            // 唯一清理任务自身记录失败并可由用例等待；窗口关闭不等候阻塞 I/O。
            CloseAsync();
        }
    }
}
