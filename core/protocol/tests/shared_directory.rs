use orbireach_protocol::{CommandFields, DeviceCode, DirectoryCommand, Operation};

const VECTORS: &str = include_str!("../../../tests/contracts/directory-v1.tsv");

fn operation(name: &str) -> Option<Operation> {
    Some(match name {
        "list" => Operation::List,
        "begin" => Operation::Begin,
        "approve" => Operation::Approve,
        "reject" => Operation::Reject,
        "revoke" => Operation::Revoke,
        "view-ready" => Operation::ViewReady,
        "view-pause" => Operation::ViewPause,
        "view-request" => Operation::ViewRequest,
        "view-accept" => Operation::ViewAccept,
        "view-reject" => Operation::ViewReject,
        "view-end" => Operation::ViewEnd,
        "view-signal" => Operation::ViewSignal,
        _ => return None,
    })
}

fn sdp(value: &str) -> String {
    if let Some(count) = value.strip_prefix("@ascii:") {
        return format!("v=0{}", "x".repeat(count.parse().unwrap()));
    }
    if let Some(count) = value.strip_prefix("@han:") {
        return format!("v=0{}", "中".repeat(count.parse().unwrap()));
    }
    value.to_string()
}

fn verify_command(row: &[&str]) {
    assert_eq!(row.len(), 12, "command columns");
    let command = operation(row[5]).map(|op| DirectoryCommand {
        operation: op,
        fields: CommandFields {
            peer_id: row[6].into(),
            fingerprint: row[7].into(),
            proposal_id: row[8].into(),
            session_id: row[9].into(),
            signal_kind: row[10].into(),
            sdp: sdp(row[11]),
        },
    });
    let wire = command
        .as_ref()
        .is_some_and(|c| c.validate_for_wire().is_ok());
    let queue = command
        .as_ref()
        .is_some_and(|c| c.validate_for_queue().is_ok());
    assert_eq!(wire, row[2] == "1", "{} wire", row[1]);
    assert_eq!(queue, row[3] == "1", "{} queue", row[1]);
}

#[test]
fn shared_directory_v1() {
    let (mut devices, mut commands) = (0, 0);
    for line in VECTORS
        .lines()
        .filter(|line| !line.starts_with('#') && !line.is_empty())
    {
        let row: Vec<_> = line
            .split('\t')
            .map(|cell| if cell == "~" { "" } else { cell })
            .collect();
        match row[0] {
            "device" => {
                assert_eq!(row.len(), 4);
                assert_eq!(
                    DeviceCode::parse(row[3]).is_ok(),
                    row[2] == "1",
                    "{}",
                    row[1]
                );
                devices += 1;
            }
            "command" => {
                verify_command(&row);
                commands += 1;
            }
            other => panic!("unexpected fixture type: {other}"),
        }
    }
    assert_eq!((devices, commands), (16, 38));
}
