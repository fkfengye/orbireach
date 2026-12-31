//! 标量观察策略 ABI；不读取身份、凭据、时间或资源。
use crate::session_budget::phase_from_code;
use orbireach_session::{decide_observation, ObservationAction, ObservationFacts, StopReason};

#[no_mangle]
pub extern "C" fn orbireach_session_observation_abi_version() -> u32 {
    1
}

// 1 忽略、2 保持、3 重设、4 收紧；负数拒绝。0 next 表示已校验失败。
#[no_mangle]
pub extern "C" fn orbireach_session_observe_decision(
    phase: u8,
    next: u8,
    expires_in_future: u8,
    tightens_deadline: u8,
    started: i64,
    last_fresh: i64,
    now: i64,
) -> i32 {
    let Some(current) = phase_from_code(phase) else {
        return -5;
    };
    if next > 2 || expires_in_future > 1 || tightens_deadline > 1 {
        return -5;
    }
    let (Ok(started), Ok(last), Ok(now)) = (
        u64::try_from(started),
        u64::try_from(last_fresh),
        u64::try_from(now),
    ) else {
        return -5;
    };
    if last > now {
        return -5;
    }
    let facts = ObservationFacts {
        phase: phase_from_code(next),
        expires_in_future: expires_in_future == 1,
        tightens_deadline: tightens_deadline == 1,
    };
    match decide_observation(current, facts, started, last, now) {
        Ok(ObservationAction::IgnoreOlder) => 1,
        Ok(ObservationAction::KeepDeadline) => 2,
        Ok(ObservationAction::ResetDeadline) => 3,
        Ok(ObservationAction::ShortenDeadline) => 4,
        Err(StopReason::StaleResponse) => -1,
        Err(StopReason::AuthorizationRemoved) => -2,
        Err(StopReason::AuthorizationRegressed) => -3,
        Err(StopReason::AuthorizationExpired) => -4,
        Err(_) => -5,
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn ffi_validates_scalars_and_actions() {
        assert_eq!(orbireach_session_observation_abi_version(), 1);
        let decide = |p, n, f, s| orbireach_session_observe_decision(p, n, f, s, 101, 100, 101);
        assert_eq!(decide(1, 2, 1, 1), 3);
        assert_eq!(decide(2, 2, 1, 1), 4);
        assert_eq!(decide(2, 2, 1, 0), 2);
        assert_eq!(decide(2, 1, 0, 1), -3);
        assert_eq!(decide(2, 0, 0, 0), -2);
        assert_eq!(decide(2, 2, 0, 1), -4);
        assert_eq!(decide(0, 2, 1, 1), -5);
        assert_eq!(decide(1, 3, 1, 1), -5);
        assert_eq!(decide(1, 2, 2, 1), -5);
        assert_eq!(decide(1, 2, 1, 2), -5);
        assert_eq!(
            orbireach_session_observe_decision(1, 0, 0, 0, 99, 100, 101),
            1
        );
        assert_eq!(
            orbireach_session_observe_decision(1, 0, 0, 0, 102, 100, 101),
            -1
        );
        assert_eq!(
            orbireach_session_observe_decision(1, 2, 1, 0, -1, 100, 101),
            -5
        );
        assert_eq!(
            orbireach_session_observe_decision(1, 2, 1, 0, 101, 102, 101),
            -5
        );
    }
}
