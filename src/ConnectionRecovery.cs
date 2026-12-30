using System;
namespace Luna {
 // Times are monotonic milliseconds within the current core attempt.
 internal sealed class ConnectionRecovery {
  const int FastStartupMilliseconds=8000;
  const int ReconnectMilliseconds=16000;
  readonly bool fastStartup;
  int retries,failures;
  long healthySince=-1,failedSince=-1;
  long tunnelReadyAt=-1;
  bool verified,recovering;
  internal ConnectionRecovery(bool fastStartup=false) { this.fastStartup=fastStartup; }
  internal bool Connected { get; private set; }
  internal bool Checking { get; private set; }
  internal int RetryNumber { get; private set; }
  internal bool ShouldRestart { get; private set; }
  internal bool AlternateBootstrap { get; private set; }
  internal long StartupDeadline {
   get {
    if(!fastStartup || verified || tunnelReadyAt<0) return long.MaxValue;
    // Give the first restart of a working Hysteria2 session time for a slow
    // handshake. The following attempt still gets the full startup window.
    if(recovering) return tunnelReadyAt+ReconnectMilliseconds;
    return retries==0?tunnelReadyAt+FastStartupMilliseconds:long.MaxValue;
   }
  }
  internal void BeginAttempt() {
   recovering=verified;
   failures=0; healthySince=failedSince=tunnelReadyAt=-1; verified=Connected=ShouldRestart=Checking=false;
  }
  internal void Recheck() {
   healthySince=failedSince=tunnelReadyAt=-1;
   failures=0; Checking=verified; ShouldRestart=false;
  }
  internal string ClassifyLoss(string failure,bool tunnelPresent) {
   // A bad TUN configuration remains fatal at startup. Loss of an interface
   // which already passed HTTPS is a recoverable change of the active network.
   return verified && !tunnelPresent && CoreFailure.Category(failure)=="ERROR_TUN"?"ERROR_NETWORK":failure;
  }
  internal bool HoldForNetwork(bool adapter,bool offline,bool tunReady) {
   // Allow one repair for stale NCSI / a broken tunnel, then leave the
   // replacement core running for periodic HTTPS checks without spending retries.
   return !adapter || (offline && tunReady && retries>0);
  }
  internal int ProbeBudget(long elapsed) {
   int limit=Connected?(failures==0?6000:4000):3000;
   return (int)Math.Max(0,Math.Min(limit,StartupDeadline-elapsed));
  }
  internal long NextProbeAt(long started,long finished,bool tunnelReady) {
   if(!tunnelReady) return finished+500;
   if(!Connected) return finished+1000;
   if(failures==0) return finished+10000;
   // Recheck long timeouts promptly, but don't exhaust the failure threshold
   // in two seconds when both endpoints immediately reject a request.
   return Math.Max(started+4000,finished+1000);
  }
  internal void TunnelReady(long elapsed) { if(tunnelReadyAt<0) tunnelReadyAt=elapsed; }
  internal string CheckLink() {
   if(!verified || Checking || ShouldRestart) return null;
   Checking=true;
   return "CHECKING";
  }
  // Only announce a change in health. A failed HTTPS check is not a request
  // to tear down the tunnel. A skipped probe alone is not a failure either.
  internal string Sample(bool tunnelReady,bool success,long elapsed,bool pending=false) {
   bool wasConnected=Connected,wasChecking=Checking;
   if(tunnelReady && success) {
    if(healthySince<0) healthySince=elapsed;
    if(elapsed-healthySince>=60000) retries=0;
    RetryNumber=0; failures=0; failedSince=-1; verified=Connected=true; ShouldRestart=Checking=false;
    return !wasConnected || wasChecking?"CONNECTED":null;
   } else {
    healthySince=-1;
    if(failedSince<0) failedSince=elapsed;
    // Windows may still be unwinding both cancelled lookups. A skipped probe
    // is not a new network failure. Bound a stuck HTTP client separately.
    if(!pending) failures++;
    bool stalled=pending && elapsed-failedSince>=10000;
    ShouldRestart=elapsed>=StartupDeadline || (failures>=3 || stalled) && (verified || elapsed>=40000);
    if(ShouldRestart) Checking=false;
    if(!tunnelReady || ShouldRestart) Connected=false;
    return pending?null:CheckLink();
   }
  }
  internal bool TryRetry(string failure,out int delay) {
   delay=0;
   if(retries>=3 || !IsTransient(failure)) return false;
   if(fastStartup && !verified) AlternateBootstrap=!AlternateBootstrap;
   delay=fastStartup && !verified && retries==0?500:2000*(1<<retries);
   retries++; RetryNumber++; return true;
  }
  internal static bool IsTransient(string failure) {
   string category=CoreFailure.Category(failure);
   return category=="ERROR_NETWORK" || category=="ERROR_DNS" || category=="ERROR_CORE";
  }
 }
}
