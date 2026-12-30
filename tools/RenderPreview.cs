using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
using System.Runtime.InteropServices;
namespace Luna {
 static class RenderPreview {
  [STAThread] static int Main(string[] args) {
   if(args.Length<1) return 1;
   Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
   var settings=new Settings { Subscription="https://example.invalid/subscription",SubscriptionInfo=SubscriptionInfo.Parse("upload=1200000000; download=89190000000; total=0; expire=1795564800") };
   var names=new[]{"EU АвтоВыбор","NL Нидерланды каскад #1","germany #3 DE","usa #3 US","🇨🇦 Toronto","UK Лондон","Финляндия","Япония","Сингапур","Швейцария"};
   for(int i=0;i<names.Length;i++) settings.Servers.Add(new Server { Name=names[i],Host="example.invalid",Protocol=i%2==0?"vless":"trojan",Uuid="11111111-1111-4111-8111-111111111111",Password="synthetic",Security="tls",Port=443 });
   settings.Selected=Array.IndexOf(args,"--us")>=0?3:1; ProfileStore.Initialize(settings);
   string original=settings.ActiveProfile; ProfileStore.Rename(settings,original,"Личный");
   ProfileStore.Upsert(settings,null,"Работа","https://example.invalid/work",settings.SubscriptionInfo,new System.Collections.Generic.List<Server>{settings.Servers[2]});
   ProfileStore.Switch(settings,original); settings.Theme=Array.IndexOf(args,"--light")>=0?ThemeMode.Light:ThemeMode.Dark;
   if(Array.IndexOf(args,"--expiring")>=0)
    settings.SubscriptionInfo=ProfileStore.Current(settings).Info=SubscriptionInfo.Parse("upload=1200000000; download=89190000000; total=125000000000; expire="+DateTimeOffset.UtcNow.AddDays(3).ToUnixTimeSeconds());
   if(Array.IndexOf(args,"--network")>=0) { settings.Network.Mode="include"; settings.Network.KillSwitch=true; settings.Network.Applications.Add(@"C:\Program Files\Mozilla Firefox\firefox.exe"); settings.Network.Applications.Add(@"C:\Users\Demo\Telegram Desktop\Telegram.exe"); }
   if(Array.IndexOf(args,"--empty-routing")>=0) { settings.Network.Mode="include"; settings.Network.ByDomain=true; }
   if(Array.IndexOf(args,"--browser")>=0) {
    var profile=ProfileStore.Current(settings);
    for(int i=0;i<settings.Servers.Count;i++) {
     var server=settings.Servers[i]; server.Host="demo"+i+".example.invalid";
     if(i==1 || i==4 || i==5) profile.Favorites.Add(server.CheckKey());
     if(i!=3) profile.Checks[server.CheckKey()]=new SavedServerCheck {
      Status=i==2?"Нет ответа":"Доступен",UnixSeconds=DateTimeOffset.Now.AddMinutes(i==4?-30:-i).ToUnixTimeSeconds(),
      LatencyMilliseconds=i==2?(int?)null:32+(i*29)%170 };
    }
   }
   if(Array.IndexOf(args,"--many-profiles")>=0 || Array.IndexOf(args,"--max-profiles")>=0) {
    var demo=new[]{"Поездки","Домашний","Игры","Запасной"};
    int total=Array.IndexOf(args,"--max-profiles")>=0?ProfileStore.MaximumProfiles:6;
    for(int i=2;i<total;i++) {
     var copy=settings.Profiles[0].Servers.GetRange(0,i==3?1:i+1>10?5:i+1);
     ProfileStore.Upsert(settings,null,i<6?demo[i-2]:"Профиль "+(i+1),i<4?"":"https://example.invalid/"+i,
      null,copy,i==3?"trojan://synthetic@example.invalid:443":"",i==2);
    }
    ProfileStore.Switch(settings,original);
   }
   if(Array.IndexOf(args,"--long-profile")>=0) ProfileStore.Rename(settings,original,new string('Ш',48));
   if(Array.IndexOf(args,"--one-profile")>=0) ProfileStore.Remove(settings,settings.Profiles[1].Id);
   if(Array.IndexOf(args,"--no-profile")>=0) {
    while(settings.Profiles.Count>0) ProfileStore.Remove(settings,settings.Profiles[0].Id);
   }
   using(var form=new MainForm(settings)) {
    if(Array.IndexOf(args,"--small")>=0) form.ClientSize=new Size(900,640);
    if(Array.IndexOf(args,"--dpi150")>=0) { form.GetType().GetField("scale",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).SetValue(form,1.5f); form.ClientSize=new Size(1560,1080); }
    Create(form); form.PerformLayout();
    if(Array.IndexOf(args,"--scroll")>=0) form.ScrollPreview(234);
    var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
    if(Array.IndexOf(args,"--installed")>=0) form.GetType().GetField("installed",flags).SetValue(form,true);
    var browser=(DashboardList)form.GetType().GetField("servers",flags).GetValue(form);
    if(Array.IndexOf(args,"--filtered")>=0 || Array.IndexOf(args,"--no-results")>=0) {
     browser.SearchIndex=DashboardList.BuildIndex(settings.Servers,System.Threading.CancellationToken.None);
     browser.Query=Array.IndexOf(args,"--filtered")>=0?"vless":"Марс";
     browser.Order=ServerOrder.Latency; browser.Rebuild(false);
    }
    if(Array.IndexOf(args,"--favorites")>=0) {browser.FavoritesOnly=true;browser.Rebuild(false);}
    if(Array.IndexOf(args,"--recent")>=0 && settings.Profiles.Count>=4) {
     var picker=((DashboardDetails)form.GetType().GetField("details",flags).GetValue(form)).Profiles;
     foreach(int i in new[]{3,2,1,0}) { ProfileStore.Switch(settings,settings.Profiles[i].Id);picker.Update(settings); }
    }
    if(Array.IndexOf(args,"--profiles")>=0 || Array.IndexOf(args,"--all-profiles")>=0) {
     form.GetType().GetMethod("ShowProfiles",flags).Invoke(form,null);
     if(Array.IndexOf(args,"--all-profiles")>=0) form.GetType().GetMethod("RunAction",flags).Invoke(form,new object[]{"profiles-all"});
    }
    if(Array.IndexOf(args,"--settings")>=0) form.GetType().GetMethod("OpenMenu",flags).Invoke(form,new object[]{"settings"});
    if(Array.IndexOf(args,"--diagnostics")>=0) {
     var journal=(Diagnostics)form.GetType().GetField("log",flags).GetValue(form);
     if(Array.IndexOf(args,"--empty")<0) foreach(string frame in new[]{"DIAG2 1 shell 47 CONFIG_READY","DIAG2 1 shell 164 XRAY_READY","DIAG2 1 shell 420 TUN_READY","DIAG2 1 sing-box 251 DNS","DIAG2 1 Xray 6000 TIMEOUT","DIAG2 1 shell 6000 PROBE_FAILED"}) journal.Add(DiagnosticEvents.Message(frame));
     form.OpenDiagnosticsPreview();
     if(Array.IndexOf(args,"--history")>=0) {
      if(Array.IndexOf(args,"--empty")<0) {
       DateTime start=new DateTime(2026,12,29,12,15,0);
       Action<string,int> receive=(frame,ms)=>journal.History.Observe(ConnectionEvent.Parse(frame),start.AddMilliseconds(ms),ms);
       receive("CONNECTED",0); receive("DIAG2 1 shell 6000 PROBE_TIMEOUT",16000);
       receive("CHECKING",16000); receive("RETRYING 1",26000); receive("DIAG KILL_SWITCH_BLOCK",26000);
       receive("CONNECTED",32820);
       for(int n=1;n<=100;n++) receive("DIAG2 2 shell 44 PROBE_OK 41",32820+n*10044);
      }
      form.GetType().GetMethod("DiagnosticsAction",flags).Invoke(form,new object[]{"diagnostics-history"});
     }
     if(Array.IndexOf(args,"--checks")>=0) {
      if(Array.IndexOf(args,"--empty")<0) {
       journal.AddCheck("Сервер #1 · Доступен · задержка 145 мс · LOCAL_PROXY · всего 460 мс");
       journal.AddCheck("Сервер #2 · Нет ответа · LOCAL_PROXY · всего 6100 мс");
      }
      form.GetType().GetMethod("DiagnosticsAction",flags).Invoke(form,new object[]{"diagnostics-checks"});
     }
    }
    if(Array.IndexOf(args,"--delete")>=0) { form.GetType().GetMethod("ShowSubscription",flags).Invoke(form,null); form.GetType().GetMethod("ConfirmDelete",flags).Invoke(form,null); }
    if(Array.IndexOf(args,"--dropdown")>=0) form.GetType().GetMethod("ShowSubscription",flags).Invoke(form,null);
    int page=Array.IndexOf(args,"--page");
    if(page>=0) {
     form.GetType().GetMethod("ShowSettings",flags).Invoke(form,null);
     form.GetType().GetMethod("SelectSection",flags).Invoke(form,new object[]{(SettingsSection)int.Parse(args[page+1]),false});
     if(Array.IndexOf(args,"--empty")<0) settings.AppRules.Add(new ApplicationRule {Executable=@"C:\Demo\Discord.exe",Profile=original});
     if(args[page+1]=="6" && Array.IndexOf(args,"--empty")<0) ((System.Collections.Generic.List<SpeedResult>)form.GetType().GetField("measurements",flags).GetValue(form)).Add(
      new SpeedResult{Identity=original+"/"+settings.Servers[settings.Selected].CheckKey(),Label="Личный / Нидерланды",Limit=8,Down=145.2,Up=53.1,Loaded=74,Time=DateTime.Today.AddHours(12)});
    }
    bool starting=Array.IndexOf(args,"--starting")>=0;
    if(Array.IndexOf(args,"--online")>=0 || Array.IndexOf(args,"--motion")>=0) {
     var details=(DashboardDetails)form.GetType().GetField("details",flags).GetValue(form);
     form.GetType().GetField("activeNetwork",flags).SetValue(form,settings.Network.Snapshot());
     if(Array.IndexOf(args,"--pending")>=0) settings.Network.KillSwitch=!settings.Network.KillSwitch;
     form.GetType().GetMethod("UpdateControls",flags).Invoke(form,null);
     details.NetworkSessionActive=true;
     details.CanApply=details.PolicyChanged && !settings.Network.NeedsSelection;
     details.ProtectionStatus=details.Applied.KillSwitch?"Kill Switch включён":"Kill Switch выключен";
     details.Elapsed="01:24:36"; details.Download="1,28 ГБ"; details.Upload="84,2 МБ"; details.Speed=MetricText.Speed(12400000,1800000);
     if(Array.IndexOf(args,"--motion")>=0) details.Tunnel=default(TunnelFrame).Advance("VERIFYING",false,0).Advance("CONNECTED",true,1).Advance("CONNECTED",true,1.3);
     form.GetType().GetField("headerOnline",flags).SetValue(form,true);
     form.GetType().GetField("state",flags).SetValue(form,"CONNECTED");
     form.GetType().GetField("tunnelLatency",flags).SetValue(form,43);
     ((UiAction)form.GetType().GetField("connect",flags).GetValue(form)).Text="Отключить";
    }
    if(starting || Array.IndexOf(args,"--connecting")>=0) {
     var details=(DashboardDetails)form.GetType().GetField("details",flags).GetValue(form);
     details.NetworkSessionActive=true;
     var tunnel=default(TunnelFrame).Advance("CONNECTING",false,0);
     details.Tunnel=starting?tunnel.Advance("CONNECTING",false,.44):tunnel.Advance("VERIFYING",false,1).Advance("VERIFYING",false,1.8);
     form.GetType().GetField("headerOnline",flags).SetValue(form,false);
     form.GetType().GetField("state",flags).SetValue(form,starting?"CONNECTING":"VERIFYING");
     ((UiAction)form.GetType().GetField("connect",flags).GetValue(form)).Text="Отменить";
    }
    if(Array.IndexOf(args,"--checking")>=0 || Array.IndexOf(args,"--retrying")>=0 || Array.IndexOf(args,"--waiting")>=0) {
     bool retry=Array.IndexOf(args,"--retrying")>=0;
     var details=(DashboardDetails)form.GetType().GetField("details",flags).GetValue(form);
     details.NetworkSessionActive=true; details.RecoveryAttempt=retry?2:0;
     details.ProtectionStatus=settings.Network.KillSwitch?"Kill Switch включён":"Kill Switch выключен";
     form.GetType().GetField("headerOnline",flags).SetValue(form,false);
     form.GetType().GetField("state",flags).SetValue(form,retry?"RETRYING":Array.IndexOf(args,"--waiting")>=0?"WAITING_NETWORK":"CHECKING");
     details.Tunnel=retry?default(TunnelFrame).Advance("RETRYING",false,0).Advance("RETRYING",false,1):default(TunnelFrame);
     ((UiAction)form.GetType().GetField("connect",flags).GetValue(form)).Text=retry?"Отменить":"Отключить";
    }
    form.GetType().GetMethod("UpdatePanel",flags).Invoke(form,null);
    var panel=((DashboardDetails)form.GetType().GetField("details",flags).GetValue(form)).Panel;
    panel.Reset();
    panel.Down="12,40 МБ/с"; panel.Up="1,80 МБ/с"; panel.Address="203.0.113.42";
    if(Array.IndexOf(args,"--mini")>=0) form.GetType().GetMethod("SetCompact",flags).Invoke(form,new object[]{true});
    else if(Array.IndexOf(args,"--panel-open")>=0) { panel.Expand(true,0);panel.Tick(1); }
    Create(form);
    using(var bitmap=new Bitmap(form.ClientSize.Width,form.ClientSize.Height)) {
     using(var graphics=form.CreateGraphics()) bitmap.SetResolution(graphics.DpiX,graphics.DpiY);
     form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,form.ClientSize));
     foreach(Control child in form.Controls) { var rich=child as DiagnosticTextBox; if(rich!=null && rich.TextLength>0 && ((DashboardDetails)form.GetType().GetField("details",flags).GetValue(form)).DiagnosticsPage) RenderJournal(bitmap,rich); }
     bitmap.Save(args[0],ImageFormat.Png);
    }
   }
   return 0;
  }
  static void Create(Control control) { var handle=control.Handle; control.PerformLayout(); foreach(Control child in control.Controls) Create(child); }
  [StructLayout(LayoutKind.Sequential)] struct PrintRect { public int Left,Top,Right,Bottom; }
  [StructLayout(LayoutKind.Sequential)] struct PrintRange { public IntPtr Hdc,Target; public PrintRect Area,Page; public int Start,End; }
  [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window,int message,IntPtr wParam,IntPtr lParam);
  static void RenderJournal(Bitmap bitmap,DiagnosticTextBox text) {
   // Rich Edit does not implement DrawToBitmap. Render its actual RTF with the
   // native formatter instead of substituting a separate mock journal drawing.
   using(var graphics=Graphics.FromImage(bitmap)) {
    float tx=1440/graphics.DpiX,ty=1440/graphics.DpiY;
    var area=new PrintRect {Left=(int)(text.Left*tx),Top=(int)(text.Top*ty),Right=(int)(text.Right*tx),Bottom=(int)(text.Bottom*ty)};
    var page=new PrintRect {Right=(int)(bitmap.Width*tx),Bottom=(int)(bitmap.Height*ty)};
    IntPtr hdc=graphics.GetHdc(),memory=Marshal.AllocHGlobal(Marshal.SizeOf(typeof(PrintRange)));
    try {
     var range=new PrintRange {Hdc=hdc,Target=hdc,Area=area,Page=page,Start=Math.Max(0,text.GetFirstCharIndexFromLine(text.FirstLine)),End=-1};
     Marshal.StructureToPtr(range,memory,false); SendMessage(text.Handle,0x439,new IntPtr(1),memory);
    } finally {SendMessage(text.Handle,0x439,IntPtr.Zero,IntPtr.Zero);Marshal.FreeHGlobal(memory);graphics.ReleaseHdc(hdc);}
   }
  }
 }
}
