using System;
using System.Diagnostics;
using System.Globalization;

namespace RemoteLink
{
    // 授权停止不可逆。新媒体事件不能刷新信令预算，只有匹配的最新服务端快照可以。
    internal sealed class SessionSafetyLease
    {
        public const int SilenceLimitMs = 5000;
        private const int RequestedAuthorizationLimitMs = 90000;
        private const int AcceptedAuthorizationLimitMs = 1800000;

        private readonly Func<DateTimeOffset> wallClock;
        private readonly Func<long> monotonicClock;
        private readonly string sessionId;
        private readonly string hostId;
        private readonly string viewerId;

        private DateTimeOffset lastWallTime;
        private DateTimeOffset authorizationDeadline;
        private long lastMonotonicTime;
        private long lastFreshSignal;
        private long monotonicDeadline;
        private string phase;
        private bool stopped;

        public string SessionId { get { return sessionId; } }
        public string Phase { get { return phase; } }
        public string Failure { get; private set; }

        public static long NowTicks()
        {
            return (long)(Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency);
        }

        public SessionSafetyLease(Session s, long requestStarted,
            Func<DateTimeOffset> wall = null, Func<long> ticks = null)
        {
            wallClock = wall ?? (() => DateTimeOffset.UtcNow);
            monotonicClock = ticks ?? NowTicks;
            if (s == null || String.IsNullOrEmpty(s.id) || String.IsNullOrEmpty(s.host)
                || String.IsNullOrEmpty(s.viewer) || s.host == s.viewer)
            {
                throw new ArgumentException("Invalid session");
            }

            sessionId = s.id;
            hostId = s.host;
            viewerId = s.viewer;
            lastWallTime = wallClock();
            lastMonotonicTime = monotonicClock();
            lastFreshSignal = requestStarted;

            DateTimeOffset expires;
            if (!TryValidateSession(s, out expires) || !IsFreshRequest(requestStarted, lastMonotonicTime))
            {
                Stop("invalid or stale authorization");
                return;
            }

            phase = s.state;
            int limit = phase == "requested" ? RequestedAuthorizationLimitMs : AcceptedAuthorizationLimitMs;
            SetDeadline(expires, lastWallTime, lastMonotonicTime, limit);
        }

        public bool IsOlder(long started)
        {
            return started < lastFreshSignal;
        }

        private bool TryValidateSession(Session session, out DateTimeOffset expires)
        {
            expires = default(DateTimeOffset);
            if (session == null || session.id != sessionId || session.host != hostId
                || session.viewer != viewerId || session.scope != "view"
                || (session.state != "accepted" && session.state != "requested")
                || String.IsNullOrEmpty(session.expires))
            {
                return false;
            }

            // 无时区信息的过期时间会受本机时区影响，必须拒绝。
            if (!HasExplicitOffset(session.expires)) return false;
            return DateTimeOffset.TryParse(session.expires, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out expires);
        }

        private static bool HasExplicitOffset(string value)
        {
            return value.EndsWith("Z", StringComparison.OrdinalIgnoreCase)
                || (value.Length >= 6
                    && (value[value.Length - 6] == '+' || value[value.Length - 6] == '-')
                    && value[value.Length - 3] == ':');
        }

        private static bool IsFreshRequest(long requestStarted, long currentTicks)
        {
            return requestStarted <= currentTicks
                && currentTicks - requestStarted < SilenceLimitMs;
        }

        private void SetDeadline(DateTimeOffset expires, DateTimeOffset currentWall,
            long currentTicks, int maximumDurationMs)
        {
            var bounded = currentWall.AddMilliseconds(maximumDurationMs);
            authorizationDeadline = expires < bounded ? expires : bounded;
            monotonicDeadline = currentTicks + MillisecondsBetween(authorizationDeadline, currentWall);

            if (monotonicDeadline <= currentTicks) Stop("authorization expired");
        }

        private static long MillisecondsBetween(DateTimeOffset end, DateTimeOffset start)
        {
            return (long)Math.Floor((end - start).TotalMilliseconds);
        }

        public void Stop(string reason)
        {
            if (stopped) return;
            stopped = true;
            Failure = reason;
        }

        public int Remaining()
        {
            if (stopped) return 0;

            var currentWall = wallClock();
            long currentTicks = monotonicClock();
            if (currentWall < lastWallTime || currentTicks < lastMonotonicTime)
            {
                Stop("unsafe clock");
                return 0;
            }

            lastWallTime = currentWall;
            lastMonotonicTime = currentTicks;

            long wallRemaining = MillisecondsBetween(authorizationDeadline, currentWall);
            long monotonicRemaining = monotonicDeadline - currentTicks;
            long signalRemaining = SilenceLimitMs - (currentTicks - lastFreshSignal);
            long remaining = Math.Min(Math.Min(wallRemaining, monotonicRemaining), signalRemaining);

            if (remaining > 0) return (int)remaining;

            Stop(wallRemaining <= 0 || monotonicRemaining <= 0
                ? "authorization expired" : "signaling lease expired");
            return 0;
        }

        public bool Observe(Session session, long requestStarted)
        {
            if (Remaining() == 0) return false;
            var currentWall = lastWallTime;
            long currentTicks = lastMonotonicTime;

            // 旧请求晚到不更新预算；停掉的授权不能被晚到响应恢复。
            if (IsOlder(requestStarted)) return true;
            if (!IsFreshRequest(requestStarted, currentTicks))
            {
                Stop("stale signaling response");
                return false;
            }

            DateTimeOffset expires;
            if (!TryValidateSession(session, out expires))
            {
                Stop("authorization removed or invalid");
                return false;
            }

            if (phase == "accepted" && session.state != "accepted")
            {
                Stop("authorization regressed");
                return false;
            }

            if (expires <= currentWall)
            {
                Stop("authorization expired");
                return false;
            }

            UpdateDeadline(session.state, expires, currentWall, currentTicks);
            lastFreshSignal = requestStarted;
            return Remaining() > 0;
        }

        private void UpdateDeadline(string nextPhase, DateTimeOffset expires,
            DateTimeOffset currentWall, long currentTicks)
        {
            // 只有 requested -> accepted 这一状态边界可以延长绝对授权时限。
            if (phase == "requested" && nextPhase == "accepted")
            {
                phase = "accepted";
                SetDeadline(expires, currentWall, currentTicks, AcceptedAuthorizationLimitMs);
                return;
            }

            if (expires < authorizationDeadline)
            {
                authorizationDeadline = expires;
                monotonicDeadline = Math.Min(monotonicDeadline,
                    currentTicks + MillisecondsBetween(expires, currentWall));
            }
        }

        public int AuthorizationSeconds
        {
            get
            {
                if (Remaining() <= 0) return 0;
                double remaining = Math.Min((authorizationDeadline - lastWallTime).TotalMilliseconds,
                    monotonicDeadline - lastMonotonicTime);
                return (int)Math.Ceiling(remaining / 1000.0);
            }
        }

        public bool Accepted
        {
            get { return phase == "accepted" && Remaining() > 0; }
        }
    }
}
