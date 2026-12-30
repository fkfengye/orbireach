using System;
using System.Diagnostics;
using System.Globalization;

namespace RemoteLink {
 // A local, irreversible authorization budget. Only fresh matching Hub
 // snapshots refresh the short signaling window; media events never do.
 internal sealed class SessionSafetyLease {
  public const int SilenceLimitMs=5000;
  readonly Func<DateTimeOffset> wall;
  readonly Func<long> ticks;
  readonly string id,host,viewer;
  DateTimeOffset lastWall,deadline;
  long lastTick,lastFresh,monotonicDeadline;
  string phase;
  bool stopped;
  public string SessionId{get{return id;}}
  public string Phase{get{return phase;}}
  public bool IsOlder(long started){return started<lastFresh;}
  public string Failure{get;private set;}
  public static long NowTicks(){return (long)(Stopwatch.GetTimestamp()*1000.0/Stopwatch.Frequency);}
  public SessionSafetyLease(Session s,long requestStarted,Func<DateTimeOffset> wall=null,Func<long> ticks=null){
   this.wall=wall??(()=>DateTimeOffset.UtcNow);this.ticks=ticks??NowTicks;
   if(s==null||String.IsNullOrEmpty(s.id)||String.IsNullOrEmpty(s.host)||String.IsNullOrEmpty(s.viewer)||s.host==s.viewer)throw new ArgumentException("Invalid session");
   id=s.id;host=s.host;viewer=s.viewer;lastWall=this.wall();lastTick=this.ticks();lastFresh=requestStarted;
   DateTimeOffset end;
   if(!Valid(s,out end)||requestStarted>lastTick||lastTick-requestStarted>=SilenceLimitMs){Stop("invalid or stale authorization");return;}
   phase=s.state;SetDeadline(end,lastWall,lastTick,phase=="requested"?90000:1800000);
  }
  bool Valid(Session s,out DateTimeOffset expires){
   expires=default(DateTimeOffset);
   if(s==null||s.id!=id||s.host!=host||s.viewer!=viewer||s.scope!="view"||(s.state!="accepted"&&s.state!="requested")||String.IsNullOrEmpty(s.expires))return false;
   string value=s.expires;
   if(!value.EndsWith("Z",StringComparison.OrdinalIgnoreCase)&&!(value.Length>=6&&(value[value.Length-6]=='+'||value[value.Length-6]=='-')&&value[value.Length-3]==':'))return false;
   return DateTimeOffset.TryParse(value,CultureInfo.InvariantCulture,DateTimeStyles.None,out expires);
  }
  void SetDeadline(DateTimeOffset end,DateTimeOffset now,long tick,int cap){
   var bounded=now.AddMilliseconds(cap);deadline=end<bounded?end:bounded;
   monotonicDeadline=tick+(long)Math.Floor((deadline-now).TotalMilliseconds);
   if(monotonicDeadline<=tick)Stop("authorization expired");
  }
  public void Stop(string reason){if(stopped)return;stopped=true;Failure=reason;}
  public int Remaining(){
   if(stopped)return 0;
   var now=wall();long tick=ticks();
   if(now<lastWall||tick<lastTick){Stop("unsafe clock");return 0;}
   lastWall=now;lastTick=tick;
   long wallRemaining=(long)Math.Floor((deadline-now).TotalMilliseconds);
   long remaining=Math.Min(Math.Min(wallRemaining,monotonicDeadline-tick),SilenceLimitMs-(tick-lastFresh));
   if(remaining<=0){Stop(wallRemaining<=0||monotonicDeadline<=tick?"authorization expired":"signaling lease expired");return 0;}
   return (int)remaining;
  }
  // A late response cannot resurrect a stopped lease or extend a previously
  // accepted deadline. Only the requested -> accepted boundary may extend it.
  public bool Observe(Session s,long requestStarted){
   if(Remaining()==0)return false;
   var now=lastWall;long tick=lastTick;
   if(requestStarted<lastFresh)return true; // older in-flight response ignored, no renewal
   if(requestStarted>tick||tick-requestStarted>=SilenceLimitMs){Stop("stale signaling response");return false;}
   DateTimeOffset end;
   if(!Valid(s,out end)){Stop("authorization removed or invalid");return false;}
   if(phase=="accepted"&&s.state!="accepted"){Stop("authorization regressed");return false;}
   if(end<=now){Stop("authorization expired");return false;}
   if(phase=="requested"&&s.state=="accepted"){
    phase="accepted";SetDeadline(end,now,tick,1800000);
   }else if(end<deadline){
    deadline=end;monotonicDeadline=Math.Min(monotonicDeadline,tick+(long)Math.Floor((end-now).TotalMilliseconds));
   }
   lastFresh=requestStarted;
   return Remaining()>0;
  }
  public int AuthorizationSeconds{get{if(Remaining()<=0)return 0;return (int)Math.Ceiling(Math.Min((deadline-lastWall).TotalMilliseconds,monotonicDeadline-lastTick)/1000.0);}}
  public bool Accepted{get{return phase=="accepted"&&Remaining()>0;}}
 }
}
