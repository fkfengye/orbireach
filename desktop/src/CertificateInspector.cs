using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace RemoteLink {
 // Public metadata only. Never a certificate trust/pairing result.
 internal sealed class CertificateInspection {
  public int version {get;set;}
  public string kind {get;set;}
  public string identityFingerprint {get;set;}
  public string documentFingerprint {get;set;}
  public string notBefore {get;set;}
  public string notAfter {get;set;}
  internal DateTimeOffset Start,End;
  internal static bool Hex(string value,int length){return value!=null&&value.Length==length&&value.All(c=>c>='0'&&c<='9'||c>='a'&&c<='f');}
  internal static string Digest(byte[] data){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(data)).Replace("-","").ToLowerInvariant();}
  internal void Validate(string mode,byte[] data){
   if(version!=1||kind!=mode||!Hex(identityFingerprint,64)||!Hex(documentFingerprint,64)||documentFingerprint!=Digest(data))
    throw new InvalidDataException("Unexpected inspection response");
   if(mode=="csr"){
    if(!String.IsNullOrEmpty(notBefore)||!String.IsNullOrEmpty(notAfter))throw new InvalidDataException("Unexpected CSR validity");
   }else{
    const string format="yyyy-MM-dd'T'HH:mm:ss'Z'";
    if(!DateTimeOffset.TryParseExact(notBefore,format,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out Start)||
       !DateTimeOffset.TryParseExact(notAfter,format,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out End)||
       End<=Start||End-Start>TimeSpan.FromHours(24))throw new InvalidDataException("Unexpected certificate validity");
   }
  }
 }
 internal interface ICertificateInspector {
  CertificateInspection Inspect(string mode,byte[] publicDer);
 }
 // Runs a fixed, bundled, read-only Go parser, not the Hub. Bytes go to stdin;
 // the helper has no file path arguments, CA key, network or mutation interface.
 internal sealed class LocalCertificateInspector:ICertificateInspector {
  readonly string helper;
  public LocalCertificateInspector():this(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"certificate-inspect.exe")){}
  internal LocalCertificateInspector(string helper){this.helper=Path.GetFullPath(helper);}
  internal static int Limit(string mode){if(mode=="csr")return 4096;if(mode=="certificate")return 8192;throw new ArgumentException("Invalid inspection mode");}
  public CertificateInspection Inspect(string mode,byte[] data){
   if(data==null||data.Length==0||data.Length>Limit(mode))throw new InvalidDataException("Invalid public DER size");
   var input=(byte[])data.Clone();
   var info=new ProcessStartInfo(helper,mode){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,
    RedirectStandardError=true,WorkingDirectory=Path.GetDirectoryName(helper)};
   using(var process=Process.Start(info)){
    if(process==null)throw new IOException("Inspection helper unavailable");
    var output=process.StandardOutput.ReadToEndAsync();var error=process.StandardError.ReadToEndAsync();
    var send=Task.Run(()=>{using(var stdin=process.StandardInput.BaseStream){stdin.Write(input,0,input.Length);}});
    if(!process.WaitForExit(5000)){
     try{process.Kill();process.WaitForExit(1000);}catch(Exception){}
     throw new TimeoutException("Inspection helper timed out");
    }
    if(!Task.WaitAll(new Task[]{send,output,error},1000)||process.ExitCode!=0||output.Result.Length>4096)
     throw new InvalidDataException("Public DER inspection failed");
    var parser=new JavaScriptSerializer(){MaxJsonLength=4096,RecursionLimit=8};
    var result=parser.Deserialize<CertificateInspection>(output.Result);
    if(result==null)throw new InvalidDataException("Missing inspection result");
    result.Validate(mode,input);return result;
   }
  }
  public static byte[] ReadSelectedFile(string path,string mode){
   int max=Limit(mode);
   using(var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
    if(input.Length<=0||input.Length>max)throw new InvalidDataException("Invalid public file size");
    int n=(int)input.Length;var bytes=new byte[n];int pos=0;
    while(pos<n){int count=input.Read(bytes,pos,n-pos);if(count==0)throw new IOException("Incomplete public file");pos+=count;}
    if(input.ReadByte()!=-1)throw new IOException("Public file grew during inspection");
    return bytes;
   }
  }
 }
}
