using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Luna {
 internal static class Release99Tests {
  const string Link="https://example.invalid/synthetic-token",Id="Luna-synthetic-099";
  const string Body="trojan://synthetic-password@a.example.invalid:443#North\ntrojan://synthetic-password@b.example.invalid:443#South";
  const long Now=1800000000;
  static readonly DateTimeOffset Time=DateTimeOffset.FromUnixTimeSeconds(Now);
  const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
  static Settings Sample() {
   var s=new Settings { Servers=Subscriptions.Parse(Body).Servers,Subscription=Link,DeviceId=Id,AutoReconnect=false };
   ProfileStore.Initialize(s);return s;
  }
  static SavedServerCheck Result(int ms,int age=0) {
   var r=new SavedServerCheck();
   r.Record(new ServerCheckResult(ms<0?"Нет ответа":"Доступен",Time.AddSeconds(-age),ms<0?(int?)null:ms));return r;
  }
  static void Isolated(Action<string> test) {
   string folder=Path.Combine(Environment.CurrentDirectory,"test-output","synthetic99-"+Guid.NewGuid().ToString("N"));
   Storage.PrivateDirectory(folder);
   string path=Path.Combine(folder,"settings.dat");
   try { test(path); }
   finally { File.Delete(path);File.Delete(Storage.Backup(path));Directory.Delete(folder); }
  }
  static void WithForm(Settings s,Action<MainForm> test) {
   var old=SynchronizationContext.Current;
   try { using(var f=new MainForm(s)) { var handle=f.Handle;test(f); } }
   finally { SynchronizationContext.SetSynchronizationContext(old); }
  }
  static void Finish(Task work) {
   var timer=Stopwatch.StartNew();
   while(!work.IsCompleted && timer.ElapsedMilliseconds<15000) {Application.DoEvents();Thread.Sleep(1);}
   if(!work.IsCompleted) throw new Exception("Test UI timeout");
   work.GetAwaiter().GetResult();
  }
  static string Plain(string path) {
   var bytes=ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser);
   try {return Encoding.UTF8.GetString(bytes);} finally {Array.Clear(bytes,0,bytes.Length);}
  }
  internal static void Run(Action<string,Action> test,Action<bool> assert) {
   test("Recommendation excludes provider auto, stale, future and inconclusive results",delegate {
    var s=Sample();var a=s.Servers[0];var b=s.Servers[1];var auto=new Server { Name="EU Автовыбор" };s.Servers.Add(auto);
    var data=new Dictionary<Server,SavedServerCheck>{{a,Result(61)},{auto,Result(1)}};
    Func<Recommendation> pick=()=>Recommendation.Pick(s.Servers,data,Time);
    assert(pick()==null);
    data[b]=Result(2,900);assert(pick()==null);
    data[b]=Result(2,-1);assert(pick()==null);
    data[b]=new SavedServerCheck {Status="Ошибка проверки",UnixSeconds=Now};assert(pick()==null);
    data[b]=Result(-1);assert(pick().Server==a);
    data[a]=Result(-1);assert(pick()==null);
    assert(Recommendation.Pick(new[]{auto},data,Time)==null);
   });
   test("Recommendation orders by recent drops, connection history, replies, median and freshness",delegate {
    var s=Sample();var a=s.Servers[0];var b=s.Servers[1];
    var data=new Dictionary<Server,SavedServerCheck>{{a,Result(3)},{b,Result(42)}};
    Func<Server> pick=()=>Recommendation.Pick(s.Servers,data,Time).Server;
    assert(pick()==a);
    data[a].Record(SessionOutcome.Dropped,Now-7*86400-1);assert(pick()==a);
    data[a].Record(SessionOutcome.Dropped,Now);assert(pick()==b);
    data[a]=Result(3);data[a].Record(SessionOutcome.Failed,Now);assert(pick()==b);
    data[b].Record(SessionOutcome.Failed,Now);data[b].Record(SessionOutcome.Connected,Now);assert(pick()==b);
    data[a]=Result(3);data[b]=Result(42);data[b].Record(SessionOutcome.Connected,Now);assert(pick()==b);
    data[b]=Result(42);data[a]=Result(-1);data[a].Record(Result(1).Read());assert(pick()==b);
    data[a]=Result(200);data[a].Record(Result(2).Read());assert(pick()==b);
    data[a].Record(Result(3).Read());assert(pick()==a);
    data[a]=Result(42,1);assert(pick()==b);
    data[a]=Result(42);assert(pick()==a && s.Selected==0 && s.Servers[0]==a);
   });
   test("Session evidence counts one drop per incident, ignores one timeout, wait and manual switch",delegate {
    var e=new SessionEvidence();
    assert(e.Observe("CONNECTED")==SessionOutcome.Connected);
    foreach(var state in new[]{"CHECKING","CONNECTED","CHECKING"}) assert(e.Observe(state)==SessionOutcome.None);
    assert(e.Observe("RETRYING")==SessionOutcome.Dropped);
    assert(e.Observe("RETRYING")==SessionOutcome.None && e.Observe("CONNECTED")==SessionOutcome.Connected);
    foreach(var state in new[]{"WAITING_NETWORK","RETRYING","CONNECTED","SWITCHING","STOPPED"}) assert(e.Observe(state)==SessionOutcome.None);
    e.Reset();assert(e.Observe("ERROR_AUTH")==SessionOutcome.Failed && e.Observe("STOPPED")==SessionOutcome.None);
    e.Reset();assert(e.Observe("ERROR_WFP")==SessionOutcome.None);
   });
   test("Bounded checks and session history survive reordering, with independent snapshots",delegate {
    var s=Sample();var key=s.Servers[0].CheckKey();var r=new SavedServerCheck();
    for(int i=1;i<=100;i++) {r.Record(Result(i,100-i).Read());r.Record(SessionOutcome.Connected,Now-100+i);}
    ProfileStore.Current(s).Checks.Add(key,r);var snapshot=Storage.Snapshot(s);
    r.Previous[1]=999;r.Sessions[0]=1;
    var reversed=Subscriptions.Parse(Body.Replace("#North","#Renamed")).Servers;reversed.Reverse();
    ProfileStore.Upsert(snapshot,snapshot.ActiveProfile,"Test",Link,null,reversed);
    var saved=ProfileStore.Current(snapshot).Checks[reversed[1].CheckKey()];
    assert(saved.Results().Select(c=>c.LatencyMilliseconds.Value).SequenceEqual(new[]{100,99,98,97,96}));
    assert(saved.Sessions.Length==10 && saved.Sessions[0]==Now && snapshot.Selected==1);
   });
   test("All five scopes respect hidden selection, favorites, search and original profile order",delegate {
    var s=Sample();var a=s.Servers[0];var b=s.Servers[1];var list=new DashboardList();
    var checks=new Dictionary<Server,ServerCheckResult>{{a,Result(-1).Read()},{b,Result(50).Read()}};
    list.Assign(s.Servers,checks,0,new[]{b},true);
    list.SearchIndex=DashboardList.BuildIndex(s.Servers,CancellationToken.None);
    list.Query="South";list.AvailableOnly=true;list.Rebuild(false);
    assert(list.Targets(CheckScope.Visible,null).Single()==b && list.Targets(CheckScope.Favorites,null).Single()==b);
    assert(list.Targets(CheckScope.Profile,null).SequenceEqual(new[]{a,b}) && list.Targets(CheckScope.Failed,null).Single()==a);
    assert(list.Targets(CheckScope.Selected,a).Single()==a && list.Selected==-1 && list.Current==a);
    assert(list.Targets(CheckScope.Selected,new Server()).Count==0);
    list.Indexing=true;assert(list.Targets(CheckScope.Visible,null).Count==0);
   });
   test("Cancellation keeps completed results and restores interrupted rows only",delegate {
    var s=Sample();var a=s.Servers[0];var b=s.Servers[1];var old=Result(35).Read();
    var before=new Dictionary<Server,ServerCheckResult>{{a,old},{b,old}};
    var after=new Dictionary<Server,ServerCheckResult>{{a,Result(53).Read()},{b,new ServerCheckResult("Проверка…")}};
    MainForm.RestoreUnfinished(s.Servers,before,after);
    assert(after[a].LatencyMilliseconds==53 && after[b]==old);
    before.Remove(b);after[b]=new ServerCheckResult("Проверка…");MainForm.RestoreUnfinished(s.Servers,before,after);
    assert(!after.ContainsKey(b));
   });
   test("Active VPN blocks every check scope without stopping the connection",delegate {
    var s=Sample();
    WithForm(s,f=> {
     using(var connection=new Connection(false)) {
      var field=typeof(MainForm).GetField("connection",Hidden);field.SetValue(f,connection);
      try {
       foreach(CheckScope scope in Enum.GetValues(typeof(CheckScope))) {
        var task=(Task)typeof(MainForm).GetMethod("CheckGroup",Hidden).Invoke(f,new object[]{scope,s.Servers[1]});
        assert(task.IsCompleted && !task.IsFaulted && field.GetValue(f)==connection && !connection.Cancelled && s.Selected==0);
       }
       assert(ProfileStore.Current(s).Checks.Count==0);
      } finally {field.SetValue(f,null);}
     }
    });
   });
   test("Subscription alerts cover 7, 3 and 1 day, renewal, opt out and expiry",delegate {
    var p=ProfileStore.Current(Sample());p.Info=new SubscriptionInfo { Expire=Now+8*86400 };
    assert(SubscriptionStatus.Due(p,Now,true)==0);
    foreach(int day in new[]{7,3,1}) {
     long instant=p.Info.Expire.Value-day*86400;
     assert(SubscriptionStatus.Due(p,instant,true)==day && SubscriptionStatus.Due(p,instant,false)==0);
     p.WarnedDays=day;p.WarnedExpiry=p.Info.Expire.Value;
     assert(SubscriptionStatus.Due(p,instant+1,true)==0);
    }
    assert(SubscriptionStatus.Days(p.Info,p.WarnedExpiry-1)==1 && SubscriptionStatus.Days(p.Info,p.WarnedExpiry)==0);
    assert(SubscriptionStatus.Due(p,p.WarnedExpiry,true)==0);
    p.Info.Expire+=86400;assert(SubscriptionStatus.Due(p,p.WarnedExpiry,true)==1);
    p.Subscription="";assert(SubscriptionStatus.Due(p,p.WarnedExpiry,true)==0);
   });
   test("Traffic and remaining days distinguish absent metadata, zero limits and overage",delegate {
    foreach(var raw in new[]{"","upload=3; total=4","total=abc;expire=0","upload=1;download=2;total=3;total=4"}) {
     var info=SubscriptionInfo.Parse(raw);
     assert(SubscriptionStatus.Days(info,Now)==null && SubscriptionStatus.Remaining(info)=="Нет данных");
    }
    assert(SubscriptionStatus.Remaining(SubscriptionInfo.Parse("total=0"))=="Безлимит");
    assert(SubscriptionStatus.Remaining(SubscriptionInfo.Parse("upload=3;download=2;total=4"))==MetricText.Bytes(0));
    assert(SubscriptionStatus.Remaining(SubscriptionInfo.Parse("upload=3;download=2;total=8"))==MetricText.Bytes(3));
   });
   test("Pre-0.99 protected profiles inherit the old on or off choice once, without changing installation ID",delegate {
    Isolated(path=> {
     foreach(bool enabled in new[]{true,false}) {
      var p=ProfileStore.Current(Sample());
      var legacy=Json.Codec().Serialize(new { Profiles=new[]{new {p.Id,p.Name,p.Servers,p.Subscription}},
       ProfilesInitialized=true,ActiveProfile=p.Id,DeviceId=Id,SendDeviceId=enabled,AutoReconnect=false });
      File.WriteAllBytes(path,ProtectedData.Protect(Encoding.UTF8.GetBytes(legacy),null,DataProtectionScope.CurrentUser));
      var s=Storage.Load(path);
      assert(ProfileStore.Current(s).SendDeviceId==enabled && s.ExpiryAlerts);
      WithForm(s,f=>assert(s.DeviceId==Id && !s.AutoReconnect && s.SendDeviceId==enabled));
      var original=s.ActiveProfile;s.SendDeviceId=!enabled;s.ExpiryAlerts=false;
      ProfileStore.Upsert(s,null,"Second",Link+"/other",null,Subscriptions.Parse(Body).Servers);
      assert(ProfileStore.Current(s).SendDeviceId==false);
      s.Profiles[0].WarnedExpiry=Now;s.Profiles[0].WarnedDays=3;
      Storage.Save(path,Storage.Snapshot(s));var loaded=Storage.Load(path);
      assert(loaded.Profiles[0].Id==original && loaded.Profiles[0].SendDeviceId==enabled && loaded.Profiles[1].SendDeviceId==false);
      assert(loaded.Profiles[0].WarnedExpiry==Now && loaded.Profiles[0].WarnedDays==3);
      assert(!loaded.AutoReconnect && !loaded.ExpiryAlerts && loaded.DeviceId==Id);
     }
    });
   });
   test("Profile refresh applies per-request consent before fetching, with no silent ID creation or rotation",delegate {
    var s=Sample();s.DeviceId="";ProfileStore.Current(s).SendDeviceId=false;
    WithForm(s,f=> {
     var ids=new List<string>();
     Func<string,string,string,Task<SubscriptionDownload>> fetch=(url,agent,id)=> {
      ids.Add(id);
      using(var request=Subscriptions.CreateRequest(new Uri(url),agent,id)) {
       foreach(string header in new[]{"x-hwid","x-device-os","x-device-model"}) assert(request.Headers.Contains(header)==(id!=""));
       if(id!="") assert(request.Headers.GetValues("x-hwid").Single()==Id);
      }
      return Task.FromResult(new SubscriptionDownload { Body=Body,Info=SubscriptionInfo.Parse("") });
     };
     Finish(f.RefreshSubscription(s.ActiveProfile,"Test",Link,fetch,()=>true));
     assert(s.DeviceId=="" && ids.Single()=="");
     s.DeviceId=Id;
     Finish(f.RefreshSubscription(s.ActiveProfile,"Test",Link,fetch,()=>true,true));
     Finish(f.RefreshSubscription(s.ActiveProfile,"Test",Link,fetch,()=>true));
     Finish(f.RefreshSubscription(null,"Other",Link+"/other",fetch,()=>true));
     assert(ids.SequenceEqual(new[]{"",Id,Id,""}) && s.DeviceId==Id);
     assert(s.Profiles[0].SendDeviceId==true && s.Profiles[1].SendDeviceId==false);
    });
   });
   test("Profile editor revokes inherited HWID on URL change and inline preferences stay independent",delegate {
    var s=Sample();
    WithForm(s,f=> {
     typeof(MainForm).GetMethod("ShowEditor",Hidden).Invoke(f,new object[]{s.ActiveProfile});
     var details=(DashboardDetails)typeof(MainForm).GetField("details",Hidden).GetValue(f);
     assert(details.SendId);
     ((TextBox)typeof(MainForm).GetField("subscriptionInput",Hidden).GetValue(f)).Text=Link+"/new";
     assert(!details.SendId && ProfileStore.Current(s).SendDeviceId==true);
     Action<string> action=id=>typeof(MainForm).GetMethod("RunAction",Hidden).Invoke(f,new object[]{id});
     action("dismiss");action("settings");action("nav-4");action("pref-hwid:0");
     assert(!s.AutoReconnect && s.ExpiryAlerts && ProfileStore.Current(s).SendDeviceId==false);
     action("pref-alerts");action("nav-1");action("pref-reconnect");
     assert(s.AutoReconnect && !s.ExpiryAlerts && ProfileStore.Current(s).SendDeviceId==false && s.DeviceId==Id);
    });
   });
   test("DPAPI mirror restores only with dated consent after corruption or loss",delegate {
    Isolated(path=> {
     var backup=Storage.Backup(path);Storage.Save(path,Sample());
     assert(File.ReadAllBytes(path).SequenceEqual(File.ReadAllBytes(backup)));
     assert(!Encoding.UTF8.GetString(File.ReadAllBytes(backup)).Contains("synthetic") && Plain(backup).Contains(Link));
     var date=File.GetLastWriteTime(backup);File.WriteAllBytes(path,new byte[]{1,2,3});
     bool replied=false;
     assert(Storage.Recover(path,d=>{replied=true;assert(d==date);return false;})==null && replied && new FileInfo(path).Length==3);
     assert(Storage.Recover(path,d=>true).DeviceId==Id && Storage.Load(path).Subscription==Link);
     File.Delete(path);bool rejected=false;
     try {Storage.Load(path);} catch(SafeException) {rejected=true;}
     assert(rejected && Storage.Recover(path,d=>true).DeviceId==Id && Storage.Load(path).DeviceId==Id);
    });
   });
   test("Invalid saves never replace the verified mirror and corrupt copies are never offered",delegate {
    Isolated(path=> {
     var s=Sample();var backup=Storage.Backup(path);Storage.Save(path,s);
     byte[] initial=File.ReadAllBytes(backup);s.Servers[0].Port=0;bool rejected=false,asked=false;
     try {Storage.Save(path,s);} catch(SafeException) {rejected=true;}
     assert(rejected && initial.SequenceEqual(File.ReadAllBytes(backup)) && initial.SequenceEqual(File.ReadAllBytes(path)));
     File.WriteAllBytes(backup,new byte[]{1,2,3});rejected=false;
     try {Storage.Recover(path,d=>{asked=true;return true;});} catch(SafeException) {rejected=true;}
     assert(rejected && !asked && Storage.Load(path).DeviceId==Id && Directory.GetFiles(Path.GetDirectoryName(path)).Length==2);
    });
   });
   test("A locked primary or locked mirror prevents a partial profile deletion",delegate {
    Isolated(path=> {
     var s=Sample();var backup=Storage.Backup(path);Storage.Save(path,s);
     byte[] initial=File.ReadAllBytes(path);
     ProfileStore.Remove(s,s.ActiveProfile);
     foreach(var locked in new[]{path,backup}) {
      bool refused=false;
      using(var stream=File.Open(locked,FileMode.Open,FileAccess.Read,FileShare.None)) {
       try { Storage.Save(path,s); } catch(IOException) {refused=true;}
      }
      assert(refused && File.ReadAllBytes(path).SequenceEqual(initial) && File.ReadAllBytes(backup).SequenceEqual(initial));
     }
    });
   });
   test("Deleting one or the last profile purges secrets and app bindings from both protected files",delegate {
    Isolated(path=> {
     var s=Sample();string remove=s.ActiveProfile;
     s.AppRules.Add(new ApplicationRule {Executable=@"C:\Test\Demo.exe",Profile=remove});
     ProfileStore.Upsert(s,null,"Keep","https://example.invalid/keep",null,new List<Server>());
     Storage.Save(path,s);ProfileStore.Remove(s,remove);Storage.Save(path,s);
     foreach(var file in new[]{path,Storage.Backup(path)}) {
      var json=Plain(file);
      assert(!json.Contains(remove) && !json.Contains("synthetic-password") && !json.Contains("synthetic-token"));
      assert(Storage.Load(file).Profiles.Single().Name=="Keep" && Storage.Load(file).AppRules.Count==0);
     }
     ProfileStore.Remove(s,s.ActiveProfile);Storage.Save(path,s);
     assert(Storage.Load(path).Profiles.Count==0 && !Plain(Storage.Backup(path)).Contains("/keep"));
    });
   });
   test("10000 servers with 5 proxy samples and 5 connection events fit the protected budget",delegate {
    Isolated(path=> {
     var s=new Settings { Subscription=Link };ProfileStore.Initialize(s);
     var profile=ProfileStore.Current(s);var data=new Dictionary<Server,SavedServerCheck>();
     for(int i=0;i<10000;i++) {
      var server=new Server { Host="demo"+i+".example.invalid",Port=443,Protocol="trojan",Name="Demo"+i,Password="synthetic",Security="tls" };
      s.Servers.Add(server);var r=new SavedServerCheck();
      for(int j=0;j<5;j++) {r.Record(Result(i+1,4-j).Read());r.Record(SessionOutcome.Connected,Now-4+j);}
      data[server]=r;profile.Checks[server.CheckKey()]=r;
     }
     var timer=Stopwatch.StartNew();var result=Recommendation.Pick(s.Servers,data,Time);
     long pick=timer.ElapsedMilliseconds;assert(result.Server==s.Servers[0]);timer.Restart();
     Storage.Save(path,Storage.Snapshot(s));long save=timer.ElapsedMilliseconds;timer.Restart();
     var loaded=Storage.Load(path);long read=timer.ElapsedMilliseconds;var size=new FileInfo(path).Length;
     assert(size<=16*1024*1024 && size==new FileInfo(Storage.Backup(path)).Length);
     var checks=ProfileStore.Current(loaded).Checks;
     assert(loaded.Servers.Count==10000 && checks.Count==10000 && checks.Values.All(c=>c.Results().Count()==5 && c.Sessions.Length==10));
     Console.WriteLine("1.06 synthetic 10000: bytes="+size+" recommendation_ms="+pick+" save_ms="+save+" load_ms="+read);
    });
   });
  }
 }
}
