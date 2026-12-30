using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace RemoteLink {
 internal sealed class DirectoryCommand {
  public string op{get;set;} public string peerId{get;set;} public string fingerprint{get;set;} public string proposalId{get;set;}
  internal DirectoryCommand(string operation,string peer="",string fp="",string proposal=""){op=operation;peerId=peer;fingerprint=fp;proposalId=proposal;}
  internal bool Valid(){
   if(op=="begin")return CertificateInspection.Hex(peerId,32)&&CertificateInspection.Hex(fingerprint,64)&&proposalId=="";
   if(op=="approve"||op=="reject")return peerId==""&&CertificateInspection.Hex(fingerprint,64)&&CertificateInspection.Hex(proposalId,32);
   if(op=="revoke")return peerId==""&&CertificateInspection.Hex(fingerprint,64)&&proposalId=="";
   return false;
  }
 }
 internal sealed class DirectoryPeer {
  public string deviceId{get;set;} public string code{get;set;} public string fingerprint{get;set;} public bool paired{get;set;}
 }
 internal sealed class DirectoryProposal {
  public string id{get;set;} public string peerFingerprint{get;set;} public bool localApproved{get;set;} public bool peerApproved{get;set;} public string expires{get;set;}
  internal DateTimeOffset Deadline;
 }
 internal sealed class DirectorySnapshot {
  public string selfFingerprint{get;set;} public string selfCode{get;set;} public DirectoryPeer[] peers{get;set;} public DirectoryProposal[] proposals{get;set;}
 }
 internal sealed class DirectoryResponse {
  public string operation{get;set;} public string result{get;set;} public DirectorySnapshot snapshot{get;set;}
  internal void Validate(string fingerprint){
   if((operation!="list"&&operation!="begin"&&operation!="approve"&&operation!="reject"&&operation!="revoke")||(result!="ok"&&result!="rejected")||snapshot==null||snapshot.selfFingerprint!=fingerprint||!FriendlyDeviceCode.Valid(snapshot.selfCode)||snapshot.peers==null||snapshot.proposals==null||snapshot.peers.Length>23||snapshot.proposals.Length>23)throw new InvalidDataException("Invalid authenticated directory");
   var codes=new HashSet<string>{snapshot.selfCode};var peers=new HashSet<string>();var ids=new HashSet<string>();var proposals=new HashSet<string>();var pending=new HashSet<string>();
   foreach(var p in snapshot.peers)if(p==null||!CertificateInspection.Hex(p.deviceId,32)||!FriendlyDeviceCode.Valid(p.code)||!codes.Add(p.code)||!CertificateInspection.Hex(p.fingerprint,64)||p.fingerprint==fingerprint||!peers.Add(p.fingerprint)||!ids.Add(p.deviceId))throw new InvalidDataException("Invalid peer");
   foreach(var p in snapshot.proposals)if(p==null||!CertificateInspection.Hex(p.id,32)||!proposals.Add(p.id)||!peers.Contains(p.peerFingerprint)||!pending.Add(p.peerFingerprint)||(p.localApproved&&p.peerApproved)||!DateTimeOffset.TryParse(p.expires,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out p.Deadline))throw new InvalidDataException("Invalid pairing proposal");
  }
 }
}
