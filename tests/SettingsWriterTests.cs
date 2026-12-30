using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
namespace Luna {
 internal static class SettingsWriterTests {
  static Settings Snapshot(Settings settings) {
   var method=typeof(Storage).GetMethod("Snapshot",BindingFlags.Static|BindingFlags.NonPublic);
   if(method==null) throw new Exception("Independent settings snapshot is not implemented");
   return (Settings)method.Invoke(null,new object[]{settings});
  }
  static object Writer(Action<Settings> write) {
   var type=typeof(Storage).Assembly.GetType("Luna.SettingsWriter");
   if(type==null) throw new Exception("Serial coalescing settings writer is not implemented");
   return Activator.CreateInstance(type,BindingFlags.Instance|BindingFlags.NonPublic,null,new object[]{write},null);
  }
  static Task<bool> Queue(object writer,Settings settings) { return (Task<bool>)writer.GetType().GetMethod("Queue",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(writer,new object[]{settings}); }
  static Task<bool> Flush(object writer) { return (Task<bool>)writer.GetType().GetMethod("FlushAsync",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(writer,null); }
  static void Field(object target,string name,object value) { var field=target.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic); if(field==null) throw new Exception("Settings coalescing field is not implemented: "+name); field.SetValue(target,value); }
  static object Call(object target,string name,params object[] values) { return target.GetType().GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(target,values); }
  internal static void Run(Action<string,Action> test,Action<bool> assert) {
   test("Check result events coalesce before one UI snapshot and preserve newer manual changes",delegate {
    var settings=new Settings(); settings.Servers.Add(new Server { Name="synthetic" });
    using(var entered=new ManualResetEventSlim()) using(var release=new ManualResetEventSlim()) {
     var themes=new List<bool>();
     var writer=Writer(snapshot=> { lock(themes) themes.Add(snapshot.LightTheme); entered.Set(); if(!release.Wait(5000)) throw new Exception("release timeout"); });
     using(var form=new MainForm(settings)) try {
      Field(form,"transient",false); Field(form,"settingsWriter",writer);
      for(int i=0;i<4;i++) Call(form,"RecordServerCheck",settings.Servers[0],new ServerCheckResult("Доступен",DateTimeOffset.Now,10+i));
      assert(!entered.IsSet);
      var timer=(System.Windows.Forms.Timer)typeof(MainForm).GetField("uiTimer",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form);
      Field(form,"lastSettingsSave",-1000L);
      typeof(System.Windows.Forms.Timer).GetMethod("OnTick",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(timer,new object[]{EventArgs.Empty});
      assert(entered.Wait(5000));
      settings.LightTheme=true; Call(form,"Save"); settings.LightTheme=false;
      release.Set(); assert(Flush(writer).GetAwaiter().GetResult());
      assert(themes.Count==2 && !themes[0] && themes[1]);
     } finally { release.Set(); }
    }
   });
   test("Windows shutdown waits for the final queued settings snapshot",delegate {
    var settings=new Settings { LightTheme=true };
    using(var entered=new ManualResetEventSlim()) using(var release=new ManualResetEventSlim()) {
     bool saved=false;
     var writer=Writer(snapshot=> { entered.Set(); if(!release.Wait(5000)) throw new Exception("release timeout"); saved=snapshot.LightTheme; });
     using(var form=new MainForm(settings)) try {
      Field(form,"transient",false); Field(form,"settingsWriter",writer);
      var unblock=Task.Run(()=> { if(!entered.Wait(5000)) throw new Exception("save was not queued"); Thread.Sleep(30); release.Set(); });
      typeof(System.Windows.Forms.Form).GetMethod("OnFormClosing",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(form,new object[]{new FormClosingEventArgs(CloseReason.WindowsShutDown,false)});
      assert(saved && Flush(writer).IsCompleted); unblock.GetAwaiter().GetResult();
     } finally { release.Set(); }
    }
   });
   test("Failed durable UI save retains unsaved changes for retry",delegate {
    using(var form=new MainForm(new Settings())) {
     int attempts=0;
     var writer=Writer(snapshot=> { if(Interlocked.Increment(ref attempts)==1) throw new IOException("synthetic failure"); });
     Field(form,"transient",false); Field(form,"settingsWriter",writer);
     var save=(Task<bool>)Call(form,"SaveDurablyAsync");
     var timeout=System.Diagnostics.Stopwatch.StartNew();
     while(!save.IsCompleted && timeout.ElapsedMilliseconds<5000) { Application.DoEvents(); Thread.Sleep(1); }
     assert(save.IsCompleted && !save.GetAwaiter().GetResult());
     assert((bool)typeof(MainForm).GetField("settingsDirty",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form));
     Field(form,"lastSettingsSave",-1000L);
     var timer=(System.Windows.Forms.Timer)typeof(MainForm).GetField("uiTimer",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form);
     typeof(System.Windows.Forms.Timer).GetMethod("OnTick",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(timer,new object[]{EventArgs.Empty});
     assert(attempts==1);
     var retry=(Task<bool>)Call(form,"SaveDurablyAsync"); timeout.Restart();
     while(!retry.IsCompleted && timeout.ElapsedMilliseconds<5000) { Application.DoEvents(); Thread.Sleep(1); }
     assert(retry.IsCompleted && retry.GetAwaiter().GetResult() && attempts==2);
    }
   });
   test("Settings snapshot owns recursive servers, checks, profile info and network collections",delegate {
    var source=new Settings { SubscriptionInfo=new SubscriptionInfo { Total=90 },Network=new NetworkPolicy { Domains=new List<string> { "example.com" } } };
    var server=new Server { Name="original",Alpn=new[]{"h2"},Dialer=new Server { Host="dialer.example.com" } }; server.XhttpMux["maxConcurrency"]="4";
    source.Servers.Add(server); ProfileStore.Initialize(source); source.Profiles[0].Checks["key"]=new SavedServerCheck { Status="Доступен",UnixSeconds=100,LatencyMilliseconds=5 };
    var copy=Snapshot(source);
    source.Servers[0].Name="changed"; server.Alpn[0]="changed"; server.XhttpMux["maxConcurrency"]="8"; server.Dialer.Host="changed";
    source.Profiles[0].Checks["key"].LatencyMilliseconds=99; source.SubscriptionInfo.Total=0; source.Network.Domains[0]="changed";
    assert(copy.Servers[0].Name=="original" && copy.Servers[0].Alpn[0]=="h2" && copy.Servers[0].XhttpMux["maxConcurrency"]=="4" && copy.Servers[0].Dialer.Host=="dialer.example.com");
    assert(copy.Profiles[0].Checks["key"].LatencyMilliseconds==5 && copy.SubscriptionInfo.Total==90 && copy.Network.Domains[0]=="example.com");
    assert(object.ReferenceEquals(copy.Servers,copy.Profiles[0].Servers) && !object.ReferenceEquals(copy.Servers,source.Servers));
   });
   test("Settings snapshot preserves every server parameter during persistence",delegate {
    var source=new Settings(); var server=new Server();
    foreach(var field in typeof(Server).GetFields(BindingFlags.Public|BindingFlags.Instance)) {
     if(field.FieldType==typeof(string)) field.SetValue(server,"synthetic-"+field.Name);
     else if(field.FieldType==typeof(int)) field.SetValue(server,17);
     else if(field.FieldType==typeof(bool)) field.SetValue(server,true);
    }
    server.Alpn=new[]{"h2","http/1.1"}; server.XhttpMux["maxConcurrency"]="4";
    server.Dialer=new Server { Protocol="trojan",Host="dialer.example.com",Password="synthetic",Port=443 };
    source.Servers.Add(server); ProfileStore.Initialize(source);
    assert(Json.Write(Snapshot(source))==Json.Write(source));
   });
   test("Settings writer runs one save at a time and coalesces to newest manual snapshot",delegate {
    using(var entered=new ManualResetEventSlim()) using(var release=new ManualResetEventSlim()) {
     var written=new List<int>(); int active=0,maximum=0;
     var writer=Writer(settings=> { int current=Interlocked.Increment(ref active); maximum=Math.Max(maximum,current); try { if(settings.Selected==1) { entered.Set(); if(!release.Wait(5000)) throw new Exception("release timeout"); } lock(written) written.Add(settings.Selected); } finally { Interlocked.Decrement(ref active); } });
     var first=Queue(writer,new Settings { Selected=1 }); assert(entered.Wait(5000));
     var older=Queue(writer,new Settings { Selected=2 }); var newest=Queue(writer,new Settings { Selected=3 });
     assert(!first.IsCompleted && !Flush(writer).IsCompleted); release.Set();
     assert(first.GetAwaiter().GetResult() && older.GetAwaiter().GetResult() && newest.GetAwaiter().GetResult() && Flush(writer).GetAwaiter().GetResult());
     assert(maximum==1 && written.Count==2 && written[0]==1 && written[1]==3);
    }
   });
   test("Settings writer reports failed durability and permits a later successful retry",delegate {
    int attempts=0;
    var writer=Writer(settings=> { if(Interlocked.Increment(ref attempts)==1) throw new IOException("synthetic secret path must not escape"); });
    assert(!Queue(writer,new Settings()).GetAwaiter().GetResult()); assert(!Flush(writer).GetAwaiter().GetResult());
    assert(Queue(writer,new Settings()).GetAwaiter().GetResult() && Flush(writer).GetAwaiter().GetResult());
   });
   test("Settings writer flush durably saves HWID and final snapshot in encrypted isolated file",delegate {
    string folder=Path.Combine(Environment.CurrentDirectory,"test-output","storage-reliability","roundtrip-"+Guid.NewGuid().ToString("N")); string path=Path.Combine(folder,"settings.dat");
    try {
     var writer=Writer(snapshot=>Storage.Save(path,snapshot)); var settings=new Settings(); Storage.EnsureDeviceId(settings);
     var first=Queue(writer,Snapshot(settings)); assert(first.GetAwaiter().GetResult());
     assert(Storage.Load(path).DeviceId==settings.DeviceId);
     settings.LightTheme=true; Queue(writer,Snapshot(settings)); settings.LightTheme=false;
     assert(Flush(writer).GetAwaiter().GetResult() && Storage.Load(path).LightTheme);
     assert(!System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(path)).Contains(settings.DeviceId));
     assert(Directory.GetFiles(folder,"*.tmp").Length==0);
    } finally { File.Delete(Storage.Backup(path)); if(File.Exists(path)) File.Delete(path); if(Directory.Exists(folder)) Directory.Delete(folder); }
   });
   test("Failed background serialization preserves the previous protected file and can recover",delegate {
    string folder=Path.Combine(Environment.CurrentDirectory,"test-output","storage-reliability","failure-"+Guid.NewGuid().ToString("N")); string path=Path.Combine(folder,"settings.dat");
    try {
     var writer=Writer(snapshot=>Storage.Save(path,snapshot)); var original=new Settings { DeviceId="Luna-stable-synthetic-id" };
     assert(Queue(writer,Snapshot(original)).GetAwaiter().GetResult());
     var oversized=Snapshot(original); oversized.Subscription=new string('x',4194305);
     assert(!Queue(writer,oversized).GetAwaiter().GetResult());
     assert(Storage.Load(path).DeviceId=="Luna-stable-synthetic-id" && Directory.GetFiles(folder,"*.tmp").Length==0);
     original.LightTheme=true; assert(Queue(writer,Snapshot(original)).GetAwaiter().GetResult() && Storage.Load(path).LightTheme);
    } finally { File.Delete(Storage.Backup(path)); if(File.Exists(path)) File.Delete(path); if(Directory.Exists(folder)) Directory.Delete(folder); }
   });
  }
 }
}
