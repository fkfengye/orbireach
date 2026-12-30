package org.orbireach.mobile.core;
import java.math.BigInteger;
import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.util.Arrays;
import java.util.Locale;
public final class PairingCode {
 private PairingCode(){}
 public static String compare(String id,String a,String b)throws Exception{
  if(!DirectoryCommand.hex(id,32)||!DirectoryCommand.hex(a,64)||!DirectoryCommand.hex(b,64)||a.equals(b))throw new IllegalArgumentException();
  if(a.compareTo(b)>0){String t=a;a=b;b=t;}
  byte[] digest=MessageDigest.getInstance("SHA-256").digest(("orbireach-pair-v1|"+id+"|"+a+"|"+b).getBytes(StandardCharsets.UTF_8));
  String n=String.format(Locale.ROOT,"%012d",new BigInteger(1,Arrays.copyOf(digest,8)).mod(BigInteger.valueOf(1000000000000L)).longValue());
  return n.substring(0,4)+" "+n.substring(4,8)+" "+n.substring(8);
 }
}
