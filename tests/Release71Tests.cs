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
 internal static class Release71Tests {
  const string Link="https://example.invalid/subscription";
  const string A="trojan://synthetic@a.example.invalid:443#A";
  const string B="trojan://synthetic@b.example.invalid:443#B";
  const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
  static Settings Sample() {
   var s=new Settings { Servers=Subscriptions.Parse(A+"\n"+B).Servers,Selected=1,Subscription=Link,DeviceId="Luna-synthetic-071" };
   ProfileStore.Initialize(s);
   return s;
  }
  static void Isolated(Action<string> body) {
   string folder=Path.Combine(Environment.CurrentDirectory,"test-output","profiles-"+Guid.NewGuid().ToString("N"));
   Directory.CreateDirectory(folder);
   string path=Path.Combine(folder,"settings.dat");
   try { body(path); }
   finally { File.Delete(Storage.Backup(path)); if(File.Exists(path)) File.Delete(path); Directory.Delete(folder); }
  }
  static void Set(MainForm form,string name,object value) { typeof(MainForm).GetField(name,Hidden).SetValue(form,value); }
  static object Get(MainForm form,string name) { return typeof(MainForm).GetField(name,Hidden).GetValue(form); }
  static object Call(MainForm form,string name,params object[] args) { return typeof(MainForm).GetMethod(name,Hidden).Invoke(form,args); }
  static void Finish(Task work) {
   var timeout=Stopwatch.StartNew();
   while(!work.IsCompleted && timeout.ElapsedMilliseconds<15000) { Application.DoEvents(); Thread.Sleep(1); }
   if(!work.IsCompleted) throw new Exception("Test UI timeout");
   work.GetAwaiter().GetResult();
  }
  // An unstarted connection records Stop() without ever touching the host network.
  static void WithSession(Action<Settings,MainForm,Connection,DashboardDetails> body) {
   var previous=SynchronizationContext.Current;
   try {
    var s=Sample();
    using(var form=new MainForm(s)) using(var connection=new Connection(false)) {
     var handle=form.Handle;
     Set(form,"connection",connection); Set(form,"state","CONNECTED"); Set(form,"activeNetwork",s.Network.Snapshot());
     Call(form,"UpdateControls");
     var details=(DashboardDetails)Get(form,"details"); details.Elapsed="01:23:45";
     body(s,form,connection,details);
    }
   } finally { SynchronizationContext.SetSynchronizationContext(previous); }
  }
  static Task Refresh(MainForm form,Settings s,string text,Func<bool> confirm) {
   return form.RefreshSubscription(s.ActiveProfile,"Test",Link,(url,format,device)=>
    Task.FromResult(new SubscriptionDownload { Body=text,Info=SubscriptionInfo.Parse("total=1000") }),confirm);
  }
  internal static void Run(Action<string,Action> test,Action<bool> assert) {
   foreach(int count in new[]{3000,4000,10000}) {
    int n=count;
    test("Protected settings reload "+n+" servers and all saved check results",delegate {
     Isolated(path=> {
      var s=new Settings { Subscription=Link,Selected=n-1 };
      ProfileStore.Initialize(s); var profile=ProfileStore.Current(s);
      for(int i=0;i<n;i++) {
       var server=new Server { Host="demo"+i+".example.invalid",Port=443,Protocol="trojan",Name="Demo"+i,Password="synthetic",Security="tls" };
       s.Servers.Add(server);
       profile.Checks[server.CheckKey()]=new SavedServerCheck { Status="Доступен",UnixSeconds=1795564800,LatencyMilliseconds=i+1 };
      }
      Storage.Save(path,Storage.Snapshot(s)); var restored=Storage.Load(path);
      var p=ProfileStore.Current(restored);
      assert(restored.Servers.Count==n && restored.Selected==n-1 && p.Checks.Count==n);
      for(int i=0;i<n;i++) assert(p.Checks[restored.Servers[i].CheckKey()].LatencyMilliseconds==i+1);
      assert(object.ReferenceEquals(restored.Servers,p.Servers));
      assert(Json.Codec().MaxJsonLength==4194304 && Subscriptions.Limit==4194304);
      Console.WriteLine("Protected bytes for "+n+" checked servers: "+new FileInfo(path).Length);
     });
    });
   }
   test("Server identity preserves standard 0.70 keys and ignores reflection, option order and display names",delegate {
    var server=new Server { Host="demo3999.example.invalid",Port=443,Protocol="trojan",Name="Demo3999",Password="synthetic",Security="tls" };
    const string known="qYn98YVgWXRuK1OKehk3jLXf95TzgGvqJo1bVMsIK10=";
    assert(server.CheckKey()==known);
    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
    typeof(Server).GetField("GrpcAuthority");
    assert(server.CheckKey()==known);
    server.XhttpMux=new Dictionary<string,string> { {"b","2"},{"a","1"} };
    server.Dialer=new Server { Name="one",Host="hop.example.invalid",Port=443 };
    var original=server.CheckKey();
    server.Name="renamed"; server.Dialer.Name="two";
    server.XhttpMux=new Dictionary<string,string> { {"a","1"},{"b","2"} };
    assert(server.CheckKey()==original);
    server.Dialer.Port=8443; assert(server.CheckKey()!=original);
   });
   test("0.70 encrypted settings migrate without duplicating an active server, HWID or losing preferences",delegate {
    Isolated(path=> {
     var s=Sample(); s.ConnectAtLogin=true; s.Network.KillSwitch=true; s.LightTheme=true;
     var legacy=ProtectedData.Protect(Encoding.UTF8.GetBytes(Json.Write(s)),null,DataProtectionScope.CurrentUser);
     File.WriteAllBytes(path,legacy);
     var old=Storage.Load(path); Storage.Save(path,old);
     var json=Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser));
     assert(json.IndexOf("b.example.invalid")>=0 && json.IndexOf("b.example.invalid")==json.LastIndexOf("b.example.invalid"));
     var back=Storage.Load(path);
     assert(back.DeviceId==s.DeviceId && back.ConnectAtLogin && back.LightTheme && back.Network.KillSwitch);
     assert(back.Selected==1 && back.Servers[1].Name=="B" && back.Subscription==Link && back.ActiveProfile==s.ActiveProfile);
    });
   });
   test("Oversize UTF-8 settings preserve the last protected file",delegate {
    Isolated(path=> {
     var s=Sample(); Storage.Save(path,s);
     var before=File.ReadAllBytes(path); bool rejected=false;
     s.Servers[1].Name=new string('Я',8500000);
     try { Storage.Save(path,s); } catch(ProfileSizeException) { rejected=true; }
     assert(rejected && before.SequenceEqual(File.ReadAllBytes(path)) && Storage.Load(path).Servers[1].Name=="B");
    });
   });
   test("Refresh preserves live session, timer, checks and server across rename and reorder",delegate {
    WithSession((s,form,c,d)=> {
     ProfileStore.Current(s).Checks[s.Servers[1].CheckKey()]=new SavedServerCheck { Status="Доступен",LatencyMilliseconds=28,UnixSeconds=1795564800 };
     var source=new TaskCompletionSource<SubscriptionDownload>();
     var task=form.RefreshSubscription(s.ActiveProfile,"Test",Link,(url,format,id)=> {
      assert(url==Link && format=="Happ" && id==s.DeviceId && !c.Cancelled);
      return source.Task;
     },()=> {throw new Exception("Unexpected confirmation");});
     assert(!task.IsCompleted && !c.Cancelled && s.Selected==1 && ((UiAction)Get(form,"connect")).Enabled);
     source.SetResult(new SubscriptionDownload { Body=B.Replace("#B","#Renamed")+"\n"+A,Info=SubscriptionInfo.Parse("total=1000") });
     Finish(task);
     assert(s.Selected==0 && s.Servers[0].Name=="Renamed" && !c.Cancelled && d.Elapsed=="01:23:45");
     assert(s.SubscriptionInfo.Total==1000 && ((DashboardList)Get(form,"servers")).Checks[s.Servers[0]].LatencyMilliseconds==28);
     Finish(Refresh(form,s,A+"\n"+B,()=>false));
     assert(s.Selected==1 && !c.Cancelled && d.Elapsed=="01:23:45");
    });
   });
   test("Download failure and empty provider response keep the original list and VPN",delegate {
    WithSession((s,form,c,d)=> {
     var original=s.Servers; int errors=0;
     try { Finish(form.RefreshSubscription(s.ActiveProfile,"Test",Link,(u,f,i)=> {throw new SafeException("Тайм-аут");},()=>true)); }
     catch(SafeException) { errors++; }
     try { Finish(Refresh(form,s,"no valid server",()=>true)); } catch(SafeException) { errors++; }
     assert(errors==2 && !c.Cancelled && s.Servers==original && s.Selected==1 && d.Elapsed=="01:23:45" && !(bool)Get(form,"busy"));
    });
   });
   test("Removed server or changed credentials require confirmation and never choose a fallback silently",delegate {
    WithSession((s,form,c,d)=> {
     int prompts=0; var original=s.Servers;
     Finish(Refresh(form,s,B.Replace("synthetic","other"),()=> {prompts++;return false;}));
     assert(prompts==1 && s.Servers==original && !c.Cancelled);
     Finish(Refresh(form,s,A,()=> {prompts++;return true;}));
     assert(prompts==2 && s.Selected==-1 && s.Servers.Count==1 && c.Cancelled);
     assert(ProfileStore.Current(s).Selected==-1);
    });
   });
   test("Failed candidate save never replaces the profile or stops a live session",delegate {
    WithSession((s,form,c,d)=> {
     int writes=0; bool failed=false; var original=s.Servers;
     Set(form,"transient",false);
     Set(form,"settingsWriter",new SettingsWriter(snapshot=> { if(++writes==2) throw new IOException("synthetic"); }));
     try { Finish(Refresh(form,s,A,()=>true)); } catch(SafeException) {failed=true;}
     assert(failed && writes==2 && s.Servers==original && s.Selected==1 && !c.Cancelled && d.Elapsed=="01:23:45");
    });
   });
   test("Real background writer commits a reordered subscription once, even during a final save",delegate {
    Isolated(path=>WithSession((s,form,c,d)=> {
     using(var writing=new ManualResetEventSlim()) using(var release=new ManualResetEventSlim()) {
      int writes=0;
      Set(form,"transient",false);
      Set(form,"settingsWriter",new SettingsWriter(snapshot=> {
       if(++writes==2) { writing.Set(); if(!release.Wait(10000)) throw new IOException("Timeout"); }
       Storage.Save(path,snapshot);
      }));
      var update=Refresh(form,s,B+"\n"+A,()=>false);
      var wait=Stopwatch.StartNew();
      try {
       while(!writing.IsSet && wait.ElapsedMilliseconds<8000) { Application.DoEvents(); Thread.Sleep(1); }
       assert(writing.IsSet && s.Selected==1 && !c.Cancelled);
       var finalSave=(Task<bool>)Call(form,"QueueSave");
       assert(!finalSave.IsCompleted && object.ReferenceEquals(finalSave,Get(form,"profileWrite")));
       release.Set(); Finish(finalSave); Finish(update);
       var disk=Storage.Load(path);
       assert(writes==2 && !c.Cancelled && s.Selected==0 && disk.Selected==0 && disk.Servers[0].Name=="B");
       assert(disk.SubscriptionInfo.Total==1000 && d.Elapsed=="01:23:45" && disk.DeviceId==s.DeviceId);
      } finally { release.Set(); }
     }
    }));
   });
   test("Late subscription response after exit cannot update the profile",delegate {
    WithSession((s,form,c,d)=> {
     var source=new TaskCompletionSource<SubscriptionDownload>();
     var work=form.RefreshSubscription(s.ActiveProfile,"Test",Link,(u,f,i)=>source.Task,()=>true);
     Set(form,"closing",true);
     source.SetResult(new SubscriptionDownload { Body=A });
     Finish(work);
     assert(s.Servers.Count==2 && s.Selected==1 && !c.Cancelled);
    });
   });
   test("Empty include policies remain editable but cannot create a tunnel or show connected",delegate {
    foreach(bool sites in new[]{false,true}) {
     var s=Sample(); s.Network.Mode="include"; s.Network.ByDomain=sites;
     if(sites) s.Network.Applications.Add(@"C:\Apps\demo.exe"); else s.Network.Domains.Add("example.invalid");
     bool rejected=false;
     try { NetworkPolicy.Apply(Configuration.Build(s.Servers[0]),s.Network,null); } catch(SafeException) { rejected=true; }
     assert(rejected && s.Network.Snapshot().NeedsSelection);
     var previous=SynchronizationContext.Current;
     try {
      using(var form=new MainForm(s)) {
       var handle=form.Handle; var d=(DashboardDetails)Get(form,"details");
       assert(((UiAction)Get(form,"connect")).Text=="Настроить VPN");
       Finish((Task)Call(form,"Toggle"));
       assert(d.SettingsPage && Get(form,"connection")==null && !(bool)Get(form,"headerOnline"));
       assert(d.ProtectionText.Contains(sites?"Не выбраны сайты":"Не выбраны приложения"));
      }
     } finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }
   });
   test("Active protection summary follows the session snapshot while pending rules are edited",delegate {
    WithSession((s,form,c,d)=> {
     Call(form,"RunAction","settings"); Call(form,"RunAction","kill"); Call(form,"RunAction","route-include");
     assert(d.PolicyChanged && d.ProtectionText.Contains("Весь трафик") && d.ProtectionText.Contains("выкл."));
     assert(s.Network.NeedsSelection && s.Network.KillSwitch && !c.Cancelled);
     Call(form,"RunAction","route-all"); Call(form,"RunAction","kill");
     assert(!d.PolicyChanged);
    });
   });
   test("Changing routing lists and removing the final app immediately updates the connection guard",delegate {
    var previous=SynchronizationContext.Current;
    try {
     var s=Sample(); s.Network.Mode="include"; s.Network.Applications.Add(@"C:\Apps\demo.exe");
     using(var form=new MainForm(s)) {
      var handle=form.Handle; var d=(DashboardDetails)Get(form,"details");
      assert(d.ProtectionText.Contains("приложения (1)"));
      Call(form,"RunAction","settings"); Call(form,"RunAction","split-sites");
      assert(!s.Network.ByDomain && !s.Network.NeedsSelection);
      Call(form,"RunAction","route-sites-include");
      assert(s.Network.NeedsSelection && d.ProtectionText.Contains("Не выбраны сайты"));
      Call(form,"RunAction","split-apps");assert(s.Network.NeedsSelection);
      Call(form,"RunAction","route-apps-include");assert(!s.Network.NeedsSelection);
      Call(form,"RunAction","app-remove:0"); assert(s.Network.NeedsSelection);
      Call(form,"RunAction","route-exclude"); assert(!s.Network.NeedsSelection && d.ProtectionText.Contains("Весь трафик"));
     }
    } finally { SynchronizationContext.SetSynchronizationContext(previous); }
   });
  }
 }
}
