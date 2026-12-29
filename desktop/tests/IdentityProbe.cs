using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Collections.Generic;
using System.Windows.Forms;
using RemoteLink;

internal static class IdentityProbe {
 static readonly List<string> results=new List<string>();
 static readonly CngProvider Provider=CngProvider.MicrosoftSoftwareKeyStorageProvider;
 static void Check(bool ok,string what){if(!ok)throw new Exception(what);results.Add("PASS "+what);}
 static string KeyName(){return "OrbiReach.devtest."+Guid.NewGuid().ToString("N");}
 static void Clean(string name){
  if(!name.StartsWith("OrbiReach.devtest.",StringComparison.Ordinal))throw new InvalidOperationException();
  if(CngKey.Exists(name,Provider))using(var key=CngKey.Open(name,Provider))key.Delete();
 }
 // Fresh process with the same Windows user, never creates an identity.
 static string ReadFromChild(string name,string executable=null){
  var info=new ProcessStartInfo(executable??Application.ExecutablePath,"--reopen "+name){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true};
  using(var p=Process.Start(info)){
   if(!p.WaitForExit(10000)){p.Kill();throw new Exception("fresh test process timed out");}
   string output=p.StandardOutput.ReadToEnd().Trim();
   if(p.ExitCode!=0)throw new Exception("fresh process could not read test identity");
   return output;
  }
 }
 [STAThread] static int Main(string[] args){
  if(args.Length==2&&args[0]=="--reopen"){
   if(!args[1].StartsWith("OrbiReach.devtest.",StringComparison.Ordinal))return 2;
   var item=new WindowsCngIdentityStore(args[1]).Read();
   if(item==null)return 3;
   Console.WriteLine(item.Fingerprint);return 0;
  }
  if(args.Length!=2)return 2;
  string first=KeyName(),second=KeyName(),wrong=KeyName();
  int code=0;
  try{
   var store=new WindowsCngIdentityStore(first);
   Check(store.Read()==null&&!CngKey.Exists(first,Provider),"reading empty store does not create a key");
   var item=store.CreateExplicit();
   Check(item.Fingerprint.Length==64&&item.PublicKeyDer().Length==91,"canonical P-256 SPKI and fingerprint");
   Check(store.CreateExplicit().Fingerprint==item.Fingerprint,"explicit create never overwrites existing identity");
   Check(ReadFromChild(first)==item.Fingerprint,"fresh process in same Windows profile preserves fingerprint");
   string copiedDir=Path.Combine(Path.GetDirectoryName(args[0]),"copied-program");Directory.CreateDirectory(copiedDir);
   string copiedExe=Path.Combine(copiedDir,"IdentityProbe.exe");File.Copy(Application.ExecutablePath,copiedExe);
   Check(ReadFromChild(first,copiedExe)==item.Fingerprint,"copied executable reopens same user key without copied private material");
   var distinct=new WindowsCngIdentityStore(second);
   Check(distinct.Read()==null,"independent test namespace has no inherited identity");
   Check(distinct.CreateExplicit().Fingerprint!=item.Fingerprint,"independent test namespace gets different key");
   using(var key=CngKey.Open(first,Provider)){
    Check(!key.IsMachineKey&&!key.IsEphemeral&&key.ExportPolicy==CngExportPolicies.None&&key.KeyUsage==CngKeyUsages.Signing,"user-scoped persisted signing-only non-exportable CNG key");
    bool denied=false;
    try{var bytes=key.Export(CngKeyBlobFormat.EccPrivateBlob);Array.Clear(bytes,0,bytes.Length);}catch(CryptographicException){denied=true;}
    Check(denied,"CNG rejects private-key export");
    var data=new byte[32];using(var rng=RandomNumberGenerator.Create())rng.GetBytes(data);
    using(var signer=new ECDsaCng(key)){signer.HashAlgorithm=CngAlgorithm.Sha256;var sig=signer.SignData(data);
     var pub=key.Export(CngKeyBlobFormat.EccPublicBlob);
     using(var publicKey=CngKey.Import(pub,CngKeyBlobFormat.EccPublicBlob))
     using(var verifier=new ECDsaCng(publicKey)){
      verifier.HashAlgorithm=CngAlgorithm.Sha256;
      Check(verifier.VerifyData(data,sig),"fresh synthetic message verified with public key only");
      data[0]^=1;Check(!verifier.VerifyData(data,sig),"changed synthetic message rejected");
     }
    }
   }
   var badParams=new CngKeyCreationParameters(){Provider=Provider,ExportPolicy=CngExportPolicies.AllowExport,KeyUsage=CngKeyUsages.Signing};
   using(var bad=CngKey.Create(CngAlgorithm.ECDsaP256,wrong,badParams)){}
   bool rejected=false;try{new WindowsCngIdentityStore(wrong).Read();}catch(CryptographicException){rejected=true;}
   Check(rejected,"existing incompatible exportable key rejected without overwriting");
   var request=store.CreateEnrollmentRequest(item.Fingerprint);
   Check(request.Length>0&&request.Length<4096,"CNG creates standard public certificate request");
   bool mismatch=false;try{store.CreateEnrollmentRequest(new string('0',64));}catch(CryptographicException){mismatch=true;}
   Check(mismatch,"certificate request rejects stale or wrong displayed identity");
   File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(args[1]),"test-enrollment.csr"),request);
   File.WriteAllBytes(args[1],item.PublicKeyDer());
   results.Add("FINGERPRINT "+item.Fingerprint);
  }catch(Exception e){results.Add("FAIL "+e);code=1;}
  finally{
   try{Clean(first);Clean(second);Clean(wrong);
    Check(!CngKey.Exists(first,Provider)&&!CngKey.Exists(second,Provider)&&!CngKey.Exists(wrong,Provider),"all temporary test keys cleaned");
   }catch(Exception e){results.Add("FAIL cleanup "+e);code=1;}
   File.WriteAllLines(args[0],results.ToArray());
  }
  return code;
 }
}
