using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RemoteLink
{
    // 正常安全登录仅编排显式同意、连接生命周期与 UI，不创建身份或授予观看。
    internal sealed class IdentityLoginDialog : Form
    {
        private readonly IdentityLoginView view;
        private readonly IdentityLoginInputs inputs;
        private readonly LocalIdentityLogin login;
        private readonly ClientDiagnostics diagnostics;
        private readonly Func<Task> beforeStart;
        private readonly Func<byte[]> rootChooser;
        private readonly Func<byte[]> certChooser;
        private readonly Action<ManagedDeviceProfile> saveProfile;
        private readonly System.Windows.Forms.Timer watchdog = new System.Windows.Forms.Timer { Interval = 200 };
        private DirectoryResponse currentDirectory;
        private DeviceDirectoryDialog directoryDialog;
        private IdentityLoginRequest currentRequest;
        private CancellationTokenSource running;
        private long last;
        private bool closeWhenDone;

        internal bool Busy { get { return running != null; } }
        internal bool Connected { get; private set; }
        internal int Observations { get; private set; }

        internal IdentityLoginDialog(TrustedServiceProfile profile, ILocalIdentityStore store,
            Func<Task> beforeStart, LocalIdentityLogin login = null, ICertificateInspector inspector = null,
            Func<byte[]> rootChooser = null, Func<byte[]> certChooser = null,
            Action<ManagedDeviceProfile> saveProfile = null, ClientDiagnostics diagnostics = null)
        {
            this.beforeStart = beforeStart;
            this.login = login ?? new LocalIdentityLogin();
            this.diagnostics = diagnostics ?? new ClientDiagnostics("identity_login");
            this.saveProfile = saveProfile;
            inputs = new IdentityLoginInputs(store, inspector ?? new LocalCertificateInspector());
            this.rootChooser = rootChooser ?? (() => SelectDer("选择已确认的服务 CA 根证书"));
            this.certChooser = certChooser ?? (() => SelectDer("选择与本机身份匹配的设备证书"));

            SuspendLayout();
            view = new IdentityLoginView(this, saveProfile != null);
            LoadProfile(profile);
            BindEvents();
            Reset();
            ResumeLayout(true);
            watchdog.Start();
        }

        private void LoadProfile(TrustedServiceProfile profile)
        {
            view.Route.Text = profile == null ? "127.0.0.1" : profile.Route;
            view.Port.Text = profile == null ? "8788" : profile.Port.ToString();
            view.Name.Text = profile == null ? "" : profile.ServiceName;
            if (profile == null) return;
            inputs.SelectRoot(profile.RootDER());
            IdentityLoginView.DisplayDigest(view.RootHash, inputs.RootDigest);
        }

        private void BindEvents()
        {
            view.Route.TextChanged += (s, e) => Reset();
            view.Port.TextChanged += (s, e) => Reset();
            view.Name.TextChanged += (s, e) => Reset();
            view.RootButton.Click += (s, e) => ChooseRoot();
            view.CertButton.Click += (s, e) => ChooseCertificate();
            view.Consent.CheckedChanged += (s, e) => RefreshStart();
            view.SaveDefault.LinkClicked += (s, e) => SaveDefault();
            view.DirectoryButton.Click += (s, e) => OpenDirectory();
            view.Start.Click += async (s, e) => await Run();
            view.Stop.Click += (s, e) => { if (Busy) Disconnect(); else Close(); };
            watchdog.Tick += (s, e) => CheckWatchdog();
            FormClosing += (s, e) =>
            {
                if (!Busy) return;
                e.Cancel = true;
                closeWhenDone = true;
                Disconnect();
            };
            FormClosed += (s, e) => watchdog.Dispose();
        }

        private byte[] SelectDer(string title)
        {
            using (var dialog = new OpenFileDialog { Title = title, Filter = "DER (*.cer;*.der)|*.cer;*.der",
                CheckFileExists = true, RestoreDirectory = true, Multiselect = false })
            {
                return dialog.ShowDialog(this) == DialogResult.OK
                    ? LocalCertificateInspector.ReadSelectedFile(dialog.FileName, "certificate") : null;
            }
        }

        private void ChooseRoot()
        {
            if (Busy) return;
            try
            {
                byte[] bytes = rootChooser();
                if (bytes == null) return;
                inputs.SelectRoot(bytes);
                IdentityLoginView.DisplayDigest(view.RootHash, inputs.RootDigest);
                Reset();
            }
            catch (Exception error)
            {
                diagnostics.Report("selection", "root_rejected", error);
                inputs.ClearRoot();
                IdentityLoginView.DisplayDigest(view.RootHash, null);
                Reset();
                view.Result.Text = "CA 文件无效";
            }
        }

        private void ChooseCertificate()
        {
            if (Busy) return;
            try
            {
                byte[] bytes = certChooser();
                if (bytes == null) return;
                inputs.SelectCertificate(bytes);
                IdentityLoginView.DisplayDigest(view.CertHash, inputs.CertificateDigest);
                IdentityLoginView.DisplayDigest(view.IdentityHash, inputs.Fingerprint);
                Reset();
            }
            catch (Exception error)
            {
                diagnostics.Report("selection", "certificate_rejected", error);
                inputs.ClearCertificate();
                IdentityLoginView.DisplayDigest(view.CertHash, null);
                IdentityLoginView.DisplayDigest(view.IdentityHash, null);
                Reset();
                view.Result.Text = "设备证书无效、过期或与本机身份不匹配";
            }
        }

        private bool Valid()
        {
            try { return inputs.Valid(view.Route.Text, view.Port.Text, view.Name.Text); }
            catch (Exception error)
            {
                diagnostics.Report("input", "validation_failed", error);
                return false;
            }
        }

        private void RefreshStart()
        {
            view.Start.Enabled = !Busy && view.Consent.Checked && Valid();
        }

        private void Reset()
        {
            if (Busy) return;
            view.Consent.Checked = false;
            view.Consent.Enabled = Valid();
            view.Result.Text = "等待配置与明确同意";
            view.Result.ForeColor = Design.Muted;
            view.Detail.Text = "只认证身份、设备目录和配对，不授予屏幕或控制权限。";
            RefreshStart();
        }

        private void SaveDefault()
        {
            if (!Connected || currentRequest == null || saveProfile == null) return;
            try
            {
                saveProfile(currentRequest.SavedProfile());
                view.Detail.Text = "已保存，以后通过我的设备直接连接";
            }
            catch (Exception error)
            {
                diagnostics.Report("profile", "save_failed", error);
                view.Detail.Text = "保存失败";
            }
        }

        private void ClearDirectory()
        {
            currentDirectory = null;
            view.SaveDefault.Enabled = false;
            view.DirectoryButton.Enabled = false;
            if (directoryDialog != null) directoryDialog.UpdateDirectory(null);
        }

        private void OpenDirectory()
        {
            if (!Connected || currentDirectory == null || directoryDialog != null) return;
            using (var dialog = new DeviceDirectoryDialog(cmd => Connected && login.Queue(cmd),
                currentDirectory, Disconnect, last))
            {
                directoryDialog = dialog;
                try { dialog.ShowDialog(this); }
                finally { directoryDialog = null; }
            }
        }

        private void CheckWatchdog()
        {
            if (!Connected || (last > 0 && Age(last) <= 4)) return;
            Disconnect();
            view.Result.Text = "状态应答超时 · 已断开";
        }

        private static double Age(long ticks)
        {
            return (Stopwatch.GetTimestamp() - ticks) / (double)Stopwatch.Frequency;
        }

        private void Disconnect()
        {
            if (running == null) return;
            Connected = false;
            ClearDirectory();
            last = 0;
            view.Result.Text = "正在断开 · 不再授权";
            view.Result.ForeColor = Design.Muted;
            view.Stop.Enabled = false;
            CancelConnection(running);
        }

        private void CancelConnection(CancellationTokenSource cancellation)
        {
            try { cancellation.Cancel(); }
            catch (Exception error) { diagnostics.Report("connection", "cancel_failed", error); }
        }

        private IdentityLoginRequest PrepareRequest()
        {
            try { return inputs.Prepare(view.Route.Text, view.Port.Text, view.Name.Text); }
            catch (Exception error)
            {
                diagnostics.Report("login", "input_rejected", error);
                view.Consent.Checked = false;
                view.Result.Text = "无法进入安全登录，请检查身份和当前会话";
                return null;
            }
        }

        private CancellationTokenSource BeginLogin(IdentityLoginRequest request)
        {
            currentRequest = request;
            var cancellation = new CancellationTokenSource();
            running = cancellation;
            Connected = false;
            Observations = 0;
            last = 0;
            view.SetFields(false, false);
            view.Start.Enabled = false;
            view.Stop.Text = "断开";
            view.Result.Text = "正在认证可信服务…";
            view.Result.ForeColor = Design.Accent;
            return cancellation;
        }

        private async Task Run()
        {
            if (Busy || !view.Consent.Checked || !Valid()) return;
            IdentityLoginRequest request = PrepareRequest();
            if (request == null) return;
            CancellationTokenSource cancellation = BeginLogin(request);
            try
            {
                await beforeStart();
                cancellation.Token.ThrowIfCancellationRequested();
                await login.Run(request.Service, request.Certificate(), request.Fingerprint, cancellation.Token,
                    (receipt, tick) => PostReceipt(cancellation, receipt, tick)).ConfigureAwait(false);
            }
            catch (OperationCanceledException error)
            {
                if (!cancellation.IsCancellationRequested)
                    diagnostics.Report("login", "unexpected_cancel", error);
            }
            catch (Exception error)
            {
                diagnostics.Report("login", "connection_failed", error);
            }
            finally
            {
                if (!TryPost(() => Finish(cancellation), "finish_dispatch_failed"))
                    cancellation.Dispose();
            }
        }

        private bool TryPost(Action action, string reason)
        {
            try { BeginInvoke(action); return true; }
            catch (InvalidOperationException error)
            {
                diagnostics.Report("ui_dispatch", reason, error);
                return false;
            }
        }

        private void PostReceipt(CancellationTokenSource cancellation, IdentityLoginReceipt receipt, long tick)
        {
            if (!TryPost(() => AcceptReceipt(cancellation, receipt, tick), "receipt_dispatch_failed"))
                CancelConnection(cancellation);
        }

        private void AcceptReceipt(CancellationTokenSource cancellation, IdentityLoginReceipt receipt, long tick)
        {
            if (running != cancellation || cancellation.IsCancellationRequested || IsDisposed) return;
            double age = Age(tick);
            if (age < 0 || age > 4)
            {
                Disconnect();
                return;
            }
            last = tick;
            Connected = true;
            currentDirectory = receipt.directory;
            view.DirectoryButton.Enabled = true;
            view.SaveDefault.Enabled = saveProfile != null;
            if (directoryDialog != null) directoryDialog.UpdateDirectory(currentDirectory, tick);
            Observations++;
            view.Result.Text = "TLS 1.3 · 身份已认证（连接中）";
            view.Result.ForeColor = Design.Green;
            view.Detail.Text = "持续状态确认 · " + Observations + " 次 · 关闭窗口即断开";
        }

        private void Finish(CancellationTokenSource cancellation)
        {
            if (IsDisposed || Disposing || running != cancellation)
            {
                cancellation.Dispose();
                return;
            }
            Connected = false;
            ClearDirectory();
            last = 0;
            running = null;
            currentRequest = null;
            view.Result.Text = cancellation.IsCancellationRequested ? "已断开" : "连接结束或认证被拒绝";
            view.Result.ForeColor = cancellation.IsCancellationRequested ? Design.Muted : Design.Danger;
            view.Detail.Text = "没有任何远控授权；不会自动连接临时组。";
            view.Consent.Checked = false;
            view.SetFields(true, Valid());
            view.Start.Enabled = false;
            view.Stop.Text = "关闭";
            view.Stop.Enabled = true;
            cancellation.Dispose();
            if (closeWhenDone) Close();
        }
    }
}
