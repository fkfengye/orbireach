using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RemoteLink
{
    // UI 线程内的单会话协调器；只协调已授权观看，不持有凭据或注入输入。
    internal sealed class SecureViewController : IDisposable
    {
        private readonly Form owner;
        private readonly Func<DirectoryCommand, bool> send;
        private readonly Action abort;
        private readonly bool synthetic;
        private readonly ClientDiagnostics diagnostics = new ClientDiagnostics("secure-view");
        private readonly HashSet<string> retiredSessions = new HashSet<string>();
        private readonly Timer clock = new Timer { Interval = 200 };

        private DirectorySnapshot latest;
        private Session active;
        private SessionSafetyLease lease;
        private MediaWindow media;
        private string outgoingPeer;
        private string lastSignal;
        private bool hostPrepared;
        private bool disposed;
        private bool requestPending;
        private bool receiveRequested;

        internal event Action Changed;
        internal string Status { get; private set; }
        internal bool HasSession { get { return active != null || requestPending; } }
        internal bool ReceiveEnabled { get { return latest != null && latest.receiveEnabled; } }
        internal bool VideoSeen { get { return media != null && media.VideoSeen; } }
        internal bool Connected { get { return media != null && media.Connected; } }

        internal bool Incoming
        {
            get
            {
                return active != null && latest != null && active.host == latest.selfDeviceId
                    && active.state == "requested" && media == null;
            }
        }

        internal SecureViewController(Form owner, Func<DirectoryCommand, bool> send,
            Action abort, bool synthetic = false)
        {
            this.owner = owner;
            this.send = send;
            this.abort = abort;
            this.synthetic = synthetic;
            Status = "等待连接";
            clock.Tick += (sender, args) =>
            {
                if (active != null && (lease == null || lease.Remaining() <= 0))
                    Stop("连接已停止", true);
            };
            clock.Start();
        }

        internal bool CanRequest(DirectoryPeer peer)
        {
            return !disposed && latest != null && !HasSession && peer != null && peer.paired && peer.canReceive;
        }

        private void NotifyChanged()
        {
            if (Changed != null) Changed();
        }

        private void SetStatus(string text)
        {
            Status = text;
            NotifyChanged();
        }

        private bool Queue(DirectoryCommand command)
        {
            return !disposed && latest != null && send(command);
        }

        private void QueueOrAbort(DirectoryCommand command)
        {
            if (Queue(command)) return;
            if (abort != null) abort();
        }

        internal bool SetReceive(bool enabled)
        {
            if (!Queue(new DirectoryCommand(enabled ? "view-ready" : "view-pause"))) return false;
            receiveRequested = enabled;
            if (!enabled && active != null && active.host == latest.selfDeviceId)
                Stop("已暂停接收连接", false);
            return true;
        }

        internal void Request(DirectoryPeer peer)
        {
            if (!CanRequest(peer)) return;
            if (!Queue(new DirectoryCommand("view-request", peer.deviceId, peer.fingerprint)))
            {
                SetStatus("请稍后重试");
                return;
            }

            outgoingPeer = peer.deviceId;
            requestPending = true;
            diagnostics.Report("request", "queued");
            SetStatus("正在请求连接…");
        }

        internal void Observe(DirectoryResponse response, long tick)
        {
            if (disposed) return;
            if (response == null || response.snapshot == null)
            {
                latest = null;
                Stop("已断开", false);
                return;
            }

            long fresh = (long)(tick * 1000.0 / Stopwatch.Frequency);
            latest = response.snapshot;
            HandleRejectedRequest(response);
            var next = latest.view;

            if (next == null)
            {
                HandleMissingSession(response.operation);
                return;
            }

            if (retiredSessions.Contains(next.id))
            {
                if (active != null) Stop("连接已停止", false);
                return;
            }

            bool valid = active == null ? TryBeginRequestedView(next, fresh) : TryUpdateActiveView(next, fresh);
            if (!valid) return;

            DeliverCurrentSignal();
            NotifyChanged();
        }

        private void HandleRejectedRequest(DirectoryResponse response)
        {
            if (response.operation != "view-request" || response.result != "rejected" || active != null) return;
            ClearPendingRequest();
            diagnostics.Report("request", "rejected");
            SetStatus("连接请求未通过");
        }

        private void HandleMissingSession(string operation)
        {
            if (operation == "view-request") ClearPendingRequest();
            if (active != null) Stop("连接已结束", false);
            else NotifyChanged();
        }

        private void ClearPendingRequest()
        {
            requestPending = false;
            outgoingPeer = null;
        }

        private bool TryBeginRequestedView(Session next, long fresh)
        {
            if (next.state != "requested")
            {
                RejectUnexpected(next);
                return false;
            }

            bool viewer = next.viewer == latest.selfDeviceId;
            bool host = next.host == latest.selfDeviceId;
            bool expectedViewerRequest = viewer && requestPending && outgoingPeer == next.host;
            bool permittedHostRequest = host && latest.receiveEnabled;
            if (!expectedViewerRequest && !permittedHostRequest)
            {
                RejectUnexpected(next);
                return false;
            }

            requestPending = false;
            active = next;
            hostPrepared = false;
            lastSignal = null;
            try { lease = new SessionSafetyLease(next, fresh); }
            catch (Exception error)
            {
                diagnostics.Report("authorization", "invalid_lease", error);
                RejectUnexpected(next);
                return false;
            }

            if (lease.Remaining() <= 0)
            {
                Stop("请求已失效", true);
                return false;
            }

            var peer = latest.peers.FirstOrDefault(item => item.deviceId == (viewer ? next.host : next.viewer));
            SetStatus(viewer ? "等待对方确认"
                : FriendlyDeviceCode.Format(peer == null ? null : peer.code) + " 请求观看屏幕");
            diagnostics.Report("authorization", "requested");
            return true;
        }

        private bool TryUpdateActiveView(Session next, long fresh)
        {
            if (active.id != next.id || lease == null || !lease.Observe(next, fresh))
            {
                Stop("连接已停止", true);
                return false;
            }

            string previousPhase = active.state;
            active = next;
            if (next.state == "accepted" && previousPhase == "requested")
            {
                if (!TryEnterAcceptedView(next)) return false;
            }

            if (media != null) media.RefreshLease();
            return true;
        }

        private bool TryEnterAcceptedView(Session session)
        {
            bool host = session.host == latest.selfDeviceId;
            if (host && (!hostPrepared || media == null))
            {
                Stop("连接未获得本机同意", true);
                return false;
            }

            diagnostics.Report("authorization", "accepted");
            SetStatus(host ? "正在共享屏幕" : "正在连接画面");
            if (!host && media == null) OpenMedia(false);
            return true;
        }

        private void DeliverCurrentSignal()
        {
            var signal = latest.signal;
            if (signal == null || active == null || lease == null || !lease.Accepted || media == null) return;
            if (signal.sessionId != active.id || lastSignal == signal.kind) return;

            lastSignal = signal.kind;
            Deliver(signal);
        }

        private void RejectUnexpected(Session session)
        {
            retiredSessions.Add(session.id);
            diagnostics.Report("authorization", "unexpected_session");
            QueueOrAbort(new DirectoryCommand("view-end", session: session.id));
            Stop("连接未获确认", false);
        }

        internal void Accept()
        {
            if (!Incoming || lease == null || lease.Remaining() <= 0) return;
            SetStatus("请选择要共享的画面");
            OpenMedia(true);
        }

        internal void Decline()
        {
            if (active == null) return;
            string sessionId = active.id;
            Stop("已拒绝连接", false);
            QueueOrAbort(new DirectoryCommand("view-reject", session: sessionId));
        }

        internal void End()
        {
            Stop("已断开连接", true);
        }

        private async void OpenMedia(bool host)
        {
            var session = active;
            var guard = lease;
            if (session == null || guard == null || guard.Remaining() <= 0 || media != null) return;

            MediaWindow window = null;
            try
            {
                window = CreateMediaWindow(session, guard, host);
                media = window;
                BindMediaWindow(window, session, guard, host);
                window.Show(owner);

                var completed = await Task.WhenAny(window.Ready, Task.Delay(15000));
                if (completed != window.Ready) throw new TimeoutException();
                await window.Ready;

                if (host && synthetic && media == window && active != null)
                    await window.Send("testCapture");
                if (!host && media == window && active != null && guard.Accepted)
                    await window.Send("viewerStart");
            }
            catch (Exception error)
            {
                diagnostics.Report("media", "open_failed", error);
                if (media == window) Stop("画面连接未建立", true);
            }
        }

        private MediaWindow CreateMediaWindow(Session session, SessionSafetyLease guard, bool host)
        {
            var peer = latest.peers.FirstOrDefault(item => item.deviceId == (host ? session.viewer : session.host));
            var window = new MediaWindow(guard, "设备 " + FriendlyDeviceCode.Format(peer == null ? null : peer.code),
                host, new object[0], synthetic);

            // 仅合成测试窗口使用离屏布局；正式交互仍由用户可见窗口确认。
            if (synthetic)
            {
                window.ShowInTaskbar = false;
                window.StartPosition = FormStartPosition.Manual;
                window.Location = new System.Drawing.Point(-1900, -1900);
                window.Opacity = 0;
            }

            return window;
        }

        private void BindMediaWindow(MediaWindow window, Session session, SessionSafetyLease guard, bool host)
        {
            window.MediaEvent += message => HandleMediaEvent(window, session, guard, host, message);
            window.LocalClosed += () => { if (media == window) Stop("已断开连接", true); };
        }

        private void HandleMediaEvent(MediaWindow window, Session session, SessionSafetyLease guard,
            bool host, Dictionary<string, object> message)
        {
            // 晚到事件必须与当前窗口、会话和授权预算全部匹配。
            if (media != window || active == null || active.id != session.id || guard.Remaining() <= 0) return;
            string kind = Convert.ToString(message["type"]);

            if (kind == "hostReady" && host && active.state == "requested" && !hostPrepared)
            {
                hostPrepared = true;
                if (!Queue(new DirectoryCommand("view-accept", session: session.id)))
                    Stop("连接未获确认", true);
            }
            else if ((kind == "offer" && !host) || (kind == "answer" && host))
            {
                ForwardMediaSignal(session, guard, kind, message);
            }
            else if (kind == "video" || kind == "connected")
            {
                SetStatus(host ? "正在共享屏幕" : "正在观看");
            }
            else if (kind == "ended" || kind == "error" || kind == "stopped")
            {
                Stop("连接已结束", true);
            }
        }

        private void ForwardMediaSignal(Session session, SessionSafetyLease guard, string kind,
            Dictionary<string, object> message)
        {
            object value;
            if (!guard.Accepted || !message.TryGetValue("sdp", out value) || !(value is string)
                || !Queue(new DirectoryCommand("view-signal", session: session.id, kind: kind, sdp: (string)value)))
            {
                Stop("连接已停止", true);
            }
        }

        private async void Deliver(DirectorySignal signal)
        {
            var window = media;
            try
            {
                if (window != null && lease != null && lease.Accepted)
                    await window.Send(signal.kind, signal.sdp);
            }
            catch (Exception error)
            {
                diagnostics.Report("media", "delivery_failed", error);
                if (media == window) Stop("画面连接未建立", true);
            }
        }

        private void Stop(string note, bool notify)
        {
            var session = active;
            var guard = lease;
            var window = media;

            active = null;
            ClearPendingRequest();
            hostPrepared = false;
            lastSignal = null;
            lease = null;
            media = null;

            if (session != null)
            {
                retiredSessions.Add(session.id);
                if (retiredSessions.Count > 1024 && abort != null) abort();
            }
            if (guard != null) guard.Stop(note);
            if (window != null) window.EndFromOwner();
            SetStatus(note);
            diagnostics.Report("session", "stopped");

            if (notify && session != null)
                QueueOrAbort(new DirectoryCommand("view-end", session: session.id));
        }

        public void Dispose()
        {
            if (disposed) return;
            bool pause = receiveRequested || ReceiveEnabled;
            Stop("已断开", true);
            if (pause) QueueOrAbort(new DirectoryCommand("view-pause"));
            disposed = true;
            clock.Dispose();
        }
    }
}
