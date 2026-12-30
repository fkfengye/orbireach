package org.orbireach.mobile.core;

import java.io.*;
import java.net.*;
import java.nio.charset.StandardCharsets;
import java.security.*;
import java.security.cert.*;
import java.util.*;
import javax.net.ssl.*;
import java.security.interfaces.ECPublicKey;

/** Foreground TLS 1.3 directory client. No ambient trust, cleartext or
 * public routes. The app provides an existing device key and public cert. */
public final class PrivateDirectoryClient implements Closeable {
 public static final class Profile {
  public final String route,serviceName,fingerprint;
  public final int port;
  private final byte[] root,certificate;
  public Profile(String route,int port,String serviceName,byte[] root,byte[] certificate,String fingerprint){
   this.route=route;this.port=port;this.serviceName=serviceName;this.root=root.clone();this.certificate=certificate.clone();this.fingerprint=fingerprint;
  }
 }
 private final SSLSocket socket;
 private final DataInputStream input;private final DataOutputStream output;
 private PrivateDirectoryClient(SSLSocket socket)throws IOException{this.socket=socket;input=new DataInputStream(socket.getInputStream());output=new DataOutputStream(socket.getOutputStream());}
 public static boolean isPrivateRoute(String route){
  try{byte[] a=parseIPv4(route);int x=a[0]&255,y=a[1]&255;return x==127||x==10||x==192&&y==168||x==172&&y>=16&&y<=31;}catch(Exception e){return false;}
 }
 private static byte[] parseIPv4(String route){
  if(route==null)throw new IllegalArgumentException();String[] parts=route.split("\\.",-1);if(parts.length!=4)throw new IllegalArgumentException();
  byte[] addr=new byte[4];for(int i=0;i<4;i++){String p=parts[i];if(!p.matches("0|[1-9][0-9]{0,2}"))throw new IllegalArgumentException();int n=Integer.parseInt(p);if(n>255)throw new IllegalArgumentException();addr[i]=(byte)n;}return addr;
 }
 private static boolean nameValid(String name){
  if(name==null||name.length()<1||name.length()>253||name.endsWith("."))return false;
  for(String label:name.split("\\.",-1))if(!label.matches("[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?"))return false;return true;
 }
 private static X509Certificate certificate(byte[] der)throws Exception{
  if(der==null||der.length<1||der.length>8192)throw new GeneralSecurityException("Invalid DER");
  X509Certificate c=(X509Certificate)CertificateFactory.getInstance("X.509").generateCertificate(new ByteArrayInputStream(der));
  if(!Arrays.equals(der,c.getEncoded()))throw new GeneralSecurityException("Noncanonical certificate");
  c.checkValidity();return c;
 }
 public static PrivateDirectoryClient connect(Profile p,KeyPair identity)throws Exception{
  return connect(p,identity,null);
 }
 /** Explicit instance-local TLS provider; never changes global Security providers. */
 public static PrivateDirectoryClient connect(Profile p,KeyPair identity,Provider provider)throws Exception{
  if(p==null||identity==null||!isPrivateRoute(p.route)||p.port<1||p.port>65535||!nameValid(p.serviceName))throw new GeneralSecurityException("Invalid private profile");
  X509Certificate root=certificate(p.root),leaf=certificate(p.certificate);
  boolean[] rootUsage=root.getKeyUsage();
  if(root.getBasicConstraints()<0||rootUsage==null||rootUsage.length<6||!rootUsage[5]||!root.getSubjectX500Principal().equals(root.getIssuerX500Principal()))throw new GeneralSecurityException("Invalid service root");
  root.verify(root.getPublicKey());
  boolean[] usage=leaf.getKeyUsage();
  if(leaf.getBasicConstraints()!=-1||usage==null||!usage[0]||!Collections.singletonList("1.3.6.1.5.5.7.3.2").equals(leaf.getExtendedKeyUsage())||leaf.getSubjectAlternativeNames()!=null||leaf.getNotAfter().getTime()-leaf.getNotBefore().getTime()>86400000L||!(leaf.getPublicKey() instanceof ECPublicKey)||((ECPublicKey)leaf.getPublicKey()).getParams().getCurve().getField().getFieldSize()!=256)throw new GeneralSecurityException("Invalid device certificate");
  for(int i=1;i<usage.length;i++)if(usage[i])throw new GeneralSecurityException("Invalid device certificate usage");
  if(!Arrays.equals(leaf.getPublicKey().getEncoded(),identity.getPublic().getEncoded())||!DeviceCsr.fingerprint(identity.getPublic().getEncoded()).equals(p.fingerprint))throw new GeneralSecurityException("Device identity mismatch");
  KeyStore roots=KeyStore.getInstance(KeyStore.getDefaultType());roots.load(null);roots.setCertificateEntry("service-root",root);
  TrustManagerFactory tm=provider==null?TrustManagerFactory.getInstance(TrustManagerFactory.getDefaultAlgorithm()):TrustManagerFactory.getInstance("PKIX",provider);tm.init(roots);
  SSLContext tls=provider==null?SSLContext.getInstance("TLSv1.3"):SSLContext.getInstance("TLSv1.3",provider);tls.init(new KeyManager[]{new DeviceKeyManager(identity.getPrivate(),leaf)},tm.getTrustManagers(),null);
  Socket raw=new Socket();SSLSocket secure=null;
  try{
   raw.connect(new InetSocketAddress(InetAddress.getByAddress(parseIPv4(p.route)),p.port),5000);raw.setSoTimeout(4000);
   secure=(SSLSocket)tls.getSocketFactory().createSocket(raw,p.serviceName,p.port,true);
   secure.setEnabledProtocols(new String[]{"TLSv1.3"});secure.setSoTimeout(4000);
   SSLParameters params=secure.getSSLParameters();params.setEndpointIdentificationAlgorithm("HTTPS");secure.setSSLParameters(params);
   secure.startHandshake();
   SSLSession state=secure.getSession();
   if(!"TLSv1.3".equals(state.getProtocol()))throw new SSLHandshakeException("TLS downgrade");
   java.security.cert.Certificate[] peer=state.getPeerCertificates();
   if(peer.length==0||!(peer[0] instanceof X509Certificate)||!Collections.singletonList("1.3.6.1.5.5.7.3.1").equals(((X509Certificate)peer[0]).getExtendedKeyUsage()))throw new SSLHandshakeException("Wrong service certificate purpose");
   PrivateDirectoryClient result=new PrivateDirectoryClient(secure);result.status(0x43,0x4f);return result;
  }catch(Exception e){try{if(secure!=null)secure.close();else raw.close();}catch(Exception ignored){}throw e;}
 }
 private void status(int op,int expected)throws IOException{output.writeByte(op);output.flush();if(input.readUnsignedByte()!=expected)throw new IOException("Status denied");}
 /** First mobile milestone: authenticated device directory, no remote input. */
 public String list()throws IOException{return exchange(DirectoryCommand.list());}
 public synchronized String exchange(DirectoryCommand command)throws IOException{
  status(0x51,0x50);byte[] cmd=command.canonical();
  output.writeByte(0x44);output.writeInt(cmd.length);output.write(cmd);output.flush();
  int size=input.readInt();if(size<1||size>262144)throw new IOException("Invalid directory frame");
  byte[] data=new byte[size];input.readFully(data);return new String(data,StandardCharsets.UTF_8);
 }
 public void close()throws IOException{socket.close();}
 /** Existing opaque key; no named/arbitrary key lookup, key creation or export. */
 private static final class DeviceKeyManager extends X509ExtendedKeyManager{
  private final PrivateKey key;private final X509Certificate cert;
  DeviceKeyManager(PrivateKey key,X509Certificate cert){this.key=key;this.cert=cert;}
  private boolean supports(String type){return type!=null&&(type.equals("EC")||type.startsWith("EC_"));}
  public String[] getClientAliases(String type,Principal[] issuers){return supports(type)?new String[]{"device"}:null;}
  public String chooseClientAlias(String[] types,Principal[] issuers,Socket socket){if(types!=null)for(String t:types)if(supports(t))return "device";return null;}
  public String chooseEngineClientAlias(String[] types,Principal[] issuers,SSLEngine engine){return chooseClientAlias(types,issuers,null);}
  public String[] getServerAliases(String t,Principal[] i){return null;}
  public String chooseServerAlias(String t,Principal[] i,Socket s){return null;}
  public X509Certificate[] getCertificateChain(String alias){return "device".equals(alias)?new X509Certificate[]{cert}:null;}
  public PrivateKey getPrivateKey(String alias){return "device".equals(alias)?key:null;}
 }
}
