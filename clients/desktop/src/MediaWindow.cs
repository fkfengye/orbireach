using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace RemoteLink
{
    public sealed class MediaWindow : Form
    {
        private static readonly Uri PageUri = new Uri("https://remotehub-media.local/index.html");
        private const int MaxMessageCharacters = 100000;
        private readonly JavaScriptSerializer serializer = new JavaScriptSerializer { MaxJsonLength = 131072 };
        private readonly WebView2 view = new WebView2 { Dock = DockStyle.Fill };
        private readonly Label status = new Label { AutoSize = true, ForeColor = Color.White, Font = new Font("Microsoft YaHei UI", 11F) };
        private readonly ClientDiagnostics diagnostics = new ClientDiagnostics("media-window");
        private readonly SessionSafetyLease lease;
        private readonly string role;
        private readonly string sessionId;
        private readonly object[] ice;
        private readonly bool synthetic;
        private readonly Timer safetyTimer = new Timer { Interval = 200 };
        private readonly TaskCompletionSource<bool> ready = new TaskCompletionSource<bool>();

        private long leaseSequence;
        private bool closeFromOwner;
        private bool initialized;
        private bool allowCapture;
        private bool stopped;

        public event Action<Dictionary<string, object>> MediaEvent;
        public event Action LocalClosed;
        public string StopReason { get; private set; }
        public bool Connected { get; private set; }
        public bool VideoSeen { get; private set; }
        public bool CapturePrepared { get; private set; }
        public Task Ready { get { return ready.Task; } }

        internal MediaWindow(SessionSafetyLease lease, string peerName, bool host,
            object[] iceServers, bool testOnly = false)
        {
            if (lease == null || lease.Remaining() <= 0)
                throw new InvalidOperationException("Session authorization unavailable");

            this.lease = lease;
            sessionId = lease.SessionId;
            role = host ? "host" : "viewer";
            ice = iceServers ?? new object[0];
            synthetic = testOnly;

            InitializeLayout(peerName, host);
            BindLifecycle();
        }

        private void InitializeLayout(string peerName, bool host)
        {
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "远程连接 · " + (host ? "正在共享" : "远程查看") + " — " + peerName;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(1000, 675);
            MinimumSize = new Size(640, 420);
            BackColor = Color.FromArgb(15, 20, 32);

            var header = CreateHeader(peerName, host);
            Controls.Add(view);
            Controls.Add(header);
            ResumeLayout(true);
        }

        private Panel CreateHeader(string peerName, bool host)
        {
            var header = new Panel { Dock = DockStyle.Top, Height = 72, BackColor = Color.FromArgb(25, 32, 49) };
            var icon = new IconTile(host ? "monitor" : "link", Color.FromArgb(55, 67, 103), Color.White)
            {
                Location = new Point(19, 15), Size = new Size(42, 42)
            };
            var heading = new Label
            {
                Text = peerName, ForeColor = Color.White, Font = Design.Font(11.5f, true),
                TextAlign = ContentAlignment.MiddleLeft, Location = new Point(75, 10),
                Size = new Size(450, 25), AutoEllipsis = true
            };

            ConfigureStatusLabel(host);
            var accessPill = new DotChip
            {
                Text = "只读已授权", ForeColor = Color.FromArgb(203, 217, 255),
                Chip = Color.FromArgb(52, 64, 105), Dot = Color.FromArgb(144, 170, 255), Size = new Size(132, 31)
            };
            var stopButton = CreateStopButton(host);
            header.Controls.AddRange(new Control[] { icon, heading, status, accessPill, stopButton });
            BindHeaderLayout(header, stopButton, accessPill, heading);
            return header;
        }

        private void ConfigureStatusLabel(bool host)
        {
            status.AutoSize = false;
            status.Font = Design.Font(9);
            status.ForeColor = Color.FromArgb(163, 176, 205);
            status.Text = host ? "等待您选择共享画面 · 仅观看" : "正在建立只读连接";
            status.Location = new Point(75, 36);
            status.Size = new Size(470, 24);
        }

        private SoftButton CreateStopButton(bool host)
        {
            var button = new SoftButton
            {
                Text = host ? "停止共享" : "断开连接", Size = new Size(138, 39),
                FillColor = Color.FromArgb(159, 45, 65), TextColor = Color.White,
                BorderVisible = false, IconName = "stop", Radius = 9, Primary = true
            };
            button.Click += (sender, args) => Close();
            return button;
        }

        private void BindHeaderLayout(Panel header, SoftButton stopButton, DotChip accessPill, Label heading)
        {
            bool layoutReady = false;
            Action arrange = () => ArrangeHeader(header, stopButton, accessPill, heading);
            header.Resize += (sender, args) => { if (layoutReady) arrange(); };
            Shown += (sender, args) => { layoutReady = true; arrange(); };
            DpiChanged += (sender, args) => { if (IsHandleCreated) BeginInvoke(arrange); };
        }

        private void ArrangeHeader(Panel header, SoftButton stopButton, DotChip accessPill, Label heading)
        {
            Func<int, int> scale = value => Design.Px(this, value);
            stopButton.Location = new Point(header.ClientSize.Width - scale(158), scale(16));
            accessPill.Location = new Point(stopButton.Left - scale(147), scale(20));
            status.Width = Math.Max(scale(180), accessPill.Left - scale(85));
            heading.Width = status.Width;
            accessPill.Visible = header.ClientSize.Width > scale(740);
        }

        private void BindLifecycle()
        {
            Shown += async (sender, args) =>
            {
                try
                {
                    await InitializeMedia();
                }
                catch (Exception error)
                {
                    diagnostics.Report("initialization", "failed", error);
                    ready.TrySetException(error);
                    Emit(new Dictionary<string, object>
                    {
                        { "type", "error" }, { "message", "媒体组件初始化失败" }
                    });
                }
            };
            FormClosing += (sender, args) =>
            {
                StopNow();
                if (!closeFromOwner && LocalClosed != null) LocalClosed();
            };
            safetyTimer.Tick += (sender, args) => CheckSafety();
            Shown += (sender, args) => safetyTimer.Start();
        }

        private void CheckSafety()
        {
            if (lease.Remaining() <= 0)
            {
                SafetyStop();
                return;
            }
            if (lease.Accepted && lease.AuthorizationSeconds <= 15)
                status.Text = "授权剩余 " + lease.AuthorizationSeconds + " 秒，到期自动停止";
        }

        private async Task InitializeMedia()
        {
            if (initialized || stopped) return;
            initialized = true;
            diagnostics.Report("initialization", "start");

            string baseDirectory = AppDomain.CurrentDomain.BaseDirectory;
            string contentFolder = Path.Combine(baseDirectory, "media");
            if (!File.Exists(Path.Combine(contentFolder, "index.html")))
                throw new FileNotFoundException("缺少媒体适配器文件");

            string runtimeFolder = Path.Combine(baseDirectory, ".runtime", "wv-" + Guid.NewGuid().ToString("N"));
            var environment = await CoreWebView2Environment.CreateAsync(null, runtimeFolder);
            await view.EnsureCoreWebView2Async(environment);

            if (stopped || lease.Remaining() <= 0)
            {
                SafetyStop();
                return;
            }

            ConfigureBrowser(view.CoreWebView2, contentFolder);
            view.CoreWebView2.Navigate(PageUri.AbsoluteUri);
        }

        private void ConfigureBrowser(CoreWebView2 browser, string contentFolder)
        {
            browser.SetVirtualHostNameToFolderMapping("remotehub-media.local",
                contentFolder, CoreWebView2HostResourceAccessKind.DenyCors);
            browser.Settings.AreDevToolsEnabled = false;
            browser.Settings.AreDefaultContextMenusEnabled = false;
            browser.Settings.IsStatusBarEnabled = false;
            browser.Settings.AreHostObjectsAllowed = false;
            browser.Settings.IsWebMessageEnabled = true;

            // 媒体页面只能访问捆绑资源。远端导航或任意页面消息不能获得系统捕获权限。
            browser.NavigationStarting += (sender, args) =>
            {
                if (!String.Equals(args.Uri, PageUri.AbsoluteUri, StringComparison.Ordinal)) args.Cancel = true;
            };
            browser.NewWindowRequested += (sender, args) => args.Handled = true;
            browser.PermissionRequested += (sender, args) => args.State = CoreWebView2PermissionState.Deny;
            browser.ScreenCaptureStarting += (sender, args) =>
            {
                if (!MayStartCapture(browser.Source)) args.Cancel = true;
            };
            browser.WebMessageReceived += (sender, args) => HandleWebMessage(args);
            browser.ProcessFailed += (sender, args) =>
            {
                if (stopped) return;
                diagnostics.Report("renderer", "process_failed");
                Emit(new Dictionary<string, object>
                {
                    { "type", "error" }, { "message", "媒体进程已停止" }, { "sessionId", sessionId }
                });
            };
        }

        private bool MayStartCapture(string source)
        {
            return role == "host" && allowCapture && !stopped && lease.Remaining() > 0
                && String.Equals(source, PageUri.AbsoluteUri, StringComparison.Ordinal);
        }

        private void HandleWebMessage(CoreWebView2WebMessageReceivedEventArgs args)
        {
            if (stopped || !String.Equals(args.Source, PageUri.AbsoluteUri, StringComparison.Ordinal)) return;
            try
            {
                string raw = args.WebMessageAsJson;
                if (raw.Length > MaxMessageCharacters) return;
                var message = serializer.Deserialize<Dictionary<string, object>>(raw);
                if (message == null || !message.ContainsKey("type")) return;
                string kind = Convert.ToString(message["type"]);

                if (kind == "ready")
                {
                    HandleReady();
                    return;
                }
                if (!message.ContainsKey("sessionId") || Convert.ToString(message["sessionId"]) != sessionId) return;

                HandleSessionMessage(kind, message);
            }
            catch (Exception error)
            {
                diagnostics.Report("web-message", "invalid_message", error);
                Emit(new Dictionary<string, object>
                {
                    { "type", "error" }, { "message", "媒体消息处理失败" }, { "sessionId", sessionId }
                });
            }
        }

        private void HandleReady()
        {
            if (ready.Task.IsCompleted) return;
            int remaining = lease.Remaining();
            if (remaining <= 0)
            {
                SafetyStop();
                return;
            }

            allowCapture = role == "host";
            Post(new
            {
                type = "configure", role, sessionId, iceServers = ice, test = synthetic,
                leaseMs = remaining, leaseUntil = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + remaining,
                leaseSequence = ++leaseSequence, accepted = lease.Accepted
            });
            ready.TrySetResult(true);
            diagnostics.Report("initialization", "ready");
        }

        private void HandleSessionMessage(string kind, Dictionary<string, object> message)
        {
            switch (kind)
            {
                case "hostReady":
                    if (role == "host")
                    {
                        CapturePrepared = true;
                        allowCapture = false;
                        status.Text = "共享画面已选定 · 等待会话授权";
                    }
                    break;
                case "connected":
                    if (!lease.Accepted) { SafetyStop(); return; }
                    Connected = true;
                    status.Text = role == "host" ? "正在共享 · 可随时停止" : "已连接 · 只读观看";
                    diagnostics.Report("media", "connected");
                    break;
                case "video":
                    if (!lease.Accepted) { SafetyStop(); return; }
                    VideoSeen = true;
                    break;
                case "error":
                    status.Text = "媒体错误 · 已停止";
                    diagnostics.Report("media", "error");
                    ResetMediaState();
                    break;
                case "stopped":
                case "ended":
                    ResetMediaState();
                    break;
                case "offer":
                case "answer":
                    break;
                default:
                    return;
            }

            Emit(message);
        }

        private void ResetMediaState()
        {
            Connected = false;
            VideoSeen = false;
            CapturePrepared = false;
        }

        private void Emit(Dictionary<string, object> message)
        {
            if (MediaEvent != null) MediaEvent(message);
        }

        private void Post(object message)
        {
            if (stopped || view.CoreWebView2 == null || view.CoreWebView2.Source != PageUri.AbsoluteUri) return;
            view.CoreWebView2.PostWebMessageAsJson(serializer.Serialize(message));
        }

        internal void RefreshLease()
        {
            if (stopped) return;
            int remaining = lease.Remaining();
            if (remaining <= 0)
            {
                SafetyStop();
                return;
            }
            if (!ready.Task.IsCompleted || ready.Task.IsCanceled || ready.Task.IsFaulted) return;

            Post(new
            {
                type = "lease", sessionId, leaseMs = remaining,
                leaseUntil = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + remaining,
                leaseSequence = ++leaseSequence, accepted = lease.Accepted
            });
        }

        public async Task Send(string type, string sdp = null)
        {
            await Ready;
            if (stopped) return;
            if (type != "stop" && lease.Remaining() <= 0)
            {
                SafetyStop();
                return;
            }
            if ((type == "viewerStart" || type == "offer" || type == "answer") && !lease.Accepted)
            {
                SafetyStop();
                return;
            }

            Post(new { type, sessionId, sdp });
        }

        private void SafetyStop()
        {
            if (stopped) return;
            StopReason = "会话授权已失效或信令失联，已立即停止本地画面";
            diagnostics.Report("authorization", "expired_or_disconnected");
            StopNow();
            if (!IsDisposed) Close();
        }

        private void StopNow()
        {
            if (stopped) return;
            allowCapture = false;
            safetyTimer.Stop();
            ResetMediaState();
            lease.Stop("local media closed");

            // 即使 WebView 已异常退出，撤销本地授权与释放资源也必须继续。
            try { Post(new { type = "stop", sessionId }); }
            catch (Exception error) { diagnostics.Report("cleanup", "stop_message_failed", error); }

            stopped = true;
            ready.TrySetCanceled();
            try { view.Dispose(); }
            catch (Exception error) { diagnostics.Report("cleanup", "dispose_failed", error); }

            diagnostics.Report("media", "stopped");
        }

        public void EndFromOwner()
        {
            closeFromOwner = true;
            StopNow();
            if (!IsDisposed) Close();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) safetyTimer.Dispose();
            base.Dispose(disposing);
        }
    }
}
