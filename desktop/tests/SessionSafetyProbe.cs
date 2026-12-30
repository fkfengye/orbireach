using System;
using System.Collections.Generic;
using System.IO;
using RemoteLink;

internal static class SessionSafetyProbe {
 static List<string> checks=new List<string>();
 static void Check(bool value,string title){if(!value)throw new Exception(title);checks.Add("PASS "+title);}
 sealed class Clock {
  public DateTimeOffset Wall=new DateTimeOffset(2026,1,1,0,0,0,TimeSpan.Zero);
  public long Ticks=100000;
  public void Advance(int ms){Wall=Wall.AddMilliseconds(ms);Ticks+=ms;}
  public Session Session(string state,int remaining){return new Session(){id="fixture-session",host="host",viewer="viewer",scope="view",state=state,expires=Wall.AddMilliseconds(remaining).ToString("o")};}
  public SessionSafetyLease Lease(Session s){return new SessionSafetyLease(s,Ticks,()=>Wall,()=>Ticks);}
 }
 static int Main(string[] args){
  try{
   var c=new Clock();var s=c.Session("accepted",10000);var l=c.Lease(s);
   Check(l.Accepted&&l.Remaining()==5000&&l.AuthorizationSeconds==10,"fresh accepted session has five-second signaling budget");
   c.Advance(4000);Check(l.Observe(s,c.Ticks)&&l.Remaining()==5000,"fresh matching poll renews short budget only");
   c.Advance(4000);Check(l.Observe(s,c.Ticks)&&l.Remaining()==2000&&l.AuthorizationSeconds==2,"new observation cannot outlive ten-second absolute deadline");
   c.Advance(2000);Check(l.Remaining()==0&&l.Failure=="authorization expired","exact authorization deadline stops without another poll");
   Check(!l.Observe(c.Session("accepted",100000),c.Ticks),"late response cannot restore expired authorization");
   c=new Clock();s=c.Session("accepted",100000);l=c.Lease(s);c.Advance(5000);
   Check(l.Remaining()==0&&l.Failure=="signaling lease expired","silent signaling stops at five seconds");
   c=new Clock();s=c.Session("requested",8000);l=c.Lease(s);
   Check(!l.Accepted&&l.Remaining()>0,"requested phase does not authorize media transmission");
   c.Advance(2000);var accepted=c.Session("accepted",15000);
   Check(l.Observe(accepted,c.Ticks)&&l.Accepted,"only requested-to-accepted transition permits new deadline");
   c.Advance(4000);Check(l.Observe(c.Session("accepted",60000),c.Ticks),"repeated accepted snapshot observed");
   c.Advance(4000);Check(l.Observe(c.Session("accepted",60000),c.Ticks),"fresh same-phase update observed");
   c.Advance(4000);Check(l.Observe(c.Session("accepted",60000),c.Ticks)&&l.Remaining()==3000,"same-phase expiry cannot extend fixed approval");
   c.Advance(3000);Check(l.Remaining()==0,"original accepted deadline still enforced");
   c=new Clock();s=c.Session("accepted",60000);l=c.Lease(s);
   long old=c.Ticks;c.Advance(1000);Check(l.Observe(s,c.Ticks),"fresh snapshot");
   c.Advance(3000);Check(l.Observe(s,old)&&l.Remaining()==2000,"older delayed response ignored without renewal");
   c.Advance(2000);Check(l.Remaining()==0,"ignored old response did not keep lease alive");
   c=new Clock();s=c.Session("accepted",60000);l=c.Lease(s);c.Advance(1000);
   var bad=c.Session("accepted",60000);bad.id="different";Check(!l.Observe(bad,c.Ticks),"different session rejected");
   c=new Clock();s=c.Session("accepted",60000);l=c.Lease(s);Check(!l.Observe(null,c.Ticks),"missing authoritative session rejected");
   c=new Clock();s=c.Session("accepted",60000);l=c.Lease(s);Check(!l.Observe(c.Session("requested",60000),c.Ticks),"state regression rejected");
   c=new Clock();s=c.Session("accepted",60000);l=c.Lease(s);c.Advance(1000);Check(l.Remaining()>0,"clock observed");
   c.Wall=c.Wall.AddMilliseconds(-1);Check(l.Remaining()==0&&l.Failure=="unsafe clock","wall clock rollback fails closed");
   c=new Clock();s=c.Session("accepted",60000);l=c.Lease(s);c.Ticks--;Check(l.Remaining()==0,"monotonic clock regression fails closed");
   c=new Clock();s=c.Session("accepted",60000);s.scope="control";l=c.Lease(s);Check(l.Remaining()==0,"non-view grant rejected");
   c=new Clock();s=c.Session("accepted",60000);s.expires="not-a-date";l=c.Lease(s);Check(l.Remaining()==0,"invalid deadline rejected");
   c=new Clock();s=c.Session("accepted",60000);l=new SessionSafetyLease(s,c.Ticks-5000,()=>c.Wall,()=>c.Ticks);
   Check(l.Remaining()==0,"stale initial observation fails closed");
   return 0;
  }catch(Exception e){checks.Add("FAIL "+e);return 1;}finally{File.WriteAllLines(args[0],checks.ToArray());}
 }
}
