using System;
using System.Diagnostics;
using System.Globalization;

namespace RemoteLink
{
    // 授权停止不可逆。新媒体事件不能刷新信令预算，只有匹配的最新服务端快照可以。
    internal sealed class SessionSafetyLease
    {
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
            int limit = RustSessionBudget.AuthorizationCap(phase);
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
            return RustSessionBudget.IsFresh(requestStarted, currentTicks);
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
            int remaining = RustSessionBudget.Remaining(wallRemaining, monotonicRemaining,
                lastFreshSignal, currentTicks);
            if (remaining > 0) return remaining;

            Stop(RustSessionBudget.Failure(remaining));
            return 0;
        }

        public bool Observe(Session session, long requestStarted)
        {
            if (Remaining() == 0) return false;
            var currentWall = lastWallTime;
            long currentTicks = lastMonotonicTime;

            DateTimeOffset expires;
            bool valid = TryValidateSession(session, out expires);
            ObservationDecision decision = RustSessionObservation.Decide(phase,
                valid ? session.state : null, valid && expires > currentWall,
                valid && expires < authorizationDeadline, requestStarted, lastFreshSignal, currentTicks);
            // 旧响应不刷新期限；任何停止或无效快照不能授予权限。
            if (decision == ObservationDecision.IgnoreOlder) return true;
            if (!valid || !ApplyDeadline(decision, session.state, expires, currentWall, currentTicks))
            {
                Stop(RustSessionObservation.Failure(decision));
                return false;
            }
            lastFreshSignal = requestStarted;
            return Remaining() > 0;
        }

        private bool ApplyDeadline(ObservationDecision decision, string nextPhase,
            DateTimeOffset expires, DateTimeOffset currentWall, long currentTicks)
        {
            switch (decision)
            {
                case ObservationDecision.ResetDeadline:
                    phase = nextPhase;
                    SetDeadline(expires, currentWall, currentTicks, RustSessionBudget.AuthorizationCap(nextPhase));
                    return true;
                case ObservationDecision.ShortenDeadline:
                    authorizationDeadline = expires;
                    monotonicDeadline = Math.Min(monotonicDeadline,
                        currentTicks + MillisecondsBetween(expires, currentWall));
                    return true;
                case ObservationDecision.KeepDeadline:
                    return true;
                default:
                    return false;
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
