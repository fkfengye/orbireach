#define TRACE
using System;
using System.Diagnostics;
using System.Web.Script.Serialization;

namespace RemoteLink
{
    // 诊断组件只接受固定阶段/原因及异常类型，不记录凭证、地址、设备码或原始异常消息。
    internal sealed class ClientDiagnostics
    {
        private readonly string component;
        private readonly Action<string> sink;
        private readonly Stopwatch elapsed = Stopwatch.StartNew();

        internal string TraceId { get; private set; }
        internal string LastSinkFailure { get; private set; }

        internal ClientDiagnostics(string component, Action<string> sink = null)
        {
            this.component = component;
            this.sink = sink ?? WriteTrace;
            TraceId = Guid.NewGuid().ToString("N");
        }

        internal void Report(string stage, string reason, Exception failure = null)
        {
            try
            {
                var record = new JavaScriptSerializer().Serialize(new
                {
                    traceId = TraceId,
                    component,
                    stage,
                    reason,
                    elapsedMs = elapsed.ElapsedMilliseconds,
                    errorType = failure == null ? null : failure.GetType().Name
                });
                sink(record);
            }
            catch (Exception diagnosticFailure)
            {
                // 诊断输出失败绝不能阻塞授权停止、窗口关闭等关键资源释放路径。
                LastSinkFailure = diagnosticFailure.GetType().Name;
            }
        }

        private static void WriteTrace(string record)
        {
            Trace.WriteLine(record);
        }
    }
}
