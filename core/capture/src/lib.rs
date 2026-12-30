#![forbid(unsafe_code)]

//! 系统授权与画面采集、输入能力之间的端口；当前无系统采集或输入注入实现。

use orbireach_codec::VideoFrame;
use orbireach_session::{AuthorizationLease, ClockSample};

#[derive(Debug, PartialEq, Eq)]
pub struct CaptureSource {
    pub platform_id: String,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum CaptureError {
    PermissionDenied,
    AuthorizationEnded,
    UnsupportedPlatform,
    Unavailable,
}

pub trait ScreenCapturer {
    // 实现者须先验证系统选择授权和当前观看租约，不得用源 ID 代替授权。
    fn start(
        &mut self,
        source: &CaptureSource,
        authorization: &mut AuthorizationLease,
        now: ClockSample,
    ) -> Result<(), CaptureError>;
    fn next_frame(
        &mut self,
        authorization: &mut AuthorizationLease,
        now: ClockSample,
    ) -> Result<VideoFrame, CaptureError>;
    fn stop(&mut self) -> Result<(), CaptureError>;
}

/// 控制授权与观看授权严格分离。功能冻结期间没有构造入口，不能从观看租约转换。
pub struct ControlAuthorization {
    _private: (),
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum InputEvent {
    PointerPosition { x: i32, y: i32 },
    Key { platform_code: u32, pressed: bool },
}

pub trait InputInjector {
    fn inject(
        &mut self,
        authorization: &ControlAuthorization,
        event: InputEvent,
    ) -> Result<(), CaptureError>;
    fn stop(&mut self) -> Result<(), CaptureError>;
}
