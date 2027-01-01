package org.orbireach.mobile;

import java.security.GeneralSecurityException;
import java.security.KeyPair;
import java.security.Provider;
import org.orbireach.mobile.core.DirectoryTransport;
import org.orbireach.mobile.core.PrivateDirectoryClient;

/** 既有前台连接的 Android 平台桥接；只读取已明确创建的本机身份。 */
final class AndroidDirectoryConnector implements DirectorySession.Connector {
    private final AndroidIdentity identity;
    private final String raw;

    AndroidDirectoryConnector(AndroidIdentity identity, String raw) {
        this.identity = identity;
        this.raw = raw;
    }

    @Override public DirectoryTransport open(DirectorySession attempt) throws Exception {
        attempt.stage(DirectorySession.Stage.IDENTITY);
        KeyPair key = identity.read();
        if (key == null) throw new GeneralSecurityException("Missing device key");
        attempt.stage(DirectorySession.Stage.PROFILE);
        MobileProfile profile = MobileProfile.parse(raw, key);
        attempt.stage(DirectorySession.Stage.PROVIDER);
        Provider provider = AndroidTlsProvider.select();
        attempt.stage(DirectorySession.Stage.CONNECT);
        return PrivateDirectoryClient.connect(profile.transport, key, provider, attempt::track,
                phase -> attempt.stage(stageOf(phase)));
    }

    private static DirectorySession.Stage stageOf(PrivateDirectoryClient.Phase phase) {
        switch (phase) {
            case TCP: return DirectorySession.Stage.TCP;
            case TLS: return DirectorySession.Stage.TLS;
            case LOGIN: return DirectorySession.Stage.LOGIN;
            default: throw new IllegalArgumentException("Unknown connection phase");
        }
    }
}
