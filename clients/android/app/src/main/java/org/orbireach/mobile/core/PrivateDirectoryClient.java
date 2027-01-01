package org.orbireach.mobile.core;

import java.io.*;
import java.net.*;
import java.security.*;
import java.security.cert.*;
import java.util.*;
import javax.net.ssl.*;

/** 仅用于明确配置的前台私网目录。系统信任和 TLS 降级均不可作为回退。 */
public final class PrivateDirectoryClient implements DirectoryTransport {
    public enum Phase { TCP, TLS, LOGIN }
    public static final class Profile {
        public final String route, serviceName, fingerprint;
        public final int port;
        private final byte[] root, certificate;

        public Profile(String route, int port, String serviceName, byte[] root, byte[] certificate, String fingerprint) {
            this.route = route;
            this.port = port;
            this.serviceName = serviceName;
            this.root = root.clone();
            this.certificate = certificate.clone();
            this.fingerprint = fingerprint;
        }

        // 导入前与连接时复用同一组校验，长时间保存的证书可能已到期。
        public void validateFor(KeyPair identity) throws GeneralSecurityException {
            checkedCertificates(identity);
        }

        public long validUntilFor(KeyPair identity) throws GeneralSecurityException {
            X509Certificate[] certificates = checkedCertificates(identity);
            return Math.min(certificates[0].getNotAfter().getTime(), certificates[1].getNotAfter().getTime());
        }

        private X509Certificate[] checkedCertificates(KeyPair identity) throws GeneralSecurityException {
            return PrivateProfileValidator.checkedCertificates(route, port, serviceName, root, certificate, fingerprint, identity);
        }
    }

    private final SSLSocket socket;
    private final DirectoryWire wire;

    private final String fingerprint;

    private PrivateDirectoryClient(SSLSocket socket, String fingerprint) throws IOException {
        this.fingerprint = fingerprint;
        this.socket = socket;
        wire = new DirectoryWire(socket.getInputStream(), socket.getOutputStream());
    }

    public static boolean isPrivateRoute(String route) {
        return PrivateProfileValidator.isPrivateRoute(route);
    }

    private static SSLContext tlsContext(Profile profile, KeyPair identity, Provider provider) throws Exception {
        if (profile == null) throw new GeneralSecurityException("Missing profile");
        X509Certificate[] certificates = profile.checkedCertificates(identity);
        KeyStore roots = KeyStore.getInstance(KeyStore.getDefaultType());
        roots.load(null);
        roots.setCertificateEntry("service-root", certificates[0]);
        TrustManagerFactory trust = provider == null
                ? TrustManagerFactory.getInstance(TrustManagerFactory.getDefaultAlgorithm())
                : TrustManagerFactory.getInstance("PKIX", provider);
        trust.init(roots);
        SSLContext tls = provider == null ? SSLContext.getInstance("TLSv1.3") : SSLContext.getInstance("TLSv1.3", provider);
        DirectoryDeviceKeyManager keys = new DirectoryDeviceKeyManager(identity.getPrivate(), certificates[1]);
        tls.init(new KeyManager[]{keys}, trust.getTrustManagers(), null);
        return tls;
    }

    public static PrivateDirectoryClient connect(Profile profile, KeyPair identity) throws Exception {
        return connect(profile, identity, null);
    }

    public static PrivateDirectoryClient connect(Profile profile, KeyPair identity, Provider provider) throws Exception {
        return connect(profile, identity, provider, socket -> {});
    }

    public static PrivateDirectoryClient connect(Profile profile, KeyPair identity, Provider provider,
                                                 java.util.function.Consumer<Socket> track) throws Exception {
        return connect(profile, identity, provider, track, phase -> {});
    }

    public static PrivateDirectoryClient connect(Profile profile, KeyPair identity, Provider provider,
                                                 java.util.function.Consumer<Socket> track,
                                                 java.util.function.Consumer<Phase> stage) throws Exception {
        SSLContext tls = tlsContext(profile, identity, provider);
        Socket raw = new Socket();
        SSLSocket secure = null;
        try {
            track.accept(raw);
            InetAddress address = InetAddress.getByAddress(PrivateProfileValidator.parseIPv4(profile.route));
            stage.accept(Phase.TCP);
            raw.connect(new InetSocketAddress(address, profile.port), 5000);
            stage.accept(Phase.TLS);
            raw.setSoTimeout(4000);
            secure = (SSLSocket) tls.getSocketFactory().createSocket(raw, profile.serviceName, profile.port, true);
            verifyServer(secure);
            stage.accept(Phase.LOGIN);
            PrivateDirectoryClient client = new PrivateDirectoryClient(secure, profile.fingerprint);
            client.wire.status(0x43, 0x4f);
            return client;
        } catch (Exception | Error failure) {
            try {
                if (secure == null) raw.close();
                else secure.close();
            } catch (IOException cleanup) {
                failure.addSuppressed(cleanup);
            }
            throw failure;
        }
    }

    private static void verifyServer(SSLSocket secure) throws Exception {
        secure.setEnabledProtocols(new String[]{"TLSv1.3"});
        secure.setSoTimeout(4000);
        SSLParameters params = secure.getSSLParameters();
        params.setEndpointIdentificationAlgorithm("HTTPS");
        secure.setSSLParameters(params);
        secure.startHandshake();
        SSLSession state = secure.getSession();
        if (!"TLSv1.3".equals(state.getProtocol())) throw new SSLHandshakeException("TLS downgrade");
        java.security.cert.Certificate[] peer = state.getPeerCertificates();
        if (peer.length == 0 || !(peer[0] instanceof X509Certificate)
                || !Collections.singletonList("1.3.6.1.5.5.7.3.1").equals(((X509Certificate) peer[0]).getExtendedKeyUsage())) {
            throw new SSLHandshakeException("Wrong service certificate purpose");
        }
    }

    @Override public String fingerprint() { return fingerprint; }

    public String list() throws IOException {
        return exchange(DirectoryCommand.list());
    }

    @Override public synchronized String exchange(DirectoryCommand command) throws IOException {
        return wire.exchange(command);
    }

    @Override public void close() throws IOException {
        socket.close();
    }

}
