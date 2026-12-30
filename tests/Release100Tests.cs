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
 internal static class Release100Tests {
  const BindingFlags Hidden=BindingFlags.NonPublic|BindingFlags.Instance;
  static object Get(MainForm f,string name) {return typeof(MainForm).GetField(name,Hidden).GetValue(f);}
  static void Set(MainForm f,string name,object value) {typeof(MainForm).GetField(name,Hidden).SetValue(f,value);}
  static object Call(MainForm f,string name,params object[] args) {return typeof(MainForm).GetMethod(name,Hidden).Invoke(f,args);}
  static void Run(MainForm f,string id) {Call(f,"RunAction",id);}
  static void Key(MainForm f,Keys k) {Call(f,"ProcessCmdKey",new Message(),k);}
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
  static AccessibleObject[] Controls(MainForm form) {
   var root=form.AccessibilityObject;
   return Enumerable.Range(0,root.GetChildCount()).Select(i=>root.GetChild(i)).ToArray();
  }
  internal static void Run(Action<string,Action> test,Action<bool> assert) {
   test("All nine inline settings pages share a sidebar and non-overlapping targets at minimum and standard size",delegate {
    Form((f,s)=>{
     foreach(var size in new[]{new Size(900,640),new Size(1040,720)}) {
      float scale=(float)Get(f,"scale");f.ClientSize=new Size((int)(scale*size.Width),(int)(scale*size.Height));
      var l=(DashboardLayout)typeof(MainForm).GetProperty("LayoutNow",Hidden).GetValue(f,null);
      var nav=new NetworkSettingsLayout(l).Nav;
      for(int i=0;i<9;i++) {
       var r=nav[i];var hit=(string)Call(f,"HitAction",new PointF(r.X+10,r.Y+8));
       assert(hit=="nav-"+i);Run(f,hit);
       assert((int)(SettingsSection)Get(f,"section")==i && ((DashboardDetails)Get(f,"details")).SettingsPage);
       var items=(System.Collections.IEnumerable)Call(f,"NetworkSettingsNodes");
       var prior=new List<RectangleF>();
       foreach(var target in items) {
        var type=target.GetType();
        if((AccessibleRole)type.GetField("Role",Hidden).GetValue(target)==AccessibleRole.StaticText) continue;
        var bounds=(RectangleF)type.GetField("Bounds",Hidden).GetValue(target);
        assert(l.SettingsPage.Contains(bounds) && !prior.Any(b=>b.IntersectsWith(bounds)));prior.Add(bounds);
       }
       assert(Get(f,"connection")==null && Get(f,"speedCancel")==null);
      }
     }
    });
   });
   test("Keyboard navigates sidebar, selects one routing radio and returns to server list",delegate {
    Form((f,s)=>{
     Run(f,"nav-1");Key(f,Keys.Down);assert((SettingsSection)Get(f,"section")==SettingsSection.Routing);
     var buttons=Controls(f).Where(a=>a.Role==AccessibleRole.RadioButton).ToArray();
     assert(buttons.Length==5 && buttons.Count(a=>(a.State&AccessibleStates.Checked)!=0)==1);
     Call(f,"FocusAction","route-all",true);Key(f,Keys.Right);
     assert(!s.Network.ByDomain && s.Network.Mode=="include");
     Key(f,Keys.Down);Key(f,Keys.Down);assert(s.Network.ByDomain && s.Network.Mode=="include");
     Key(f,Keys.Escape);assert(!((DashboardDetails)Get(f,"details")).SettingsPage);
    });
   });
   test("Browsing inactive rules, sorting, scrolling and marking do not silently change the policy",delegate {
    Form((f,s)=>{
     s.Network.Mode="include";s.Network.Applications.Add(@"C:\Demo\One.exe");
     for(int i=0;i<64;i++) s.Network.Domains.Add("s"+i+".example");
     var before=s.Network.Snapshot();
     Run(f,"nav-2");Run(f,"split-sites");Run(f,"pref-sort");
     Run(f,"pref-mark:0");Run(f,"pref-mark:1");Key(f,Keys.PageDown);
     assert(((HashSet<string>)Get(f,"selectedRoutes")).Count==2 && (int)Get(f,"listTop")>0);
     assert(s.Network.SameRules(before) && s.Network.Domains.SequenceEqual(before.Domains));
     Set(f,"routeQuery","s63.");Call(f,"NetworkSettingsNodes");
     assert((int)Get(f,"listTop")==0 && Controls(f).Any(c=>c.Name=="s63.example"));
    });
   });
   test("Multi-domain entry normalizes, deduplicates and rejects mixed invalid input and overflow atomically",delegate {
    var domains=new List<string>{"one.example"};
    var result=RoutingPicker.ParseDomains("ONE.example\r\nhttps://Two.example/a;three.example\ntwo.example",domains);
    assert(result.SequenceEqual(new[]{"two.example","three.example"}));
    int failed=0;
    foreach(var raw in new[]{"ok.example\n*.invalid","one.example",string.Join("\n",Enumerable.Range(0,64).Select(i=>"x"+i+".example"))})
     try { RoutingPicker.ParseDomains(raw,domains); } catch(SafeException) {failed++;}
    assert(failed==3 && domains.Count==1);
   });
   test("Cancelling pending changes restores the acknowledged network snapshot without touching the live connection",delegate {
    Form((f,s)=>{
     using(var connection=new Connection(false)) {
      var live=s.Network.Snapshot();live.KillSwitch=true;s.Network=live.Snapshot();
      Set(f,"connection",connection);Set(f,"activeNetwork",live);Set(f,"state","CONNECTED");
      Set(f,"policyKnown",true);Set(f,"protectedNow",true);Call(f,"UpdateControls");
      Run(f,"nav-3");Run(f,"kill");var details=(DashboardDetails)Get(f,"details");
      assert(!s.Network.KillSwitch && live.KillSwitch && details.PolicyChanged && details.ProtectionStatus.Contains("включён"));
      Run(f,"pref-revert");assert(s.Network.KillSwitch && !details.PolicyChanged && s.Network!=live && !connection.Cancelled);
      Run(f,"nav-6");assert(!(bool)Call(f,"EnabledAction","pref-run") && Get(f,"speedCancel")==null);
      Set(f,"connection",null);
     }
    });
   });
   test("Background subscription refresh keeps the live profile, server reference, connection and per-profile consent",delegate {
    Form((f,s)=>{
     var first=ProfileStore.Current(s);var live=s.Servers.Single();var other=new SubscriptionProfile {
      Name="Other",Subscription="https://other.invalid/sub",SendDeviceId=false };
     s.Profiles.Add(other);s.DeviceId="Luna-synthetic-100";first.SendDeviceId=true;
     using(var connection=new Connection(false)) {
      Set(f,"connection",connection);string sent=null;
      Wait(f.RefreshSubscription(other.Id,other.Name,other.Subscription,(url,format,id)=>{
       sent=id;return Task.FromResult(new SubscriptionDownload{Body="trojan://new@other.example.invalid:443#Second",Info=SubscriptionInfo.Parse("total=10")});
      },()=>false,null,true));
      assert(sent=="" && s.Profiles[1].Servers.Single().Name=="Second" && s.Profiles[1].SendDeviceId==false);
      assert(ProfileStore.Current(s)==first && s.Servers.Single()==live && !connection.Cancelled && Get(f,"connection")==connection);
      Set(f,"connection",null);
     }
    });
   });
   test("Auto-VPN priority, individual pause and global pause are independent of manual ownership",delegate {
    Form((f,s)=>{
     s.AppRules.Add(new ApplicationRule{Executable=@"C:\Demo\One.exe",Profile=s.ActiveProfile});
     s.AppRules.Add(new ApplicationRule{Executable=@"C:\Demo\Two.exe",Profile=s.ActiveProfile});
     Run(f,"nav-5");Run(f,"pref-rule:1");Run(f,"pref-rule-up");Run(f,"pref-rule-on:0");
     assert(s.AppRules[0].Executable.EndsWith("Two.exe") && s.AppRules[0].Disabled && !s.AppRules[1].Disabled);
     Run(f,"pref-auto");assert(!s.AutomationEnabled && s.AppRules.Count==2);
     using(var conn=new Connection(false)) {
      var owner=new ApplicationControl();assert(!owner.Owns(conn));owner.Own(conn);
      assert(owner.Decide(conn,"a","",1000,30,true)==null && owner.Remaining(6000,30)==25);
      owner.Manual();assert(!owner.Owns(conn) && owner.Decide(conn,"a","",40000,30,true)==null);
     }
    });
   });
   test("New UI choices, disabled rules and global stop survive snapshots and DPAPI without modifying user settings",delegate {
    var folder=Path.Combine(Environment.CurrentDirectory,"test-output","1.06","prefs-"+Guid.NewGuid().ToString("N"));
    var path=Path.Combine(folder,"synthetic.dat");
    try {
     Form((f,s)=>{
      Run(f,"pref-hidden");Run(f,"pref-motion");Run(f,"pref-exit");Run(f,"pref-notify");Run(f,"nav-4");Run(f,"pref-alerts");
      s.AutomationEnabled=false;
      s.AppRules.Add(new ApplicationRule{Executable=@"C:\Demo\Test.exe",Disabled=true,Profile=s.ActiveProfile});
      var copy=Storage.Snapshot(s);s.AppRules[0].Disabled=false;
      Storage.Save(path,copy);var loaded=Storage.Load(path);
      assert(loaded.StartHidden && loaded.ReduceMotion && loaded.ExitOnClose && !loaded.TrayNotifications && !loaded.ExpiryAlerts && !loaded.AutomationEnabled && loaded.AppRules.Single().Disabled);
      assert(Storage.Load(Storage.Backup(path)).StartHidden);
      assert(MainForm.VerifyCopy(Storage.Backup(path)).StartsWith("Проверена"));
      byte[] primary=File.ReadAllBytes(path);
      File.WriteAllBytes(Storage.Backup(path),new byte[]{1,2,3});
      assert(MainForm.VerifyCopy(Storage.Backup(path)).StartsWith("Не удалось") && primary.SequenceEqual(File.ReadAllBytes(path)));
     });
    } finally {File.Delete(path);File.Delete(Storage.Backup(path));if(Directory.Exists(folder)) Directory.Delete(folder);}
   });
   test("Diagnostics filter and event copy respect multiline failures and cancellation of clearing",delegate {
    Form((f,s)=>{
     var log=(Diagnostics)Get(f,"log");log.Add("Состояние: ERROR_DNS");log.Add("Готово");
     Run(f,"nav-7");Run(f,"pref-errors");var box=(DiagnosticTextBox)Get(f,"diagnosticsText");
     assert(box.Text.Contains("ERROR_DNS") && !box.Text.Contains("Готово") && MainForm.EventAt(box.Text,0).Contains("ERROR_DNS"));
     f.ConfirmClear=()=>false;Run(f,"diagnostics-clear");assert(log.Report().Contains("Готово"));
     f.ConfirmClear=()=>true;Run(f,"diagnostics-clear");assert(!log.Report().Contains("Готово"));
     const string lines="01:02:03\tone\ncontinued\n02:03:04\ttwo";
     assert(MainForm.EventAt(lines,18).Contains("continued") && !MainForm.EventAt(lines,18).Contains("two"));
     assert(MainForm.MatchesDiagnostic(new DiagnosticDisplayEvent {Message="Ошибка DNS",Failure=true},true,"dns"));
    });
   });
   test("Speedtest comparison uses two explicit results without initiating any network transfer",delegate {
    Form((f,s)=>{
     var rows=(List<SpeedResult>)Get(f,"measurements");
     rows.Add(new SpeedResult{Label="Demo A",Down=50,Up=10,Limit=8});rows.Add(new SpeedResult{Label="Demo B",Down=40,Up=20,Limit=8});
     Run(f,"nav-6");Run(f,"pref-measure:0");Run(f,"pref-measure:1");
     assert((int)Get(f,"historyFirst")==0 && (int)Get(f,"historySecond")==1 && Get(f,"speedCancel")==null);
     assert(Controls(f).Any(c=>c.Name.Contains("Первый минус второй")));
    });
   });
  }
 }
}
