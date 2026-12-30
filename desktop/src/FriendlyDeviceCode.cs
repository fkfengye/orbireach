using System;
using System.Linq;
namespace RemoteLink {
 internal static class FriendlyDeviceCode {
  internal static bool Valid(string code){return code!=null&&code.Length==9&&code[0]!='0'&&code.All(c=>c>='0'&&c<='9');}
  internal static string Normalize(string text){if(text==null)return "";return new string(text.Where(c=>c!=' '&&c!='-'&&c!='\u00a0').ToArray());}
  internal static string Format(string code){return Valid(code)?code.Substring(0,3)+" "+code.Substring(3,3)+" "+code.Substring(6,3):"—";}
 }
}
