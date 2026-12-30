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
 internal static class ServerBrowserTests {
  const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
  const string Link="https://example.invalid/list";
  const string One="trojan://synthetic@alpha.example.invalid:443#DE%20Berlin";
  const string Two="trojan://synthetic@beta.example.invalid:443#NL%20Amsterdam";
  const string Three="trojan://synthetic@gamma.example.invalid:443#FI%20Helsinki";
  static Settings Sample() {
   var s=new Settings { Servers=Subscriptions.Parse(One+"\n"+Two+"\n"+Three).Servers,Selected=1,Subscription=Link };
   ProfileStore.Initialize(s); return s;
  }
  static object Get(MainForm f,string name) { return typeof(MainForm).GetField(name,Hidden).GetValue(f); }
  static void Set(MainForm f,string name,object value) { typeof(MainForm).GetField(name,Hidden).SetValue(f,value); }
  static object Call(MainForm f,string name,params object[] args) { return typeof(MainForm).GetMethod(name,Hidden).Invoke(f,args); }
  static void Key(MainForm f,Keys k) { Call(f,"ProcessCmdKey",new Message(),k); }
  static void WithForm(Action<MainForm,Settings,DashboardList> body) {
   var before=SynchronizationContext.Current;
   try {
    var s=Sample();
    using(var form=new MainForm(s)) {
     var handle=form.Handle;
     body(form,s,(DashboardList)Get(form,"servers"));
    }
   } finally { SynchronizationContext.SetSynchronizationContext(before); }
  }
  static void Pump(Task task) {
   var timer=Stopwatch.StartNew();
   while(!task.IsCompleted && timer.ElapsedMilliseconds<12000) { Application.DoEvents(); Thread.Sleep(1); }
   if(!task.IsCompleted) throw new Exception("Test UI timeout");
   task.GetAwaiter().GetResult();
  }
  static void Click(MainForm form,PointF p) {
   var scale=(float)Get(form,"scale");
   var e=new MouseEventArgs(MouseButtons.Left,1,(int)(p.X*scale),(int)(p.Y*scale),0);
   Call(form,"OnMouseDown",e); Call(form,"OnMouseUp",e);
  }
  internal static void Run(Action<string,Action> test,Action<bool> assert) {
   test("Browser search combines country, name, protocol and transport without indexing credentials",delegate {
    var s=Sample(); var list=new DashboardList();
    s.Servers[2].Protocol="hysteria2";
    list.Assign(s.Servers,new Dictionary<Server,ServerCheckResult>(),s.Selected,null,true);
    list.SearchIndex=DashboardList.BuildIndex(s.Servers,CancellationToken.None);
    foreach(var q in new[]{"ГЕРМАНИЯ trojan","berLin tcp","Germany","DE berlin"}) {
     list.Query=q; list.Rebuild(false); assert(list.Items.Count==1 && list.Items[0]==s.Servers[0]);
    }
    list.Query="финляндия hy2"; list.Rebuild(false);
    assert(list.Items.Count==1 && list.Items[0]==s.Servers[2] && list.Current==s.Servers[1] && list.Selected==-1);
    list.Query="synthetic"; list.Rebuild(false);
    assert(list.Items.Count==0 && list.Current==s.Servers[1] && list.CountLabel=="0 из 3" && list.SelectionTitle.Contains("скрыт фильтром"));
    list.Query=" "; list.Rebuild(false); assert(list.Selected==1 && list.Items.SequenceEqual(s.Servers) && list.SelectionTitle=="Выбранный сервер");
   });
   test("Stable latency and availability orders keep unknown measurements behind measured rows",delegate {
    WithForm((form,s,list)=> {
     var original=s.Servers.ToArray();
     list.Checks[original[0]]=new ServerCheckResult("Доступен",DateTimeOffset.Now,65);
     list.Checks[original[2]]=new ServerCheckResult("Доступен",DateTimeOffset.Now,23);
     list.Order=ServerOrder.Latency; list.Rebuild(false);
     assert(list.Items.SequenceEqual(new[]{original[2],original[0],original[1]}) && list.Selected==2);
     list.Checks[original[0]]=new ServerCheckResult("Нет ответа",DateTimeOffset.Now);
     list.Order=ServerOrder.Availability; list.Rebuild(false);
     assert(list.Items.SequenceEqual(new[]{original[2],original[1],original[0]}));
     list.AvailableOnly=true; list.Rebuild(false);
     assert(list.Items.Count==1 && list.Current==original[1]);
     list.Choose(0); assert(s.Selected==2 && list.Current==original[2]);
     list.AvailableOnly=false; list.Order=ServerOrder.Name; list.Rebuild(false);
     assert(list.Items.SequenceEqual(original.OrderBy(Dashboard.ServerTitle,StringComparer.CurrentCultureIgnoreCase)));
     list.Order=ServerOrder.Provider; list.Rebuild(false);
     assert(list.Items.SequenceEqual(original) && s.Servers.SequenceEqual(original) && list.Selected==2);
    });
   });
   test("Proxy measurements expire at fifteen minutes, including restored results and invalid future dates",delegate {
    var time=DateTimeOffset.FromUnixTimeSeconds(1794000000);
    var measurement=new SavedServerCheck { Status="Доступен",UnixSeconds=time.ToUnixTimeSeconds(),LatencyMilliseconds=42 }.Read();
    assert(!measurement.IsStale(time.AddMinutes(15).AddTicks(-1)));
    assert(measurement.IsStale(time.AddMinutes(15)) && measurement.IsStale(time.AddMinutes(-1)));
    string label=measurement.Description(time.AddHours(1));
    assert(label.Contains("через локальный прокси 42 мс") && label.Contains("устарел") && label.Contains(measurement.TimeLabel));
    assert(!new ServerCheckResult("Проверка…").IsStale(time));
    assert(!new ServerCheckResult("Доступен",time).Description(time).Contains("прокси"));
   });
   test("Aging reorders check-based views without switching the selected server or dropping old measurements",delegate {
    WithForm((form,s,list)=> {
     var a=s.Servers[0]; var b=s.Servers[1]; var c=s.Servers[2];
     var now=DateTimeOffset.UtcNow;
     list.Checks[a]=new ServerCheckResult("Доступен",now.AddMinutes(-5),89);
     list.Checks[b]=new ServerCheckResult("Доступен",now.AddMinutes(-10),4);
     foreach(var order in new[]{ServerOrder.Latency,ServerOrder.Availability}) {
      list.Order=order; list.AvailableOnly=false; list.Rebuild(false);
      assert(list.Items.SequenceEqual(new[]{b,a,c}));
      list.Checks[b]=new ServerCheckResult("Доступен",now.AddMinutes(-16),4);
      Set(form,"lastAgeRefresh",now.AddMinutes(-2)); Call(form,"RefreshCheckAges");
      assert(list.Items.SequenceEqual(new[]{a,c,b}) && list.Current==b && list.Selected==2 && s.Selected==1);
      assert(((string)Call(form,"CheckDescription",b)).Contains("устарел"));
      list.AvailableOnly=true; list.Rebuild(false);
      assert(list.Items.SequenceEqual(new[]{a,b}) && list.Checks[b].LatencyMilliseconds==4);
      list.Checks[b]=new ServerCheckResult("Доступен",now.AddMinutes(-10),4);
     }
    });
   });
   test("A stale proxy latency uses a less prominent shade in both themes",delegate {
    var s=Sample(); var list=new DashboardList();
    list.Assign(s.Servers,new Dictionary<Server,ServerCheckResult>(),s.Selected,null,true);
    var layout=new DashboardLayout(new Size(900,640));
    var previous=Palette.Theme;
    try {
     foreach(ThemeMode theme in Enum.GetValues(typeof(ThemeMode))) {
      var ink=new int[2];
      for(int pass=0;pass<2;pass++) {
       list.Checks[s.Servers[0]]=new ServerCheckResult("Доступен",DateTimeOffset.UtcNow.AddMinutes(-30*pass),123);
       using(var image=new Bitmap(900,640)) using(var g=Graphics.FromImage(image)) {
        Dashboard.DrawServerViewport(g,layout,list,theme);
        for(int y=(int)layout.List.Top+4;y<(int)layout.List.Top+40;y++)
         for(int x=(int)layout.List.Right-90;x<(int)layout.List.Right-15;x++) ink[pass]+=image.GetPixel(x,y).R;
       }
      }
      assert(theme==ThemeMode.Light?ink[0]<ink[1]:ink[0]>ink[1]);
     }
    } finally { Palette.Theme=previous; }
   });
   test("Clicking a row star never chooses it and the visible selection maps back to provider order",delegate {
    WithForm((form,s,list)=> {
     var l=(DashboardLayout)typeof(MainForm).GetProperty("LayoutNow",Hidden).GetValue(form,null);
     var third=s.Servers[2]; var initial=s.Servers[1];
     Click(form,new PointF(l.List.Left+20,l.List.Top+2*DashboardList.RowPitch+18));
     assert(list.Favorites.Contains(third) && list.Items[0]==third && s.Selected==1 && list.Current==initial);
     Click(form,new PointF(l.OnlyFavorites.Left+15,l.OnlyFavorites.Top+15));
     assert(list.FavoritesOnly && list.Items.Count==1 && list.Selected==-1 && list.Current==initial);
     Click(form,new PointF(l.List.Left+100,l.List.Top+16));
     assert(s.Selected==2 && list.Current==third && list.Selected==0);
     Click(form,new PointF(l.List.Left+16,l.List.Top+16));
     assert(list.Items.Count==0 && s.Selected==2 && list.Current==third && ProfileStore.Current(s).Favorites.Count==0);
    });
   });
   test("Search keyboard, Escape, row cursor and favorite shortcuts keep focus separate from connection",delegate {
    WithForm((form,s,list)=> {
     Key(form,Keys.Control|Keys.F);
     var input=(TextBox)Get(form,"searchInput"); assert(input!=null && list.Editing);
     input.Text="Berlin"; assert(list.Items.Count==1 && list.Selected==-1 && s.Selected==1);
     Key(form,Keys.Enter); assert(Get(form,"searchInput")==null && list.KeyboardCursor && s.Selected==1);
     Key(form,Keys.Space); assert(list.Favorites.Contains(s.Servers[0]) && s.Selected==1);
     Key(form,Keys.Enter); assert(s.Selected==0);
     Key(form,Keys.Escape); assert(list.Query=="" && list.Items.Count==3);
     Key(form,Keys.End); assert(list.CursorRow==2 && s.Selected==0);
     Key(form,Keys.Enter); assert(s.Selected==2);
     Key(form,Keys.Control|Keys.F); Key(form,Keys.Tab);
     assert(Get(form,"searchInput")==null && (int)Get(form,"focus")==61);
    });
   });
   test("Filtering, pinning and sorting with an active session never send a switch or stop",delegate {
    WithForm((form,s,list)=> {
     using(var connection=new Connection(false)) {
      Set(form,"connection",connection); Set(form,"state","CONNECTED"); Set(form,"activeNetwork",s.Network.Snapshot());
      Call(form,"UpdateControls");
      var d=(DashboardDetails)Get(form,"details"); d.Elapsed="01:02:03";
      Call(form,"ToggleStar",s.Servers[0]); Call(form,"RunAction","favorites");
      list.Order=ServerOrder.Latency; list.Rebuild(false);
      Call(form,"FocusAction","list",true); Key(form,Keys.Down);
      assert(!connection.Cancelled && !(bool)Get(form,"awaitingSwitch") && (string)Get(form,"state")=="CONNECTED");
      assert(list.Current==s.Servers[1] && s.Selected==1 && list.Selected==-1 && d.Elapsed=="01:02:03");
     }
    });
   });
   test("Favorites survive DPAPI, profile refresh and rename and stay isolated from another profile",delegate {
    var s=Sample(); var first=ProfileStore.Current(s); var key=s.Servers[0].CheckKey(); first.Favorites.Add(key);
    var snap=Storage.Snapshot(s); first.Favorites.Clear();
    assert(ProfileStore.Current(snap).Favorites.Single()==key);
    ProfileStore.Upsert(snap,null,"Other",Link,null,Subscriptions.Parse(One).Servers);
    assert(ProfileStore.Current(snap).Favorites.Count==0);
    ProfileStore.Switch(snap,first.Id);
    var dir=Path.Combine(Environment.CurrentDirectory,"test-output","1.06","stars-"+Guid.NewGuid().ToString("N"));
    var path=Path.Combine(dir,"settings.dat");
    try {
     Storage.Save(path,snap); var loaded=Storage.Load(path);
     assert(ProfileStore.Current(loaded).Favorites.Single()==key && !System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(path)).Contains(key));
     ProfileStore.Upsert(loaded,first.Id,"Demo",Link,null,Subscriptions.Parse(Three+"\n"+One.Replace("Berlin","Hamburg")+"\n"+Two).Servers);
     assert(ProfileStore.Current(loaded).Favorites.Single()==key && loaded.Selected==2);
     ProfileStore.Upsert(loaded,first.Id,"Demo",Link,null,Subscriptions.Parse(Two+"\n"+One.Replace("synthetic","other")).Servers);
     assert(ProfileStore.Current(loaded).Favorites.Count==0 && loaded.Selected==0);
    } finally { File.Delete(Storage.Backup(path)); if(File.Exists(path)) File.Delete(path); if(Directory.Exists(dir)) Directory.Delete(dir); }
   });
   test("Refreshing a filtered subscription preserves the matching favorite and selected server independently",delegate {
    WithForm((form,s,list)=> {
     Call(form,"ToggleStar",s.Servers[0]); Call(form,"RunAction","favorites");
     Key(form,Keys.Control|Keys.F); ((TextBox)Get(form,"searchInput")).Text="DE";
     Pump(form.RefreshSubscription(s.ActiveProfile,"Test",Link,(u,f,i)=>Task.FromResult(new SubscriptionDownload { Body=Two+"\n"+One.Replace("Berlin","Hamburg") }),()=>false));
     assert(s.Selected==0 && list.Current==s.Servers[0] && list.Selected==-1 && list.FavoritesOnly && list.Query=="DE");
     assert(list.Items.Count==1 && list.Items[0]==s.Servers[1] && list.Items[0].Name.Contains("Hamburg"));
    });
   });
   test("A completed background search can finish synchronously before control returns to the UI",delegate {
    WithForm((form,s,list)=> {
     var index=DashboardList.BuildIndex(s.Servers,CancellationToken.None);
     var work=form.PrepareIndexAsync((input,token)=>Task.FromResult(index));
     assert(work.IsCompleted);
     work.GetAwaiter().GetResult();
     assert(!list.Indexing && Get(form,"indexing")==null && list.SearchIndex==index);
     Key(form,Keys.Control|Keys.F); ((TextBox)Get(form,"searchInput")).Text="Helsinki";
     assert(list.Items.Single()==s.Servers[2]);
    });
   });
   test("A pending background search cannot replace the next profile or its restored stars",delegate {
    WithForm((form,s,list)=> {
     var first=s.ActiveProfile;
     var favorite=s.Servers[2];
     Call(form,"ToggleStar",favorite);
     var bulk=Enumerable.Range(0,600).Select(i=>new Server {Name="DE Demo "+i,Host="demo"+i+".example.invalid",Protocol="vless"}).ToList();
     ProfileStore.Upsert(s,null,"Bulk",Link,null,bulk);
     Call(form,"FillServers");
     assert(list.Favorites.Count==0 && list.Items.Count==bulk.Count);
     Key(form,Keys.Control|Keys.F); ((TextBox)Get(form,"searchInput")).Text="Demo 599";
     var timer=Stopwatch.StartNew();
     while(list.Indexing && timer.ElapsedMilliseconds<8000) { Application.DoEvents(); Thread.Sleep(1); }
     assert(!list.Indexing && list.Items.Count==1 && list.Items[0]==bulk[599]);
     // Keep the old result pending regardless of CPU speed or a warm country cache.
     var oldIndex=list.SearchIndex;
     Call(form,"FillServers");
     var delayed=new TaskCompletionSource<Dictionary<Server,string>>();
     CancellationToken pending=CancellationToken.None;
     var work=form.PrepareIndexAsync((input,token)=> {
      pending=token;
      return delayed.Task;
     });
     Key(form,Keys.Control|Keys.F);
     assert(list.Indexing && !work.IsCompleted && pending.CanBeCanceled && !pending.IsCancellationRequested);
     ProfileStore.Switch(s,first); Call(form,"FillServers");
     Key(form,Keys.Control|Keys.F); ((TextBox)Get(form,"searchInput")).Text="Helsinki";
     assert(pending.IsCancellationRequested && list.SearchIndex.Count==3);
     var currentIndex=list.SearchIndex;
     delayed.SetResult(oldIndex);
     Pump(work);
     assert(!list.Indexing && list.SearchIndex==currentIndex && list.Query=="Helsinki");
     assert(list.Favorites.Single()==favorite && list.Items.Single()==favorite && list.Current==s.Servers[1]);
    });
   });
   test("Tray favorite choices honor guards and reveal a server hidden by the search",delegate {
    WithForm((form,s,list)=> {
     Call(form,"ToggleStar",s.Servers[2]);
     using(var menu=new ToolStripMenuItem()) {
      form.FillTrayFavorites(menu); form.FillTrayFavorites(menu);
      assert(menu.DropDownItems.Count==3);
      Key(form,Keys.Control|Keys.F); ((TextBox)Get(form,"searchInput")).Text="Berlin";
      list.CanChoose=false; form.ChooseTrayFavorite(s.Servers[2]); assert(s.Selected==1);
      list.CanChoose=true; menu.DropDownItems[0].PerformClick();
      assert(s.Selected==2 && list.Items[list.Selected]==s.Servers[2] && Get(form,"connection")==null);
     }
    });
   });
   test("Retained accessible rows cannot select another server after filtering or pinning",delegate {
    WithForm((form,s,list)=> {
     var root=form.AccessibilityObject;
     var rows=Enumerable.Range(0,root.GetChildCount()).Select(i=>root.GetChild(i)).First(child=>child.Name=="Список серверов");
     var old=rows.GetChild(0);
     Call(form,"ToggleStar",s.Servers[2]); assert(old.Name.Contains("Berlin"));
     Call(form,"RunAction","favorites");
     assert((old.State&AccessibleStates.Unavailable)!=0 && rows.GetChildCount()==1 && rows.GetSelected()==null);
     old.DoDefaultAction(); Application.DoEvents(); assert(s.Selected==1);
    });
   });
   test("Compact toolbar fits the minimum size with six complete rows and room for the name",delegate {
    var l=new DashboardLayout(new Size(900,640));
    assert(l.Search.Width>=180 && !l.Search.IntersectsWith(l.OnlyFavorites) && !l.OnlyFavorites.IntersectsWith(l.Sort));
    assert(l.List.Height>=DashboardList.RowPitch*6-2 && l.List.Top>l.Sort.Bottom && l.List.Bottom<l.Footer.Top);
    assert(l.List.Width-12-196-78-10>=200);
   });
   test("Search indexes ten thousand synthetic servers and cancels outdated work",delegate {
    var input=Enumerable.Range(0,10000).Select(i=>new Server {Name="DE Demo "+i,Host="demo"+i+".example.invalid",Protocol="vless"}).ToList();
    var watch=Stopwatch.StartNew();
    var list=new DashboardList(); list.Assign(input,new Dictionary<Server,ServerCheckResult>(),702,null,true);
    list.SearchIndex=DashboardList.BuildIndex(input,CancellationToken.None);
    long ready=watch.ElapsedMilliseconds;
    list.Query="Германия 9999 vless"; list.Rebuild(false);
    Console.WriteLine("Search 10000 rows: index "+ready+" ms, filter "+(watch.ElapsedMilliseconds-ready)+" ms");
    assert(list.Items.Count==1 && list.Items[0]==input[9999] && list.Current==input[702]);
    bool canceled=false;
    try { DashboardList.BuildIndex(input,new CancellationToken(true)); } catch(OperationCanceledException) { canceled=true; }
    assert(canceled);
   });
  }
 }
}
