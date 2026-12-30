package org.orbireach.mobile.core;

import java.io.*;
import java.net.*;
import java.nio.charset.StandardCharsets;
import java.security.*;
import java.security.cert.*;
import java.util.*;
import javax.net.ssl.*;
import java.security.interfaces.ECPublicKey;

/** 仅用于明确配置的前台私网目录。系统信任和 TLS 降级均不可作为回退。 */
public final class PrivateDirectoryClient implements DirectoryTransport {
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

        private X509Certificate[] checkedCertificates(KeyPair identity) throws GeneralSecurityException {
            if (identity == null || !isPrivateRoute(route) || port < 1 || port > 65535 || !nameValid(serviceName)) {
                throw new GeneralSecurityException("Invalid private profile");
            }
            X509Certificate authority = parseCertificate(root);
            boolean[] usage = authority.getKeyUsage();
            if (authority.getBasicConstraints() < 0 || usage == null || usage.length < 6 || !usage[5]
                    || !authority.getSubjectX500Principal().equals(authority.getIssuerX500Principal())) {
                throw new GeneralSecurityException("Invalid service root");
            }
            authority.verify(authority.getPublicKey());
            X509Certificate leaf = parseCertificate(certificate);
            checkDeviceCertificate(leaf, identity.getPublic(), fingerprint);
            return new X509Certificate[]{authority, leaf};
        }
    }

    private final SSLSocket socket;
    private final DataInputStream input;
    private final DataOutputStream output;

    private final String fingerprint;

    private PrivateDirectoryClient(SSLSocket socket, String fingerprint) throws IOException {
        this.fingerprint = fingerprint;
        this.socket = socket;
        input = new DataInputStream(socket.getInputStream());
        output = new DataOutputStream(socket.getOutputStream());
    }

    public static boolean isPrivateRoute(String route) {
        try {
            byte[] addr = parseIPv4(route);
            int first = addr[0] & 255, second = addr[1] & 255;
            return first == 127 || first == 10 || first == 192 && second == 168
                    || first == 172 && second >= 16 && second <= 31;
        } catch (IllegalArgumentException malformed) {
            return false;
        }
    }

    private static byte[] parseIPv4(String route) {
        if (route == null) throw new IllegalArgumentException();
        String[] parts = route.split("\\.", -1);
        if (parts.length != 4) throw new IllegalArgumentException();
        byte[] addr = new byte[4];
        for (int index = 0; index < parts.length; index++) {
            if (!parts[index].matches("0|[1-9][0-9]{0,2}")) throw new IllegalArgumentException();
            int octet = Integer.parseInt(parts[index]);
            if (octet > 255) throw new IllegalArgumentException();
            addr[index] = (byte) octet;
        }
        return addr;
    }

    private static boolean nameValid(String name) {
        if (name == null || name.isEmpty() || name.length() > 253 || name.endsWith(".")) return false;
        for (String label : name.split("\\.", -1)) {
            if (!label.matches("[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?")) return false;
        }
        return true;
    }

    private static X509Certificate parseCertificate(byte[] der) throws GeneralSecurityException {
        if (der.length < 1 || der.length > 8192) throw new GeneralSecurityException("Invalid DER");
        CertificateFactory factory = CertificateFactory.getInstance("X.509");
        X509Certificate cert = (X509Certificate) factory.generateCertificate(new ByteArrayInputStream(der));
        if (!Arrays.equals(der, cert.getEncoded())) throw new GeneralSecurityException("Noncanonical certificate");
        cert.checkValidity();
        return cert;
    }

    private static void checkDeviceCertificate(X509Certificate leaf, PublicKey key, String expected)
            throws GeneralSecurityException {
        boolean[] usage = leaf.getKeyUsage();
        if (leaf.getBasicConstraints() != -1 || usage == null || usage.length == 0 || !usage[0]
                || !Collections.singletonList("1.3.6.1.5.5.7.3.2").equals(leaf.getExtendedKeyUsage())
                || leaf.getSubjectAlternativeNames() != null
                || leaf.getNotAfter().getTime() - leaf.getNotBefore().getTime() > 86_400_000L
                || !(leaf.getPublicKey() instanceof ECPublicKey)
                || ((ECPublicKey) leaf.getPublicKey()).getParams().getCurve().getField().getFieldSize() != 256) {
            throw new GeneralSecurityException("Invalid device certificate");
        }
        for (int i = 1; i < usage.length; i++) {
            if (usage[i]) throw new GeneralSecurityException("Invalid device certificate usage");
        }
        if (!Arrays.equals(leaf.getPublicKey().getEncoded(), key.getEncoded())
                || !DeviceCsr.fingerprint(key.getEncoded()).equals(expected)) {
            throw new GeneralSecurityException("Device identity mismatch");
        }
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
        DeviceKeyManager keys = new DeviceKeyManager(identity.getPrivate(), certificates[1]);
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
        SSLContext tls = tlsContext(profile, identity, provider);
        Socket raw = new Socket();
        SSLSocket secure = null;
        try {
            track.accept(raw);
            InetAddress address = InetAddress.getByAddress(parseIPv4(profile.route));
            raw.connect(new InetSocketAddress(address, profile.port), 5000);
            raw.setSoTimeout(4000);
            secure = (SSLSocket) tls.getSocketFactory().createSocket(raw, profile.serviceName, profile.port, true);
            verifyServer(secure);
            PrivateDirectoryClient client = new PrivateDirectoryClient(secure, profile.fingerprint);
            client.status(0x43, 0x4f);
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

    private void status(int op, int expected) throws IOException {
        output.writeByte(op);
        output.flush();
        if (input.readUnsignedByte() != expected) throw new ProtocolException("Status denied");
    }

    @Override public String fingerprint() { return fingerprint; }

    public String list() throws IOException {
        return exchange(DirectoryCommand.list());
    }

    @Override public synchronized String exchange(DirectoryCommand command) throws IOException {
        status(0x51, 0x50);
        byte[] cmd = command.canonical();
        output.writeByte(0x44);
        output.writeInt(cmd.length);
        output.write(cmd);
        output.flush();
        int size = input.readInt();
        if (size < 1 || size > 262144) throw new ProtocolException("Invalid directory frame");
        byte[] data = new byte[size];
        input.readFully(data);
        return StandardCharsets.UTF_8.newDecoder().decode(java.nio.ByteBuffer.wrap(data)).toString();
    }

    @Override public void close() throws IOException {
        socket.close();
    }

    /** 只允许本设备已有的签名密钥参与握手。 */
    private static final class DeviceKeyManager extends X509ExtendedKeyManager {
        private final PrivateKey key;
        private final X509Certificate certificate;

        DeviceKeyManager(PrivateKey key, X509Certificate certificate) {
            this.key = key;
            this.certificate = certificate;
        }

        private boolean supports(String type) {
            return type != null && (type.equals("EC") || type.startsWith("EC_"));
        }

        @Override public String[] getClientAliases(String type, Principal[] issuers) {
            return supports(type) ? new String[]{"device"} : null;
        }

        @Override public String chooseClientAlias(String[] types, Principal[] issuers, Socket socket) {
            if (types == null) return null;
            for (String type : types) {
                if (supports(type)) return "device";
            }
            return null;
        }

        @Override public String chooseEngineClientAlias(String[] types, Principal[] issuers, SSLEngine engine) {
            return chooseClientAlias(types, issuers, null);
        }

        @Override public String[] getServerAliases(String type, Principal[] issuers) { return null; }
        @Override public String chooseServerAlias(String type, Principal[] issuers, Socket socket) { return null; }

        @Override public X509Certificate[] getCertificateChain(String alias) {
            return "device".equals(alias) ? new X509Certificate[]{certificate} : null;
        }

        @Override public PrivateKey getPrivateKey(String alias) {
            return "device".equals(alias) ? key : null;
        }
    }
}
