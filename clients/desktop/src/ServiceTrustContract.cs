using System;
using System.IO;

namespace RemoteLink {
 // 公共配置：实际连接路由与 TLS 服务身份独立。预检通过不等于登录。
 internal sealed class TrustedServiceProfile {
  readonly byte[] root;
  public string Route{get;private set;}
  public int Port{get;private set;}
  public string ServiceName{get;private set;}
  public string RootDigest{get;private set;}

  public TrustedServiceProfile(string route,int port,string serviceName,byte[] rootDer){
   if(String.IsNullOrWhiteSpace(route)||route.Length>64||port<1||port>65535
    ||String.IsNullOrWhiteSpace(serviceName)||serviceName.Length>253
    ||rootDer==null||rootDer.Length==0||rootDer.Length>8192)
    throw new ArgumentException("Invalid service profile");
   Route=route;Port=port;ServiceName=serviceName;
   root=(byte[])rootDer.Clone();RootDigest=CertificateInspection.Digest(root);
  }

  public byte[] RootDER(){return (byte[])root.Clone();}
 }

 internal sealed class ServiceTrustResult {
  public string status{get;set;}
  public string route{get;set;}
  public int port{get;set;}
  public string serviceName{get;set;}
  public string rootDigest{get;set;}
  public string leafDigest{get;set;}
  public string protocol{get;set;}
  public bool Verified{get{return status=="verified";}}

  internal void Validate(TrustedServiceProfile profile){
   if(route!=profile.Route||port!=profile.Port||serviceName!=profile.ServiceName)
    throw new InvalidDataException("Service profile mismatch");
   if(status=="invalid-profile"){
    if(!EmptyProof())throw new InvalidDataException("Invalid service profile receipt");
    return;
   }
   if(rootDigest!=profile.RootDigest)throw new InvalidDataException("Trust root mismatch");
   if(Verified){
    if(!CertificateInspection.Hex(leafDigest,64)||(protocol!="TLS 1.2"&&protocol!="TLS 1.3"))
     throw new InvalidDataException("Invalid service trust receipt");
    return;
   }
   if((status!="unreachable"&&status!="identity-rejected"&&status!="tls-failed")||!EmptyProof())
    throw new InvalidDataException("Invalid service trust status");
  }

  bool EmptyProof(){return String.IsNullOrEmpty(leafDigest)&&String.IsNullOrEmpty(protocol);}
 }
}
