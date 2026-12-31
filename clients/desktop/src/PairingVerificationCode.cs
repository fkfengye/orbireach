using System;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace RemoteLink {
 internal static class PairingVerificationCode {
  // 仅用于双方人工核对；不作为凭据，也不替代 TLS 身份验证。
  static bool Hex(string value,int length){
   return value!=null&&value.Length==length
    &&value.All(c=>c>='0'&&c<='9'||c>='a'&&c<='f');
  }

  internal static string Create(string id,string local,string peer){
   if(!Hex(id,32)||!Hex(local,64)||!Hex(peer,64)||local==peer)
    throw new ArgumentException("Invalid proposal");
   if(String.CompareOrdinal(local,peer)>0){
    var swap=local;
    local=peer;
    peer=swap;
   }
   using(var sha=SHA256.Create()){
    var digest=sha.ComputeHash(Encoding.UTF8.GetBytes("orbireach-pair-v1|"+id+"|"+local+"|"+peer));
    ulong number=0;
    for(int i=0;i<8;i++)number=(number<<8)|digest[i];
    var code=(number%1000000000000UL).ToString("D12",CultureInfo.InvariantCulture);
    return code.Substring(0,4)+" "+code.Substring(4,4)+" "+code.Substring(8,4);
   }
  }
 }
}
