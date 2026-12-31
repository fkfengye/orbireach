//! JNI primitive bridge. No Java references are dereferenced or retained.
use crate::{orbireach_core_abi_version, orbireach_device_code_valid};
use std::ffi::c_void;

#[export_name = "Java_org_orbireach_mobile_core_SharedCore_nativeAbiVersion"]
pub extern "system" fn jni_abi_version(_env: *mut c_void, _class: *mut c_void) -> i32 {
    orbireach_core_abi_version() as i32
}

#[export_name = "Java_org_orbireach_mobile_core_SharedCore_nativeDeviceCodeValid"]
pub extern "system" fn jni_device_code_valid(
    _env: *mut c_void,
    _class: *mut c_void,
    code: i32,
) -> i32 {
    match u32::try_from(code) {
        Ok(number) => i32::from(orbireach_device_code_valid(number)),
        Err(_) => 0,
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::ptr::null_mut;

    #[test]
    fn jni_primitives_share_the_c_abi_rule() {
        assert_eq!(jni_abi_version(null_mut(), null_mut()), 1);
        assert_eq!(
            jni_device_code_valid(null_mut(), null_mut(), 100_000_000),
            1
        );
        assert_eq!(
            jni_device_code_valid(null_mut(), null_mut(), 999_999_999),
            1
        );
        assert_eq!(jni_device_code_valid(null_mut(), null_mut(), -1), 0);
        assert_eq!(jni_device_code_valid(null_mut(), null_mut(), 99_999_999), 0);
    }
}
