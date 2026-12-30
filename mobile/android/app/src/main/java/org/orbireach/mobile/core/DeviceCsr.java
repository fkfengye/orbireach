package org.orbireach.mobile.core;

import java.io.ByteArrayOutputStream;
import java.security.KeyPair;
import java.security.MessageDigest;
import java.security.Signature;
import java.security.interfaces.ECPublicKey;
import javax.security.auth.x500.X500Principal;

/** A fixed PKCS#10 public enrollment request. No generic signing API. */
public final class DeviceCsr {
 private DeviceCsr(){}
 public static String fingerprint(byte[] spki) throws Exception {
  byte[] digest=MessageDigest.getInstance("SHA-256").digest(spki);
  StringBuilder s=new StringBuilder();for(byte b:digest)s.append(String.format(java.util.Locale.ROOT,"%02x",b&255));return s.toString();
 }
 public static byte[] create(KeyPair key) throws Exception {
  if(!(key.getPublic() instanceof ECPublicKey)||((ECPublicKey)key.getPublic()).getParams().getCurve().getField().getFieldSize()!=256)throw new IllegalArgumentException("P-256 required");
  byte[] info=der(0x30,join(new byte[]{2,1,0},new X500Principal("CN=OrbiReach Device Enrollment").getEncoded(),key.getPublic().getEncoded(),new byte[]{(byte)0xa0,0}));
  Signature sign=Signature.getInstance("SHA256withECDSA");sign.initSign(key.getPrivate());sign.update(info);
  byte[] algorithm={0x30,0x0a,0x06,0x08,0x2a,(byte)0x86,0x48,(byte)0xce,0x3d,0x04,0x03,0x02};
  return der(0x30,join(info,algorithm,der(3,join(new byte[]{0},sign.sign()))));
 }
 private static byte[] join(byte[]... parts)throws Exception{ByteArrayOutputStream out=new ByteArrayOutputStream();for(byte[] p:parts)out.write(p);return out.toByteArray();}
 private static byte[] der(int tag,byte[] body)throws Exception{
  ByteArrayOutputStream out=new ByteArrayOutputStream();out.write(tag);int n=body.length;
  if(n<128)out.write(n);else if(n<256){out.write(0x81);out.write(n);}else{out.write(0x82);out.write(n>>8);out.write(n);}
  out.write(body);return out.toByteArray();
 }
}
