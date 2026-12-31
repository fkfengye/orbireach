using System;

namespace RemoteLink {
 internal sealed class ApprovalDeadline {
  static readonly TimeSpan MaximumLifetime=TimeSpan.FromSeconds(90);
  readonly DateTimeOffset expires;
  DateTimeOffset? lastObserved;
  bool invalidated;

  internal ApprovalDeadline(DateTimeOffset expires){
   this.expires=expires;
  }

  // 一次观察使用同一个时钟值；失效后不能被后续时间恢复。
  internal TimeSpan Observe(DateTimeOffset now){
   if(invalidated)return TimeSpan.Zero;
   var remaining=expires-now;
   if((lastObserved.HasValue&&now<lastObserved.Value)
    ||remaining<=TimeSpan.Zero||remaining>MaximumLifetime){
    invalidated=true;
    return TimeSpan.Zero;
   }
   lastObserved=now;
   return remaining;
  }
 }
}
