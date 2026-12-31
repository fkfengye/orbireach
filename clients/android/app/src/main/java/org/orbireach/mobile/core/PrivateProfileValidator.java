package org.orbireach.mobile.core;

import java.io.ByteArrayInputStream;
import java.security.GeneralSecurityException;
import java.security.KeyPair;
import java.security.PublicKey;
import java.security.cert.CertificateFactory;
import java.security.cert.X509Certificate;
import java.security.interfaces.ECPublicKey;
import java.util.Arrays;
import java.util.Collections;

/** 配置的既有私网范围与严格公共证书规则；不发起连接。 */
final class PrivateProfileValidator {
    private PrivateProfileValidator() { }

    static X509Certificate[] checkedCertificates(String route, int port, String serviceName,
            byte[] root, byte[] certificate, String fingerprint, KeyPair identity) throws GeneralSecurityException {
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

    static boolean isPrivateRoute(String route) {
        try {
            byte[] addr = parseIPv4(route);
            int first = addr[0] & 255, second = addr[1] & 255;
            return first == 127 || first == 10 || first == 192 && second == 168
                    || first == 172 && second >= 16 && second <= 31;
        } catch (IllegalArgumentException malformed) {
            return false;
        }
    }

    static byte[] parseIPv4(String route) {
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
}
