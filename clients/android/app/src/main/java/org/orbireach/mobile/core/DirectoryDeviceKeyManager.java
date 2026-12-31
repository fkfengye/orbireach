package org.orbireach.mobile.core;

import java.net.Socket;
import java.security.Principal;
import java.security.PrivateKey;
import java.security.cert.X509Certificate;
import javax.net.ssl.SSLEngine;
import javax.net.ssl.X509ExtendedKeyManager;

    /** 只允许本设备已有的签名密钥参与握手。 */
final class DirectoryDeviceKeyManager extends X509ExtendedKeyManager {
        private final PrivateKey key;
        private final X509Certificate certificate;

        DirectoryDeviceKeyManager(PrivateKey key, X509Certificate certificate) {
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
