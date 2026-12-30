using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
namespace Luna {
 internal static class KillSwitchTests {
  const string Core=@"C:\doomra\sing-box.exe", App=@"C:\apps\protected.exe", Other=@"C:\apps\other.exe";
  internal static void Run(Action<string,Action> test,Action<bool> assert) {
   test("Restart detects residual WFP protection read-only and refuses takeover until explicit recovery",delegate {
    var api=new FakeWfp();
    using(var previous=ArmNative(api)) previous.SetTunnelLuid(42);
    var ids=api.Filters.Select(f=>f.Id).ToArray();int writes=api.Writes;
    using(var inventory=new WfpKillSwitchStore(api)) {
     assert(inventory.HasFilters() && api.Writes==writes);
     assert(Fails(delegate { ArmNative(api); }) && ids.SequenceEqual(api.Filters.Select(f=>f.Id)));
     api.ReadFailure=true; assert(Fails(delegate { inventory.HasFilters(); }) && api.Filters.Count==ids.Length);
     api.ReadFailure=false; inventory.Remove(true);
     assert(!inventory.HasFilters() && api.RemovedObjects);
    }
   });
   test("Applying split policy rolls back on WFP commit failure and publishes rules only after success",delegate {
    var api=new FakeWfp();
    using(var session=ArmNative(api)) {
     var policy=new NetworkPolicy {Mode="include",KillSwitch=true,Applications=new List<string>{App}};
     var ids=api.Filters.Select(f=>f.Id).ToArray(); api.FailCommit=true;
     assert(Fails(delegate {session.PrepareSwitch(new[]{Core},policy);}));
     assert(api.Filters.Select(f=>f.Id).SequenceEqual(ids) && !api.CurrentRules.Any(r=>r.Application==App));
     api.FailCommit=false;session.PrepareSwitch(new[]{Core},policy);
     policy.Applications.Clear();session.SetTunnelLuid(29);
     assert(api.CurrentRules.Count(r=>r.Application==App)==4 && api.CurrentRules.Count(r=>r.Interface==29)==4);
    }
   });
   test("One timeout preserves active WFP filters and only a committed tunnel loss records a block",delegate {
    var api=new FakeWfp(); var events=new List<string>();
    var health=new ConnectionRecovery(); health.BeginAttempt();
    using(var session=ArmNative(api)) {
     assert(!Worker.SetProtectedTunnel(session,99,events.Add));
     int writes=api.Writes;
     health.Sample(true,true,0);
     assert(health.Sample(true,false,16000)=="CHECKING");
     assert(!Worker.SetProtectedTunnel(session,99,events.Add));
     assert(health.Connected && events.Count==0 && api.Writes==writes && session.HasTunnel);
     assert(health.Sample(true,true,17100)=="CONNECTED");
     assert(Worker.SetProtectedTunnel(session,0,events.Add) && health.CheckLink()=="CHECKING");
     assert(!Worker.SetProtectedTunnel(session,0,events.Add) && !session.HasTunnel && !api.RemovedObjects);
     assert(!Worker.SetProtectedTunnel(session,101,events.Add));
     assert(health.Sample(true,true,27200)=="CONNECTED" && events.SequenceEqual(new[]{"KILL_SWITCH_BLOCK"}));
    }
   });
   test("Kill switch healthy integrity audits preserve actual filter IDs without write transactions",delegate {
    var api=new FakeWfp();
    using(var session=ArmNative(api)) {
     session.SetTunnelLuid(99);var ids=api.Filters.Select(f=>f.Id).ToArray();int writes=api.Writes;
     for(int i=0;i<20;i++) Audit(session);
     assert(api.Reads==20 && api.Writes==writes && api.Filters.Select(f=>f.Id).SequenceEqual(ids));
    }
   });
   test("Kill switch audit repairs a missing actual filter with the committed tunnel policy",delegate {
    var api=new FakeWfp();
    using(var session=ArmNative(api)) {
     session.SetTunnelLuid(99);int count=api.Filters.Count;api.Filters.RemoveAt(0);int writes=api.Writes;
     Audit(session);
     assert(api.Writes==writes+1 && api.Filters.Count==count && api.CurrentRules.Count(r=>r.Interface==99)==4);
     int repairedWrites=api.Writes;Audit(session);assert(api.Writes==repairedWrites);
    }
   });
   test("Kill switch audit detects replaced IDs even when actual filter count is unchanged",delegate {
    var api=new FakeWfp();
    using(var session=ArmNative(api)) {
     api.Filters[0].Id=99999;int writes=api.Writes;Audit(session);
     assert(api.Writes==writes+1 && !api.Filters.Any(f=>f.Id==99999));
    }
   });
   test("Kill switch audit repairs disabled filters without releasing protection",delegate {
    var api=new FakeWfp();
    using(var session=ArmNative(api)) {
     api.Filters[0].Disabled=true;int writes=api.Writes;Audit(session);
     assert(api.Writes==writes+1 && api.Filters.All(f=>!f.Disabled) && !api.RemovedObjects);
    }
   });
   test("Kill switch audit refuses partial foreign ownership and complete filter disappearance",delegate {
    foreach(bool foreign in new[]{false,true}) {
     var api=new FakeWfp();
     using(var session=ArmNative(api)) {
      if(foreign) api.Filters.Add(new WfpKillSwitchStore.OwnedFilter { Id=99999,Session=Guid.NewGuid() });else api.Filters.Clear();
      int writes=api.Writes;assert(Fails(delegate { Audit(session); }));
      assert(api.Writes==writes && (foreign?api.Filters.Any(f=>f.Id==99999):api.Filters.Count==0));
     }
    }
   });
   test("Kill switch repair rechecks ownership inside its write transaction",delegate {
    var api=new FakeWfp();
    using(var session=ArmNative(api)) {
     api.Filters.RemoveAt(0);var prior=api.Filters.Select(f=>f.Id).ToArray();
     api.BeforeWrite=delegate { api.Filters.Add(new WfpKillSwitchStore.OwnedFilter { Id=99999,Session=Guid.NewGuid() }); };
     assert(Fails(delegate { Audit(session); }));
     assert(api.Filters.Count==prior.Length+1 && prior.All(id=>api.Filters.Any(f=>f.Id==id)) && api.Filters.Any(f=>f.Id==99999));
    }
   });
   test("Kill switch audit propagates WFP read failures without attempting a write",delegate {
    var api=new FakeWfp();
    using(var session=ArmNative(api)) {
     api.ReadFailure=true;int writes=api.Writes;assert(Fails(delegate { Audit(session); }));
     assert(api.Writes==writes && api.Aborts==1);
    }
   });
   test("Kill switch failed repair rolls back and retries from the last committed filter IDs",delegate {
    var api=new FakeWfp();
    using(var session=ArmNative(api)) {
     session.SetTunnelLuid(99);api.Filters.RemoveAt(0);var prior=api.Filters.Select(f=>f.Id).ToArray();api.FailCommit=true;
     assert(Fails(delegate { Audit(session); }));assert(api.Filters.Select(f=>f.Id).SequenceEqual(prior));
     api.FailCommit=false;Audit(session);assert(api.Filters.Count==prior.Length+1 && api.CurrentRules.Count(r=>r.Interface==99)==4);
     int writes=api.Writes;Audit(session);assert(api.Writes==writes);
    }
   });
   test("Kill switch changed tunnel refuses foreign filters without deleting any owner",delegate {
    var api=new FakeWfp();
    using(var session=ArmNative(api)) {
     api.Filters.Add(new WfpKillSwitchStore.OwnedFilter { Id=99999,Session=Guid.NewGuid() });var ids=api.Filters.Select(f=>f.Id).ToArray();
     assert(Fails(delegate { session.SetTunnelLuid(99); }));assert(api.Filters.Select(f=>f.Id).SequenceEqual(ids));
    }
   });
   test("Kill switch replaces only on a changed tunnel across 400 identical worker observations",delegate {
    var store=new FakeStore();
    using(var session=KillSwitchSession.ArmWithStore(new NetworkPolicy { KillSwitch=true },new[]{Core},()=>store)) {
     session.SetTunnelLuid(99);
     int before=store.Replacements;
     for(int i=0;i<400;i++) session.SetTunnelLuid(99);
     Console.WriteLine("Kill switch identical observations: "+(store.Replacements-before)+" replacements / 400");
     assert(store.Replacements==before);
     session.SetTunnelLuid(0);session.SetTunnelLuid(0);
     assert(store.Replacements==before+1 && !store.Rules.Any(r=>r.Interface!=0));
    }
   });
   test("Kill switch switch preparation invalidates the tunnel once and compares normalized core sets",delegate {
    const string xray=@"C:\doomra\xray.exe";
    var store=new FakeStore();
    using(var session=KillSwitchSession.ArmWithStore(new NetworkPolicy { KillSwitch=true },new[]{Core,xray},()=>store)) {
     session.SetTunnelLuid(99);int before=store.Replacements;
     session.PrepareSwitch(new[]{xray.ToUpperInvariant(),Core,Core});
     assert(store.Replacements==before+1 && !store.Rules.Any(r=>r.Interface!=0));
     session.PrepareSwitch(new[]{Core,xray});session.SetTunnelLuid(0);
     assert(store.Replacements==before+1);
     session.PrepareSwitch(new[]{Core});
     assert(store.Replacements==before+2 && !store.Rules.Any(r=>string.Equals(r.Application,xray,StringComparison.OrdinalIgnoreCase)));
    }
   });
   test("Kill switch retries a failed changed tunnel without caching uncommitted state",delegate {
    var store=new FakeStore();
    using(var session=KillSwitchSession.ArmWithStore(new NetworkPolicy { KillSwitch=true },new[]{Core},()=>store)) {
     store.Fail=true;bool failed=false;try { session.SetTunnelLuid(99); } catch(InvalidOperationException) { failed=true; }
     store.Fail=false;session.SetTunnelLuid(99);session.SetTunnelLuid(99);
     assert(failed && store.Replacements==2 && store.Rules.Count(r=>r.Interface==99)==4);
    }
   });
   test("Application include leaves shared DNS and unrelated applications online during VPN failure",delegate {
    string host=System.IO.Path.Combine(Environment.SystemDirectory,"svchost.exe");
    foreach(ulong tunnel in new ulong[]{0,99}) {
     var rules=KillSwitchPlan.Build(new NetworkPolicy {Mode="include",Applications=new List<string>{App}},new[]{Core},tunnel);
     foreach(ushort port in new ushort[]{53,853,443}) foreach(byte protocol in new byte[]{6,17}) for(int layer=0;layer<4;layer++) {
      assert(Allowed(rules,layer,host,42,false,port,protocol));
      assert(Allowed(rules,layer,Other,42,false,port,protocol));
      assert(!Allowed(rules,layer,App,42,false,port,protocol));
      if(tunnel!=0) assert(Allowed(rules,layer,App,tunnel,false,port,protocol));
     }
    }
   });
   test("Kill switch blocks protected IPv4/IPv6 outbound and inbound before tunnel exists",delegate {
    foreach(string mode in new[]{"all","include","exclude"}) {
     var policy=new NetworkPolicy { Mode=mode,KillSwitch=true,Applications=new List<string>{mode=="exclude"?Other:App} };
     var rules=KillSwitchPlan.Build(policy,new[]{Core},0);
     for(int layer=0;layer<4;layer++) { assert(!Allowed(rules,layer,App,42,false,443,6));assert(Allowed(rules,layer,App,42,true,443,6)); }
    }
   });
   test("Kill switch exact application selection preserves direct apps and denies renamed protected bypass in exclude",delegate {
    foreach(string mode in new[]{"include","exclude"}) {
     var rules=KillSwitchPlan.Build(new NetworkPolicy { Mode=mode,Applications=new List<string>{mode=="include"?App:Other} },new[]{Core},0);
     for(int layer=0;layer<4;layer++) { assert(Allowed(rules,layer,Other.ToUpperInvariant(),42,false,443,6));assert(!Allowed(rules,layer,App,42,false,443,6)); }
     if(mode=="exclude") assert(!Allowed(rules,0,Other+".renamed",42,false,443,6));
    }
   });
   test("Kill switch permits exact TUN LUID and trusted core outbound only",delegate {
    var rules=KillSwitchPlan.Build(new NetworkPolicy(),new[]{Core},99);
    for(int layer=0;layer<4;layer++) { assert(Allowed(rules,layer,App,99,false,443,6));assert(!Allowed(rules,layer,App,100,false,443,6));assert(Allowed(rules,layer,Core,100,false,443,6)==(layer<2)); }
   });
   test("Kill switch DNS denies outrank direct application exceptions; tunnel DNS still works",delegate {
    var host=System.IO.Path.Combine(Environment.SystemDirectory,"svchost.exe");
    var rules=KillSwitchPlan.Build(new NetworkPolicy { Mode="exclude",Applications=new List<string>{Other,host} },new[]{Core},99);
    foreach(ushort port in new ushort[]{53,853}) foreach(byte protocol in new byte[]{6,17}) for(int layer=0;layer<4;layer++) {
     assert(!Allowed(rules,layer,Other,42,false,port,protocol));assert(Allowed(rules,layer,Other,99,false,port,protocol));
    }
    foreach(byte protocol in new byte[]{6,17}) { assert(!Allowed(rules,0,host,42,false,443,protocol));assert(Allowed(rules,0,host,99,false,443,protocol)); }
    assert(Allowed(rules,0,host,42,false,123,17));assert(Allowed(rules,0,Other,42,false,443,6));
   });
   test("Kill switch disposal preserves protection and only explicit Release removes it",delegate {
    var store=new FakeStore();var policy=new NetworkPolicy { KillSwitch=true };
    using(var session=KillSwitchSession.ArmWithStore(policy,new[]{Core},()=>store)) { assert(store.Rules.Count>0);session.SetTunnelLuid(99);session.SetTunnelLuid(0);assert(!store.Rules.Any(r=>r.Interface!=0)); }
    assert(store.Closed && !store.Removed && store.Rules.Count>0);
    store=new FakeStore();using(var session=KillSwitchSession.ArmWithStore(policy,new[]{Core},()=>store)) session.Release();assert(store.Removed);
   });
   test("Worker preserves Kill Switch when a check or bridge cannot confirm shutdown",delegate {
    foreach(bool requested in new[]{false,true}) foreach(bool stopped in new[]{false,true})
     foreach(string failure in new[]{"ERROR_STOP","ERROR_CONFIG",null}) {
      var store=new FakeStore();bool unconfirmed=false;
      using(var session=KillSwitchSession.ArmWithStore(new NetworkPolicy { KillSwitch=true },new[]{Core},()=>store)) {
       try { Worker.FinishProtection(session,requested,stopped,failure); }
       catch(CoreStopException) { unconfirmed=true; }
      }
      assert(store.Closed && store.Removed==(requested && stopped && failure!="ERROR_STOP"));
      assert(unconfirmed==(requested && !stopped && failure!="ERROR_STOP"));
     }
   });
   test("Kill switch failed policy update retains prior committed protection",delegate {
    var store=new FakeStore();using(var session=KillSwitchSession.ArmWithStore(new NetworkPolicy { KillSwitch=true },new[]{Core},()=>store)) {
     store.Fail=true;bool failed=false;try { session.SetTunnelLuid(99); } catch(InvalidOperationException) { failed=true; }
     assert(failed && !store.Rules.Any(r=>r.Interface!=0) && !store.Removed);
    }
   });
   test("Server switch keeps protection armed while replacing core exceptions",delegate {
    const string xray=@"C:\doomra\xray.exe";
    var store=new FakeStore();
    using(var session=KillSwitchSession.ArmWithStore(new NetworkPolicy { KillSwitch=true },new[]{Core,xray},()=>store)) {
     session.SetTunnelLuid(99);
     session.SetTunnelLuid(0);
     session.PrepareSwitch(new[]{Core});
     assert(!store.Removed && !store.Rules.Any(r=>r.Interface!=0 || r.Application==xray));
     assert(!Allowed(store.Rules,0,App,42,false,443,6));
     session.SetTunnelLuid(100);
     assert(Allowed(store.Rules,0,App,100,false,443,6) && !Allowed(store.Rules,0,App,99,false,443,6));
    }
   });
   test("Kill switch native x64 SDK structures retain union alignment",delegate {
    assert(IntPtr.Size==8);assert(Marshal.SizeOf(typeof(WfpKillSwitchStore.Filter))==200);
    assert(Marshal.SizeOf(typeof(WfpKillSwitchStore.Condition))==40);
    assert(Marshal.SizeOf(typeof(WfpKillSwitchStore.Provider))==64);
    assert(Marshal.SizeOf(typeof(WfpKillSwitchStore.Sublayer))==72);
    assert(Marshal.OffsetOf(typeof(WfpKillSwitchStore.Filter),"Context").ToInt32()==152);
    assert(Marshal.OffsetOf(typeof(WfpKillSwitchStore.Filter),"Id").ToInt32()==176);
    assert(Marshal.OffsetOf(typeof(WfpKillSwitchStore.Filter),"EffectiveWeight").ToInt32()==184);
    assert(WfpKillSwitchStore.OwnedKey("user1","provider")==WfpKillSwitchStore.OwnedKey("user1","provider"));
    assert(WfpKillSwitchStore.OwnedKey("user1","provider")!=WfpKillSwitchStore.OwnedKey("user2","provider"));
   });
  }
  static bool Allowed(IEnumerable<KillSwitchRule> rules,int layer,string app,ulong luid,bool loopback,ushort port,byte protocol) {
   var match=rules.Where(r=>r.Layer==layer && (r.Application==null || string.Equals(r.Application,app,StringComparison.OrdinalIgnoreCase)) && (r.Interface==0 || r.Interface==luid) && (!r.Loopback || loopback) && (r.Port==0 || r.Port==port) && (r.Protocol==0 || r.Protocol==protocol)).OrderByDescending(r=>r.Weight).FirstOrDefault();
   return match==null || match.Permit;
  }
  static KillSwitchSession ArmNative(FakeWfp api) { return KillSwitchSession.ArmWithStore(new NetworkPolicy { KillSwitch=true },new[]{Core},()=>new WfpKillSwitchStore(api)); }
  static void Audit(KillSwitchSession session) { session.VerifyIntegrity(); }
  static bool Fails(Action action) { try { action();return false; } catch(InvalidOperationException) { return true; } }
  // Only the native WFP boundary is simulated. Session decisions, transaction
  // orchestration, ownership validation and integrity comparison are production code.
  sealed class FakeWfp : WfpKillSwitchStore.IBackend {
   internal List<WfpKillSwitchStore.OwnedFilter> Filters=new List<WfpKillSwitchStore.OwnedFilter>();
   internal Dictionary<ulong,KillSwitchRule> Rules=new Dictionary<ulong,KillSwitchRule>();
   internal IEnumerable<KillSwitchRule> CurrentRules { get { return Filters.Where(f=>Rules.ContainsKey(f.Id)).Select(f=>Rules[f.Id]); } }
   internal int Reads,Writes,Aborts;internal bool ReadFailure,FailCommit,RemovedObjects;internal Action BeforeWrite;
   List<WfpKillSwitchStore.OwnedFilter> previous;Dictionary<ulong,KillSwitchRule> previousRules;
   ulong nextId;bool readOnly;
   public void Begin(bool read) {
    readOnly=read;if(read) Reads++;else { Writes++;var before=BeforeWrite;BeforeWrite=null;if(before!=null) before(); }
    previous=Filters.Select(f=>new WfpKillSwitchStore.OwnedFilter { Id=f.Id,Session=f.Session,Disabled=f.Disabled }).ToList();previousRules=new Dictionary<ulong,KillSwitchRule>(Rules);
   }
   public void Commit() { if(!readOnly && FailCommit) throw new InvalidOperationException("Simulated WFP commit failure");previous=null;previousRules=null; }
   public void Abort() { Aborts++;if(previous!=null) { Filters=previous;Rules=previousRules;previous=null;previousRules=null; } }
   void Writable() { if(readOnly) throw new InvalidOperationException("Write attempted inside read-only WFP audit"); }
   public void EnsureObjects() { Writable(); }
   public bool ValidateObjects(bool required) { if(ReadFailure) throw new InvalidOperationException("Simulated BFE/RPC read error");return true; }
   public List<WfpKillSwitchStore.OwnedFilter> OwnedFilters() { return Filters.Select(f=>new WfpKillSwitchStore.OwnedFilter { Id=f.Id,Session=f.Session,Disabled=f.Disabled }).ToList(); }
   public ulong Add(KillSwitchRule rule,Guid session) { Writable();ulong id=++nextId;Filters.Add(new WfpKillSwitchStore.OwnedFilter { Id=id,Session=session });Rules[id]=rule;return id; }
   public void Delete(ulong id) { Writable();Filters.RemoveAll(f=>f.Id==id);Rules.Remove(id); }
   public void RemoveObjects() { Writable();RemovedObjects=true; }
   public void Dispose() { }
  }
  sealed class FakeStore : IKillSwitchStore {
   internal List<KillSwitchRule> Rules=new List<KillSwitchRule>();internal bool Removed,Closed,Fail;internal int Replacements;
   public void Replace(IList<KillSwitchRule> rules,bool initial) { if(Fail) throw new InvalidOperationException("Simulated atomic update failure");Rules=rules.ToList();Replacements++; }
   public void VerifyIntegrity() { if(Fail) throw new InvalidOperationException("Simulated WFP read failure"); }
   public void Remove(bool all) { Removed=true;Rules.Clear(); }
   public void Dispose() { Closed=true; }
  }
 }
}
