using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using RemoteLink;

// Test-only process. Never included in RemoteLink.exe. No trust-store writes,
// no real application key, and no network destination except IPv4 loopback.
internal static class WindowsTlsProbe {
 static readonly CngProvider Provider=CngProvider.MicrosoftSoftwareKeyStorageProvider;
 static bool TestServer(X509Certificate certificate, SslPolicyErrors errors, byte[] expected){
  if(certificate==null || (errors & ~SslPolicyErrors.RemoteCertificateChainErrors)!=0)return false;
  using(var leaf=new X509Certificate2(certificate)){
   // The exact generated server certificate is the out-of-band lab trust anchor.
   // This test policy is NOT a general production CA validation callback.
   var actual=leaf.RawData;
   if(actual.Length!=expected.Length)return false;
   int diff=0;for(int i=0;i<actual.Length;i++)diff|=actual[i]^expected[i];
   if(diff!=0 || DateTime.UtcNow<leaf.NotBefore.ToUniversalTime() ||
      DateTime.UtcNow>=leaf.NotAfter.ToUniversalTime())return false;
   foreach(X509Extension ext in leaf.Extensions){
    var eku=ext as X509EnhancedKeyUsageExtension;
    if(eku==null)continue;
    foreach(Oid oid in eku.EnhancedKeyUsages)if(oid.Value=="1.3.6.1.5.5.7.3.1")return true;
   }
   return false;
  }
 }
 static int Main(){
  string name="OrbiReach.devtest."+Guid.NewGuid().ToString("N");
  int result=1;
  try{
   var store=new WindowsCngIdentityStore(name);var identity=store.CreateExplicit();
   Console.WriteLine(Convert.ToBase64String(store.CreateEnrollmentRequest(identity.Fingerprint)));
   Console.Out.Flush();
   var port=Int32.Parse(Console.ReadLine());
   var certLine=Console.ReadLine();
   var pin=Convert.FromBase64String(Console.ReadLine());
   var target=Console.ReadLine();
   var expectedFingerprint=Console.ReadLine()=="mismatch"?new string('0',64):identity.Fingerprint;
   bool probeConnection=Console.ReadLine()=="connection-status";
   if(port<1||port>65535 || (target!="orbireach.test"&&target!="wrong.test"))throw new InvalidOperationException();
   try{
    using(var client=certLine=="-"?null:store.OpenTlsCertificate(Convert.FromBase64String(certLine),expectedFingerprint))
    using(var tcp=new TcpClient(AddressFamily.InterNetwork)){
     tcp.Connect(IPAddress.Loopback,port);
     tcp.ReceiveTimeout=5000;tcp.SendTimeout=5000;
     using(var ssl=new SslStream(tcp.GetStream(),false,
      (sender,certificate,chain,errors)=>{
       bool accepted=TestServer(certificate,errors,pin);
       if(!accepted)Console.WriteLine("SERVER_VALIDATION_REJECTED");
       return accepted;
      },
      (sender,host,local,remote,issuers)=>client)){
      var collection=new X509CertificateCollection();
      if(client!=null)collection.Add(client);
      ssl.AuthenticateAsClient(target,collection,SslProtocols.Tls12,false);
      if(!ssl.IsAuthenticated||!ssl.IsEncrypted||!ssl.IsSigned||!ssl.IsMutuallyAuthenticated)
       throw new AuthenticationException("Mutual TLS not established");
      ssl.WriteByte(0x43);ssl.Flush();
      if(ssl.ReadByte()!=0x4f)throw new AuthenticationException("No authenticated server acknowledgement");
      if(probeConnection){ssl.WriteByte(0x51);ssl.Flush();if(ssl.ReadByte()!=0x50)throw new AuthenticationException("No connection-bound status reply");Console.WriteLine("PASS CONNECTION STATUS");}
      Console.WriteLine("PASS TLS "+ssl.SslProtocol);
      result=0;
     }
    }
   }catch(ArgumentException e){Console.WriteLine("DENIED certificate bind: "+e.GetType().Name);result=3;}
    catch(CryptographicException e){Console.WriteLine("DENIED cryptography: "+e.GetType().Name);result=3;}
    catch(AuthenticationException e){Console.WriteLine("DENIED authentication: "+e.GetType().Name);result=3;}
    catch(IOException e){Console.WriteLine("DENIED stream: "+e.GetType().Name);result=3;}
  }catch(Exception e){Console.WriteLine("FAIL "+e);result=1;}
  finally{
   try{if(CngKey.Exists(name,Provider))using(var key=CngKey.Open(name,Provider))key.Delete();
    if(CngKey.Exists(name,Provider))throw new Exception("disposable key still present");
    Console.WriteLine("CLEAN");
   }catch(Exception e){Console.WriteLine("FAIL cleanup "+e);result=1;}
  }
  return result;
 }
}
