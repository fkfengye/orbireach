using System;
using System.Collections.Generic;
namespace RemoteLink {
 public sealed class Device { public string id{get;set;} public string code{get;set;} public string name{get;set;} public bool canShare{get;set;} public string lastSeen{get;set;} }
 public sealed class Credentials { public Device device{get;set;} public string token{get;set;} }
 public sealed class Session { public string id{get;set;} public string viewer{get;set;} public string host{get;set;} public string state{get;set;} public string scope{get;set;} public string reason{get;set;} public string expires{get;set;} }
 public sealed class HubEvent { public string type{get;set;} public Session session{get;set;} public string sdp{get;set;} }
 public sealed class PollResult { public Device[] devices{get;set;} public Session[] sessions{get;set;} public HubEvent[] events{get;set;} }
 public sealed class HubConfig { public object[] iceServers{get;set;} public string version{get;set;} public string scope{get;set;} }
}