using System;
using System.Threading;
using System.Runtime.ExceptionServices;
using System.Threading.Tasks;

namespace RemoteLink
{
    // 一次性实验用例仅复用本地协议；显式审批仍由窗口提供。
    internal sealed class CertificateLabWorkflow : IDisposable
    {
        private readonly Func<string, byte[], Task<CertificateCenterDocument>> inspect;
        private readonly Func<byte[], string, string, CancellationToken, Task<LocalEnrollmentLabSession>> begin;
        private LocalEnrollmentLabSession active;
        private CancellationTokenSource cancellation;
        private bool running;
        private bool disposed;

        internal CertificateLabWorkflow(Func<string, byte[], Task<CertificateCenterDocument>> inspect,
            ClientDiagnostics diagnostics = null,
            Func<byte[], string, string, CancellationToken, Task<LocalEnrollmentLabSession>> begin = null)
        {
            this.inspect = inspect;
            var reporter = diagnostics ?? new ClientDiagnostics("certificate_lab");
            this.begin = begin ?? ((csr, digest, fingerprint, token) =>
                LocalEnrollmentLabSession.Begin(csr, digest, fingerprint, reporter, token));
        }

        internal async Task<CertificateCenterDocument> Run(CertificateCenterDocument request,
            Func<LocalEnrollmentLabSession, bool> confirm)
        {
            if (disposed || running || request == null || request.Kind != "csr" || confirm == null)
                throw new InvalidOperationException("Local lab not available");

            running = true;
            cancellation = new CancellationTokenSource();
            CertificateCenterDocument result = null;
            ExceptionDispatchInfo failure = null;
            try { result = await RunCore(request, confirm); }
            catch (Exception error) { failure = ExceptionDispatchInfo.Capture(error); }

            // .NET Framework 编译器不支持 catch/finally 中的 await，保留原异常后异步收尾。
            try
            {
                if (active != null) await active.CloseAsync();
            }
            finally
            {
                active = null;
                cancellation.Dispose();
                cancellation = null;
                running = false;
            }
            if (failure != null) failure.Throw();
            return disposed ? null : result;
        }

        private async Task<CertificateCenterDocument> RunCore(CertificateCenterDocument request,
            Func<LocalEnrollmentLabSession, bool> confirm)
        {
            active = await begin(request.PublicDer(), request.DocumentFingerprint,
                request.IdentityFingerprint, cancellation.Token);
            if (disposed) return null;
            bool approved = confirm(active);
            if (disposed) return null;
            byte[] certificate = await active.Decide(approved);
            if (disposed || !approved) return null;
            if (certificate == null) throw new InvalidOperationException("No issued certificate");
            var issued = await inspect("certificate", certificate);
            if (disposed) return null;
            if (issued == null || issued.IdentityFingerprint != request.IdentityFingerprint)
                throw new InvalidOperationException("Certificate key mismatch");
            return issued;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (cancellation != null) cancellation.Cancel();
            if (active != null) active.Dispose();
        }
    }
}
