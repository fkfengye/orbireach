//! 固定标量 C ABI：仅计算预算，不创建授权、句柄或平台时钟。
use orbireach_session::{
    authorization_cap_ms, remaining_budget_ms, request_is_fresh, Phase, StopReason,
};

#[no_mangle]
pub extern "C" fn orbireach_session_budget_abi_version() -> u32 {
    1
}

#[no_mangle]
pub extern "C" fn orbireach_session_cap_ms(phase: u8) -> i64 {
    phase_from_code(phase).map_or(0, authorization_cap_ms)
}

pub(crate) fn phase_from_code(code: u8) -> Option<Phase> {
    match code {
        1 => Some(Phase::Requested),
        2 => Some(Phase::Accepted),
        _ => None,
    }
}

#[no_mangle]
pub extern "C" fn orbireach_session_request_fresh(started: i64, now: i64) -> u8 {
    match (u64::try_from(started), u64::try_from(now)) {
        (Ok(started), Ok(now)) => u8::from(request_is_fresh(started, now)),
        _ => 0,
    }
}

// 正数：剩余毫秒；负数：-1 授权到期，-2 信令到期，-3 无效时钟。
#[no_mangle]
pub extern "C" fn orbireach_session_remaining_ms(
    wall_remaining: i64,
    monotonic_remaining: i64,
    last_fresh: i64,
    now: i64,
) -> i32 {
    let age = match (u64::try_from(last_fresh), u64::try_from(now)) {
        (Ok(last_fresh), Ok(now)) => now.checked_sub(last_fresh),
        _ => None,
    };
    let Some(age) = age else { return -3 };
    match remaining_budget_ms(wall_remaining, monotonic_remaining.max(0) as u64, age) {
        Ok(value) => i32::try_from(value).unwrap_or(-3),
        Err(StopReason::AuthorizationExpired) => -1,
        Err(StopReason::SignalingExpired) => -2,
        Err(_) => -3,
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn ffi_budget_rejects_invalid_inputs() {
        assert_eq!(orbireach_session_budget_abi_version(), 1);
        assert_eq!(orbireach_session_cap_ms(1), 90000);
        assert_eq!(orbireach_session_cap_ms(2), 1800000);
        assert_eq!(orbireach_session_cap_ms(0), 0);
        assert_eq!(orbireach_session_request_fresh(-1, 0), 0);
        assert_eq!(orbireach_session_request_fresh(10, 9), 0);
        assert_eq!(
            orbireach_session_remaining_ms(10000, 10000, 100000, 104999),
            1
        );
        assert_eq!(
            orbireach_session_remaining_ms(10000, 10000, 100000, 105000),
            -2
        );
        assert_eq!(orbireach_session_remaining_ms(0, -1, 100000, 105000), -1);
        assert_eq!(
            orbireach_session_remaining_ms(10000, 10000, 100001, 100000),
            -3
        );
        assert_eq!(
            orbireach_session_remaining_ms(i64::MAX, i64::MAX, 0, i64::MAX),
            -2
        );
    }
}
