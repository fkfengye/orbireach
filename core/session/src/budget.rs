//! 会话时限纯规则；平台负责读取时钟与授权快照。
use crate::{Phase, StopReason};

pub const SIGNAL_SILENCE_MS: u64 = 5_000;

pub fn authorization_cap_ms(phase: Phase) -> i64 {
    match phase {
        Phase::Requested => 90_000,
        Phase::Accepted => 1_800_000,
    }
}

pub fn request_is_fresh(request_ms: u64, current_ms: u64) -> bool {
    current_ms
        .checked_sub(request_ms)
        .is_some_and(|age| age < SIGNAL_SILENCE_MS)
}

/// 墙钟与单调钟任一到期优先停止，信令不能延长绝对授权。
pub fn remaining_budget_ms(
    wall_remaining: i64,
    monotonic_remaining: u64,
    signal_age: u64,
) -> Result<u64, StopReason> {
    if wall_remaining <= 0 || monotonic_remaining == 0 {
        return Err(StopReason::AuthorizationExpired);
    }
    let signal_remaining = SIGNAL_SILENCE_MS.saturating_sub(signal_age);
    if signal_remaining == 0 {
        return Err(StopReason::SignalingExpired);
    }
    Ok((wall_remaining as u64)
        .min(monotonic_remaining)
        .min(signal_remaining))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn boundary_budgets_and_priority() {
        assert_eq!(remaining_budget_ms(10000, 10000, 4999), Ok(1));
        assert_eq!(
            remaining_budget_ms(10000, 10000, 5000),
            Err(StopReason::SignalingExpired)
        );
        assert_eq!(
            remaining_budget_ms(0, 10000, 5000),
            Err(StopReason::AuthorizationExpired)
        );
        assert_eq!(
            remaining_budget_ms(10000, 0, 5000),
            Err(StopReason::AuthorizationExpired)
        );
        assert_eq!(remaining_budget_ms(20, 10, 0), Ok(10));
        assert!(!request_is_fresh(101, 100));
        assert!(request_is_fresh(100, 5099));
        assert!(!request_is_fresh(100, 5100));
    }
}
