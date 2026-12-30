#define TRACE
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace RemoteLink {
    internal sealed class ManagedDevicesWindow {
        readonly CancellationTokenSource cancellation = new CancellationTokenSource();
        readonly LocalIdentityLogin login;
        readonly string traceId = Guid.NewGuid().ToString("N");
        readonly Stopwatch elapsed = Stopwatch.StartNew();
        readonly DeviceDirectoryDialog dialog;
        bool connected;
        long lastObservation;

        ManagedDevicesWindow(LocalIdentityLogin login) {
            this.login = login;
            dialog = new DeviceDirectoryDialog(
                command => connected && !cancellation.IsCancellationRequested && login.Queue(command),
                null, () => Disconnect("session", "cancelled", "会话已停止"));
        }

        internal static void Show(Form owner, ManagedDeviceProfile profile, Func<Task> leavePreview,
                                  ILocalIdentityStore store, LocalIdentityLogin login = null,
                                  ICertificateInspector inspector = null) {
            var window = new ManagedDevicesWindow(login ?? new LocalIdentityLogin());
            window.Run(owner, profile, leavePreview, store, inspector ?? new LocalCertificateInspector());
        }

        void Run(Form owner, ManagedDeviceProfile profile, Func<Task> leavePreview,
                 ILocalIdentityStore store, ICertificateInspector inspector) {
            Task running = null;
            using (dialog)
            using (var watchdog = new System.Windows.Forms.Timer { Interval = 200 }) {
                dialog.SetConnecting();
                watchdog.Tick += (sender, args) => {
                    if (connected && Stale(lastObservation)) Timeout();
                };
                dialog.FormClosing += (sender, args) => {
                    connected = false;
                    watchdog.Stop();
                    cancellation.Cancel();
                };
                dialog.Shown += (sender, args) => running = Execute(profile, leavePreview, store, inspector);
                watchdog.Start();
                try {
                    dialog.ShowDialog(owner);
                } finally {
                    cancellation.Cancel();
                    if (running == null) cancellation.Dispose();
                    else running.ContinueWith(task => cancellation.Dispose(), TaskScheduler.Default);
                }
            }
        }

        static bool Stale(long started) {
            double age = (Stopwatch.GetTimestamp() - started) / (double)Stopwatch.Frequency;
            return age < 0 || age > 4;
        }

        static void VerifyIdentity(ManagedDeviceProfile profile, byte[] certificate, ILocalIdentityStore store,
                                   ICertificateInspector inspector) {
            var local = store.Read();
            var parsed = inspector.Inspect("certificate", certificate);
            if (local == null || local.Fingerprint != profile.fingerprint || parsed.identityFingerprint != profile.fingerprint)
                throw new InvalidDataException("Device identity mismatch");
            var now = DateTimeOffset.UtcNow;
            if (now < parsed.Start || now >= parsed.End)
                throw new InvalidDataException("Certificate not current");
        }

        async Task Execute(ManagedDeviceProfile profile, Func<Task> leavePreview,
                           ILocalIdentityStore store, ICertificateInspector inspector) {
            var token = cancellation.Token;
            string stage = "profile";
            Report(stage, "start");
            try {
                var trust = profile.Service();
                var cert = profile.Certificate();
                stage = "identity";
                await Task.Run(() => VerifyIdentity(profile, cert, store, inspector), token);
                token.ThrowIfCancellationRequested();
                stage = "preview";
                await leavePreview();
                token.ThrowIfCancellationRequested();
                stage = "directory";
                await login.Run(trust, cert, profile.fingerprint, token,
                    (receipt, tick) => Post(token, () => Observe(receipt, tick))).ConfigureAwait(false);
                Post(token, () => Disconnect(stage, "closed", "设备服务已断开"));
            } catch (OperationCanceledException) {
                if (!token.IsCancellationRequested) Post(token, Timeout);
            } catch (TimeoutException) {
                Post(token, Timeout);
            } catch (Exception error) {
                string reason = error is InvalidDataException ? "invalid_data" : error is IOException ? "io" : "failed";
                string message = stage == "directory" ? "连接失败，请检查电脑服务和程序文件" :
                                 stage == "preview" ? "未能退出本地体验" : "请检查设备身份、配置和证书有效期";
                Post(token, () => Disconnect(stage, reason, message));
            }
        }

        // 关闭窗口与后台回执可能交错。排队前和真正执行时都要检查同一连接。
        void Post(CancellationToken token, Action action) {
            if (token.IsCancellationRequested) return;
            try {
                dialog.BeginInvoke(new Action(() => {
                    if (!token.IsCancellationRequested && !dialog.IsDisposed) action();
                }));
            } catch (InvalidOperationException) {
                Report("ui", "window_closed");
                cancellation.Cancel();
            }
        }

        void Observe(IdentityLoginReceipt receipt, long tick) {
            if (Stale(tick)) {
                Timeout();
                return;
            }
            if (!connected) Report("directory", "online");
            connected = true;
            lastObservation = tick;
            dialog.UpdateDirectory(receipt.directory, tick);
        }

        void Timeout() {
            Disconnect("directory", "timeout", "连接超时，请检查电脑和网络");
        }

        void Disconnect(string stage, string reason, string message) {
            if (cancellation.IsCancellationRequested) return;
            connected = false;
            cancellation.Cancel();
            Report(stage, reason);
            if (!dialog.IsDisposed) dialog.SetDisconnected(message + "（诊断号 " + traceId.Substring(0, 8) + "）");
        }

        void Report(string stage, string reason) {
            Trace.WriteLine(new JavaScriptSerializer().Serialize(new {
                traceId, stage, reason, elapsedMs = elapsed.ElapsedMilliseconds
            }));
        }
    }
}
