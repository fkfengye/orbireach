using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace RemoteLink
{
    // 前台一次性实验协议。真实的本地子进程由独立的 LocalLabProcess 管理。
    internal sealed class LocalEnrollmentLabSession : IDisposable
    {
        private sealed class Proposal
        {
            public string type { get; set; }
            public string mode { get; set; }
            public string id { get; set; }
            public string requestDigest { get; set; }
            public string identityFingerprint { get; set; }
            public string expires { get; set; }
        }

        private sealed class Result
        {
            public string type { get; set; }
            public string mode { get; set; }
            public string certificate { get; set; }
            public string certificateId { get; set; }
            public string identityFingerprint { get; set; }
            public string requestDigest { get; set; }
        }

        private readonly LocalLabProcess process;
        private readonly CancellationToken callerToken;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 16384, RecursionLimit = 8 };
        private int abandoned;
        private int decided;
        public string ProposalId { get; private set; }
        public string RequestDigest { get; private set; }
        public string IdentityFingerprint { get; private set; }
        public DateTimeOffset Expires { get; private set; }

        private LocalEnrollmentLabSession(LocalLabProcess process, CancellationToken cancellation)
        {
            this.process = process;
            callerToken = cancellation;
        }

        internal static Task<LocalEnrollmentLabSession> Begin(byte[] csr, string digest, string fingerprint,
            ClientDiagnostics diagnostics, CancellationToken cancellation)
        {
            // 生产入口只使用随客户端打包的固定本地助手。
            string exe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "enrollment-lab.exe");
            var info = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                WorkingDirectory = Path.GetDirectoryName(exe) };
            return BeginWithProcess(csr, digest, fingerprint, () => LocalLabProcess.Start(info, diagnostics, cancellation), cancellation);
        }

        // 内部注入边界用于本地故障夹具，不接受来自 UI 或网络的可执行路径。
        internal static async Task<LocalEnrollmentLabSession> BeginWithProcess(byte[] csr, string digest, string fingerprint,
            Func<LocalLabProcess> start, CancellationToken cancellation)
        {
            if (csr == null || csr.Length == 0 || csr.Length > 4096 || !CertificateInspection.Hex(digest, 64)
                || !CertificateInspection.Hex(fingerprint, 64) || CertificateInspection.Digest(csr) != digest)
                throw new InvalidDataException("Invalid local public CSR");
            cancellation.ThrowIfCancellationRequested();

            var session = new LocalEnrollmentLabSession(start(), cancellation);
            ExceptionDispatchInfo failure;
            try
            {
                await session.process.WriteLine(session.json.Serialize(new { type = "begin", csr = Convert.ToBase64String(csr) }));
                var proposal = session.json.Deserialize<Proposal>(await session.process.ReadLine());
                session.AcceptProposal(proposal, digest, fingerprint);
                cancellation.ThrowIfCancellationRequested();
                return session;
            }
            catch (Exception error)
            {
                failure = ExceptionDispatchInfo.Capture(error);
            }
            await session.CloseAsync();
            failure.Throw();
            return null;
        }

        private void AcceptProposal(Proposal proposal, string digest, string fingerprint)
        {
            DateTimeOffset deadline;
            var now = DateTimeOffset.UtcNow;
            if (proposal == null || proposal.type != "proposal" || proposal.mode != "local-lab"
                || !CertificateInspection.Hex(proposal.id, 32) || proposal.requestDigest != digest
                || proposal.identityFingerprint != fingerprint
                || !DateTimeOffset.TryParse(proposal.expires, CultureInfo.InvariantCulture, DateTimeStyles.None, out deadline)
                || deadline <= now || deadline - now > TimeSpan.FromSeconds(90))
                throw new InvalidDataException("Invalid or expired local proposal");
            ProposalId = proposal.id;
            RequestDigest = proposal.requestDigest;
            IdentityFingerprint = proposal.identityFingerprint;
            Expires = deadline;
        }

        public async Task<byte[]> Decide(bool approve)
        {
            if (Volatile.Read(ref abandoned) != 0 || Interlocked.Exchange(ref decided, 1) != 0)
                throw new InvalidOperationException("Proposal already consumed");
            byte[] certificate = null;
            ExceptionDispatchInfo failure = null;
            try
            {
                callerToken.ThrowIfCancellationRequested();
                if (approve && DateTimeOffset.UtcNow >= Expires) throw new InvalidOperationException("Proposal expired");
                await process.WriteLine(json.Serialize(new { type = "decide", id = ProposalId,
                    requestDigest = RequestDigest, identityFingerprint = IdentityFingerprint, approve = approve }));
                await process.CloseInput();
                var result = json.Deserialize<Result>(await process.ReadLine());
                await process.RequireCleanExit();
                certificate = ValidateResult(result, approve);
            }
            catch (Exception error)
            {
                failure = ExceptionDispatchInfo.Capture(error);
            }
            bool clean = await CloseAsync();
            if (failure != null) failure.Throw();
            if (!clean) throw new IOException("Local lab cleanup not confirmed");
            callerToken.ThrowIfCancellationRequested();
            if (Volatile.Read(ref abandoned) != 0) throw new OperationCanceledException();
            return certificate;
        }

        private byte[] ValidateResult(Result result, bool approve)
        {
            if (result == null || result.mode != "local-lab") throw new InvalidDataException("Local lab failed");
            if (!approve)
            {
                if (result.type != "declined" || !String.IsNullOrEmpty(result.certificate))
                    throw new InvalidDataException("Unexpected decision result");
                return null;
            }
            if (result.type != "issued" || result.identityFingerprint != IdentityFingerprint
                || result.requestDigest != RequestDigest || !CertificateInspection.Hex(result.certificateId, 64))
                throw new InvalidDataException("Certificate result mismatch");
            byte[] der = Convert.FromBase64String(result.certificate);
            if (der.Length == 0 || der.Length > 8192 || CertificateInspection.Digest(der) != result.certificateId)
                throw new InvalidDataException("Certificate digest mismatch");
            return der;
        }

        internal Task<bool> CloseAsync() { return process.CloseAsync(); }

        public void Dispose()
        {
            Interlocked.Exchange(ref abandoned, 1);
            process.Dispose();
        }
    }
}
