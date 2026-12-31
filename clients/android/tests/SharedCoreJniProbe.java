package org.orbireach.mobile;

import org.orbireach.mobile.core.SharedCore;

public final class SharedCoreJniProbe {
    public static void main(String[] args) {
        if (args.length == 1 && "--missing".equals(args[0])) {
            try {
                SharedCore.checkRuntime();
            } catch (LinkageError expected) {
                System.out.println("PASS missing JNI library denies startup");
                return;
            }
            throw new AssertionError("Missing JNI library allowed startup");
        }
        if (args.length == 1 && "--incompatible".equals(args[0])) {
            try {
                SharedCore.checkRuntime();
            } catch (IllegalStateException expected) {
                System.out.println("PASS incompatible JNI ABI denies startup");
                return;
            }
            throw new AssertionError("Incompatible JNI ABI allowed startup");
        }
        SharedCore.checkRuntime();
        if (!SharedCore.validDeviceCode("100000000") || !SharedCore.validDeviceCode("999999999")
                || SharedCore.validDeviceCode("099999999") || SharedCore.validDeviceCode("１２３４５６７８９")
                || SharedCore.validDeviceCode(null)) {
            throw new AssertionError("JNI device-code rule mismatch");
        }
        System.out.println("PASS Java calls Rust JNI ABI and numeric device-code rules");
    }
}
