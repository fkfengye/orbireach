#![forbid(unsafe_code)]

//! 设备密钥平台抽象。禁止导出私钥、默认信任或替换经过验证的密码学实现。

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct DeviceFingerprint(pub [u8; 32]);

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum IdentityError {
    KeyUnavailable,
    InvalidChallenge,
    SigningFailed,
}

pub struct AuthenticationChallenge(Vec<u8>);

impl AuthenticationChallenge {
    pub fn new(bytes: Vec<u8>) -> Result<Self, IdentityError> {
        if bytes.is_empty() || bytes.len() > 4_096 {
            return Err(IdentityError::InvalidChallenge);
        }
        Ok(Self(bytes))
    }

    pub fn bytes(&self) -> &[u8] {
        &self.0
    }
}

/// 仅提供公开身份及认证签名接口，平台密钥仓库负责持久密钥保管。
pub trait DeviceIdentity {
    fn fingerprint(&self) -> Result<DeviceFingerprint, IdentityError>;
    fn public_key_der(&self) -> Result<Vec<u8>, IdentityError>;
    fn sign_authentication_challenge(
        &self,
        challenge: &AuthenticationChallenge,
    ) -> Result<Vec<u8>, IdentityError>;
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn authentication_challenge_is_bounded() {
        assert!(AuthenticationChallenge::new(vec![]).is_err());
        assert!(AuthenticationChallenge::new(vec![1; 4096]).is_ok());
        assert!(AuthenticationChallenge::new(vec![1; 4097]).is_err());
    }
}
