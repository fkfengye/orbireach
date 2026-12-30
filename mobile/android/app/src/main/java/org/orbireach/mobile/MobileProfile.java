package org.orbireach.mobile;
import org.json.JSONObject;
import java.security.KeyPair;
import java.util.Base64;
import org.orbireach.mobile.core.*;
final class MobileProfile {
 final PrivateDirectoryClient.Profile transport;
 final String fingerprint;
 private MobileProfile(PrivateDirectoryClient.Profile transport,String fingerprint){this.transport=transport;this.fingerprint=fingerprint;}
 static MobileProfile parse(String json,KeyPair local)throws Exception{
  if(json==null||json.length()>32768||local==null)throw new IllegalArgumentException();
  JSONObject p=new JSONObject(json);if(p.length()!=9||p.getInt("version")!=1)throw new IllegalArgumentException();
  String route=p.getString("route"),name=p.getString("serviceName"),fp=p.getString("fingerprint");
  int port=p.getInt("port");if(!PrivateDirectoryClient.isPrivateRoute(route)||port<1||port>65535||!DeviceCsr.fingerprint(local.getPublic().getEncoded()).equals(fp))throw new IllegalArgumentException();
  byte[] root=Base64.getDecoder().decode(p.getString("rootDER")),cert=Base64.getDecoder().decode(p.getString("certificate"));
  if(root.length==0||root.length>8192||cert.length==0||cert.length>8192||!DeviceCsr.fingerprint(root).equals(p.getString("rootDigest"))||!DeviceCsr.fingerprint(cert).equals(p.getString("certificateDigest")))throw new IllegalArgumentException();
  return new MobileProfile(new PrivateDirectoryClient.Profile(route,port,name,root,cert,fp),fp);
 }
}
