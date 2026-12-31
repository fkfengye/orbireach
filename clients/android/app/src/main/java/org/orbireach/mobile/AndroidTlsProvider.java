package org.orbireach.mobile;

import android.util.Log;
import java.security.GeneralSecurityException;
import java.security.Provider;
import javax.net.ssl.SSLContext;
import org.conscrypt.Conscrypt;

/** TLS 1.3 应用内兼容层，不修改系统 Provider。 */
final class AndroidTlsProvider {
    private AndroidTlsProvider() { }

    static Provider select() throws Exception {
        if (platformSupports()) return null;
        try {
            Conscrypt.checkAvailability();
            Provider provider = Conscrypt.newProviderBuilder().setName("OrbiReachTLS")
                    .provideTrustManager(true).defaultTlsProtocol("TLSv1.3").build();
            if (!supports(provider)) throw new GeneralSecurityException("TLS 1.3 unavailable");
            return provider;
        } catch (LinkageError unavailable) {
            throw new GeneralSecurityException("TLS 1.3 provider unavailable", unavailable);
        }
    }

    private static boolean platformSupports() {
        try {
            return supports(null);
        } catch (GeneralSecurityException unavailable) {
            // 旧系统不支持是可预期分支；仅记录类型，再试应用内兼容层。
            MobileDiagnostics diagnostics = new MobileDiagnostics(event -> Log.i("OrbiReach.TLS", event));
            diagnostics.report("provider", "PLATFORM", "tls13_unavailable", System.nanoTime(), unavailable);
            return false;
        }
    }

    private static boolean supports(Provider provider) throws GeneralSecurityException {
        SSLContext ctx = provider == null
                ? SSLContext.getInstance("TLSv1.3") : SSLContext.getInstance("TLSv1.3", provider);
        ctx.init(null, null, null);
        for (String protocol : ctx.getSupportedSSLParameters().getProtocols()) {
            if ("TLSv1.3".equals(protocol)) return true;
        }
        return false;
    }
}
