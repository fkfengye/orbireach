using System;
using System.Threading;
using System.Threading.Tasks;

namespace RemoteLink
{
    internal static class DiagnosticOperation
    {
        // 取消是用户决定，而非服务身份错误；异常只记录固定原因及类型。
        internal static async Task<T> Run<T>(Func<CancellationToken, Task<T>> operation,
            CancellationToken token, ClientDiagnostics diagnostics)
        {
            try
            {
                T result = await operation(token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                return result;
            }
            catch (OperationCanceledException error)
            {
                if (token.IsCancellationRequested) diagnostics.Report("diagnostic", "cancelled");
                else diagnostics.Report("diagnostic", "helper_failed", error);
                return default(T);
            }
            catch (Exception error)
            {
                if (token.IsCancellationRequested) diagnostics.Report("diagnostic", "cancelled");
                else diagnostics.Report("diagnostic", "helper_failed", error);
                return default(T);
            }
        }
    }
}
