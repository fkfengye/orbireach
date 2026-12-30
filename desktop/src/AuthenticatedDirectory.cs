using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace RemoteLink {
 internal sealed class DirectoryCommand {
  public string op{get;set;} public string peerId{get;set;} public string fingerprint{get;set;} public string proposalId{get;set;} public string sessionId{get;set;} public string signalKind{get;set;} public string sdp{get;set;}
  internal DirectoryCommand(string operation,string peer="",string fp="",string proposal="",string session="",string kind="",string sdp=""){op=operation;peerId=peer;fingerprint=fp;proposalId=proposal;sessionId=session;signalKind=kind;this.sdp=sdp;}
  internal bool Valid(){
   bool fields=peerId==""&&fingerprint==""&&proposalId=="";
   bool session=sessionId==""&&signalKind==""&&sdp=="";
   if(op=="view-ready"||op=="view-pause")return fields&&session;
   if(op=="begin"||op=="view-request")return CertificateInspection.Hex(peerId,32)&&CertificateInspection.Hex(fingerprint,64)&&proposalId==""&&session;
   if(op=="approve"||op=="reject")return peerId==""&&CertificateInspection.Hex(fingerprint,64)&&CertificateInspection.Hex(proposalId,32)&&session;
   if(op=="revoke")return peerId==""&&CertificateInspection.Hex(fingerprint,64)&&proposalId==""&&session;
   if(op=="view-accept"||op=="view-reject"||op=="view-end")return fields&&CertificateInspection.Hex(sessionId,32)&&signalKind==""&&sdp=="";
   if(op=="view-signal")return fields&&CertificateInspection.Hex(sessionId,32)&&(signalKind=="offer"||signalKind=="answer")&&SDPValid(sdp);
   return false;
  }
  internal static bool SDPValid(string value){return value!=null&&value.Length>=3&&System.Text.Encoding.UTF8.GetByteCount(value)<=60000&&value.StartsWith("v=0",StringComparison.Ordinal);}

 }
 internal sealed class DirectoryPeer {
  public string deviceId{get;set;} public string code{get;set;} public string fingerprint{get;set;} public bool paired{get;set;}public bool canReceive{get;set;}
 }
 internal sealed class DirectoryProposal {
  public string id{get;set;} public string peerFingerprint{get;set;} public bool localApproved{get;set;} public bool peerApproved{get;set;} public string expires{get;set;}
  internal DateTimeOffset Deadline;
 }
 internal sealed class DirectorySignal {public string sessionId{get;set;}public string kind{get;set;}public string sdp{get;set;}}
 internal sealed class DirectorySnapshot {
 public string selfDeviceId{get;set;}public bool receiveEnabled{get;set;}public Session view{get;set;}public DirectorySignal signal{get;set;}
  public string selfFingerprint{get;set;} public string selfCode{get;set;} public DirectoryPeer[] peers{get;set;} public DirectoryProposal[] proposals{get;set;}
 }
 internal sealed class DirectoryResponse {
  public string operation{get;set;} public string result{get;set;} public DirectorySnapshot snapshot{get;set;}
  internal void Validate(string fingerprint){
   if((!new[]{"list","begin","approve","reject","revoke","view-ready","view-pause","view-request","view-accept","view-reject","view-end","view-signal"}.Contains(operation))||(result!="ok"&&result!="rejected")||snapshot==null||snapshot.selfFingerprint!=fingerprint||!FriendlyDeviceCode.Valid(snapshot.selfCode)||!CertificateInspection.Hex(snapshot.selfDeviceId,32)||snapshot.peers==null||snapshot.proposals==null||snapshot.peers.Length>23||snapshot.proposals.Length>23)throw new InvalidDataException("Invalid authenticated directory");
   var codes=new HashSet<string>{snapshot.selfCode};var peers=new HashSet<string>();var ids=new HashSet<string>();var proposals=new HashSet<string>();var pending=new HashSet<string>();
   foreach(var p in snapshot.peers)if(p==null||!CertificateInspection.Hex(p.deviceId,32)||p.deviceId==snapshot.selfDeviceId||!FriendlyDeviceCode.Valid(p.code)||!codes.Add(p.code)||!CertificateInspection.Hex(p.fingerprint,64)||p.fingerprint==fingerprint||!peers.Add(p.fingerprint)||!ids.Add(p.deviceId))throw new InvalidDataException("Invalid peer");
   foreach(var p in snapshot.proposals)if(p==null||!CertificateInspection.Hex(p.id,32)||!proposals.Add(p.id)||!peers.Contains(p.peerFingerprint)||!pending.Add(p.peerFingerprint)||(p.localApproved&&p.peerApproved)||!DateTimeOffset.TryParse(p.expires,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out p.Deadline))throw new InvalidDataException("Invalid pairing proposal");
   var v=snapshot.view;var sig=snapshot.signal;
   if(v==null){if(sig!=null)throw new InvalidDataException("Unexpected signal");return;}
   DateTimeOffset time;
   if(!CertificateInspection.Hex(v.id,32)||v.scope!="view"||(v.state!="requested"&&v.state!="accepted")||v.host==v.viewer||
    (v.host!=snapshot.selfDeviceId&&v.viewer!=snapshot.selfDeviceId)||!snapshot.peers.Any(p=>p.paired&&p.deviceId==(v.host==snapshot.selfDeviceId?v.viewer:v.host))||!DateTimeOffset.TryParse(v.expires,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out time))throw new InvalidDataException("Invalid viewing session");
   if(sig!=null&&(v.state!="accepted"||sig.sessionId!=v.id||!DirectoryCommand.SDPValid(sig.sdp)||!((sig.kind=="offer"&&v.host==snapshot.selfDeviceId)||(sig.kind=="answer"&&v.viewer==snapshot.selfDeviceId))))throw new InvalidDataException("Invalid viewing signal");

  }
 }
}
