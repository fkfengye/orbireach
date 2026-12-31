package org.orbireach.mobile;

import java.net.Inet4Address;
import java.net.InetAddress;
import java.net.NetworkInterface;
import java.net.SocketException;
import java.util.Collections;
import java.util.Enumeration;
import java.util.Set;
import java.util.TreeSet;

/** 只供用户主动设备检测，不扫描网络、不记录地址。 */
final class WifiAddressCheck {
    private WifiAddressCheck() { }

    static String read() throws SocketException {
        Set<String> addresses = new TreeSet<>();
        Enumeration<NetworkInterface> interfaces = NetworkInterface.getNetworkInterfaces();
        if (interfaces == null) interfaces = Collections.emptyEnumeration();
        while (interfaces.hasMoreElements()) {
            NetworkInterface network = interfaces.nextElement();
            if (!isWifi(network.getName()) || !network.isUp()) continue;
            Enumeration<InetAddress> entries = network.getInetAddresses();
            while (entries.hasMoreElements()) {
                String address = candidate(network.getName(), true, entries.nextElement());
                if (address != null) addresses.add(address);
            }
        }
        return String.join(", ", addresses);
    }

    private static boolean isWifi(String name) {
        return name != null && name.matches("wlan[0-9]+|wifi[0-9]+");
    }

    static String candidate(String name, boolean active, InetAddress address) {
        if (!active || !isWifi(name) || !(address instanceof Inet4Address)) return null;
        if (!address.isSiteLocalAddress()) return null;
        return address.getHostAddress();
    }
}
