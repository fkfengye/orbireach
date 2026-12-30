package org.orbireach.mobile;
import android.security.keystore.KeyGenParameterSpec;
import android.security.keystore.KeyProperties;
import java.security.*;
import java.security.spec.ECGenParameterSpec;

/** Existing user-scoped opaque AndroidKeyStore key. Explicit creation only. */
final class AndroidIdentity {
 private static final String ALIAS="OrbiReach.Device.P256.v1";
 KeyPair read()throws Exception{
  KeyStore store=KeyStore.getInstance("AndroidKeyStore");store.load(null);
  if(!store.containsAlias(ALIAS))return null;
  PrivateKey key=(PrivateKey)store.getKey(ALIAS,null);
  if(key==null||key.getEncoded()!=null)throw new GeneralSecurityException("Invalid device key");
  return new KeyPair(store.getCertificate(ALIAS).getPublicKey(),key);
 }
 KeyPair createExplicit()throws Exception{
  KeyPair current=read();if(current!=null)return current;
  KeyPairGenerator g=KeyPairGenerator.getInstance(KeyProperties.KEY_ALGORITHM_EC,"AndroidKeyStore");
  g.initialize(new KeyGenParameterSpec.Builder(ALIAS,KeyProperties.PURPOSE_SIGN|KeyProperties.PURPOSE_VERIFY)
   .setAlgorithmParameterSpec(new ECGenParameterSpec("secp256r1")).setDigests(KeyProperties.DIGEST_SHA256).build());
  return g.generateKeyPair();
 }
}
