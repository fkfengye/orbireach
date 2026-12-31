using System;
using System.Threading.Tasks;

namespace RemoteLink
{
    // 只持有验证过的公开 DER 与不可变元数据，不代表信任或登录授权。
    internal sealed class CertificateCenterDocument
    {
        private readonly byte[] der;
        internal string Kind { get; private set; }
        internal string IdentityFingerprint { get; private set; }
        internal string DocumentFingerprint { get; private set; }
        internal DateTimeOffset Start { get; private set; }
        internal DateTimeOffset End { get; private set; }

        internal CertificateCenterDocument(string mode, byte[] der, CertificateInspection inspection)
        {
            if (der == null || der.Length == 0 || der.Length > LocalCertificateInspector.Limit(mode)
                || inspection == null)
                throw new ArgumentException("Invalid public document");
            this.der = (byte[])der.Clone();
            inspection.Validate(mode, this.der);
            Kind = inspection.kind;
            IdentityFingerprint = inspection.identityFingerprint;
            DocumentFingerprint = inspection.documentFingerprint;
            Start = inspection.Start;
            End = inspection.End;
        }

        internal byte[] PublicDer() { return (byte[])der.Clone(); }
    }

    internal enum CertificateLocalMatch { Missing, Match, Mismatch, ReadFailed }
    internal enum CertificateTimeState { Request, Future, Expired, Current, Unavailable }

    internal sealed class CertificateCenterState
    {
        private readonly ILocalIdentityStore store;
        private readonly ICertificateInspector inspector;
        private readonly Func<DateTimeOffset> clock;
        private readonly ClientDiagnostics diagnostics;
        private CertificateCenterDocument labCertificate;

        internal CertificateCenterDocument Current { get; private set; }
        internal bool CanIssue { get { return Current != null && Current.Kind == "csr"; } }
        internal bool CanSave { get { return labCertificate != null; } }

        internal CertificateCenterState(ILocalIdentityStore store, ICertificateInspector inspector,
            Func<DateTimeOffset> clock, ClientDiagnostics diagnostics)
        {
            this.store = store;
            this.inspector = inspector;
            this.clock = clock;
            this.diagnostics = diagnostics;
        }

        internal Task<CertificateCenterDocument> InspectAsync(string mode, byte[] der)
        {
            if (der == null || der.Length == 0 || der.Length > LocalCertificateInspector.Limit(mode))
                throw new ArgumentException("Invalid public DER");
            byte[] snapshot = (byte[])der.Clone();
            return Task.Run(() =>
            {
                // 解析器不持有状态；再次核对原始快照的完整摘要。
                var metadata = inspector.Inspect(mode, (byte[])snapshot.Clone());
                return new CertificateCenterDocument(mode, snapshot, metadata);
            });
        }

        internal void Reset()
        {
            Current = null;
            labCertificate = null;
        }

        internal void SetPublic(CertificateCenterDocument document)
        {
            if (document == null) throw new ArgumentNullException("document");
            Current = document;
            labCertificate = null;
        }

        internal void SetIssued(CertificateCenterDocument request, CertificateCenterDocument issued)
        {
            if (!CanIssue || !ReferenceEquals(request, Current) || issued == null
                || issued.Kind != "certificate" || request.IdentityFingerprint != issued.IdentityFingerprint)
                throw new InvalidOperationException("Lab result does not match current request");
            Current = issued;
            labCertificate = issued;
        }

        internal void ClearLabResult() { labCertificate = null; }

        internal byte[] LabCertificate()
        {
            return labCertificate == null ? null : labCertificate.PublicDer();
        }

        internal CertificateLocalMatch LocalMatch()
        {
            if (Current == null) return CertificateLocalMatch.ReadFailed;
            try
            {
                var local = store.Read();
                if (local == null) return CertificateLocalMatch.Missing;
                return local.Fingerprint == Current.IdentityFingerprint
                    ? CertificateLocalMatch.Match : CertificateLocalMatch.Mismatch;
            }
            catch (Exception error)
            {
                diagnostics.Report("inspection", "local_identity_read_failed", error);
                return CertificateLocalMatch.ReadFailed;
            }
        }

        internal CertificateTimeState TimeState()
        {
            if (Current == null) return CertificateTimeState.Unavailable;
            if (Current.Kind == "csr") return CertificateTimeState.Request;
            try
            {
                DateTimeOffset now = clock();
                if (now < Current.Start) return CertificateTimeState.Future;
                if (now >= Current.End) return CertificateTimeState.Expired;
                return CertificateTimeState.Current;
            }
            catch (Exception error)
            {
                diagnostics.Report("inspection", "clock_read_failed", error);
                return CertificateTimeState.Unavailable;
            }
        }
    }
}
