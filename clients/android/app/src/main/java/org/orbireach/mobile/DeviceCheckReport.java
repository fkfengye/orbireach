package org.orbireach.mobile;

import android.content.Context;
import android.content.pm.PackageManager;
import android.net.ConnectivityManager;
import android.net.Network;
import android.net.NetworkCapabilities;
import android.os.Build;
import java.time.Instant;
import java.security.cert.CertificateExpiredException;
import java.security.cert.CertificateNotYetValidException;
import java.util.ArrayList;
import java.util.List;

/** 用户主动打开的联调报告，只读本机状态，不连接、不创建身份、不采集设备唯一标识。 */
final class DeviceCheckReport {
    private final Context context;
    private final AndroidIdentity identity;
    private final MobileDiagnostics diagnostics;

    DeviceCheckReport(Context context, AndroidIdentity identity, MobileDiagnostics diagnostics) {
        this.context = context;
        this.identity = identity;
        this.diagnostics = diagnostics;
    }

    String build(String stored, String lastConnection) {
        return "APP " + appVersion()
                + "\n设备 " + Build.MODEL + " · Android " + Build.VERSION.RELEASE + " / API " + Build.VERSION.SDK_INT
                + "\nABI " + String.join(", ", Build.SUPPORTED_ABIS)
                + "\n时间 UTC " + Instant.now().toString()
                + "\n网络 " + activeNetwork()
                + "\nWi-Fi IPv4/网段 " + wifi()
                + "\nTLS 1.3 " + tls()
                + "\n" + profile(stored)
                + "\n最近连接 " + lastConnection
                + "\n仅本机诊断，不代表已连接电脑。";
    }

    @SuppressWarnings("deprecation") // API 26 保留旧版 PackageManager 接口以兼容 API 26
    private String appVersion() {
        try {
            String name = context.getPackageManager().getPackageInfo(context.getPackageName(), 0).versionName;
            return name == null ? "未知版本" : name;
        } catch (PackageManager.NameNotFoundException | SecurityException unavailable) {
            report("version_unavailable", unavailable);
            return "无法读取";
        }
    }

    private String activeNetwork() {
        try {
            ConnectivityManager manager = (ConnectivityManager) context.getSystemService(Context.CONNECTIVITY_SERVICE);
            if (manager == null) return "不可用";
            Network network = manager.getActiveNetwork();
            if (network == null) return "未检测到默认网络";
            NetworkCapabilities caps = manager.getNetworkCapabilities(network);
            if (caps == null) return "状态未知";
            List<String> types = new ArrayList<>();
            if (caps.hasTransport(NetworkCapabilities.TRANSPORT_WIFI)) types.add("Wi-Fi");
            if (caps.hasTransport(NetworkCapabilities.TRANSPORT_CELLULAR)) types.add("移动数据");
            if (caps.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET)) types.add("以太网");
            if (caps.hasTransport(NetworkCapabilities.TRANSPORT_VPN)) types.add("VPN");
            String type = types.isEmpty() ? "其他" : String.join(" / ", types);
            return type + (caps.hasCapability(NetworkCapabilities.NET_CAPABILITY_VALIDATED)
                    ? " · 系统联网验证通过" : " · 系统联网未验证");
        } catch (SecurityException unavailable) {
            report("network_state_unavailable", unavailable);
            return "无法读取";
        }
    }

    private String wifi() {
        try {
            String value = WifiAddressCheck.read();
            return value.isEmpty() ? "未检测到私有 IPv4" : value;
        } catch (java.net.SocketException | SecurityException unavailable) {
            report("wifi_unavailable", unavailable);
            return "无法读取";
        }
    }

    private String tls() {
        try {
            return AndroidTlsProvider.select() == null ? "系统支持" : "应用兼容层支持";
        } catch (Exception | LinkageError unavailable) {
            report("tls_unavailable", unavailable);
            return "不可用";
        }
    }

    private String profile(String stored) {
        if (stored == null) return "配置 未导入";
        try {
            MobileProfile profile = MobileProfile.parse(stored, identity.read());
            return "配置 有效 · " + profile.transport.route + ":" + profile.transport.port
                    + "\n服务 " + profile.transport.serviceName
                    + "\n配置截止 UTC " + Instant.ofEpochMilli(profile.validUntilMillis)
                    + "\n服务识别码 " + profile.rootDigest.substring(0, 12);
        } catch (CertificateExpiredException | CertificateNotYetValidException invalidTime) {
            report("profile_time", invalidTime);
            return "配置 已过期或未生效";
        } catch (Exception | LinkageError unavailable) {
            report("profile_unavailable", unavailable);
            return "配置 无效或本机身份不匹配";
        }
    }

    private void report(String reason, Throwable failure) {
        diagnostics.report("device_check", "REPORT", reason, System.nanoTime(), failure);
    }
}
