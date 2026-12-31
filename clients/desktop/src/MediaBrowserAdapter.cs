using System;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace RemoteLink
{
    // 媒体 SDK 边界只由当前原生窗口在 UI 线程调用。
    internal interface IMediaBrowser : IDisposable
    {
        Control Control { get; }
        Task CreateEnvironmentAsync(string runtimeFolder);
        Task InitializeControlAsync();
        void Configure(string contentFolder, Func<string, bool> mayCapture,
            Action<string, string> onMessage, Action processFailed);
        void Navigate();
        void Post(string json);
    }

    internal sealed class MediaBrowserAdapter : IMediaBrowser
    {
        private readonly WebView2 view = new WebView2 { Dock = DockStyle.Fill };
        private CoreWebView2Environment environment;
        private bool disposed;
        private readonly ClientDiagnostics diagnostics = new ClientDiagnostics("media-browser");

        public Control Control { get { return view; } }

        public async Task CreateEnvironmentAsync(string runtimeFolder)
        {
            var created = await CoreWebView2Environment.CreateAsync(null, runtimeFolder);
            if (!disposed) environment = created;
        }

        public Task InitializeControlAsync()
        {
            if (disposed) throw new ObjectDisposedException("MediaBrowserAdapter");
            return view.EnsureCoreWebView2Async(environment);
        }

        public void Configure(string contentFolder, Func<string, bool> mayCapture,
            Action<string, string> onMessage, Action processFailed)
        {
            if (disposed) throw new ObjectDisposedException("MediaBrowserAdapter");
            var browser = view.CoreWebView2;
            browser.SetVirtualHostNameToFolderMapping("remotehub-media.local", contentFolder,
                CoreWebView2HostResourceAccessKind.DenyCors);
            ConfigureSettings(browser);
            BindPageRestrictions(browser, mayCapture);
            browser.WebMessageReceived += (sender, args) =>
            {
                if (disposed) return;
                string raw;
                try { raw = args.WebMessageAsJson; }
                catch (Exception error)
                {
                    diagnostics.Report("web-message", "read_failed", error);
                    return;
                }
                onMessage(args.Source, raw);
            };
            browser.ProcessFailed += (sender, args) => { if (!disposed) processFailed(); };
        }

        private static void ConfigureSettings(CoreWebView2 browser)
        {
            browser.Settings.AreDevToolsEnabled = false;
            browser.Settings.AreDefaultContextMenusEnabled = false;
            browser.Settings.IsStatusBarEnabled = false;
            browser.Settings.AreHostObjectsAllowed = false;
            browser.Settings.IsWebMessageEnabled = true;
        }

        private static void BindPageRestrictions(CoreWebView2 browser, Func<string, bool> mayCapture)
        {
            // 仅本地捆绑页面可导航；不改变既有同步系统捕获许可规则。
            browser.NavigationStarting += (sender, args) =>
            {
                if (!MediaPageProtocol.IsLocalPage(args.Uri)) args.Cancel = true;
            };
            browser.NewWindowRequested += (sender, args) => args.Handled = true;
            browser.PermissionRequested += (sender, args) => args.State = CoreWebView2PermissionState.Deny;
            browser.ScreenCaptureStarting += (sender, args) =>
            {
                if (!mayCapture(browser.Source)) args.Cancel = true;
            };
        }

        public void Navigate()
        {
            if (disposed) return;
            view.CoreWebView2.Navigate(MediaPageProtocol.PageUri.AbsoluteUri);
        }

        public void Post(string json)
        {
            if (disposed) return;
            var browser = view.CoreWebView2;
            if (browser == null || !MediaPageProtocol.IsLocalPage(browser.Source)) return;
            browser.PostWebMessageAsJson(json);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            environment = null;
            view.Dispose();
        }
    }
}
