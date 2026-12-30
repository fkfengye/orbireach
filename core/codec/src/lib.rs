#![forbid(unsafe_code)]

//! 编解码平台端口；不实现或选择具体硬件编码器。

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum PixelFormat {
    Bgra8,
    Nv12,
    I420,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Codec {
    H264,
    H265,
    Vp8,
    Av1,
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct VideoFrame {
    pub width: u32,
    pub height: u32,
    pub timestamp_us: u64,
    pub format: PixelFormat,
    pub bytes: Vec<u8>,
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct EncodedFrame {
    pub codec: Codec,
    pub timestamp_us: u64,
    pub key_frame: bool,
    pub bytes: Vec<u8>,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum CodecError {
    UnsupportedFormat,
    InvalidFrame,
    ResourceUnavailable,
    Closed,
}

/// 平台适配器负责验证帧格式、尺寸和资源生命周期；核心不假定硬编一定可用。
pub trait VideoEncoder {
    fn encode(&mut self, frame: &VideoFrame) -> Result<EncodedFrame, CodecError>;
    fn close(&mut self) -> Result<(), CodecError>;
}

pub trait VideoDecoder {
    fn decode(&mut self, frame: &EncodedFrame) -> Result<VideoFrame, CodecError>;
    fn close(&mut self) -> Result<(), CodecError>;
}
