package org.orbireach.mobile;

import java.security.GeneralSecurityException;
import java.security.Provider;
import javax.net.ssl.SSLContext;
import org.conscrypt.Conscrypt;

/** App-local TLS 1.3 fallback for pre-Android 10; no OS provider changes. */
final class AndroidTlsProvider {
 private AndroidTlsProvider(){}
 static Provider select() throws Exception {
  try {
   if (supports(null)) return null;
  } catch (GeneralSecurityException ignored) { /* absent platform TLS 1.3 */ }
  try {
   Conscrypt.checkAvailability();
   Provider provider=Conscrypt.newProviderBuilder().setName("OrbiReachTLS")
     .provideTrustManager(true).defaultTlsProtocol("TLSv1.3").build();
   if(!supports(provider))throw new GeneralSecurityException("TLS 1.3 unavailable");
   return provider;
  } catch(LinkageError unavailable) {
   throw new GeneralSecurityException("TLS 1.3 provider unavailable",unavailable);
  }
 }
 private static boolean supports(Provider provider)throws GeneralSecurityException{
  SSLContext ctx=provider==null?SSLContext.getInstance("TLSv1.3"):SSLContext.getInstance("TLSv1.3",provider);
  ctx.init(null,null,null);
  for(String protocol:ctx.getSupportedSSLParameters().getProtocols())if("TLSv1.3".equals(protocol))return true;
  return false;
 }
}
