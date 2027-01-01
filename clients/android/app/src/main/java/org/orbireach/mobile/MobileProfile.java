package org.orbireach.mobile;

import java.security.GeneralSecurityException;
import java.security.KeyPair;
import java.util.Base64;
import org.json.JSONException;
import org.json.JSONObject;
import org.orbireach.mobile.core.DeviceCsr;
import org.orbireach.mobile.core.PrivateDirectoryClient;

/** 公开配置只提供待核对的服务身份。配置内摘要不能代替用户从电脑独立核对。 */
final class MobileProfile {
    static final int MAX_BYTES = 32768;
    final PrivateDirectoryClient.Profile transport;
    final String rootDigest;
    final long validUntilMillis;

    private MobileProfile(PrivateDirectoryClient.Profile transport, String rootDigest, long validUntilMillis) {
        this.transport = transport;
        this.rootDigest = rootDigest;
        this.validUntilMillis = validUntilMillis;
    }

    static MobileProfile parse(String json, KeyPair local) throws JSONException, GeneralSecurityException {
        if (json == null || json.length() > MAX_BYTES || local == null) {
            throw new IllegalArgumentException("Missing local profile or key");
        }
        JSONObject profile = new JSONObject(json);
        if (profile.length() != 9 || !Integer.valueOf(1).equals(profile.get("version"))
                || !(profile.get("port") instanceof Integer)) {
            throw new IllegalArgumentException("Invalid profile schema");
        }
        byte[] root = decode(profile, "rootDER");
        byte[] leaf = decode(profile, "certificate");
        String rootDigest = DeviceCsr.fingerprint(root);
        if (!rootDigest.equals(profile.get("rootDigest"))
                || !DeviceCsr.fingerprint(leaf).equals(profile.get("certificateDigest"))) {
            throw new GeneralSecurityException("Profile digest mismatch");
        }
        PrivateDirectoryClient.Profile transport = new PrivateDirectoryClient.Profile(
                text(profile, "route"), profile.getInt("port"), text(profile, "serviceName"),
                root, leaf, text(profile, "fingerprint"));
        return new MobileProfile(transport, rootDigest, transport.validUntilFor(local));
    }

    private static String text(JSONObject profile, String key) throws JSONException {
        Object value = profile.get(key);
        if (!(value instanceof String)) throw new IllegalArgumentException("Expected string");
        return (String) value;
    }

    private static byte[] decode(JSONObject profile, String key) throws JSONException {
        byte[] data = Base64.getDecoder().decode(text(profile, key));
        if (data.length == 0 || data.length > 8192) throw new IllegalArgumentException("Invalid certificate size");
        return data;
    }
}
