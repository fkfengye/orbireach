package org.orbireach.mobile.core;

import java.io.ByteArrayOutputStream;
import java.security.GeneralSecurityException;
import java.security.KeyPair;
import java.security.MessageDigest;
import java.security.Signature;
import java.security.interfaces.ECPublicKey;
import java.util.Locale;
import javax.security.auth.x500.X500Principal;

/** 固定用途的 PKCS#10 公开申请。每次签名结果可能不同，核对与导出必须共用同一份字节。 */
public final class DeviceCsr {
    private final byte[] encoded;
    public final String requestDigest;
    public final String publicKeyFingerprint;

    private DeviceCsr(byte[] encoded, byte[] publicKey) throws GeneralSecurityException {
        this.encoded = encoded;
        requestDigest = fingerprint(encoded);
        publicKeyFingerprint = fingerprint(publicKey);
    }

    public byte[] encoded() {
        return encoded.clone();
    }

    public static String fingerprint(byte[] data) throws GeneralSecurityException {
        byte[] digest = MessageDigest.getInstance("SHA-256").digest(data);
        StringBuilder text = new StringBuilder(64);
        for (byte value : digest) {
            text.append(String.format(Locale.ROOT, "%02x", value & 255));
        }
        return text.toString();
    }

    public static DeviceCsr prepare(KeyPair key) throws Exception {
        if (!(key.getPublic() instanceof ECPublicKey)
                || ((ECPublicKey) key.getPublic()).getParams().getCurve().getField().getFieldSize() != 256) {
            throw new IllegalArgumentException("P-256 required");
        }
        byte[] publicKey = key.getPublic().getEncoded();
        byte[] subject = new X500Principal("CN=OrbiReach Device Enrollment").getEncoded();
        byte[] info = der(0x30, join(new byte[]{2, 1, 0}, subject, publicKey, new byte[]{(byte) 0xa0, 0}));
        Signature signature = Signature.getInstance("SHA256withECDSA");
        signature.initSign(key.getPrivate());
        signature.update(info);
        byte[] algorithm = {0x30, 0x0a, 0x06, 0x08, 0x2a, (byte) 0x86, 0x48, (byte) 0xce, 0x3d, 0x04, 0x03, 0x02};
        byte[] bits = der(3, join(new byte[]{0}, signature.sign()));
        return new DeviceCsr(der(0x30, join(info, algorithm, bits)), publicKey);
    }

    private static byte[] join(byte[]... parts) {
        ByteArrayOutputStream out = new ByteArrayOutputStream();
        for (byte[] part : parts) {
            out.write(part, 0, part.length);
        }
        return out.toByteArray();
    }

    private static byte[] der(int tag, byte[] body) {
        ByteArrayOutputStream out = new ByteArrayOutputStream();
        out.write(tag);
        int size = body.length;
        if (size < 128) {
            out.write(size);
        } else if (size < 256) {
            out.write(0x81);
            out.write(size);
        } else {
            out.write(0x82);
            out.write(size >> 8);
            out.write(size);
        }
        out.write(body, 0, size);
        return out.toByteArray();
    }
}
