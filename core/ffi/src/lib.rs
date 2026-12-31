//! 最小 C ABI。当前仅导出纯规则，不触发连接、不暴露私钥、不接入生产授权链。

mod android_jni;
mod session_budget;
mod session_observation;

use orbireach_protocol::DeviceCode;

#[no_mangle]
pub extern "C" fn orbireach_core_abi_version() -> u32 {
    1
}

/// 固定宽度整数 ABI 避免跨语言字符串所有权、空指针与异常跨边界。
#[no_mangle]
pub extern "C" fn orbireach_device_code_valid(code: u32) -> u8 {
    u8::from(DeviceCode::from_number(code).is_ok())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn ffi_uses_the_shared_protocol_rule() {
        assert_eq!(orbireach_core_abi_version(), 1);
        assert_eq!(orbireach_device_code_valid(100_000_000), 1);
        assert_eq!(orbireach_device_code_valid(999_999_999), 1);
        assert_eq!(orbireach_device_code_valid(99_999_999), 0);
        assert_eq!(orbireach_device_code_valid(1_000_000_000), 0);
    }
}
