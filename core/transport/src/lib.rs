#![forbid(unsafe_code)]

//! 认证目录传输的可替换端口。当前不创建 UDP、ICE 或公网监听。

use orbireach_protocol::DirectoryCommand;

pub const MAX_DIRECTORY_BYTES: usize = 262_144;

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum TransportError {
    Cancelled,
    Unreachable,
    Timeout,
    AuthenticationFailed,
    InvalidFrame,
    Closed,
}

#[derive(Debug, PartialEq, Eq)]
pub struct DirectoryFrame(Vec<u8>);

impl DirectoryFrame {
    pub fn new(bytes: Vec<u8>) -> Result<Self, TransportError> {
        if bytes.is_empty() || bytes.len() > MAX_DIRECTORY_BYTES {
            return Err(TransportError::InvalidFrame);
        }
        Ok(Self(bytes))
    }

    pub fn bytes(&self) -> &[u8] {
        &self.0
    }
}

/// 握手完成后的目录连接。平台实现必须关闭取消的资源，禁止自动重用已关闭授权。
pub trait DirectoryTransport {
    fn exchange(&mut self, command: &DirectoryCommand) -> Result<DirectoryFrame, TransportError>;
    fn close(&mut self) -> Result<(), TransportError>;
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn frame_size_is_checked_before_parsing() {
        assert_eq!(
            DirectoryFrame::new(vec![]),
            Err(TransportError::InvalidFrame)
        );
        assert_eq!(
            DirectoryFrame::new(vec![0; MAX_DIRECTORY_BYTES])
                .unwrap()
                .bytes()
                .len(),
            MAX_DIRECTORY_BYTES
        );
        assert_eq!(
            DirectoryFrame::new(vec![0; MAX_DIRECTORY_BYTES + 1]),
            Err(TransportError::InvalidFrame)
        );
    }
}
