package org.orbireach.mobile;

import java.io.IOException;
import java.net.ConnectException;
import java.net.NoRouteToHostException;
import java.net.ProtocolException;
import java.net.SocketTimeoutException;
import java.nio.charset.CharacterCodingException;
import java.security.cert.CertificateExpiredException;
import java.security.cert.CertificateNotYetValidException;
import javax.net.ssl.SSLException;

/** 分类仅依据异常类型与固定阶段，不读取异常内容。 */
enum DirectoryFailure {
    TIMEOUT("连接超时，请检查网络后重试"),
    TCP_TIMEOUT("连接超时，未能到达电脑服务"),
    TLS_TIMEOUT("已到达电脑，安全连接等待超时"),
    LOGIN_TIMEOUT("已建立安全连接，设备登录等待超时"),
    DIRECTORY_TIMEOUT("设备连接已建立，目录响应超时"),
    ROUTE("无法连接电脑，请确认电脑服务已启动且网络可达"),
    IDENTITY("无法使用本机设备密钥，请检查设备身份"),
    CERTIFICATE("证书尚未生效或已过期，请核对时间及证书"),
    PROFILE("电脑配置与本机身份不符或配置无效"),
    PROVIDER("本机无法启用 TLS 1.3，请检查兼容组件"),
    TLS("安全连接未建立，请核对服务和设备证书"),
    PROTOCOL("设备目录数据无效，已断开"),
    DISCONNECTED("连接已结束，请确认电脑服务和设备准入状态"),
    INTERNAL("设备连接异常，请重试");

    final String message;
    DirectoryFailure(String message) { this.message = message; }

    static DirectoryFailure classify(DirectorySession.Stage stage, Throwable error) {
        if (contains(error, SocketTimeoutException.class)) return timeoutAt(stage);
        if (contains(error, CertificateExpiredException.class)
                || contains(error, CertificateNotYetValidException.class)) return CERTIFICATE;
        if (stage == DirectorySession.Stage.IDENTITY) return IDENTITY;
        if (stage == DirectorySession.Stage.PROFILE) return PROFILE;
        if (stage == DirectorySession.Stage.PROVIDER || contains(error, LinkageError.class)) return PROVIDER;
        if (contains(error, ConnectException.class) || contains(error, NoRouteToHostException.class)) return ROUTE;
        if (contains(error, SSLException.class) || contains(error, java.security.GeneralSecurityException.class)) return TLS;
        if (contains(error, ProtocolException.class) || contains(error, CharacterCodingException.class)) return PROTOCOL;
        return contains(error, IOException.class) ? DISCONNECTED : INTERNAL;
    }

    private static DirectoryFailure timeoutAt(DirectorySession.Stage stage) {
        switch (stage) {
            case TCP: return TCP_TIMEOUT;
            case TLS: return TLS_TIMEOUT;
            case LOGIN: return LOGIN_TIMEOUT;
            case DIRECTORY: return DIRECTORY_TIMEOUT;
            default: return TIMEOUT;
        }
    }

    private static boolean contains(Throwable error, Class<? extends Throwable> type) {
        for (int depth = 0; error != null && depth < 8; depth++) {
            if (type.isInstance(error)) return true;
            error = error.getCause();
        }
        return false;
    }
}
