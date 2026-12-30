using System;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace RemoteLink {
 // The administrator explicitly saves this public-only configuration after a
 // successful authenticated connection. Ordinary use needs no technical input.
 internal sealed class ManagedDeviceProfile {
  public int version{get;set;} public string route{get;set;} public int port{get;set;} public string serviceName{get;set;}
  public string rootDER{get;set;} public string certificate{get;set;} public string fingerprint{get;set;}
  public string rootDigest{get;set;} public string certificateDigest{get;set;}
  internal static ManagedDeviceProfile Create(TrustedServiceProfile service,byte[] cert,string fingerprint){
   return new ManagedDeviceProfile{version=1,route=service.Route,port=service.Port,serviceName=service.ServiceName,rootDER=Convert.ToBase64String(service.RootDER()),certificate=Convert.ToBase64String(cert),fingerprint=fingerprint,rootDigest=service.RootDigest,certificateDigest=CertificateInspection.Digest(cert)};
  }
  internal TrustedServiceProfile Service(){
   if(version!=1||!CertificateInspection.Hex(fingerprint,64)||String.IsNullOrEmpty(rootDER)||rootDER.Length>11000)throw new InvalidDataException("Invalid device service profile");
   var profile=new TrustedServiceProfile(route,port,serviceName,Convert.FromBase64String(rootDER));
   if(profile.RootDigest!=rootDigest)throw new InvalidDataException("Invalid service root");
   return profile;
  }
  internal byte[] Certificate(){
   if(String.IsNullOrEmpty(certificate)||certificate.Length>11000)throw new InvalidDataException("Invalid device certificate");
   var d=Convert.FromBase64String(certificate);
   if(d.Length==0||d.Length>8192||certificateDigest!=CertificateInspection.Digest(d))throw new InvalidDataException("Invalid certificate data");
   return d;
  }
  internal void Validate(){Service();Certificate();}
 }
 internal sealed class ManagedDeviceProfileStore {
  readonly string file;
  public ManagedDeviceProfileStore():this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"OrbiReach","managed-device-profile.local.json")){}
  internal ManagedDeviceProfileStore(string file){this.file=Path.GetFullPath(file);}
  internal ManagedDeviceProfile Load(){
   byte[] raw;
   try{
    using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read)){
     if(stream.Length<1||stream.Length>32768)throw new InvalidDataException("Invalid device profile size");
     raw=new byte[(int)stream.Length];int offset=0;
     while(offset<raw.Length){int n=stream.Read(raw,offset,raw.Length-offset);if(n<=0)throw new InvalidDataException("Incomplete profile");offset+=n;}
     if(stream.ReadByte()!=-1)throw new InvalidDataException("Profile changed during read");
    }
   }catch(FileNotFoundException){return null;}catch(DirectoryNotFoundException){return null;}
   var parser=new JavaScriptSerializer(){MaxJsonLength=32768,RecursionLimit=8};
   var p=parser.Deserialize<ManagedDeviceProfile>(Encoding.UTF8.GetString(raw));if(p==null)throw new InvalidDataException("Missing device profile");
   p.Validate();return p;
  }
  internal void SaveExplicit(ManagedDeviceProfile p){
   p.Validate();var dir=Path.GetDirectoryName(file);Directory.CreateDirectory(dir);
   var parser=new JavaScriptSerializer(){MaxJsonLength=32768,RecursionLimit=8};var raw=Encoding.UTF8.GetBytes(parser.Serialize(p));
   if(raw.Length>32768)throw new InvalidDataException("Invalid device profile size");
   string temp=Path.Combine(dir,".managed-profile-"+Guid.NewGuid().ToString("N")+".tmp");
   try{
    using(var outFile=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){outFile.Write(raw,0,raw.Length);outFile.Flush(true);}
    if(File.Exists(file))File.Replace(temp,file,null);else File.Move(temp,file);
    var saved=Load();if(saved==null||saved.rootDigest!=p.rootDigest||saved.certificateDigest!=p.certificateDigest||saved.fingerprint!=p.fingerprint||saved.route!=p.route||saved.port!=p.port||saved.serviceName!=p.serviceName)throw new InvalidDataException("Device profile readback failed");
   }finally{if(File.Exists(temp))File.Delete(temp);}
  }
 }
}
