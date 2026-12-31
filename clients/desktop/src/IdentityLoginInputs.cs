using System;
using System.Net;

namespace RemoteLink
{
    // 已确认的输入快照，避免异步用例读取可变 UI 字段。只含公开证书。
    internal sealed class IdentityLoginRequest
    {
        private readonly byte[] certificate;
        internal TrustedServiceProfile Service { get; private set; }
        internal string Fingerprint { get; private set; }

        internal IdentityLoginRequest(TrustedServiceProfile service, byte[] certificate, string fingerprint)
        {
            Service = service;
            this.certificate = (byte[])certificate.Clone();
            Fingerprint = fingerprint;
        }

        internal byte[] Certificate()
        {
            return (byte[])certificate.Clone();
        }

        internal ManagedDeviceProfile SavedProfile()
        {
            return ManagedDeviceProfile.Create(Service, certificate, Fingerprint);
        }
    }

    // 输入与本机身份匹配的纯业务边界，无 UI、网络或创建身份能力。
    internal sealed class IdentityLoginInputs
    {
        private readonly ILocalIdentityStore store;
        private readonly ICertificateInspector inspector;
        private readonly Func<DateTimeOffset> clock;
        private byte[] root;
        private byte[] certificate;
        private CertificateInspection inspected;

        internal IdentityLoginInputs(ILocalIdentityStore store, ICertificateInspector inspector,
            Func<DateTimeOffset> clock = null)
        {
            this.store = store;
            this.inspector = inspector;
            this.clock = clock ?? (() => DateTimeOffset.UtcNow);
        }

        internal string RootDigest { get { return root == null ? null : CertificateInspection.Digest(root); } }
        internal string CertificateDigest { get { return inspected == null ? null : inspected.documentFingerprint; } }
        internal string Fingerprint { get { return inspected == null ? null : inspected.identityFingerprint; } }

        internal void SelectRoot(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0 || bytes.Length > 8192)
                throw new ArgumentException("Invalid public CA");
            root = (byte[])bytes.Clone();
        }

        internal void ClearRoot() { root = null; }

        internal void SelectCertificate(byte[] bytes)
        {
            var local = store.Read();
            var parsed = inspector.Inspect("certificate", bytes);
            if (local == null || parsed == null || local.Fingerprint != parsed.identityFingerprint
                || !CurrentlyValid(parsed))
                throw new InvalidOperationException("Certificate does not match current local identity");
            certificate = (byte[])bytes.Clone();
            inspected = parsed;
        }

        internal void ClearCertificate()
        {
            certificate = null;
            inspected = null;
        }

        private bool CurrentlyValid(CertificateInspection value)
        {
            if (value == null) return false;
            DateTimeOffset now = clock();
            return now >= value.Start && now < value.End;
        }

        private static bool PrivateIPv4(IPAddress ip)
        {
            byte[] a = ip.GetAddressBytes();
            return a.Length == 4 && (a[0] == 10
                || (a[0] == 172 && a[1] >= 16 && a[1] <= 31)
                || (a[0] == 192 && a[1] == 168));
        }

        private bool TryService(string route, string port, string name, out TrustedServiceProfile service)
        {
            service = null;
            route = (route ?? "").Trim();
            port = (port ?? "").Trim();
            name = (name ?? "").Trim();
            IPAddress ip;
            int number;
            if (root == null || !IPAddress.TryParse(route, out ip)
                || (!IPAddress.IsLoopback(ip) && !PrivateIPv4(ip))
                || !Int32.TryParse(port, out number) || number < 1 || number > 65535
                || route.Length > 64 || String.IsNullOrWhiteSpace(name) || name.Length > 253)
                return false;
            service = new TrustedServiceProfile(route, number, name, root);
            return true;
        }

        internal bool Valid(string route, string port, string name)
        {
            TrustedServiceProfile service;
            return TryService(route, port, name, out service)
                && certificate != null && CurrentlyValid(inspected);
        }

        internal IdentityLoginRequest Prepare(string route, string port, string name)
        {
            TrustedServiceProfile service;
            if (!TryService(route, port, name, out service) || certificate == null || !CurrentlyValid(inspected))
                throw new InvalidOperationException("Invalid login input");
            // 用户确认后身份可能改变，实际启动前再次读取而不是使用旧快照授权。
            var current = store.Read();
            if (current == null || current.Fingerprint != Fingerprint)
                throw new InvalidOperationException("Local identity changed");
            return new IdentityLoginRequest(service, certificate, Fingerprint);
        }
    }
}
