package org.orbireach.mobile.core;

/** Android 与宿主 JVM 共用的最小原生设备码适配层。 */
public final class SharedCore {
    private static final int ABI_VERSION = 1;
    private static final int CODE_LENGTH = 9;

    static {
        System.loadLibrary("orbireach_ffi");
    }

    private SharedCore() { }

    private static native int nativeAbiVersion();
    private static native int nativeDeviceCodeValid(int value);

    public static void checkRuntime() {
        if (nativeAbiVersion() != ABI_VERSION
                || nativeDeviceCodeValid(100000000) != 1
                || nativeDeviceCodeValid(99999999) != 0) {
            throw new IllegalStateException("Incompatible OrbiReach core");
        }
    }

    public static boolean validDeviceCode(String value) {
        if (value == null || value.length() != CODE_LENGTH) return false;
        int number = 0;
        for (int i = 0; i < value.length(); i++) {
            char digit = value.charAt(i);
            if (digit < '0' || digit > '9') return false;
            number = number * 10 + digit - '0';
        }
        return nativeDeviceCodeValid(number) == 1;
    }
}
