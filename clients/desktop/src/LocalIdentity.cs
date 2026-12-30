using System;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace RemoteLink {
 // Only public information can leave the platform identity store.
 internal sealed class LocalDeviceIdentity {
  readonly byte[] spki;
  public const string Algorithm="ECDSA-P256-SPKI-v1";
  public string Fingerprint {get;private set;}
  internal LocalDeviceIdentity(byte[] publicDer){
   if(publicDer==null || publicDer.Length!=91)throw new ArgumentException("Invalid public identity");
   spki=(byte[])publicDer.Clone();
   using(var sha=SHA256.Create())Fingerprint=BitConverter.ToString(sha.ComputeHash(spki)).Replace("-","").ToLowerInvariant();
  }
  public byte[] PublicKeyDer(){return (byte[])spki.Clone();}
 }
 internal interface ILocalIdentityStore {
  // A read never creates or replaces a key.
  LocalDeviceIdentity Read();
  LocalDeviceIdentity CreateExplicit();
 }
 // Windows user-scoped software CNG provider. No files, private-key export,
 // machine-wide key, background enrollment or network operations.
 internal interface IEnrollmentRequestSource {
  byte[] CreateEnrollmentRequest(string expectedFingerprint);
 }
 internal sealed class WindowsCngIdentityStore:ILocalIdentityStore,IEnrollmentRequestSource {
  const string AppKeyName="OrbiReach.LocalIdentity.P256.v1";
  static readonly CngProvider Provider=CngProvider.MicrosoftSoftwareKeyStorageProvider;
  readonly string keyName;
  public WindowsCngIdentityStore():this(AppKeyName){}
  internal WindowsCngIdentityStore(string name){
   if(String.IsNullOrEmpty(name))throw new ArgumentException("Missing key name");
   keyName=name;
  }
  public LocalDeviceIdentity Read(){
   if(!CngKey.Exists(keyName,Provider,CngKeyOpenOptions.UserKey))return null;
   using(var key=CngKey.Open(keyName,Provider,CngKeyOpenOptions.UserKey))return Describe(key);
  }
  public LocalDeviceIdentity CreateExplicit(){
   var existing=Read();if(existing!=null)return existing;
   var options=new CngKeyCreationParameters(){
    Provider=Provider,ExportPolicy=CngExportPolicies.None,
    KeyUsage=CngKeyUsages.Signing,KeyCreationOptions=CngKeyCreationOptions.None
   };
   // No OverwriteExistingKey flag: another process creating the key wins,
   // and a failed creation is surfaced, never silently replaced.
   using(var key=CngKey.Create(CngAlgorithm.ECDsaP256,keyName,options))return Describe(key);
  }
  // Explicit local action only. A fixed PKCS#10 request is not a login
  // credential; no arbitrary message/signature API or network is provided.
  public byte[] CreateEnrollmentRequest(string expectedFingerprint){
   using(var key=CngKey.Open(keyName,Provider,CngKeyOpenOptions.UserKey)){
    var identity=Describe(key);
    if(!String.Equals(identity.Fingerprint,expectedFingerprint,StringComparison.Ordinal))
     throw new CryptographicException("Displayed identity no longer matches the local key.");
    using(var signer=new ECDsaCng(key)){
     var request=new CertificateRequest("CN=OrbiReach Device Enrollment",signer,HashAlgorithmName.SHA256);
     return request.CreateSigningRequest();
    }
   }
  }
  // Associates a public DER certificate with the same user-scoped CNG key.
  // Does NOT establish issuer trust, create a session, import a PFX, or
  // add anything to the Windows certificate stores. Caller disposes the
  // resulting certificate; the transport must validate certificate policy.
  internal X509Certificate2 OpenTlsCertificate(byte[] certificateDer,string expectedFingerprint){
   if(certificateDer==null||certificateDer.Length==0||certificateDer.Length>8192||
      X509Certificate2.GetCertContentType(certificateDer)!=X509ContentType.Cert)
    throw new CryptographicException("Expected a bounded public DER certificate.");
   using(var key=CngKey.Open(keyName,Provider,CngKeyOpenOptions.UserKey)){
    var identity=Describe(key);
    if(!String.Equals(identity.Fingerprint,expectedFingerprint,StringComparison.Ordinal))
     throw new CryptographicException("Displayed identity no longer matches the local key.");
    using(var leaf=new X509Certificate2(certificateDer))
    using(var signer=new ECDsaCng(key)){
     var raw=leaf.RawData;
     if(leaf.HasPrivateKey||raw.Length!=certificateDer.Length)
      throw new CryptographicException("Certificate is not a canonical public DER certificate.");
     for(int i=0;i<raw.Length;i++)if(raw[i]!=certificateDer[i])
      throw new CryptographicException("Certificate contains unexpected data.");
     // Framework checks that the certificate public key matches the signer.
     return leaf.CopyWithPrivateKey(signer);
    }
   }
  }
  static LocalDeviceIdentity Describe(CngKey key){
   if(!key.Algorithm.Equals(CngAlgorithm.ECDsaP256)||key.IsMachineKey||key.IsEphemeral||
      key.ExportPolicy!=CngExportPolicies.None||key.KeyUsage!=CngKeyUsages.Signing)
    throw new CryptographicException("Existing key has an incompatible policy.");
   byte[] blob=key.Export(CngKeyBlobFormat.EccPublicBlob);
   // BCRYPT_ECCKEY_BLOB header: little-endian ECS1, 32-byte coordinates;
   // convert only its public coordinates to standard DER SubjectPublicKeyInfo.
   if(blob.Length!=72||BitConverter.ToUInt32(blob,0)!=0x31534345u||BitConverter.ToUInt32(blob,4)!=32u)
    throw new CryptographicException("Unexpected ECDSA P-256 public key format.");
   byte[] prefix={0x30,0x59,0x30,0x13,0x06,0x07,0x2a,0x86,0x48,0xce,0x3d,0x02,0x01,0x06,0x08,0x2a,0x86,0x48,0xce,0x3d,0x03,0x01,0x07,0x03,0x42,0x00,0x04};
   byte[] spki=new byte[prefix.Length+64];
   Buffer.BlockCopy(prefix,0,spki,0,prefix.Length);
   Buffer.BlockCopy(blob,8,spki,prefix.Length,64);
   return new LocalDeviceIdentity(spki);
  }
 }
}
