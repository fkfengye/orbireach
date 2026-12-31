//! 快照观察的纯决策。调用者必须先检查现有租约仍有预算。
use crate::{request_is_fresh, Phase, StopReason};

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct ObservationFacts {
    pub phase: Option<Phase>,
    pub expires_in_future: bool,
    pub tightens_deadline: bool,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum ObservationAction {
    IgnoreOlder,
    KeepDeadline,
    ResetDeadline,
    ShortenDeadline,
}

/// 输入是调用端校验的快照事实，不代表授权来源；不能恢复停止的租约。
pub fn decide_observation(
    current_phase: Phase,
    facts: ObservationFacts,
    request_started_ms: u64,
    last_fresh_ms: u64,
    now_ms: u64,
) -> Result<ObservationAction, StopReason> {
    if request_started_ms < last_fresh_ms {
        return Ok(ObservationAction::IgnoreOlder);
    }
    if !request_is_fresh(request_started_ms, now_ms) {
        return Err(StopReason::StaleResponse);
    }
    let next_phase = facts.phase.ok_or(StopReason::AuthorizationRemoved)?;
    if current_phase == Phase::Accepted && next_phase == Phase::Requested {
        return Err(StopReason::AuthorizationRegressed);
    }
    if !facts.expires_in_future {
        return Err(StopReason::AuthorizationExpired);
    }
    if current_phase == Phase::Requested && next_phase == Phase::Accepted {
        return Ok(ObservationAction::ResetDeadline);
    }
    if facts.tightens_deadline {
        return Ok(ObservationAction::ShortenDeadline);
    }
    Ok(ObservationAction::KeepDeadline)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn precedence_is_explicit() {
        let removed = ObservationFacts {
            phase: None,
            expires_in_future: false,
            tightens_deadline: true,
        };
        let regression = ObservationFacts {
            phase: Some(Phase::Requested),
            ..removed
        };
        assert_eq!(
            decide_observation(Phase::Accepted, removed, 99, 100, 101),
            Ok(ObservationAction::IgnoreOlder)
        );
        assert_eq!(
            decide_observation(Phase::Accepted, removed, 102, 100, 101),
            Err(StopReason::StaleResponse)
        );
        assert_eq!(
            decide_observation(Phase::Accepted, removed, 101, 100, 101),
            Err(StopReason::AuthorizationRemoved)
        );
        assert_eq!(
            decide_observation(Phase::Accepted, regression, 101, 100, 101),
            Err(StopReason::AuthorizationRegressed)
        );
        assert_eq!(
            decide_observation(Phase::Requested, regression, 101, 100, 101),
            Err(StopReason::AuthorizationExpired)
        );
    }

    #[test]
    fn only_valid_acceptance_resets_deadline() {
        let mut facts = ObservationFacts {
            phase: Some(Phase::Accepted),
            expires_in_future: true,
            tightens_deadline: true,
        };
        assert_eq!(
            decide_observation(Phase::Requested, facts, 101, 100, 101),
            Ok(ObservationAction::ResetDeadline)
        );
        assert_eq!(
            decide_observation(Phase::Accepted, facts, 101, 100, 101),
            Ok(ObservationAction::ShortenDeadline)
        );
        facts.tightens_deadline = false;
        assert_eq!(
            decide_observation(Phase::Accepted, facts, 101, 100, 101),
            Ok(ObservationAction::KeepDeadline)
        );
    }
}
