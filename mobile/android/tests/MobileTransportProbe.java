import org.orbireach.mobile.core.*;
import java.nio.file.*;
import java.security.*;
import java.security.spec.ECGenParameterSpec;

/** On desktop this uses only an ephemeral software fixture, never user keys. */
public final class MobileTransportProbe {
 private static Provider provider;
 private static PrivateDirectoryClient connect(PrivateDirectoryClient.Profile profile, KeyPair key)throws Exception{
  return provider==null?PrivateDirectoryClient.connect(profile,key):PrivateDirectoryClient.connect(profile,key,provider);
 }
 public static void main(String[] a)throws Exception{
  if("1".equals(System.getenv("ORBIREACH_TEST_CONSCRYPT"))){
   Class<?> type=Class.forName("org.conscrypt.Conscrypt");
   Object builder=type.getMethod("newProviderBuilder").invoke(null);
   builder.getClass().getMethod("setName",String.class).invoke(builder,"OrbiReachTestTLS");
   builder.getClass().getMethod("provideTrustManager",boolean.class).invoke(builder,true);
   provider=(Provider)builder.getClass().getMethod("build").invoke(builder);
   if(Security.getProvider(provider.getName())!=null)throw new AssertionError("Provider registered globally");
   System.out.println("PASS application-scoped provider ready");
  }
  KeyPairGenerator g=KeyPairGenerator.getInstance("EC");g.initialize(new ECGenParameterSpec("secp256r1"));KeyPair key=g.generateKeyPair();
  Files.write(Paths.get(a[0]),DeviceCsr.create(key));
  for(int i=0;i<200&&!Files.exists(Paths.get(a[1]));i++)Thread.sleep(50);
  byte[] cert=Files.readAllBytes(Paths.get(a[1])),root=Files.readAllBytes(Paths.get(a[2]));
  String fp=DeviceCsr.fingerprint(key.getPublic().getEncoded());
  int port=Integer.parseInt(a[3]);String route=a.length>4?a[4]:"127.0.0.1";
  try(PrivateDirectoryClient ignored=connect(new PrivateDirectoryClient.Profile(route,port,"wrong.test",root,cert,fp),key)){throw new AssertionError("wrong service name accepted");}catch(java.security.GeneralSecurityException|javax.net.ssl.SSLException expected){System.out.println("PASS wrong service name denied");}
  try(PrivateDirectoryClient client=connect(new PrivateDirectoryClient.Profile(route,port,"orbireach.test",root,cert,fp),key)){
   for(int i=0;i<2;i++){String result=client.list();System.out.println("DIRECTORY "+result);Thread.sleep(500);}
   String bad=client.exchange(DirectoryCommand.begin("00000000000000000000000000000000","1111111111111111111111111111111111111111111111111111111111111111"));System.out.println("REJECTED "+bad);
  }
  try{connect(new PrivateDirectoryClient.Profile("8.8.8.8",port,"orbireach.test",root,cert,fp),key);throw new AssertionError("public route accepted");}catch(java.security.GeneralSecurityException expected){System.out.println("PASS public route denied");}
 }
}
