package org.orbireach.mobile;

import java.net.InetAddress;

public final class WifiAddressProbe {
    private static void check(String name, boolean active, byte[] raw, String expected) throws Exception {
        String result = WifiAddressCheck.candidate(name, active, InetAddress.getByAddress(raw));
        if (!java.util.Objects.equals(result, expected)) throw new AssertionError("Wi-Fi address classification");
    }

    public static void main(String[] args) throws Exception {
        byte[] privateIp = {10, 0, 1, 12};
        check("wlan0", true, privateIp, "10.0.1.12");
        check("wifi1", true, new byte[]{(byte)192, (byte)168, 1, 2}, "192.168.1.2");
        check("wlan1", true, new byte[]{(byte)172, 16, 3, 4}, "172.16.3.4");
        check("wlan0", false, privateIp, null);
        check("rmnet0", true, privateIp, null);
        check("tun0", true, privateIp, null);
        check(null, true, privateIp, null);
        check("wlan0", true, new byte[]{127, 0, 0, 1}, null);
        check("wlan0", true, new byte[]{(byte)169, (byte)254, 4, 5}, null);
        check("wlan0", true, new byte[]{8, 8, 8, 8}, null);
        check("wlan0", true, new byte[16], null);
        if (!"10.0.1.12/23".equals(WifiAddressCheck.withPrefix("10.0.1.12", 23))
                || !"192.168.1.1/32".equals(WifiAddressCheck.withPrefix("192.168.1.1", 32))
                || WifiAddressCheck.withPrefix("10.0.1.12", -1).contains("/-1")) {
            throw new AssertionError("IPv4 prefix display");
        }
        System.out.println("PASS 11 local Wi-Fi IPv4 classification and 3 prefix checks");
    }
}
