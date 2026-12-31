use orbireach_session::{AuthorizationLease, ClockSample, Phase, StopReason, ViewSnapshot};

const WALL_BASE: i64 = 1_767_225_600_000;
const TICK_BASE: u64 = 100_000;

enum State {
    Active(AuthorizationLease),
    Rejected(StopReason),
}

impl State {
    fn result(&mut self, clock: ClockSample) -> (bool, u64, &'static str) {
        match self {
            Self::Active(lease) => {
                let remaining = lease.remaining_ms(clock);
                (
                    lease.accepted(clock),
                    remaining,
                    reason(lease.stop_reason()),
                )
            }
            Self::Rejected(error) => (false, 0, reason(Some(*error))),
        }
    }
}

fn reason(value: Option<StopReason>) -> &'static str {
    match value {
        None => "-",
        Some(StopReason::InvalidAuthorization) => "invalid",
        Some(StopReason::AuthorizationExpired) => "expired",
        Some(StopReason::SignalingExpired) => "silence",
        Some(StopReason::UnsafeClock) => "clock",
        Some(StopReason::StaleResponse) => "stale",
        Some(StopReason::AuthorizationRemoved) => "removed",
        Some(StopReason::AuthorizationRegressed) => "regressed",
        Some(StopReason::LocalStop) => "local-stop",
    }
}

fn snapshot(kind: &str, expires: &str) -> Option<ViewSnapshot> {
    if kind == "missing" {
        return None;
    }
    let mut value = ViewSnapshot {
        id: "session".into(),
        host: "host".into(),
        viewer: "viewer".into(),
        phase: Phase::Accepted,
        expires_wall_ms: WALL_BASE + expires.parse::<i64>().unwrap(),
    };
    match kind {
        "accepted" => (),
        "requested" => value.phase = Phase::Requested,
        "wrong-host" => value.host = "other".into(),
        "wrong-viewer" => value.viewer = "other".into(),
        "wrong-session" => value.id = "other".into(),
        _ => panic!("unknown snapshot {kind}"),
    }
    Some(value)
}

fn apply(state: &mut Option<State>, fields: &[&str], clock: ClockSample) -> Option<bool> {
    let request = || TICK_BASE + fields[4].parse::<u64>().unwrap();
    match fields[1] {
        "begin" => {
            let value = snapshot(fields[5], fields[6]).unwrap();
            *state = Some(match AuthorizationLease::new(value, request(), clock) {
                Ok(lease) => State::Active(lease),
                Err(error) => State::Rejected(error),
            });
            None
        }
        "observe" => {
            let next = snapshot(fields[5], fields[6]);
            Some(match state.as_mut().unwrap() {
                State::Active(lease) => lease.observe(next.as_ref(), request(), clock),
                State::Rejected(_) => false,
            })
        }
        "stop" => {
            if let State::Active(lease) = state.as_mut().unwrap() {
                lease.stop(StopReason::LocalStop);
            }
            None
        }
        "tick" => None,
        _ => panic!("unknown action"),
    }
}

#[test]
fn shared_session_lease_v1() {
    let fixture = include_str!("../../../tests/contracts/session-lease-v1.tsv");
    let mut state = None;
    let mut current = "";
    let mut seen = std::collections::HashSet::new();
    let mut count = 0;
    for (index, line) in fixture.lines().enumerate().skip(1) {
        let fields: Vec<_> = line.split('\t').collect();
        assert_eq!(fields.len(), 11, "row {}", index + 1);
        let label = format!("{} row {}", fields[0], index + 1);
        if fields[0] != current {
            assert!(seen.insert(fields[0]), "{label}: repeated scenario");
            assert_eq!(fields[1], "begin", "{label}");
            current = fields[0];
            state = None;
        } else {
            assert_ne!(fields[1], "begin", "{label}");
        }
        let clock = ClockSample {
            wall_ms: WALL_BASE + fields[2].parse::<i64>().unwrap(),
            monotonic_ms: TICK_BASE + fields[3].parse::<u64>().unwrap(),
        };
        let observed = apply(&mut state, &fields, clock);
        let (accepted, remaining, failure) = state.as_mut().unwrap().result(clock);
        assert_eq!(if accepted { "1" } else { "0" }, fields[7], "{label}");
        assert_eq!(remaining, fields[8].parse::<u64>().unwrap(), "{label}");
        assert_eq!(failure, fields[9], "{label}");
        assert_eq!(
            observed.map_or("-", |value| if value { "1" } else { "0" }),
            fields[10],
            "{label}"
        );
        count += 1;
    }
    assert!(seen.len() >= 33 && count >= 101, "incomplete fixture");
    println!("PASS {} scenarios, {count} session steps", seen.len());
}
