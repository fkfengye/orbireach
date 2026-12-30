#![forbid(unsafe_code)]

//! 不依赖系统时钟、网络或 UI 的观看授权状态机。调用方必须传入已认证的会话快照。

pub const SIGNAL_SILENCE_MS: u64 = 5_000;
const REQUEST_CAP_MS: i64 = 90_000;
const ACCEPTED_CAP_MS: i64 = 1_800_000;

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct ClockSample {
    pub wall_ms: i64,
    pub monotonic_ms: u64,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Phase {
    Requested,
    Accepted,
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct ViewSnapshot {
    pub id: String,
    pub host: String,
    pub viewer: String,
    pub phase: Phase,
    pub expires_wall_ms: i64,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum StopReason {
    InvalidAuthorization,
    AuthorizationExpired,
    SignalingExpired,
    UnsafeClock,
    StaleResponse,
    AuthorizationRemoved,
    AuthorizationRegressed,
    LocalStop,
}

#[derive(Debug)]
pub struct AuthorizationLease {
    identity: ViewSnapshot,
    phase: Phase,
    last_clock: ClockSample,
    last_fresh_ms: u64,
    wall_deadline_ms: i64,
    monotonic_deadline_ms: u64,
    stopped: Option<StopReason>,
}

impl AuthorizationLease {
    pub fn new(
        snapshot: ViewSnapshot,
        request_started_ms: u64,
        now: ClockSample,
    ) -> Result<Self, StopReason> {
        if snapshot.id.is_empty()
            || snapshot.host.is_empty()
            || snapshot.viewer.is_empty()
            || snapshot.host == snapshot.viewer
            || !is_fresh(request_started_ms, now.monotonic_ms)
        {
            return Err(StopReason::InvalidAuthorization);
        }
        let (wall_deadline_ms, monotonic_deadline_ms) =
            bounded_deadline(snapshot.expires_wall_ms, snapshot.phase, now)?;
        Ok(Self {
            phase: snapshot.phase,
            identity: snapshot,
            last_clock: now,
            last_fresh_ms: request_started_ms,
            wall_deadline_ms,
            monotonic_deadline_ms,
            stopped: None,
        })
    }

    pub fn stop(&mut self, reason: StopReason) {
        if self.stopped.is_none() {
            self.stopped = Some(reason);
        }
    }

    pub fn stop_reason(&self) -> Option<StopReason> {
        self.stopped
    }

    pub fn remaining_ms(&mut self, now: ClockSample) -> u64 {
        if self.stopped.is_some() {
            return 0;
        }
        if now.wall_ms < self.last_clock.wall_ms || now.monotonic_ms < self.last_clock.monotonic_ms
        {
            self.stop(StopReason::UnsafeClock);
            return 0;
        }
        self.last_clock = now;
        let wall_budget = self.wall_deadline_ms.saturating_sub(now.wall_ms);
        let monotonic_budget = self.monotonic_deadline_ms.saturating_sub(now.monotonic_ms);
        if wall_budget <= 0 || monotonic_budget == 0 {
            self.stop(StopReason::AuthorizationExpired);
            return 0;
        }
        let signal_budget =
            SIGNAL_SILENCE_MS.saturating_sub(now.monotonic_ms.saturating_sub(self.last_fresh_ms));
        if signal_budget == 0 {
            self.stop(StopReason::SignalingExpired);
            return 0;
        }
        (wall_budget as u64)
            .min(monotonic_budget)
            .min(signal_budget)
    }

    pub fn accepted(&mut self, now: ClockSample) -> bool {
        self.phase == Phase::Accepted && self.remaining_ms(now) > 0
    }

    pub fn observe(
        &mut self,
        snapshot: Option<&ViewSnapshot>,
        request_started_ms: u64,
        now: ClockSample,
    ) -> bool {
        if self.remaining_ms(now) == 0 {
            return false;
        }
        // 老的在途响应不能刷新授权或复活已停止的会话。
        if request_started_ms < self.last_fresh_ms {
            return true;
        }
        if !is_fresh(request_started_ms, now.monotonic_ms) {
            self.stop(StopReason::StaleResponse);
            return false;
        }
        let next = match snapshot {
            Some(value) if self.matches_identity(value) => value,
            _ => {
                self.stop(StopReason::AuthorizationRemoved);
                return false;
            }
        };
        if self.phase == Phase::Accepted && next.phase != Phase::Accepted {
            self.stop(StopReason::AuthorizationRegressed);
            return false;
        }
        if next.expires_wall_ms <= now.wall_ms {
            self.stop(StopReason::AuthorizationExpired);
            return false;
        }
        if !self.update_deadline(next, now) {
            return false;
        }
        self.last_fresh_ms = request_started_ms;
        self.remaining_ms(now) > 0
    }

    fn matches_identity(&self, next: &ViewSnapshot) -> bool {
        self.identity.id == next.id
            && self.identity.host == next.host
            && self.identity.viewer == next.viewer
    }

    fn update_deadline(&mut self, next: &ViewSnapshot, now: ClockSample) -> bool {
        // 只有 requested → accepted 转换可延长绝对期限；持续心跳不能无限续期。
        if self.phase == Phase::Requested && next.phase == Phase::Accepted {
            match bounded_deadline(next.expires_wall_ms, Phase::Accepted, now) {
                Ok((wall, monotonic)) => {
                    self.phase = Phase::Accepted;
                    self.wall_deadline_ms = wall;
                    self.monotonic_deadline_ms = monotonic;
                }
                Err(error) => {
                    self.stop(error);
                    return false;
                }
            }
        } else if next.expires_wall_ms < self.wall_deadline_ms {
            self.wall_deadline_ms = next.expires_wall_ms;
            let duration = next.expires_wall_ms.saturating_sub(now.wall_ms) as u64;
            self.monotonic_deadline_ms = self
                .monotonic_deadline_ms
                .min(now.monotonic_ms.saturating_add(duration));
        }
        true
    }
}

fn is_fresh(request_ms: u64, current_ms: u64) -> bool {
    current_ms
        .checked_sub(request_ms)
        .is_some_and(|age| age < SIGNAL_SILENCE_MS)
}

fn bounded_deadline(
    expires_ms: i64,
    phase: Phase,
    now: ClockSample,
) -> Result<(i64, u64), StopReason> {
    let limit = match phase {
        Phase::Requested => REQUEST_CAP_MS,
        Phase::Accepted => ACCEPTED_CAP_MS,
    };
    let deadline = expires_ms.min(now.wall_ms.saturating_add(limit));
    let duration = deadline.saturating_sub(now.wall_ms);
    if duration <= 0 {
        return Err(StopReason::AuthorizationExpired);
    }
    Ok((deadline, now.monotonic_ms.saturating_add(duration as u64)))
}

#[cfg(test)]
mod tests {
    use super::*;

    fn clock(ms: u64) -> ClockSample {
        ClockSample {
            wall_ms: 10_000 + ms as i64,
            monotonic_ms: ms,
        }
    }

    fn snapshot(phase: Phase, expires: i64) -> ViewSnapshot {
        ViewSnapshot {
            id: "session".into(),
            host: "host".into(),
            viewer: "viewer".into(),
            phase,
            expires_wall_ms: expires,
        }
    }

    #[test]
    fn silent_signaling_stops_at_exact_limit() {
        let mut lease =
            AuthorizationLease::new(snapshot(Phase::Accepted, 60_000), 0, clock(0)).unwrap();
        assert_eq!(lease.remaining_ms(clock(4_999)), 1);
        assert_eq!(lease.remaining_ms(clock(5_000)), 0);
        assert_eq!(lease.stop_reason(), Some(StopReason::SignalingExpired));
        assert!(!lease.observe(
            Some(&snapshot(Phase::Accepted, 60_000)),
            5_001,
            clock(5_001)
        ));
    }

    #[test]
    fn same_phase_update_cannot_extend_absolute_deadline() {
        let mut lease =
            AuthorizationLease::new(snapshot(Phase::Accepted, 14_000), 0, clock(0)).unwrap();
        assert!(lease.observe(
            Some(&snapshot(Phase::Accepted, 60_000)),
            3_000,
            clock(3_000)
        ));
        assert_eq!(lease.remaining_ms(clock(4_000)), 0);
        assert_eq!(lease.stop_reason(), Some(StopReason::AuthorizationExpired));
    }

    #[test]
    fn accepted_transition_can_extend_requested_deadline() {
        let mut lease =
            AuthorizationLease::new(snapshot(Phase::Requested, 12_000), 0, clock(0)).unwrap();
        assert!(!lease.accepted(clock(1_000)));
        assert!(lease.observe(
            Some(&snapshot(Phase::Accepted, 60_000)),
            1_500,
            clock(1_500)
        ));
        assert!(lease.accepted(clock(2_000)));
    }

    #[test]
    fn old_response_does_not_renew_budget() {
        let next = snapshot(Phase::Accepted, 60_000);
        let mut lease = AuthorizationLease::new(next.clone(), 0, clock(0)).unwrap();
        assert!(lease.observe(Some(&next), 2_000, clock(2_000)));
        assert!(lease.observe(Some(&next), 1_999, clock(3_000)));
        assert_eq!(lease.remaining_ms(clock(7_000)), 0);
    }

    #[test]
    fn identity_and_state_must_not_regress() {
        let next = snapshot(Phase::Accepted, 60_000);
        let mut lease = AuthorizationLease::new(next.clone(), 0, clock(0)).unwrap();
        assert!(!lease.observe(Some(&snapshot(Phase::Requested, 60_000)), 100, clock(100)));
        assert_eq!(
            lease.stop_reason(),
            Some(StopReason::AuthorizationRegressed)
        );
        let mut separate = AuthorizationLease::new(next.clone(), 0, clock(0)).unwrap();
        let mut wrong = next;
        wrong.host = "other".into();
        assert!(!separate.observe(Some(&wrong), 100, clock(100)));
        assert_eq!(
            separate.stop_reason(),
            Some(StopReason::AuthorizationRemoved)
        );
    }

    #[test]
    fn clock_rollback_fails_closed() {
        let mut lease =
            AuthorizationLease::new(snapshot(Phase::Accepted, 60_000), 0, clock(0)).unwrap();
        assert!(lease.remaining_ms(clock(100)) > 0);
        assert_eq!(lease.remaining_ms(clock(99)), 0);
        assert_eq!(lease.stop_reason(), Some(StopReason::UnsafeClock));
    }
}
