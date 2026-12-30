#![forbid(unsafe_code)]

//! 共享设备目录协议的纯校验规则；不直接访问网络、密钥或界面。

pub const DEVICE_CODE_LENGTH: usize = 9;
pub const MAX_SDP_BYTES: usize = 60_000;

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct DeviceCode(u32);

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct InvalidDeviceCode;

impl DeviceCode {
    pub fn parse(value: &str) -> Result<Self, InvalidDeviceCode> {
        let bytes = value.as_bytes();
        if bytes.len() != DEVICE_CODE_LENGTH
            || bytes[0] == b'0'
            || !bytes.iter().all(u8::is_ascii_digit)
        {
            return Err(InvalidDeviceCode);
        }
        let number = value.parse::<u32>().map_err(|_| InvalidDeviceCode)?;
        Self::from_number(number)
    }

    pub fn from_number(number: u32) -> Result<Self, InvalidDeviceCode> {
        if (100_000_000..=999_999_999).contains(&number) {
            Ok(Self(number))
        } else {
            Err(InvalidDeviceCode)
        }
    }

    pub fn number(self) -> u32 {
        self.0
    }
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Operation {
    List,
    Begin,
    Approve,
    Reject,
    Revoke,
    ViewReady,
    ViewPause,
    ViewRequest,
    ViewAccept,
    ViewReject,
    ViewEnd,
    ViewSignal,
}

#[derive(Debug, Clone, PartialEq, Eq, Default)]
pub struct CommandFields {
    pub peer_id: String,
    pub fingerprint: String,
    pub proposal_id: String,
    pub session_id: String,
    pub signal_kind: String,
    pub sdp: String,
}

impl CommandFields {
    fn no_peer_fields(&self) -> bool {
        self.peer_id.is_empty() && self.fingerprint.is_empty() && self.proposal_id.is_empty()
    }

    fn no_session_fields(&self) -> bool {
        self.session_id.is_empty() && self.signal_kind.is_empty() && self.sdp.is_empty()
    }

    fn valid_peer_request(&self) -> bool {
        lower_hex(&self.peer_id, 32)
            && lower_hex(&self.fingerprint, 64)
            && self.proposal_id.is_empty()
            && self.no_session_fields()
    }

    fn valid_pairing_decision(&self) -> bool {
        self.peer_id.is_empty()
            && lower_hex(&self.fingerprint, 64)
            && lower_hex(&self.proposal_id, 32)
            && self.no_session_fields()
    }

    fn valid_session_decision(&self) -> bool {
        self.no_peer_fields()
            && lower_hex(&self.session_id, 32)
            && self.signal_kind.is_empty()
            && self.sdp.is_empty()
    }
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct DirectoryCommand {
    pub operation: Operation,
    pub fields: CommandFields,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum CommandError {
    InvalidFields,
    PollCannotBeQueued,
}

impl DirectoryCommand {
    pub fn validate_for_wire(&self) -> Result<(), CommandError> {
        let fields = &self.fields;
        let valid = match self.operation {
            Operation::List | Operation::ViewReady | Operation::ViewPause => {
                fields.no_peer_fields() && fields.no_session_fields()
            }
            Operation::Begin | Operation::ViewRequest => fields.valid_peer_request(),
            Operation::Approve | Operation::Reject => fields.valid_pairing_decision(),
            Operation::Revoke => {
                fields.peer_id.is_empty()
                    && lower_hex(&fields.fingerprint, 64)
                    && fields.proposal_id.is_empty()
                    && fields.no_session_fields()
            }
            Operation::ViewAccept | Operation::ViewReject | Operation::ViewEnd => {
                fields.valid_session_decision()
            }
            Operation::ViewSignal => {
                fields.no_peer_fields()
                    && lower_hex(&fields.session_id, 32)
                    && matches!(fields.signal_kind.as_str(), "offer" | "answer")
                    && valid_sdp(&fields.sdp)
            }
        };
        if valid {
            Ok(())
        } else {
            Err(CommandError::InvalidFields)
        }
    }

    // list 为传输层轮询操作，不进入用户命令队列。
    pub fn validate_for_queue(&self) -> Result<(), CommandError> {
        if self.operation == Operation::List {
            return Err(CommandError::PollCannotBeQueued);
        }
        self.validate_for_wire()
    }
}

fn lower_hex(value: &str, length: usize) -> bool {
    value.len() == length
        && value
            .bytes()
            .all(|byte| byte.is_ascii_digit() || (b'a'..=b'f').contains(&byte))
}

pub fn valid_sdp(value: &str) -> bool {
    value.starts_with("v=0") && value.len() <= MAX_SDP_BYTES
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn device_codes_are_exact_nine_ascii_digits() {
        for valid in ["100000000", "123456789", "999999999"] {
            let code = DeviceCode::parse(valid).expect("valid fixture");
            assert!(DeviceCode::from_number(code.number()).is_ok());
        }
        for invalid in [
            "",
            "012345678",
            "12345678",
            "1234567890",
            "123 56789",
            "１２３４５６７８９",
        ] {
            assert_eq!(DeviceCode::parse(invalid), Err(InvalidDeviceCode));
        }
    }

    #[test]
    fn queue_excludes_poll_and_unknown_fields() {
        let mut command = DirectoryCommand {
            operation: Operation::List,
            fields: CommandFields::default(),
        };
        assert!(command.validate_for_wire().is_ok());
        assert_eq!(
            command.validate_for_queue(),
            Err(CommandError::PollCannotBeQueued)
        );
        command.fields.session_id = "a".repeat(32);
        assert_eq!(
            command.validate_for_wire(),
            Err(CommandError::InvalidFields)
        );
    }

    #[test]
    fn pairing_requires_both_identity_and_proposal() {
        let mut command = DirectoryCommand {
            operation: Operation::Approve,
            fields: CommandFields {
                fingerprint: "a".repeat(64),
                proposal_id: "b".repeat(32),
                ..Default::default()
            },
        };
        assert!(command.validate_for_queue().is_ok());
        command.fields.peer_id = "c".repeat(32);
        assert_eq!(
            command.validate_for_queue(),
            Err(CommandError::InvalidFields)
        );
    }

    #[test]
    fn viewing_signal_rejects_wrong_kind_and_binary_budget() {
        let mut command = DirectoryCommand {
            operation: Operation::ViewSignal,
            fields: CommandFields {
                session_id: "a".repeat(32),
                signal_kind: "offer".into(),
                sdp: "v=0".into(),
                ..Default::default()
            },
        };
        assert!(command.validate_for_queue().is_ok());
        command.fields.signal_kind = "candidate".into();
        assert!(command.validate_for_queue().is_err());
        assert!(valid_sdp(&format!("v=0{}", "x".repeat(59_997))));
        assert!(!valid_sdp(&format!("v=0{}", "中".repeat(20_000))));
    }
}
