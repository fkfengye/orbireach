// Isolated ABI mismatch fixture: never distributed.
#[no_mangle]
pub extern "C" fn orbireach_core_abi_version() -> u32 {
    2
}

#[no_mangle]
pub extern "C" fn orbireach_device_code_valid(_code: u32) -> u8 {
    0
}


// JNI test fixture: explicitly incompatible version, no access to Java references.
#[export_name = "Java_org_orbireach_mobile_core_SharedCore_nativeAbiVersion"]
pub extern "system" fn fixture_jni_version(_env: *mut std::ffi::c_void, _class: *mut std::ffi::c_void) -> i32 {
    2
}
