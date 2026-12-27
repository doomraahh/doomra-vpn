using System;
namespace Luna {
 // Times are monotonic milliseconds within the current core attempt.
 internal sealed class ConnectionRecovery {
  const int FastStartupMilliseconds=8000;
  readonly bool fastStartup;
  int retries,failures;
  long healthySince=-1;
  long tunnelReadyAt=-1;
  bool verified;
  internal ConnectionRecovery(bool fastStartup=false) { this.fastStartup=fastStartup; }
  internal bool Connected { get; private set; }
  internal bool ShouldRestart { get; private set; }
  internal long StartupDeadline {
   get { return fastStartup && !verified && retries==0 && tunnelReadyAt>=0?tunnelReadyAt+FastStartupMilliseconds:long.MaxValue; }
  }
  internal void BeginAttempt() { failures=0; healthySince=tunnelReadyAt=-1; verified=Connected=ShouldRestart=false; }
  internal void TunnelReady(long elapsed) { if(tunnelReadyAt<0) tunnelReadyAt=elapsed; }
  internal void Sample(bool tunnelReady,bool success,long elapsed) {
   if(tunnelReady && success) {
    if(healthySince<0) healthySince=elapsed;
    if(elapsed-healthySince>=60000) retries=0;
    failures=0; verified=Connected=true; ShouldRestart=false;
   } else {
    healthySince=-1; failures++;
    ShouldRestart=elapsed>=StartupDeadline || failures>=3 && (verified || elapsed>=40000);
    if(!tunnelReady || ShouldRestart) Connected=false;
   }
  }
  internal bool TryRetry(string failure,out int delay) {
   delay=0;
   if(retries>=3 || !IsTransient(failure)) return false;
   delay=fastStartup && !verified && retries==0?500:2000*(1<<retries);
   retries++; return true;
  }
  internal static bool IsTransient(string failure) {
   string category=CoreFailure.Category(failure);
   return category=="ERROR_NETWORK" || category=="ERROR_DNS" || category=="ERROR_CORE";
  }
 }
}
