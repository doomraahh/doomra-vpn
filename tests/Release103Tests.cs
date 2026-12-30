using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Luna {
 internal static class Release103Tests {
  const BindingFlags Hidden=BindingFlags.NonPublic|BindingFlags.Instance;
  static object Get(MainForm f,string name) {return typeof(MainForm).GetField(name,Hidden).GetValue(f);}
  static void Set(MainForm f,string name,object value) {typeof(MainForm).GetField(name,Hidden).SetValue(f,value);}
  static object Call(MainForm f,string name,params object[] args) {return typeof(MainForm).GetMethod(name,Hidden).Invoke(f,args);}
  static void Run(MainForm f,string id) {Call(f,"RunAction",id);}
  static void Wait(Task task) {
   var timer=Stopwatch.StartNew();
   while(!task.IsCompleted && timer.ElapsedMilliseconds<15000) {Application.DoEvents();Thread.Sleep(1);}
   if(!task.IsCompleted) throw new Exception("Test UI timeout");
   task.GetAwaiter().GetResult();
  }
  static void Form(Action<MainForm,Settings> body) {
   var previous=SynchronizationContext.Current;
   try {
    var s=new Settings {Subscription="https://example.invalid/synthetic",SendDeviceId=false,
     Servers=Subscriptions.Parse("trojan://synthetic@demo.example.invalid:443#North").Servers};
    ProfileStore.Initialize(s);
    using(var form=new MainForm(s)) {
     var handle=form.Handle;Run(form,"settings");body(form,s);
    }
   } finally {SynchronizationContext.SetSynchronizationContext(previous);}
  }
  static SubscriptionDownload Example() {
   return new SubscriptionDownload {Body="trojan://synthetic@other.example.invalid:443#First\ntrojan://synthetic@demo.example.invalid:443#Updated",
    Info=SubscriptionInfo.Parse("total=1000; upload=125; download=250; expire=2110000000")};
  }
  static Control[] Children(Control item) {
   return item.Controls.Cast<Control>().SelectMany(c=>new[]{c}.Concat(Children(c))).ToArray();
  }
  internal static void Run(Action<string,Action> test,Action<bool> assert) {
   test("Launch fetch is once, uses only the current HTTPS profile and preserves selected identity after reorder",delegate {
    Form((f,s)=>{
     int calls=0;string device=null,link=null,agent=null;
     var other=new SubscriptionProfile{Name="Other",Subscription="https://other.invalid/private",SendDeviceId=true};
     s.Profiles.Add(other);
     var task=f.CheckStartupSubscription((uri,format,id,c)=>{calls++;link=uri;agent=format;device=id;return Task.FromResult(Example());});
     Wait(f.CheckStartupSubscription((uri,format,id,c)=>{calls++;return Task.FromResult(Example());}));Wait(task);
     assert(calls==1 && device=="" && s.DeviceId=="" && link==s.Subscription && agent=="Happ");
     assert(s.Profiles.Count==2 && s.Profiles[1].Info==null && s.Selected==1 && s.Servers[1].Name=="Updated");
     assert(s.SubscriptionInfo.Used==375 && s.SubscriptionInfo.Total==1000 && s.SubscriptionInfo.Expire==2110000000);
     assert(Get(f,"connection")==null && !((DashboardDetails)Get(f,"details")).CheckingSubscription);
    });
   });
   test("Automatic subscription check respects per-profile device consent and leaves a live session running",delegate {
    Form((f,s)=>{
     var p=ProfileStore.Current(s);p.SendDeviceId=true;s.DeviceId="Luna-1234567890-test";
     string sent=null;s.SendDeviceId=false;
     using(var live=new Connection(false)) {
      Set(f,"connection",live);Set(f,"state","CONNECTED");
      try {
       Wait(f.CheckStartupSubscription((u,a,id,t)=>{sent=id;return Task.FromResult(Example());}));
       assert(sent=="Luna-1234567890-test" && sent==s.DeviceId && Get(f,"connection")==live && !live.Cancelled);
       assert(s.Servers.Count==2 && s.Servers[s.Selected].Host=="demo.example.invalid" && ProfileStore.Current(s).SendDeviceId==true);
      } finally {Set(f,"connection",null);}
     }
    });
   });
   test("Startup never provisions or replaces a missing or invalid device ID without a manual refresh",delegate {
    foreach(var original in new[]{"","bad","Luna-1234567890-test\n"}) Form((f,s)=>{
     ProfileStore.Current(s).SendDeviceId=true;s.DeviceId=original;int calls=0;
     Wait(f.CheckStartupSubscription((uri,format,id,c)=>{calls++;return Task.FromResult(Example());}));
     var errors=(Dictionary<string,string>)Get(f,"refreshIssues");
     assert(calls==0 && s.DeviceId==original && errors[s.ActiveProfile].Contains("ID установки"));
     assert(s.Servers.Count==1 && !((DashboardDetails)Get(f,"details")).CheckingSubscription);
    });
   });
   test("Launch skips local and direct profiles, invalid URLs, disabled checks, locked storage and leftover protection",delegate {
    foreach(var mode in new[]{"local","direct","http","disabled","locked","protected","empty"}) Form((f,s)=>{
     var p=ProfileStore.Current(s);
     switch(mode) {
      case "local":p.LocalImport=true;break;
      case "direct":p.DirectUrl="trojan://example.invalid";break;
      case "http":p.Subscription="http://example.invalid/test";break;
      case "disabled":s.CheckOnLaunch=false;break;
      case "locked":Set(f,"storageReady",false);break;
      case "protected":((DashboardDetails)Get(f,"details")).Leftover=true;break;
      case "empty":ProfileStore.Remove(s,p.Id);break;
     }
     int requests=0;
     Wait(f.CheckStartupSubscription((u,a,id,t)=>{requests++;return Task.FromResult(Example());}));
     assert(requests==0 && Get(f,"connection")==null);
    });
   });
   test("Launch keeps cached servers after provider failure, invalid response or disappearance of the selected server",delegate {
    foreach(var mode in new[]{"error","invalid","replaced"}) Form((f,s)=>{
     var list=s.Servers;var old=s.SubscriptionInfo;
     Wait(f.CheckStartupSubscription((u,a,id,t)=>{
      if(mode=="error") throw new Exception("https://secret.invalid/token");
      return Task.FromResult(new SubscriptionDownload{Body=mode=="invalid"?"not-a-subscription":"trojan://other@replacement.invalid:443#Other"});
     }));
     var errors=(Dictionary<string,string>)Get(f,"refreshIssues");
     assert(errors.ContainsKey(s.ActiveProfile) && !errors[s.ActiveProfile].Contains("secret.invalid"));
     assert(list==s.Servers && old==s.SubscriptionInfo && !(bool)Get(f,"busy") && Get(f,"connection")==null);
    });
   });
   test("A late launch response cannot overwrite a switch, changed consent, user cancellation or open editor",delegate {
    foreach(var mode in new[]{"switch","hwid","cancel","editor","stop"}) Form((f,s)=>{
     var original=ProfileStore.Current(s);var old=s.Servers;
     var reply=new TaskCompletionSource<SubscriptionDownload>();bool started=false;CancellationToken request=default(CancellationToken);
     var task=f.CheckStartupSubscription((url,agent,id,t)=>{started=true;request=t;return reply.Task;});
     Application.DoEvents();assert(started && !(bool)Get(f,"busy") && ((UiAction)Get(f,"connect")).Enabled);
     if(mode=="switch") ProfileStore.Upsert(s,null,"Other","https://other.invalid/next",null,Subscriptions.Parse("trojan://synthetic@other.invalid:443#Other").Servers);
     if(mode=="hwid") {Run(f,"nav-4");Run(f,"pref-hwid:0");assert(request.IsCancellationRequested);}
     if(mode=="cancel") {Run(f,"nav-4");Run(f,"pref-startup-check");assert(request.IsCancellationRequested);}
     if(mode=="editor") Set(f,"dropdown",true);
     if(mode=="stop") Set(f,"closing",true);
     reply.SetResult(Example());Wait(task);
     assert(original.Servers==old && old.Count==1 && Get(f,"startupCancel")==null);
    });
   });
   test("A manual refresh cancels the startup request before making a second request",delegate {
    Form((f,s)=>{
     var first=new TaskCompletionSource<SubscriptionDownload>();bool launched=false,manual=false;
     var task=f.CheckStartupSubscription((url,a,id,t)=>{launched=true;t.Register(()=>first.TrySetCanceled());return first.Task;});
     Application.DoEvents();assert(launched);
     var update=f.RefreshSubscription(s.ActiveProfile,"Test",s.Subscription,(u,a,id)=>{
      manual=first.Task.IsCanceled;return Task.FromResult(Example());
     },()=>false);
     Wait(update);Wait(task);
     assert(manual && s.Servers.Count==2 && Get(f,"startupCancel")==null);
    });
   });
   test("Opting out of launch verification survives both DPAPI files and old settings use the default",delegate {
    assert(Json.Read<Settings>("{}").CheckOnLaunch);
    var dir=Path.Combine(Environment.CurrentDirectory,"test-output","1.06","launch-"+Guid.NewGuid().ToString("N"));
    var path=Path.Combine(dir,"settings.dat");
    try {
     Form((f,s)=>{
      Run(f,"nav-4");Run(f,"pref-startup-check");assert(!s.CheckOnLaunch);
      Storage.Save(path,Storage.Snapshot(s));
      foreach(var file in new[]{path,Storage.Backup(path)}) {
       var saved=Storage.Load(file);assert(!saved.CheckOnLaunch && saved.AutoReconnect && saved.ExpiryAlerts);
      }
     });
    } finally {File.Delete(path);File.Delete(Storage.Backup(path));if(Directory.Exists(dir)) Directory.Delete(dir);}
   });
   test("Confirmation opens with cancellation as the safe default and long text remains selectable",delegate {
    using(var d=new NoticeDialog("Защита",new string('x',5000),"Отключить",true)) {
     var handle=d.Handle;
     assert(d.CancelButton==d.Dismiss && d.AcceptButton==d.Dismiss && d.ActiveControl==d.Dismiss);
     assert(d.Dismiss.DialogResult==DialogResult.Cancel && d.Proceed.DialogResult==DialogResult.Yes);
     assert(d.Body.ReadOnly && d.Body.TextLength==5000 && d.Body.ScrollBars==ScrollBars.Vertical);
    }
   });
   test("Timer validates the range and the step buttons respect both limits",delegate {
    using(var d=new DelayDialog(60)) {
     var input=Children(d).OfType<TextBox>().Single();
     var buttons=Children(d).OfType<DialogButton>().ToArray();
     foreach(var value in new[]{"","-1","4","3601","word"}) {input.Text=value;assert(!((Button)d.AcceptButton).Enabled);}
     input.Text="5";assert(d.Seconds==5 && !buttons.Single(b=>b.Text=="−").Enabled);
     input.Text="3600";assert(d.Seconds==3600 && !buttons.Single(b=>b.Text=="+").Enabled);
    }
   });
   test("Dialogs keep controls in bounds, separate actions and distinguish both policies in each theme",delegate {
    var previous=Palette.Theme;
    try {
     foreach(ThemeMode mode in Enum.GetValues(typeof(ThemeMode))) {
      Palette.Theme=mode;
      using(var compare=new ToolWindow("Правила VPN"))
      using(var import=new LocalImportDialog("Test",true))
      using(var timer=new DelayDialog(60))
      using(var info=new NoticeDialog("ID установки",SubscriptionStatus.Disclosure)) {
       compare.Compare(new NetworkPolicy{KillSwitch=true},new NetworkPolicy());
       var lists=Children(compare).OfType<ListBox>().ToList();
       assert(lists.Count==2 && lists[0].AccessibleName.Contains("Действуют") && lists[1].AccessibleName.Contains("После переподключения"));
       foreach(var dialog in new ClientDialog[]{compare,import,timer,info}) {
        var handle=dialog.Handle;
        if(!dialog.MinimumSize.IsEmpty) dialog.Size=dialog.MinimumSize;
        dialog.PerformLayout();assert(dialog.CancelButton!=null && dialog.BackColor==Palette.Background);
        var controls=dialog.Controls.Cast<Control>().ToList();
        foreach(var c in controls) {
         assert(dialog.ClientRectangle.Contains(c.Bounds));
         assert(!controls.Any(other=>other!=c && other.Bounds.IntersectsWith(c.Bounds)));
        }
       }
      }
     }
    } finally {Palette.Theme=previous;}
   });
  }
 }
}
