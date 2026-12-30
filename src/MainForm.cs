using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
namespace Luna {
 public sealed partial class MainForm : Form {
  readonly string settingsPath=Path.Combine(Storage.Folder,"settings.dat");
  readonly SettingsWriter settingsWriter;
  bool settingsDirty,storageSaveFailed;
  long lastSettingsSave;
  readonly bool transient;
  float scale=1; bool headerOnline,dragging,inSizeMove,resizing; string hot="",pressed=""; int focus,dragY,dragScroll;
  Settings settings=new Settings(); readonly Diagnostics log=new Diagnostics();
  readonly Dictionary<Server,ServerCheckResult> checks=new Dictionary<Server,ServerCheckResult>();
  readonly UiAction connect=new UiAction("Подключить"),add=new UiAction("Профили"),check=new UiAction("Проверки и рекомендация");
  readonly DashboardDetails details=new DashboardDetails();
  readonly SessionMeter meter=new SessionMeter();
  readonly ConnectionTiming connectionTiming=new ConnectionTiming();
  int? tunnelLatency;
  bool verifyingRetry;
  string latestAdvice="";
  readonly System.Diagnostics.Stopwatch tickClock=System.Diagnostics.Stopwatch.StartNew();
  readonly System.Windows.Forms.Timer uiTimer=new System.Windows.Forms.Timer();
  readonly System.Windows.Forms.Timer scrollTimer=new System.Windows.Forms.Timer { Interval=16 };
  int scrollTarget;
  readonly ToolTip nameTip=new ToolTip { InitialDelay=650,ReshowDelay=150,AutoPopDelay=10000,ShowAlways=true };
  string tipText="",editingId; TextBox subscriptionInput,profileInput; bool dropdown; long lastPoll;
  readonly DashboardList servers=new DashboardList();
  bool loading,busy,closing,exiting,storageReady=true; string state="STOPPED";
  Connection connection; Task session,checking; CancellationTokenSource checkCancel; bool awaitingSwitch;
  NetworkPolicy activeNetwork,applying;
  bool protectedNow,policyKnown,sleeping,initializing;
  int powerPending;
  public MainForm() : this(null,false) { }
  internal MainForm(bool atLogin) : this(null,atLogin) { }
  internal MainForm(Settings initial) : this(initial,false) { }
  MainForm(Settings initial,bool atLogin) {
   transient=initial!=null; details.DrawPage=PaintPage;
   if(!transient) settingsWriter=new SettingsWriter(settingsPath);
   using(var graphics=Graphics.FromHwnd(IntPtr.Zero)) scale=Math.Max(1,graphics.DpiX/96f);
   Text="VPN"; StartPosition=FormStartPosition.CenterScreen; Font=UiFonts.Native(11);
   FormBorderStyle=FormBorderStyle.None; AutoScaleMode=AutoScaleMode.None; MinimumSize=new Size((int)(900*scale),(int)(640*scale)); ClientSize=new Size((int)(1040*scale),(int)(720*scale)); KeyPreview=true;
   SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint,true);
   using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Doomra.Icon")) if(stream!=null) using(var icon=new Icon(stream)) Icon=(Icon)icon.Clone();
   try { settings=initial??Storage.Load(settingsPath); }
   catch(SafeException e) {
    storageReady=false;
    try {
     var restored=Storage.Recover(settingsPath,date=>MessageBox.Show(
      "Основные настройки недоступны. Восстановить проверенную зашифрованную копию от "+date.ToString("dd.MM.yyyy HH:mm:ss")+"?"+
      "\r\nПри отказе запись настроек будет отключена до перезапуска.","Восстановление настроек",MessageBoxButtons.YesNo,
      MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes);
     if(restored!=null) {settings=restored;storageReady=true;}
    } catch { Shown+=delegate { Error(e.Message+" Нет доступной исправной копии. Запись отключена."); }; }
   }
   ProfileStore.Initialize(settings); settings.Network=(settings.Network??new NetworkPolicy()).Snapshot(); ApplyTheme();
   servers.SelectedChanged+=SelectServer;
   FillServers(); focus=Selected()==null?1:0;
   uiTimer.Interval=250; uiTimer.Tick+=delegate {
    UpdateDiagnosticsView();
    CheckSubscriptions(); PollApplications();
    if(settingsDirty && checkCancel==null && !storageSaveFailed && !closing && tickClock.ElapsedMilliseconds-lastSettingsSave>=1000) Save();
    bool changed=details.Tunnel.Active || Panel.Animating,footerChanged=false,speedChanged=false;
    bool overlay=Panel.Overlay;
    if(changed) UpdateTunnel();
    if(meter.Active && tickClock.ElapsedMilliseconds-lastPoll>=1000) {
     lastPoll=tickClock.ElapsedMilliseconds; meter.Poll();
     RefreshSessionMetrics(out footerChanged,out speedChanged);
    }
    if(closing || !Visible || WindowState==FormWindowState.Minimized) return;
    if(overlay || Panel.Compact) {
     if(changed || footerChanged || speedChanged) Invalidate();
     return;
    }
    // Flush this narrow strip before invalidating the separate connection card.
    if(changed) { Invalidate(BarPaintBounds); Update(); }
    if(details.SettingsPage) {
     if(tickClock.ElapsedMilliseconds-lastPageTick>=1000) {lastPageTick=tickClock.ElapsedMilliseconds;Invalidate();}
     return;
    }
    RefreshCheckAges();
    if(footerChanged) Invalidate(FooterPaintBounds);
    if(changed || speedChanged) Invalidate(ConnectionPaintBounds);
   }; uiTimer.Start();
   scrollTimer.Tick+=delegate { AdvanceScroll(); };
   if(!transient) InitializeTray(atLogin);
   FormClosing+=async delegate(object sender,FormClosingEventArgs e) {
    if(exiting) return;
    if(e.CloseReason==CloseReason.WindowsShutDown) {
     closing=true; CancelStartupCheck(); if(checkCancel!=null) checkCancel.Cancel();
     // Shutdown does not guarantee another UI turn: snapshot now and wait only
     // for the background writer, whose work never depends on the UI thread.
     if(storageReady && !QueueSave().GetAwaiter().GetResult()) log.Add("Не удалось сохранить защищённые настройки при завершении Windows.");
     return;
    }
    e.Cancel=true; if(closing) return;
    if(tray!=null && !exitRequested && !settings.ExitOnClose && e.CloseReason==CloseReason.UserClosing) { HideSubscription(); Hide(); return; }
    closing=true; CancelStartupCheck(); HideSubscription(); uiTimer.Stop(); UpdateControls();
    if(checkCancel!=null) checkCancel.Cancel(); if(checking!=null) { try { await checking; } catch {} }
    if(speedCancel!=null) {speedCancel.Cancel();if(speedTask!=null) try {await speedTask;} catch {} }
    await Disconnect();
    if(storageReady && !await SaveDurablyAsync()) {
     closing=false; uiTimer.Start(); UpdateControls();
     Error("Не удалось сохранить защищённые настройки. Изменения остаются в памяти. Проверьте доступ к диску и повторите выход."); return;
    }
    exiting=true; Close();
   };
  }
  DashboardLayout LayoutNow { get { return new DashboardLayout(new Size(Math.Max(1,(int)(ClientSize.Width/scale)),Math.Max(1,(int)(ClientSize.Height/scale)))); } }
  PointF Logical(Point point) { return new PointF(point.X/scale,point.Y/scale); }
  protected override void Dispose(bool disposing) { if(disposing) { ReleaseRouteIcons(); if(speedCancel!=null) speedCancel.Cancel();ClearPanelAddress(); if(indexing!=null) indexing.Cancel(); if(sortMenu!=null) sortMenu.Dispose(); if(settingsWriter!=null) settingsWriter.FlushAsync().GetAwaiter().GetResult(); uiTimer.Dispose(); scrollTimer.Dispose(); nameTip.Dispose(); DisposeTray(); } base.Dispose(disposing); }
  void ApplyTheme() {
   Palette.Theme=details.Theme=settings.Theme; BackColor=Palette.Background; ForeColor=Palette.Text;
   foreach(Control control in Controls) { control.BackColor=Palette.Input; control.ForeColor=Palette.Text; }
   Invalidate();
  }
  void PositionInput() {
   if(subscriptionInput==null) return;
   var field=LayoutNow.Input;field.Width-=88;
   PlaceInput(subscriptionInput,field); PlaceInput(profileInput,LayoutNow.NameInput);
  }
  void PlaceInput(TextBox input,RectangleF r) { if(input!=null) input.SetBounds((int)((r.X+10)*scale),(int)((r.Y+10)*scale),(int)((r.Width-20)*scale),(int)((r.Height-16)*scale)); }
  TextBox MakeInput(string text,bool secret,int limit,string name,int tabFocus) {
   var input=new TextBox { Text=text,UseSystemPasswordChar=false,PasswordChar=secret?'·':'\0',BorderStyle=BorderStyle.None,BackColor=Palette.Input,ForeColor=Palette.Text,Font=UiFonts.Get(15*scale),MaxLength=limit,AccessibleName=name };
   var ownedFont=input.Font; input.Disposed+=delegate { ownedFont.Dispose(); };
   input.GotFocus+=delegate { focus=tabFocus; NotifyAccess(); Invalidate(); }; Controls.Add(input); return input;
  }
  void OpenMenu(string menu) {
   if(Panel.Compact) SetCompact(false);
   Panel.Reset();
   if(menu=="settings") { ShowSettings(); return; }
   HideSubscription(); dropdown=details.Dropdown=true; details.Menu=menu;
   nameTip.Hide(this); nameTip.SetToolTip(this,null); tipText=""; UpdateControls(); Invalidate();
  }
  void ShowProfiles() {
   if(settings.Profiles.Count==0) { ShowEditor(null);return; }
   details.Profiles.All=false;
   OpenMenu("profiles");
   FocusAction("dismiss",details.KeyboardFocus);
  }
  void ShowSubscription() { var current=ProfileStore.Current(settings); ShowEditor(current==null?null:current.Id); }
  void ShowSettings() { if(Panel.Compact) SetCompact(false); Panel.Reset(); HideSubscription(); details.SettingsPage=true; SelectSection(SettingsSection.General); UpdateControls(); FocusAction("back",false); NotifyAccess(); Invalidate(); }
  void BackToMain() { EndPageInput();details.SettingsPage=false; UpdateDiagnosticsView(); FocusAction("settings",true); NotifyAccess(); Invalidate(); }
  void ConfirmDelete() {
   SetSubscriptionVisible(false);
   var profile=settings.Profiles.FirstOrDefault(p=>p.Id==editingId); if(profile==null) return;
   details.DeleteName=profile.Name; details.Menu="delete";
   if(profileInput!=null) profileInput.Visible=false; if(subscriptionInput!=null) subscriptionInput.Visible=false;
   FocusAction("dismiss",false); NotifyAccess(); Invalidate();
  }
  void CancelDelete() {
   details.Menu="editor"; if(profileInput!=null) profileInput.Visible=true; if(subscriptionInput!=null) subscriptionInput.Visible=true;
   PositionInput(); FocusAction("name",true); NotifyAccess(); Invalidate();
  }
  async Task DeleteProfile() {
   if(busy || closing || editingId==null) return;
   string id=editingId; bool active=settings.ActiveProfile==id;
   busy=true; UpdateControls();
   try {
    if(active) await Disconnect(); if(closing) return;
    if(!storageReady) return;
    if(!transient) {
     var candidate=Storage.Snapshot(settings); ProfileStore.Remove(candidate,id);
     profileWrite=settingsWriter.Queue(candidate);
     try { if(!await profileWrite) throw new SafeException("Профиль не удалён. Проверьте доступ к защищённым настройкам и резервной копии."); }
     finally { profileWrite=null; }
    }
    ProfileStore.Remove(settings,id);
    measurements.RemoveAll(m=>m.Identity!=null && m.Identity.StartsWith(id+"/",StringComparison.Ordinal));refreshIssues.Remove(id);
    if(active) { ResetSession(); checks.Clear(); }
    if(!closing) { HideSubscription(); FillServers(); if(settings.Profiles.Count>0) ShowProfiles(); }
   } finally { busy=false; if(!closing) UpdateControls(); }
  }
  void ShowEditor(string id) {
   editingId=id; var profile=settings.Profiles.FirstOrDefault(p=>p.Id==id);
   details.SendId=profile!=null && profile.SendDeviceId==true;
   OpenMenu("editor"); details.NewProfile=profile==null; details.Notice=connection!=null?"Смена ссылки или профиля отключит VPN":"HTTPS-подписка или прямая ссылка на сервер";
   if(profile!=null && profile.LocalImport) details.Notice="Локальный профиль. Можно переименовать или заменить файлом / текстом.";
   profileInput=MakeInput(profile==null?"Профиль "+(settings.Profiles.Count+1):profile.Name,false,48,"Название профиля",13);
   subscriptionInput=MakeInput(profile==null?"":profile.SourceUrl,true,8192,"Ссылка на сервер или подписку",9);
   details.SubscriptionVisible=false;details.SubscriptionHasValue=subscriptionInput.Text.Length>0;
   bool inheritedId=details.SendId;
   subscriptionInput.TextChanged+=delegate {
    // Opt in again before sending an existing identifier to a new destination.
    if(inheritedId && subscriptionInput.Text.Trim()!=profile.SourceUrl) inheritedId=details.SendId=false;
    details.SubscriptionHasValue=subscriptionInput.Text.Length>0;NotifyAccess();Invalidate();};
   PositionInput(); FocusAction("name",false);
  }
  void HideSubscription() {
   EndSearch();
   if(dropdown) ClearPickerHover();
   details.SubscriptionVisible=false;details.SubscriptionHasValue=false;
   dropdown=details.Dropdown=false; details.Menu="";
   details.CanRefresh=EnabledAction("refresh-profile");
   if(subscriptionInput!=null) { Controls.Remove(subscriptionInput); subscriptionInput.Dispose(); subscriptionInput=null; }
   if(profileInput!=null) { Controls.Remove(profileInput); profileInput.Dispose(); profileInput=null; }
   focus=Panel.Compact?WindowPanel.PowerFocus:1; Invalidate();
  }
  void SetSubscriptionVisible(bool visible) {
   if(subscriptionInput==null) return;
   int start=subscriptionInput.SelectionStart,length=subscriptionInput.SelectionLength;
   subscriptionInput.PasswordChar=visible?'\0':'·';details.SubscriptionVisible=visible;
   subscriptionInput.Select(start,length);NotifyAccess();Invalidate();
  }
  void CopySubscription(Action<string> write) {
   if(subscriptionInput==null || subscriptionInput.Text.Length==0) return;
   try {write(subscriptionInput.Text);details.Notice="Ссылка скопирована.";}
   catch {details.Notice="Не удалось скопировать ссылку. Повторите попытку.";}
   Invalidate();
  }
  string HitAction(PointF point) {
   var layout=LayoutNow;
   if(!dropdown) {
    string item=Panel.Hit(point,layout.Size.Width);
    if(item!="" || Panel.Compact) return item;
    if(Panel.Overlay && point.Y>=50) return "";
   }
   if(details.SettingsPage) {
    if(layout.Back.Contains(point)) return "back";
    string networkAction=NetworkSettingsHit(point); if(networkAction!="") return networkAction;
    if(layout.Close.Contains(point)) return "close"; if(layout.Maximize.Contains(point)) return "max"; if(layout.Minimize.Contains(point)) return "min"; return "";
   }
   if(dropdown) {
    if(details.Menu=="profiles") return new ProfileMenuLayout(layout,details).Hit(point);
    if(layout.MenuClose(details.Menu).Contains(point)) return "dismiss";
    if(details.Menu=="delete" && layout.MenuSubmit(details.Menu).Contains(point)) return "confirm-delete";
    if(details.Menu=="editor" && editingId!=null && layout.Delete.Contains(point)) return "delete";
    if(details.Menu=="editor" && layout.Submit.Contains(point)) return "save";
    if(details.Menu=="editor" && layout.SendId.Contains(point)) return "profile-id";
    if(details.Menu=="editor" && layout.ExplainId.Contains(point)) return "explain-id";
    if(details.Menu=="editor" && layout.ImportFile.Contains(point)) return "import-file";
    if(details.Menu=="editor" && layout.ImportText.Contains(point)) return "import-text";
    if(details.Menu=="editor" && layout.SubscriptionEye.Contains(point)) return "toggle-subscription";
    if(details.Menu=="editor" && layout.SubscriptionCopy.Contains(point)) return "copy-subscription";

    return "";
   }
   if(servers.Query!="" && layout.ClearSearch.Contains(point)) return "clear-search";
   if(layout.List.Contains(point) && point.X<layout.List.X+36) {
    int y=(int)(point.Y-layout.List.Y+servers.Scroll);
    if(y%DashboardList.RowPitch<DashboardList.RowHeight && y/DashboardList.RowPitch<servers.Items.Count)
     return "star:"+y/DashboardList.RowPitch;
   }
   return layout.Hit(point);
  }
  bool EnabledAction(string action) {
   if(closing) return false;
   if(action.StartsWith("nav-") || action.StartsWith("pref-")) return details.SettingsPage && NetworkSettingsNodes().Any(n=>n.Id==action && n.Enabled);
   if(action=="pin" || action=="compact" || action=="panel") return !dropdown;
   if(action=="panel-connect") return (Panel.Open || Panel.Compact) && connect.Enabled;
   if(action.StartsWith("star:")) return !dropdown && !details.SettingsPage && !busy && storageReady;
   if(action=="search" || action=="clear-search" || action=="favorites" || action=="sort") return !dropdown && !details.SettingsPage;
   if(action.StartsWith("theme-")) return section==SettingsSection.General && NetworkActionEnabled(action) && Array.IndexOf(NetworkSettingsLayout.ThemeActions,action)>=0;
   if(action.StartsWith("settings-") || action.StartsWith("diagnostics-")) return details.SettingsPage;
   if(action=="toggle-subscription" || action=="copy-subscription") return dropdown && details.Menu=="editor" && !busy && subscriptionInput!=null && subscriptionInput.Text.Length>0;
   if(IsNetworkAction(action)) return NetworkActionEnabled(action);
   if(details.SettingsPage && action!="back" && action!="close" && action!="min" && action!="max") return false;
   if(action=="profile-id" || action=="explain-id") return dropdown && details.Menu=="editor" && !busy;
   if(action=="delete" || action=="confirm-delete") return dropdown && !busy;
   if(action=="connect") return connect.Enabled;
   if(action=="add") return add.Enabled;
   if(action=="check") return check.Enabled;
   if(action=="refresh-profile") return storageReady && !dropdown && !busy && !closing && ProfileStore.Current(settings)!=null && !string.IsNullOrWhiteSpace(settings.Subscription);
   if(action=="settings") return true;
   if(action=="save") return dropdown && details.Menu=="editor" && !busy;
   if(action=="new" || action.StartsWith("profiles-") || action.StartsWith("profile:") || action.StartsWith("edit:")) {
    if(!dropdown || details.Menu!="profiles" || busy || !storageReady) return false;
    if(action.StartsWith("profile:") || action.StartsWith("edit:")) return true;
    return new ProfileMenuLayout(LayoutNow,details).Parts.Any(part=>part.Id==action && part.Enabled);
   }
   if(action=="import-file" || action=="import-text") return dropdown && details.Menu=="editor" && !busy;
   return true;
  }
  async void RunAction(string action) {
   if(!EnabledAction(action)) return;
   try {
    if(PanelAction(action)) return;
    if(action=="panel-connect") {
     if(Panel.Open) SetPanelOpen(false,details.KeyboardFocus);
     await Toggle();
    }
    else if(action=="connect") await Toggle();
    else if(action=="search") BeginSearch();
    else if(action=="clear-search") ClearSearch();
    else if(action=="favorites") { servers.FavoritesOnly=!servers.FavoritesOnly; RefreshRows(false); }
    else if(action=="sort") OpenSortMenu();
    else if(action=="add") ShowProfiles();
    else if(action=="profiles-all") ShowAllProfiles(details.Profiles.Current);
    else if(action=="profiles-back") BackToQuickProfiles();
    else if(action=="profiles-prev" || action=="profiles-next") ScrollProfiles((action=="profiles-next"?1:-1)*ProfilePicker.PageSize);
    else if(action=="settings") ShowSettings();
    else if(action=="back") BackToMain();
    else if(action.StartsWith("nav-")) SelectSection((SettingsSection)int.Parse(action.Substring(4)),details.KeyboardFocus);
    else if(action.StartsWith("pref-")) await PageAction(action);
    else if(action.StartsWith("settings-") || action.StartsWith("diagnostics-")) DiagnosticsAction(action);
    else if(IsNetworkAction(action)) await NetworkSettingsAction(action);
    else if(action=="delete") ConfirmDelete();
    else if(action=="confirm-delete") await DeleteProfile();
    else if(action.StartsWith("theme-")) {
     var theme=(ThemeMode)Array.IndexOf(NetworkSettingsLayout.ThemeActions,action);
     if(theme!=settings.Theme) { settings.Theme=theme; ApplyTheme(); Save(); NotifyAccess(); }
    }
    else if(action=="new") { if(settings.Profiles.Count>=ProfileStore.MaximumProfiles) { Error("Можно добавить до 24 профилей."); return; } ShowEditor(null); }
    else if(action.StartsWith("profile:") || action.StartsWith("edit:")) {
     int index; if(!int.TryParse(action.Substring(action.IndexOf(':')+1),out index) || index<0 || index>=settings.Profiles.Count) return;
     string id=settings.Profiles[index].Id;
     if(action.StartsWith("profile:") && id==settings.ActiveProfile) { HideSubscription(); return; }
     if(action.StartsWith("edit:")) { ShowEditor(id); }
     else await SelectProfile(settings.Profiles[index],name=>NoticeDialog.Confirm(this,"Сменить профиль?","VPN отключится. Выбрать профиль «"+name+"»?","Сменить",true));
    }
    else if(action=="profile-id") { details.SendId=!details.SendId; NotifyAccess(); Invalidate(); }
    else if(action=="explain-id") NoticeDialog.Info(this,"ID установки (HWID)",SubscriptionStatus.Disclosure);
    else if(action=="save") await AddSubscription();
    else if(action=="toggle-subscription") SetSubscriptionVisible(!details.SubscriptionVisible);
    else if(action=="copy-subscription") CopySubscription(text=>Clipboard.SetText(text,TextDataFormat.UnicodeText));
    else if(action=="import-file" || action=="import-text") await ShowLocalImport(action=="import-file");
    else if(action=="refresh-profile") await RefreshCurrentProfile();
    else if(action=="dismiss") { if(details.Menu=="delete") CancelDelete(); else HideSubscription(); }
    else if(action=="check") { if(checkCancel!=null) checkCancel.Cancel(); else OpenCheckMenu(Selected(),null); }
    else if(action=="close") Close();
    else if(action=="min") WindowState=FormWindowState.Minimized;
    else if(action=="max") WindowState=WindowState==FormWindowState.Maximized?FormWindowState.Normal:FormWindowState.Maximized;
   } catch(SafeException e) { if(!closing) Error(e.Message); } catch { if(!closing) Error("Не удалось выполнить действие."); }
  }
  async Task SelectProfile(SubscriptionProfile target,Func<string,bool> confirm) {
   if(connection!=null && !confirm(target.Name)) return;
   if(closing || busy || !dropdown || details.Menu!="profiles" || !settings.Profiles.Contains(target)) return;
   await PrepareProfileChange(); if(closing) return;
   ProfileStore.Switch(settings,target.Id); ResetSession(); checks.Clear(); HideSubscription(); Save(); FillServers();
  }
  async Task PrepareProfileChange() { busy=true; UpdateControls(); try { await Disconnect(); } finally { busy=false; if(!closing) UpdateControls(); } }
  void ResetSession() {
   lastProbe=null;tunnelLatency=null; Panel.Delay=""; details.RecoveryAttempt=0; verifyingRetry=false; latestAdvice="";
   meter.Reset(); ClearPanelAddress(); Panel.Down=Panel.Up="—"; details.Elapsed="00:00:00"; details.Upload=details.Download="—"; details.Speed=MetricText.Speed(null,null);
  }
  void RefreshSessionMetrics(out bool footerChanged,out bool speedChanged) {
   string elapsed=meter.Elapsed;
   string download=meter.Traffic.Available?MetricText.Bytes(meter.Traffic.Received):"—";
   string upload=meter.Traffic.Available?MetricText.Bytes(meter.Traffic.Sent):"—";
   string speed=MetricText.Speed(meter.Traffic.ReceivedPerSecond,meter.Traffic.SentPerSecond);
   Panel.Down=MetricText.Rate(meter.Traffic.ReceivedPerSecond)+" МБ/с";
   Panel.Up=MetricText.Rate(meter.Traffic.SentPerSecond)+" МБ/с";
   footerChanged=details.Elapsed!=elapsed || details.Download!=download || details.Upload!=upload;
   speedChanged=details.Speed!=speed;
   details.Elapsed=elapsed; details.Download=download; details.Upload=upload; details.Speed=speed;
  }
  protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); MaximizedBounds=Screen.FromControl(this).WorkingArea; }
  protected override void OnResizeBegin(EventArgs e) {
   base.OnResizeBegin(e); inSizeMove=true; scrollTimer.Stop();
  }
  protected override void OnResizeEnd(EventArgs e) {
   base.OnResizeEnd(e); inSizeMove=false;
   if(resizing) { resizing=false; UpdateWindowRegion(); Invalidate(); }
  }
  void UpdateWindowRegion() {
   var previous=Region;
   if(resizing || WindowState==FormWindowState.Maximized) {
    if(previous!=null) Region=null;
   } else if(Width>0 && Height>0) {
    using(var path=Dashboard.Round(new RectangleF(0,0,Width,Height),(Panel.Compact?WindowPanel.MiniRadius:Dashboard.WindowRadius)*scale)) Region=new Region(path);
   } else return;
   if(previous!=null) previous.Dispose();
  }
  protected override void OnResize(EventArgs e) {
   base.OnResize(e);
   if(details!=null && Panel.Compact) { UpdateWindowRegion(); Invalidate(); return; }
   if(servers!=null) { servers.Viewport=(int)LayoutNow.List.Height; servers.ScrollTo(servers.Scroll); }
   if(!resizing) { resizing=inSizeMove; UpdateWindowRegion(); }
   PositionInput(); PositionSearch(); PositionPageInput();UpdateDiagnosticsView(); Invalidate();
  }
  Rectangle BarPaintBounds { get { return new Rectangle(0,0,ClientSize.Width,(int)Math.Ceiling(52*scale)); } }
  Rectangle ConnectionPaintBounds { get { var r=RectangleF.Inflate(LayoutNow.ConnectCard,2,2); return Rectangle.Ceiling(new RectangleF(r.X*scale,r.Y*scale,r.Width*scale,r.Height*scale)); } }
  Rectangle FooterPaintBounds {
   get {
    var r=RectangleF.Inflate(LayoutNow.Footer,2,2);
    return Rectangle.FromLTRB((int)Math.Floor(r.Left*scale),(int)Math.Floor(r.Top*scale),(int)Math.Ceiling(r.Right*scale),(int)Math.Ceiling(r.Bottom*scale));
   }
  }
  Rectangle ServerPaintBounds {
   get {
    var r=LayoutNow.List;
    return Rectangle.FromLTRB((int)Math.Floor(r.Left*scale),(int)Math.Floor(r.Top*scale),(int)Math.Ceiling(r.Right*scale),(int)Math.Ceiling(r.Bottom*scale));
   }
  }
  protected override void OnPaintBackground(PaintEventArgs e) { }
  protected override void OnPaint(PaintEventArgs e) {
   PaintDashboard(e.Graphics,e.ClipRectangle);
  }
  void PaintDashboard(Graphics g,Rectangle clip) {
   var saved=g.Save(); g.ScaleTransform(scale,scale);
   var layout=LayoutNow;
   if(Panel.Compact) {
    Dashboard.DrawCompact(g,connect,state,headerOnline,hot,pressed,focus,details);
    g.Restore(saved);return;
   }
   servers.Viewport=(int)layout.List.Height; servers.ScrollTo(servers.Scroll);
   if(resizing) Dashboard.DrawLive(g,layout,servers,connect,add,check,state,headerOnline,hot,pressed,focus,WindowState==FormWindowState.Maximized,details);
   else if(!Panel.Overlay && !dropdown && BarPaintBounds.Contains(clip)) Dashboard.DrawWindowBar(g,layout,state,headerOnline,hot,pressed,focus,WindowState==FormWindowState.Maximized,details,true);
   else if(!Panel.Overlay && !dropdown && !details.SettingsPage && ConnectionPaintBounds.Contains(clip)) Dashboard.DrawConnection(g,layout,connect,state,headerOnline,hot,pressed,focus,details,true,servers.Current!=null);
   else if(!Panel.Overlay && !dropdown && !details.SettingsPage && ServerPaintBounds.Contains(clip)) Dashboard.DrawServerViewport(g,layout,servers,details.Theme);
   else if(!Panel.Overlay && !dropdown && !details.SettingsPage && FooterPaintBounds.Contains(clip)) Dashboard.DrawSessionFooter(g,layout,details,true);
   else Dashboard.Draw(g,layout,servers,connect,add,check,state,headerOnline,hot,pressed,focus,WindowState==FormWindowState.Maximized,details);
   g.Restore(saved);
  }
  protected override void OnMouseMove(MouseEventArgs e) {
   base.OnMouseMove(e); var point=Logical(e.Location); var layout=LayoutNow;
   if(dragging) { float thumb=Math.Max(24,layout.List.Height*layout.List.Height/Math.Max(1,servers.Items.Count*DashboardList.RowPitch)); servers.ScrollTo(dragScroll+(int)((point.Y-dragY)*servers.MaxScroll/Math.Max(1,layout.List.Height-thumb))); Invalidate(ServerPaintBounds); return; }
   string next=HitAction(point); int row=!Panel.Overlay && !Panel.Compact && !dropdown && !details.SettingsPage && layout.List.Contains(point)?(int)((point.Y-layout.List.Y+servers.Scroll)/DashboardList.RowPitch):-1;
   string tip=next=="refresh-profile"?"Обновить серверы профиля":(next=="check"?check.Text:(next=="settings"?"Настройки":(next.StartsWith("edit:")?"Редактировать профиль":(!dropdown && row>=0 && row<servers.Items.Count?ServerTooltip(servers.Items[row]):(!dropdown && !details.SettingsPage && layout.SelectedCard.Contains(point) && Selected()!=null?Selected().Name:"")))));
   if(details.SettingsPage && (next.StartsWith("pref-mark:") || next.StartsWith("pref-rule:"))) {
    var rowNode=NetworkSettingsNodes().FirstOrDefault(n=>n.Id==next);
    if(rowNode!=null) tip=rowNode.Description;
   }
   if(next=="toggle-subscription") tip=details.SubscriptionVisible?"Скрыть ссылку":"Показать ссылку";
   if(next=="copy-subscription") tip="Копировать ссылку";
   if(next=="add") tip=details.Profiles.Current<0?"Добавить профиль":"Профили подписок · "+details.ProfileName;
   if(details.Menu=="profiles" && next!="") {
    var part=new ProfileMenuLayout(layout,details).Parts.FirstOrDefault(p=>p.Id==next);
    if(part!=null) tip=next=="new" && !part.Enabled?"Достигнут лимит в 24 профиля":part.Name;
   }
   if(next=="search") tip="Поиск по названию, стране или протоколу (Ctrl+F)";
   if(next=="clear-search") tip="Очистить поиск";
   if(next=="favorites") tip=servers.FavoritesOnly?"Показать все серверы":"Показать только избранные";
   if(next=="sort") tip=DashboardList.OrderLabels[(int)servers.Order]+(servers.AvailableOnly?" · Только доступные":"");
   if(next.StartsWith("star:") && row>=0 && row<servers.Items.Count)
    tip=servers.Favorites.Contains(servers.Items[row])?"Убрать из избранного":"Добавить в избранное";
   if(Panel.Overlay || Panel.Compact || next=="pin" || next=="panel" || next=="compact") tip=PanelTip(next);
   if(tip!=tipText) { tipText=tip; nameTip.SetToolTip(this,tip.Length==0?null:tip); }
   if(next!=hot || row!=servers.Hover) { hot=next; servers.Hover=row; Cursor=next!="" || (row>=0 && servers.CanChoose)?Cursors.Hand:Cursors.Default; Invalidate(); }
  }
  protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); nameTip.Hide(this); hot=""; servers.Hover=-1; Invalidate(); }
  protected override void OnMouseDown(MouseEventArgs e) {
   scrollTimer.Stop();
   base.OnMouseDown(e);
   if(e.Button==MouseButtons.Right && RowMenu(e.Location)) return;
   if(e.Button!=MouseButtons.Left) return;
   var point=Logical(e.Location); var layout=LayoutNow;
   if(!layout.Search.Contains(point)) EndSearch();
   Focus(); details.KeyboardFocus=servers.KeyboardCursor=false;
   if(dropdown) {
    var panel=details.Menu=="profiles"?new ProfileMenuLayout(layout,details).Panel:layout.MenuRect(details.Menu);
    if(!panel.Contains(point)) { HideSubscription(); return; }
   }
   string action=HitAction(point);
   if(Panel.Overlay && action=="") {
    if(!Panel.Island(layout.Size.Width).Contains(point)) SetPanelOpen(false,false);
    return;
   }
   if(action.StartsWith("star:")) {
    if(EnabledAction(action)) { pressedStar=servers.Items[int.Parse(action.Substring(5))]; pressed=action; focus=3; Capture=true; }
    return;
   }
   if(action!="" && EnabledAction(action)) { pressed=action; focus=FocusId(action); Capture=true; Invalidate(); return; }
   if(!Panel.Compact && !Panel.Overlay && !dropdown && !details.SettingsPage && layout.List.Contains(point) && servers.Enabled) {
    focus=3;
    if(servers.MaxScroll>0 && point.X>=layout.List.Right-14) {
     float thumb=Math.Max(24,layout.List.Height*layout.List.Height/Math.Max(1,servers.Items.Count*DashboardList.RowPitch));
     float top=layout.List.Y+(layout.List.Height-thumb)*servers.Scroll/Math.Max(1,servers.MaxScroll);
     if(point.Y<top || point.Y>top+thumb) servers.ScrollTo((int)((point.Y-layout.List.Y-thumb/2)*servers.MaxScroll/Math.Max(1,layout.List.Height-thumb)));
     dragY=(int)point.Y; dragScroll=servers.Scroll; dragging=true; Capture=true;
    } else {
     int y=(int)(point.Y-layout.List.Y+servers.Scroll);
     if(y%DashboardList.RowPitch<DashboardList.RowHeight) servers.Choose(y/DashboardList.RowPitch);
    }
    Invalidate();
   }
  }
  protected override void OnMouseUp(MouseEventArgs e) {
   base.OnMouseUp(e); string action=pressed; var star=pressedStar; pressedStar=null; pressed=""; dragging=false; Capture=false; Invalidate();
   if(star!=null) {
    if(e.Button==MouseButtons.Left && HitAction(Logical(e.Location))==action && action.StartsWith("star:") && servers.Items[int.Parse(action.Substring(5))]==star) ToggleStar(star);
    return;
   }
   if(e.Button==MouseButtons.Left && action!="" && HitAction(Logical(e.Location))==action) RunAction(action);
  }
  protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); if(!Capture) { pressedStar=null; pressed=""; dragging=false; Invalidate(); } }
  protected override void OnMouseWheel(MouseEventArgs e) {
   if(Panel.Overlay || Panel.Compact) return;
   if(details.SettingsPage && !details.DiagnosticsPage) { ScrollPage(-Math.Sign(e.Delta)*2);return; }
   if(dropdown && details.Menu=="profiles") {
    if(details.Profiles.All) ScrollProfiles(-Math.Sign(e.Delta));
   } else if(!dropdown && !details.SettingsPage && servers.Enabled && !dragging) {
    int start=scrollTimer.Enabled?scrollTarget:servers.Scroll;
    scrollTarget=Math.Max(0,Math.Min(servers.MaxScroll,start-(int)Math.Round(e.Delta*.45)));
    if(settings.ReduceMotion) { servers.ScrollTo(scrollTarget);Invalidate(ServerPaintBounds); }
    else if(scrollTarget!=servers.Scroll) scrollTimer.Start();
   }
  }
  void AdvanceScroll() {
   if(closing || dropdown || details.SettingsPage || !servers.Enabled) { scrollTimer.Stop(); return; }
   scrollTarget=Math.Min(scrollTarget,servers.MaxScroll);
   int remaining=scrollTarget-servers.Scroll;
   if(remaining!=0) {
    int step=(int)Math.Ceiling(Math.Abs(remaining)*.3);
    servers.ScrollTo(servers.Scroll+Math.Sign(remaining)*step);
    servers.Hover=-1;
    Invalidate(ServerPaintBounds);
   }
   if(servers.Scroll==scrollTarget) scrollTimer.Stop();
  }
  static readonly Dictionary<string,int> PageFocus=new Dictionary<string,int>();
  internal static int FocusId(string action) {
   if(action.StartsWith("nav-")) return 200+int.Parse(action.Substring(4));
   if(action.StartsWith("pref-") || action.StartsWith("route-sites-") || action.StartsWith("route-apps-")) {
    lock(PageFocus) {int id;if(!PageFocus.TryGetValue(action,out id)) PageFocus.Add(action,id=1000+PageFocus.Count);return id;}
   }
   if(action=="panel") return WindowPanel.StatusFocus;
   if(action=="pin") return WindowPanel.PinFocus;
   if(action=="compact") return WindowPanel.SizeFocus;
   if(action=="panel-connect") return WindowPanel.PowerFocus;
   int journal=Array.IndexOf(DiagnosticsView.Actions,action);
   if(journal>=0) return 55+journal;
   if(action=="search") return 60; if(action=="favorites") return 61; if(action=="sort") return 62; if(action=="clear-search") return 63;
   if(action=="toggle-subscription") return 22; if(action=="copy-subscription") return 23;
   if(action=="import-file") return 20; if(action=="import-text") return 21;
   if(action=="launch-at-login") return 27; if(action=="connect-at-login") return 28;
   if(action=="subscription-options") return 75;
   if(action=="profile-id") return 76;
   if(action=="explain-id") return 77;
   if(action=="profiles-all") return 78;
   if(action=="profiles-back") return 79;
   if(action=="profiles-prev") return 80;
   if(action=="profiles-next") return 81;
   if(action=="compare-policy") return 74;
   if(action=="apply-policy") return 67;
   if(action=="auto-apps") return 68;
   if(action=="speedtest") return 69;
   if(action=="split-apps") return 38;
   if(action=="split-sites") return 39;
   if(action=="route-all") return 30; if(action=="route-include") return 31; if(action=="route-exclude") return 32; if(action=="app-add") return 33; if(action=="apps-prev") return 34; if(action=="apps-next") return 35; if(action=="kill") return 36; if(action=="network-recover") return 37; if(action.StartsWith("app-remove:")) { int i; return int.TryParse(action.Substring(11),out i)?400+i:-1; }
   if(action=="connect") return 0; if(action=="add") return 1; if(action=="check") return 2; if(action=="list") return 3;
   if(action=="settings-network") return 50; if(action=="settings-diagnostics") return 51; if(action=="diagnostics-copy") return 52; if(action=="diagnostics-clear") return 53; if(action=="diagnostics-report") return 54;
   if(action=="back") return 17; if(action=="delete") return 18; if(action=="confirm-delete") return 19; if(action=="refresh-profile") return 16; if(action=="url") return 9; if(action=="save") return 10; if(action=="dismiss") return 11; if(action=="settings") return 12; if(action=="name") return 13; if(action=="new") return 14;
   if(action.StartsWith("theme-")) return NetworkSettingsLayout.ThemeFocus+Array.IndexOf(NetworkSettingsLayout.ThemeActions,action);
   int index; if(action.StartsWith("profile:") && int.TryParse(action.Substring(8),out index)) return 100+index*2;
   if(action.StartsWith("edit:") && int.TryParse(action.Substring(5),out index)) return 101+index*2;
   return -1;
  }
  void FocusAction(string action,bool keyboard) {
   if(action!="search") EndSearch();
   focus=FocusId(action); details.KeyboardFocus=keyboard;
   servers.KeyboardCursor=action=="list" && keyboard;
   if(servers.KeyboardCursor) servers.MoveCursor(servers.CursorRow);
   if(action=="search") BeginSearch();
   else if(action=="url" && subscriptionInput!=null) subscriptionInput.Focus();
   else if(action=="diagnostics-report" && diagnosticsText!=null) diagnosticsText.Focus();
   else if(action=="name" && profileInput!=null) profileInput.Focus();
   else { ActiveControl=null; Focus(); }
   NotifyAccess(); Invalidate();
  }
  protected override bool ProcessCmdKey(ref Message msg,Keys keyData) {
   if(pageInput!=null && pageInput.Focused) {
    if(keyData==Keys.Escape || keyData==Keys.Enter || keyData==Keys.Tab) {
     EndPageInput(); FocusAction("pref-find",true);return true;
    }
    return base.ProcessCmdKey(ref msg,keyData);
   }
   if(details.SettingsPage && !Panel.Overlay && !Panel.Compact && PageKey(keyData)) return true;
   if(keyData==Keys.Escape && Panel.Open) { SetPanelOpen(false,true);return true; }
   if(keyData==Keys.Escape && Panel.Compact) { SetCompact(false);return true; }
   if(!Panel.Overlay && !Panel.Compact && BrowserKey(keyData)) return true;
   if(searchInput!=null && (keyData&Keys.KeyCode)!=Keys.Tab) return base.ProcessCmdKey(ref msg,keyData);
   if((keyData&(Keys.Alt|Keys.Control))!=0) return base.ProcessCmdKey(ref msg,keyData);
   Keys key=keyData&Keys.KeyCode;
   if(!dropdown && !Panel.Compact && !Panel.Overlay && !details.SettingsPage && focus==1 && key==Keys.Down && add.Enabled) {
    ShowProfiles();return true;
   }
   if(dropdown && details.Menu=="profiles" && ProfileKey(key)) return true;
   if(details.SettingsPage && details.DiagnosticsPage && focus>=55 && focus<=57 &&
      (key==Keys.Left || key==Keys.Right || key==Keys.Up || key==Keys.Down)) {
    string nextJournal=DiagnosticsView.NextJournal(focus,key);
    FocusAction(nextJournal,true); RunAction(nextJournal); return true;
   }
   int option=focus-NetworkSettingsLayout.ThemeFocus;
   var themes=NetworkSettingsLayout.ThemeActions;
   if(details.SettingsPage && !details.DiagnosticsPage && option>=0 && option<themes.Length &&
      (key==Keys.Left || key==Keys.Right || key==Keys.Up || key==Keys.Down)) {
    int step=key==Keys.Left || key==Keys.Up?-1:1;
    int target=(option+step+themes.Length)%themes.Length;
    string next=themes[target];
    if(EnabledAction(next)) { FocusAction(next,true); RunAction(next); }
    return true;
   }
   if(key==Keys.Escape && details.SettingsPage) { BackToMain(); return true; }
   if(key==Keys.Escape && dropdown && details.Menu=="delete") { CancelDelete(); return true; }
   if(key==Keys.Escape && dropdown) { HideSubscription(); FocusAction("add",true); return true; }
   if(key==Keys.Tab) {
    var actions=Nodes().Where(n=>n.Enabled && (n.Role==AccessibleRole.PushButton || n.Role==AccessibleRole.CheckButton || n.Role==AccessibleRole.List || n.Native!=null ||
     n.Role==AccessibleRole.RadioButton && (n.Id==themes[(int)settings.Theme] || n.Id==DiagnosticsView.SelectedJournal(details) || n.Id==RouteId))).Where(n=>dropdown?n.Popup:!n.Popup && n.Id!="min" && n.Id!="max" && n.Id!="close").ToList();
    if(actions.Count==0) return true;
    int current=actions.FindIndex(n=>FocusId(n.Id)==focus),step=(keyData&Keys.Shift)!=0?-1:1;
    int next=(current+step+actions.Count)%actions.Count; FocusAction(actions[next].Id,true); return true;
   }
   if(dropdown && details.Menu=="editor" && (subscriptionInput.Focused || profileInput.Focused || focus==9 || focus==13)) {
    if(key==Keys.Enter) { RunAction("save"); return true; } return base.ProcessCmdKey(ref msg,keyData);
   }
   if(key==Keys.Enter || key==Keys.Space) {
    var node=Nodes().FirstOrDefault(n=>FocusId(n.Id)==focus && n.Enabled && n.Role!=AccessibleRole.StaticText);
    if(node!=null && node.Id!="list") RunAction(node.Id); return true;
   }
   return base.ProcessCmdKey(ref msg,keyData);
  }
  protected override void WndProc(ref Message m) {
   if(m.Msg==0x218 && (m.WParam.ToInt32()==4 || m.WParam.ToInt32()==7 || m.WParam.ToInt32()==18))
    PowerEvent(m.WParam.ToInt32()==4);
   if(m.Msg==ShowMessage && ShowMessage!=0 && tray!=null) { ShowFromTray(); return; }
   if(m.Msg==TaskbarButtonCreated && TaskbarButtonCreated!=0) { taskbarButtonReady=true; RefreshTaskbarBadge(); }
   if(details!=null && Panel.Compact) {
    if(m.Msg==0xA3) { SetCompact(false); return; } // Double-click the drag area.
    if(m.Msg==0x112 && ((long)m.WParam&0xfff0)==0xf030) return;
   }
   if(m.Msg==0x84) {
    long raw=m.LParam.ToInt64(); var point=Logical(PointToClient(new Point((short)(raw&0xffff),(short)((raw>>16)&0xffff)))); float x=point.X,y=point.Y,w=ClientSize.Width/scale,h=ClientSize.Height/scale;
    if(details!=null && Panel.Compact) {
     m.Result=(IntPtr)(Panel.Hit(point,WindowPanel.MiniWidth)==""?2:1);return;
    }
    if(WindowState==FormWindowState.Normal) { int hit=0; if(y<7) hit=x<7?13:(x>w-8?14:12); else if(y>h-8) hit=x<7?16:(x>w-8?17:15); else if(x<7) hit=10; else if(x>w-8) hit=11; if(hit!=0) { m.Result=(IntPtr)hit; return; } }
    if(y>=0 && y<48 && x<w-144) {
     if(!dropdown && details!=null && (Panel.Hit(point,(int)w)!="" || (Panel.Overlay && Panel.Island((int)w).Contains(point)))) {
      m.Result=(IntPtr)1;return;
     }
     m.Result=(IntPtr)2;return;
    }
   }
   base.WndProc(ref m);
  }
  internal void ScrollPreview(int offset) { servers.ScrollTo(offset); Invalidate(); }
  sealed class Node {
   internal string Id,Name,Description; internal RectangleF Bounds; internal AccessibleRole Role; internal bool Enabled,Popup; internal Control Native;
   internal Server Target;
   internal bool Checked;
  }
  List<Node> Nodes() {
   var layout=LayoutNow; var nodes=new List<Node>();
   Action<string,string,RectangleF,AccessibleRole,bool,Control> append=(id,name,bounds,role,popup,native)=>nodes.Add(new Node { Id=id,Name=name,Bounds=bounds,Role=role,Popup=popup,Native=native,Enabled=(popup || !dropdown || id=="close" || id=="min" || id=="max") && (id=="list"?servers.Enabled:EnabledAction(id)) });
   if(Panel.Compact || Panel.Open) {
    PanelNodes(layout.Size.Width,append);
    if(Panel.Compact) return nodes;
   }
   if(details.SettingsPage || Panel.Open) {
    append("min","Свернуть",layout.Minimize,AccessibleRole.PushButton,false,null);
    append("max","Развернуть",layout.Maximize,AccessibleRole.PushButton,false,null);
    append("close","Закрыть",layout.Close,AccessibleRole.PushButton,false,null);
    if(Panel.Open) return nodes;
    PanelNodes(layout.Size.Width,append);
    append("back","Назад к серверам",layout.Back,AccessibleRole.PushButton,false,null);
    nodes.AddRange(NetworkSettingsNodes());
    append("page-title","Настройки",layout.SettingsPage,AccessibleRole.StaticText,false,null);
    return nodes;
   }
   append("connect",connect.Text,layout.Connect,AccessibleRole.PushButton,false,null);
   append("add",details.Profiles.Current<0?"Добавить профиль":"Профили подписок. "+details.ProfileName+". "+ProfilePicker.ServerCount(servers.Total),layout.Add,AccessibleRole.PushButton,false,null);
   append("check",check.Text,layout.Check,AccessibleRole.PushButton,false,null);
   append("search","Поиск по названию, стране или протоколу",layout.Search,AccessibleRole.PushButton,false,searchInput);
   if(servers.Query!="") append("clear-search","Очистить поиск",layout.ClearSearch,AccessibleRole.PushButton,false,null);
   append("favorites","Только избранные",layout.OnlyFavorites,AccessibleRole.CheckButton,false,null);
   append("sort","Сортировка. "+DashboardList.OrderLabels[(int)servers.Order]+(servers.AvailableOnly?". Только доступные":""),layout.Sort,AccessibleRole.PushButton,false,null);
   append("list","Список серверов",layout.List,AccessibleRole.List,false,null);
   append("min","Свернуть",layout.Minimize,AccessibleRole.PushButton,false,null);
   append("max","Развернуть",layout.Maximize,AccessibleRole.PushButton,false,null);
   append("close","Закрыть",layout.Close,AccessibleRole.PushButton,false,null);
   string selection=servers.Current==null?"":". "+servers.SelectionTitle+". "+Dashboard.ServerTitle(servers.Current);
   append("status",Dashboard.ConnectionText(state,headerOnline,details.RecoveryAttempt)+". "+details.ProtectionText+(headerOnline?". Скорость приёма и отправки: "+details.Speed:"")+selection,layout.ConnectCard,AccessibleRole.StaticText,false,null);
   append("stats","Профиль "+details.ProfileName+". Срок: "+MetricText.Expiry(settings.SubscriptionInfo)+". Использовано: "+MetricText.Usage(settings.SubscriptionInfo)+". Доступно: "+SubscriptionStatus.Remaining(settings.SubscriptionInfo)+". "+SubscriptionStatus.Duration(SubscriptionStatus.Days(settings.SubscriptionInfo,DateTimeOffset.UtcNow.ToUnixTimeSeconds()))+". "+MetricText.Updated(settings.SubscriptionInfo)+". Сеанс: "+details.Elapsed+". Получено: "+details.Download+". Отправлено: "+details.Upload,layout.Footer,AccessibleRole.StaticText,false,null);
   append("settings","Настройки",layout.Settings,AccessibleRole.PushButton,false,null);
   if(!dropdown) PanelNodes(layout.Size.Width,append);
   append("refresh-profile","Обновить серверы профиля",layout.RefreshProfile,AccessibleRole.PushButton,false,null);
   if(dropdown) {
    if(details.Menu=="editor") {
     append("name","Название профиля",layout.NameInput,AccessibleRole.Text,true,profileInput);
     append("url","Ссылка на сервер или подписку",layout.Input,AccessibleRole.Text,true,subscriptionInput);
     append("toggle-subscription",details.SubscriptionVisible?"Скрыть ссылку":"Показать ссылку",layout.SubscriptionEye,AccessibleRole.CheckButton,true,null);
     append("copy-subscription","Копировать ссылку",layout.SubscriptionCopy,AccessibleRole.PushButton,true,null);
     if(editingId!=null) append("delete","Удалить профиль",layout.Delete,AccessibleRole.PushButton,true,null);
     append("save","Сохранить профиль",layout.Submit,AccessibleRole.PushButton,true,null);
     append("import-file","Импорт из файла",layout.ImportFile,AccessibleRole.PushButton,true,null);
     append("import-text","Вставить текст подписки",layout.ImportText,AccessibleRole.PushButton,true,null);
     append("profile-id","Передавать ID установки (HWID)",layout.SendId,AccessibleRole.CheckButton,true,null);
     append("explain-id","Зачем провайдеру HWID",layout.ExplainId,AccessibleRole.PushButton,true,null);

    } else if(details.Menu=="delete") {
     append("confirm-delete","Подтвердить удаление профиля",layout.MenuSubmit(details.Menu),AccessibleRole.PushButton,true,null);
    } else if(details.Menu=="profiles") {
     var menu=new ProfileMenuLayout(layout,details);
     foreach(var part in menu.Parts) {
      var item=new Node { Id=part.Id,Name=part.Name,Bounds=part.Bounds,Role=AccessibleRole.PushButton,Popup=true,
       Enabled=part.Enabled && !closing && (!busy || part.Id=="dismiss"),
       Checked=part.Id=="profile:"+details.Profiles.Current };
      if(part.Id.StartsWith("profile:") && !item.Checked && details.NetworkSessionActive) item.Description="Смена профиля отключит VPN";
      nodes.Add(item);
     }
     return nodes;
    }
    append("dismiss","Закрыть меню",layout.MenuClose(details.Menu),AccessibleRole.PushButton,true,null);
   }
   return nodes;
  }
  protected override AccessibleObject CreateAccessibilityInstance() { return new CanvasAccessibility(this); }
  sealed class CanvasAccessibility : ControlAccessibleObject {
   readonly MainForm owner;
   internal CanvasAccessibility(MainForm form) : base(form) { owner=form; }
   public override int GetChildCount() { return owner.Nodes().Count; }
   public override AccessibleObject GetChild(int index) { var nodes=owner.Nodes(); if(index<0 || index>=nodes.Count) return null; return nodes[index].Native!=null?nodes[index].Native.AccessibilityObject:new CanvasItem(owner,nodes[index]); }
   public override AccessibleObject GetFocused() {
    var nodes=owner.Nodes(); var input=nodes.FirstOrDefault(n=>n.Native!=null && n.Native.Focused);
    if(input!=null) return input.Native.AccessibilityObject;
    if(!owner.ContainsFocus) return null;
    if(owner.focus==3 && owner.servers.CursorRow>=0) return new CanvasItem(owner,owner.ServerNode(owner.servers.CursorRow));
    var focused=nodes.FirstOrDefault(n=>FocusId(n.Id)==owner.focus); return focused==null?null:new CanvasItem(owner,focused);
   }
  }
  string CheckDescription(Server server) {
   ServerCheckResult result;
   return checks.TryGetValue(server,out result)?result.Description(DateTimeOffset.UtcNow):"Не проверен";
  }
  string ServerTooltip(Server server) { return server.Name+"\r\n"+CheckDescription(server); }
  Node ServerNode(int index) {
   var layout=LayoutNow;
   var server=servers.Items[index];
   return new Node { Id="server:"+index,Target=server,Name=Dashboard.ServerTitle(server),Description=CheckDescription(server)+(servers.Favorites.Contains(server)?". В избранном. Пробел снимает отметку.":". Пробел добавляет в избранное."),Role=AccessibleRole.ListItem,Enabled=servers.Enabled && servers.CanChoose && !dropdown && !details.SettingsPage,Bounds=RectangleF.Intersect(layout.List,new RectangleF(layout.List.X,layout.List.Y+index*DashboardList.RowPitch-servers.Scroll,layout.List.Width,DashboardList.RowHeight)) };
  }
  sealed class CanvasItem : AccessibleObject {
   readonly MainForm owner; readonly Node node;
   internal CanvasItem(MainForm form,Node item) { owner=form; node=item; }
   Node Current { get {
    if(node.Target!=null) {
     int index=owner.servers.Items.IndexOf(node.Target);
     return index>=0?owner.ServerNode(index):new Node { Id=node.Id,Name=node.Name,Role=node.Role,Target=node.Target };
    }
    return owner.Nodes().FirstOrDefault(n=>n.Id==node.Id)??new Node { Id=node.Id,Name="",Bounds=RectangleF.Empty,Role=node.Role,Enabled=false };
   } }
   public override string Name { get { return Current.Name; } set {} }
   public override string Description { get { return Current.Description; } }
   public override AccessibleRole Role { get { return Current.Role; } }
   public override Rectangle Bounds { get { var r=Current.Bounds; return owner.RectangleToScreen(Rectangle.Round(new RectangleF(r.X*owner.scale,r.Y*owner.scale,r.Width*owner.scale,r.Height*owner.scale))); } }
   public override AccessibleStates State { get {
    var current=Current;
    if(current.Role==AccessibleRole.StaticText) return AccessibleStates.ReadOnly;
    var state=current.Enabled?AccessibleStates.Focusable:AccessibleStates.Unavailable;
    if(node.Id==NetworkSettingsLayout.ThemeActions[(int)owner.settings.Theme]) state|=AccessibleStates.Checked;
    if(current.Checked) state|=AccessibleStates.Checked;
    if(node.Id=="pin" && owner.Panel.Pinned) state|=AccessibleStates.Checked;
    if(node.Id=="panel") state|=owner.Panel.Open?AccessibleStates.Expanded:AccessibleStates.Collapsed;
    if(node.Id=="add" && owner.details.Profiles.Current>=0) state|=owner.details.Menu=="profiles"?AccessibleStates.Expanded:AccessibleStates.Collapsed;
    if(node.Id=="favorites" && owner.servers.FavoritesOnly) state|=AccessibleStates.Checked;
    if(node.Id=="toggle-subscription" && owner.details.SubscriptionVisible) state|=AccessibleStates.Checked;
    if(node.Id=="launch-at-login" && owner.details.LaunchAtLogin) state|=AccessibleStates.Checked;
    if(node.Id=="connect-at-login" && owner.settings.ConnectAtLogin) state|=AccessibleStates.Checked;
    if(node.Id=="profile-id" && owner.details.SendId) state|=AccessibleStates.Checked;
    if(node.Id=="kill" && owner.settings.Network.KillSwitch) state|=AccessibleStates.Checked;
    if(node.Id==DiagnosticsView.SelectedJournal(owner.details)) state|=AccessibleStates.Checked;
    if(node.Id.StartsWith("route-") && node.Id.Substring(6)==owner.settings.Network.Mode) state|=AccessibleStates.Checked;
    if(node.Id==(owner.browseSites?"split-sites":"split-apps")) state|=AccessibleStates.Checked;
    if(owner.ContainsFocus && FocusId(node.Id)==owner.focus) state|=AccessibleStates.Focused;
    if(node.Target!=null) {
     int index=owner.servers.Items.IndexOf(node.Target); state|=AccessibleStates.Selectable;
     if(index>=0 && index==owner.servers.Selected) state|=AccessibleStates.Selected;
     if(index>=0 && index==owner.servers.CursorRow && owner.focus==3 && owner.ContainsFocus) state|=AccessibleStates.Focused;
     if(current.Bounds.IsEmpty) state|=AccessibleStates.Offscreen;
    }
    return state;
   } }
   public override int GetChildCount() { return node.Id=="list"?owner.servers.Items.Count:0; }
   public override AccessibleObject GetChild(int index) { return node.Id=="list" && index>=0 && index<owner.servers.Items.Count?new CanvasItem(owner,owner.ServerNode(index)):null; }
   public override AccessibleObject GetSelected() { return node.Id=="list" && owner.servers.Selected>=0?new CanvasItem(owner,owner.ServerNode(owner.servers.Selected)):null; }
   public override string DefaultAction { get { return node.Role==AccessibleRole.StaticText?"":"Нажать"; } }
   public override void DoDefaultAction() {
    if(owner.IsDisposed || !owner.IsHandleCreated || !Current.Enabled || Current.Role==AccessibleRole.StaticText) return;
    owner.BeginInvoke((Action)(()=>{ if(!Current.Enabled) return; if(node.Target!=null) owner.servers.Choose(owner.servers.Items.IndexOf(node.Target)); else if(node.Id=="list") owner.FocusAction(node.Id,true); else owner.RunAction(node.Id); }));
   }
  }
  void Error(string text) { log.Add(text); NoticeDialog.Info(this,"doomraVPN",text,true); }
  Task<bool> QueueSave() {
   try {
    // Never let a timer or shutdown overwrite an in-flight profile commit with the old list.
    if(profileWrite!=null) return profileWrite;
    if(transient) { ProfileStore.Capture(settings); settingsDirty=false; return Task.FromResult(true); }
    if(!storageReady) return Task.FromResult(false);
    var snapshot=Storage.Snapshot(settings);
    settingsDirty=false; lastSettingsSave=tickClock.ElapsedMilliseconds;
    return settingsWriter.Queue(snapshot);
   } catch { settingsDirty=true; return Task.FromResult(false); }
  }
  void Save() { ObserveSave(QueueSave()); }
  async void ObserveSave(Task<bool> pending) {
   bool saved=await pending;
   if(saved) { storageSaveFailed=false; return; }
   settingsDirty=true;
   if(storageSaveFailed || !storageReady || closing || IsDisposed || Disposing) return;
   storageSaveFailed=true;
   Error(settingsWriter!=null && settingsWriter.TooLarge?new ProfileSizeException().Message:"Не удалось сохранить защищённые настройки. Изменения остаются в памяти. Проверьте доступ к диску и повторите действие.");
  }
  async Task<bool> SaveDurablyAsync() {
   bool saved=await QueueSave();
   if(saved) storageSaveFailed=false;
   else { settingsDirty=true; storageSaveFailed=true; }
   return saved;
  }
  Server Selected() { return settings.Selected>=0 && settings.Selected<settings.Servers.Count?settings.Servers[settings.Selected]:null; }
  void NotifyAccess() { if(IsHandleCreated) { AccessibilityNotifyClients(AccessibleEvents.Focus,-1); AccessibilityNotifyClients(AccessibleEvents.Selection,-1); } }
  protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); NotifyAccess(); }
  void UpdateControls() {
   details.Network=settings.Network; details.NetworkEditAllowed=!busy && !closing && storageReady; details.NetworkSessionActive=connection!=null;
   details.PolicyChanged=activeNetwork!=null && !activeNetwork.SameRules(settings.Network);
   details.Applied=activeNetwork;
   details.CanApply=details.PolicyChanged && !settings.Network.NeedsSelection && !busy && !closing && applying==null &&
    connection!=null && !connection.Cancelled && !awaitingSwitch && (state=="CONNECTED" || state=="WAITING_NETWORK" || state=="CHECKING" || state=="BLOCKED");
   details.ProtectionStatus=details.Leftover?"Проверьте Kill Switch":connection==null?
    (settings.Network.KillSwitch?"Kill Switch при подключении":"Kill Switch выключен"):
    !policyKnown?"Проверяем Kill Switch":protectedNow?"Kill Switch включён":"Kill Switch выключен";
   details.ProtectionText=(activeNetwork==null?"При подключении  ·  ":"")+(activeNetwork??settings.Network).Summary+
    (details.PolicyChanged?"  ·  Изменения отложены":"");
   details.Installed=installed; details.LaunchAtLogin=launchAtLogin; details.ConnectAtLogin=settings.ConnectAtLogin;
   bool wasOnline=headerOnline; headerOnline=UiState.IsOnline(state,connection!=null,connection!=null&&connection.Cancelled,closing);
   UpdatePanel(); UpdateTunnel();
   if(headerOnline!=wasOnline) RefreshConnectionBadge();
   bool measuring=headerOnline || (state=="CHECKING" && meter.Active && connection!=null && !connection.Cancelled && !closing);
   if(meter.Active!=measuring) {
    if(meter.Active) meter.Poll();
    meter.SetActive(measuring);
    if(measuring) { meter.Poll(); lastPoll=tickClock.ElapsedMilliseconds; }
    bool footerChanged,speedChanged;
    RefreshSessionMetrics(out footerChanged,out speedChanged);
   }
   details.Subscription=settings.SubscriptionInfo; var currentProfile=ProfileStore.Current(settings); details.ProfileName=currentProfile==null?"Нет профиля":currentProfile.Name;
   details.DirectProfile=currentProfile!=null && currentProfile.DirectUrl.Length>0;
   details.LocalProfile=currentProfile!=null && currentProfile.LocalImport;
   details.Profiles.Update(settings);
   details.NoServers=settings.Servers.Count==0;
   details.CheckingSubscription=startupCancel!=null && startupProfile==settings.ActiveProfile;
   details.SubscriptionIssue=!details.CheckingSubscription && refreshIssues.ContainsKey(settings.ActiveProfile);
   details.CanRefresh=EnabledAction("refresh-profile");
   add.Enabled=storageReady && !busy && !closing; check.Enabled=!closing && (checkCancel!=null || (!busy && settings.Servers.Count>0));
   servers.Enabled=(!busy || checkCancel!=null) && !closing;
   bool canDisconnect=state=="WAITING_NETWORK" || state=="CONNECTED" || state=="CHECKING" || state=="BLOCKED";
   servers.CanChoose=!busy && (connection==null || (!connection.Cancelled && canDisconnect));
   connect.Enabled=!initializing && (!busy || (downloading && connection!=null && !connection.Cancelled)) && !closing &&
    (Selected()!=null || connection!=null || settings.Network.NeedsSelection);
   connect.Text=connection==null?"Подключить":canDisconnect?"Отключить":"Отменить";
   if(connection==null && settings.Network.NeedsSelection) connect.Text="Настроить VPN";
   RefreshTrayStatus();
   if(IsHandleCreated) AccessibilityNotifyClients(AccessibleEvents.StateChange,-1); Invalidate();
  }
  void SelectServer(int index) {
   if(loading) return;
   long selectedAt=tickClock.ElapsedMilliseconds;
   var selected=servers.Items[index];
   int original=settings.Servers.IndexOf(selected);
   if(original<0) { servers.SetCurrent(Selected()); return; }
   if(connection!=null) {
    try { connection.SwitchServer(selected); }
    catch(Exception e) {
     servers.SetCurrent(Selected());
     Error(e is SafeException?e.Message:"Не удалось отправить команду смены сервера.");
     return;
    }
    appControl.Manual();
    awaitingSwitch=true;
    log.History.End(true,DateTime.Now,selectedAt);
    connectionTiming.Begin(selectedAt,true);
    state="SWITCHING";
    ResetSession();
   }
   settings.Selected=original; Save(); UpdateControls(); NotifyAccess();
  }
  void UpdateTunnel() {
   details.Tunnel=settings.ReduceMotion || closing || (connection!=null && connection.Cancelled)
    ?default(TunnelFrame):details.Tunnel.Advance(verifyingRetry?"VERIFYING":state,headerOnline,tickClock.Elapsed.TotalSeconds);
   Panel.Tick(tickClock.Elapsed.TotalSeconds+(settings.ReduceMotion?1:0));
   int interval=(details.Tunnel.Active || Panel.Animating) && Visible && WindowState!=FormWindowState.Minimized?25:250;
   if(uiTimer.Interval!=interval) uiTimer.Interval=interval;
  }
  void LoadSavedChecks(List<Server> favorites=null) {
   checks.Clear(); quality.Clear();
   var profile=ProfileStore.Current(settings);
   if(profile==null) return;
   var keys=favorites==null?null:new HashSet<string>(profile.Favorites);
   if(profile.Checks.Count==0 && (keys==null || keys.Count==0)) return;
   foreach(var server in settings.Servers) {
    string key=server.CheckKey();
    if(keys!=null && keys.Contains(key)) favorites.Add(server);
    SavedServerCheck saved;
    if(profile.Checks.TryGetValue(key,out saved) && saved!=null) {
     quality[server]=saved;
     var result=saved.Read();
     if(result!=null) checks[server]=result;
    }
   }
  }
  void RecordServerCheck(Server server,ServerCheckResult result) {
   checks[server]=result;
   var profile=ProfileStore.Current(settings);
   if(profile!=null && result.CheckedAt.HasValue) {
    EvidenceFor(profile,server).Record(result);
    settingsDirty=true;
   }
  }
  void FillServers() {
   scrollTimer.Stop(); loading=true;
   var favorites=new List<Server>();
   LoadSavedChecks(favorites); BindBrowser(true,favorites);
   loading=false; UpdateControls();
  }
  Task AddSubscription() { return SaveProfile(); }
  async Task SaveProfile() {
   if(busy || closing || subscriptionInput==null || profileInput==null) return;
   string address=subscriptionInput.Text.Trim(),name;
   try { name=ProfileStore.CleanName(profileInput.Text); } catch(SafeException e) { details.Notice=e.Message; profileInput.Focus(); Invalidate(); return; }
   string targetId=editingId; var existing=settings.Profiles.FirstOrDefault(p=>p.Id==targetId);
   if(existing!=null && existing.SourceUrl==address && (address.Length>0 || existing.LocalImport)) { ProfileStore.Rename(settings,targetId,name); existing.SendDeviceId=details.SendId;
    Save(); HideSubscription(); UpdateControls(); return; }
   int separator=address.IndexOf("://",StringComparison.Ordinal);
   string scheme=separator>0?address.Substring(0,separator).ToLowerInvariant():"";
   if(new[]{"vless","vmess","trojan","ss","hysteria2","hy2","tuic","anytls"}.Contains(scheme)) {
    Server server;
    try { server=Subscriptions.ParseDirectServer(address); }
    catch(SafeException e) { details.Notice=e.Message; subscriptionInput.Focus(); Invalidate(); return; }
    await CommitImport(targetId,name,new List<Server>{server},address);
    return;
   }
   Uri uri;
   if(scheme!="https" || !Uri.TryCreate(address,UriKind.Absolute,out uri) || uri.UserInfo!="" || uri.Fragment!="") {
    details.Notice="Введите ссылку на сервер или HTTPS-подписку"; subscriptionInput.Focus(); Invalidate(); return;
   }
   await DownloadProfile(targetId,name,address,details.SendId);
  }
  async Task ShowLocalImport(bool fromFile) {
   SetSubscriptionVisible(false);
   if(profileInput==null || busy || closing) return;
   using(var dialog=new LocalImportDialog(profileInput.Text,connection!=null)) {
    if(fromFile && !dialog.ChooseFile()) return;
    if(dialog.ShowDialog(this)==DialogResult.OK) await ApplyLocalImport(dialog.ProfileName,dialog.Result);
   }
  }
  async Task ApplyLocalImport(string name,ImportResult imported) {
   if(busy || closing || imported==null || imported.Servers.Count==0) return;
   string clean=ProfileStore.CleanName(name),targetId=editingId;
   // Reject limits before changing an active connection or the saved profile.
   var existing=settings.Profiles.FirstOrDefault(p=>p.Id==targetId);
   if((targetId!=null && existing==null) || (existing==null && settings.Profiles.Count>=ProfileStore.MaximumProfiles)) throw new SafeException("Невозможно добавить профиль: проверьте список профилей и ограничение 24 профиля.");
   if(settings.Profiles.Where(p=>p!=existing).Sum(p=>(long)p.Servers.Count)+imported.Servers.Count>ProfileStore.MaximumServers) throw new SafeException("Слишком много серверов во всех профилях.");
   foreach(var server in imported.Servers) Subscriptions.Validate(server);
   await CommitImport(targetId,clean,imported.Servers,"");
  }
  Task RefreshCurrentProfile() {
   var profile=ProfileStore.Current(settings);
   if(!EnabledAction("refresh-profile") || profile==null) return Task.FromResult(0);
   return DownloadProfile(profile.Id,profile.Name,profile.Subscription);
  }
  Task CheckAll() { return CheckGroup(CheckScope.Profile,null); }
  async Task CheckGroup(CheckScope scope,Server target) {
   if(!CanCheck) return;
   var snapshot=servers.Targets(scope,target);
   if(snapshot.Count==0) return;
   var original=new Dictionary<Server,int>();
   for(int i=0;i<settings.Servers.Count;i++) original[settings.Servers[i]]=i+1;
   var previous=new Dictionary<Server,ServerCheckResult>(checks);
   busy=true; checkCancel=new CancellationTokenSource();
   var durations=new System.Diagnostics.Stopwatch[snapshot.Count]; int completed=0; check.Text="Стоп · 0/"+snapshot.Count; UpdateControls();
   try {
    checking=ServerCheckBatch.Run(snapshot,(index,result)=>{
     RecordServerCheck(snapshot[index],result);
     if(!result.CheckedAt.HasValue) durations[index]=System.Diagnostics.Stopwatch.StartNew();
     log.AddCheck("Сервер #"+original[snapshot[index]]+" · "+result.Text+(result.LatencyMilliseconds.HasValue?" · задержка "+result.LatencyLabel:"")+" · LOCAL_PROXY"+(result.CheckedAt.HasValue && durations[index]!=null?" · всего "+durations[index].ElapsedMilliseconds+" мс":""));
     if(result.CheckedAt.HasValue) {
      completed++;
     }
     check.Text="Стоп · "+completed+"/"+snapshot.Count;
     if(!closing) Invalidate(ServerPaintBounds);
    },checkCancel.Token);
    await checking;
   } catch(OperationCanceledException) {
    log.AddCheck("Проверка остановлена. Завершено "+completed+" из "+snapshot.Count+".");
   } catch {
    const string message="Не удалось завершить проверку серверов.";
    log.AddCheck(message);
    if(!closing) NoticeDialog.Info(this,"Проверка серверов",message,true);
   }
   finally {
    RestoreUnfinished(snapshot,previous,checks);
    if(completed>0 && storageReady) Save();
    checkCancel.Dispose(); checkCancel=null; checking=null; busy=false;
    if(!closing && servers.UsesChecks) RefreshRows(true);
    if(!closing) { check.Text="Проверки и рекомендация"; UpdateControls(); }
   }
  }
  Task Toggle() { return ToggleSession(false); }
  async Task ToggleSession(bool automatic) {
   if(initializing || (toolsOpen && !(downloading && connection!=null)) || sleeping) return;
   if(!automatic) appControl.Manual();
   long requestedAt=tickClock.ElapsedMilliseconds;
   if(connection!=null) { await Disconnect(); return; }
   if(busy || closing) return;
   if(details.Leftover) { OpenRecovery(); return; }
   if(settings.Network.NeedsSelection) {
    if(!Visible && tray!=null) ShowFromTray();
    details.DiagnosticsPage=false; ShowSettings(); SelectSection(SettingsSection.Routing);FocusAction("app-add",true);
    return;
   }
   if(Selected()==null) return;
   connectionTiming.Begin(requestedAt,false);
   log.History.Begin(); sessionEvidence.Reset();
   activeNetwork=settings.Network.Snapshot();
   policyKnown=protectedNow=false; powerPending=0;
   HideSubscription(); ResetSession();
   log.Add("Подключение сервера #"+(settings.Selected+1)+"; режим="+settings.Network.Mode+"; по сайтам="+settings.Network.ByDomain+"; Kill Switch="+settings.Network.KillSwitch+".");
   var current=new Connection(); connection=current; if(automatic) appControl.Own(current); state="CONNECTING"; UpdateControls();
   current.Status+=value=>ReceiveConnectionStatus(current,value);
   try { session=current.Start(Selected(),settings.AutoReconnect,activeNetwork); await session; }
   catch(Exception e) {
    if(!current.Cancelled && !closing) {
     state=SessionFault.Code(e,"ERROR_WORKER"); log.Add("Состояние: "+state);
     log.History.Observe(ConnectionEvent.Parse(state),DateTime.Now,tickClock.ElapsedMilliseconds);
     ResetSession(); UpdateControls();
     Error(e is SafeException?e.Message:"Не удалось запустить подключение.");
    }
   }
   finally { current.Dispose(); if(connection==current) { connection=null; activeNetwork=applying=null; powerPending=0; } session=null; awaitingSwitch=false; state="STOPPED"; ResetSession(); log.Add("Сеанс завершён."); if(!closing) { UpdateControls(); if(!transient && File.Exists(ProtectionMarker)) InspectAfterStop(); } }
  }
  internal void ReceiveConnectionStatus(Connection current,string value) {
   long received=tickClock.ElapsedMilliseconds;
   DateTime time=DateTime.Now;
   if(IsDisposed || Disposing) return;
   if(value=="POWER_OK") {
    Action acknowledge=()=> { if(connection==current && powerPending>0) powerPending--; };
    if(!InvokeRequired) acknowledge(); else try { BeginInvoke(acknowledge); } catch(InvalidOperationException) {}
    return;
   }
   var item=ConnectionEvent.Parse(value);
   Action handleStatus=()=>ApplyConnectionStatus(current,item,time,received);
   // Service startup and shutdown can finish on the UI thread before a posted event runs.
   if(!InvokeRequired) handleStatus();
   else try { BeginInvoke(handleStatus); } catch(InvalidOperationException) {}
  }
  void ApplyConnectionStatus(Connection current,ConnectionEvent item,DateTime time,long received) {
   if(connection!=current) return;
   string category=item.Category;
   if(category=="STOPPED" && current.Cancelled) MarkProtection(false);
   if((closing || current.Cancelled) && !item.Terminal) return;
   if((sleeping || powerPending>0) && (category=="CONNECTED" || item.Code=="PROBE_OK")) return;
   // The old core can still finish a probe while the SWITCH command is in flight.
   if(awaitingSwitch && category!="SWITCHING" && !item.Terminal) return;
   if(category=="POLICY_ON" || category=="POLICY_OFF") {
    if(applying!=null) { activeNetwork=applying; applying=null; }
    inspectedProtection=null;policyKnown=true; protectedNow=category=="POLICY_ON";
    MarkProtection(protectedNow); UpdateControls(); return;
   }
   if(category=="BLOCKED") applying=null;
   if(!closing && !current.Cancelled) {
    log.History.Observe(item,time,received);
    if(!item.IsDiagnostic) ObserveServer(category,time);
   }
   if(item.IsDiagnostic) {
    if(item.Code=="KILL_SWITCH_BLOCK") lastBlock=time;
    if(item.Code=="IPC_READY" && activeNetwork!=null && activeNetwork.KillSwitch) MarkProtection(true);
    log.AddEvent(item);
    string advice=SessionFault.Advice(item.Code);
    if(advice!="") latestAdvice=advice;
    if(item.Code=="PROBE_OK") {
     lastProbe=time;tunnelLatency=item.TunnelLatency; latestAdvice="";
     if(headerOnline) { UpdatePanel(); UpdateTunnel(); Invalidate(Panel.Overlay || Panel.Compact?ClientRectangle:BarPaintBounds); }
    }
    UpdateDiagnosticsView();
    return;
   }
   log.Add("Состояние: "+category+item.ExitSuffix+(item.RetryNumber>0?" · попытка "+item.RetryNumber:""));
   if(closing || current.Cancelled) {
    if(category.StartsWith("ERROR_")) log.Add(FailureMessage(category));
    return;
   }
   string timing=connectionTiming.Observe(category,received);
   if(timing!="") log.Add(timing);
   awaitingSwitch=false;
   verifyingRetry=category=="VERIFYING" && details.RecoveryAttempt>0;
   state=verifyingRetry?"RETRYING":category;
   if(state!="CONNECTED") tunnelLatency=null;
   if(!verifyingRetry) details.RecoveryAttempt=state=="RETRYING"?Math.Max(1,item.RetryNumber):0;
   string recommendation=state=="BLOCKED" || state=="ERROR_NETWORK"?latestAdvice:"";
   if(item.Terminal || state=="SWITCHING") ResetSession();
   UpdateControls();
   if(state=="BLOCKED") Error("Соединение потеряно. Kill Switch блокирует "+((activeNetwork??settings.Network).ByDomain?"весь интернет.":"трафик приложений, назначенных VPN.")+" Нажмите «Отключить», чтобы вернуть обычный интернет."+recommendation);
   if(state.StartsWith("ERROR") && !current.Cancelled) Error(FailureMessage(state)+item.ExitSuffix+recommendation);
  }
  Task Disconnect() { return EndConnection(false); }
  async Task EndConnection(bool automatic) {
   if(connection==null) return;
   if(!connection.Cancelled) {
    appControl.Manual();
    if(automatic) log.History.AppClosed(DateTime.Now); else log.History.End(false,DateTime.Now,tickClock.ElapsedMilliseconds);
    log.Add("Запрошено отключение."); state="STOPPING"; connection.Stop(automatic); ResetSession();
    UpdateControls(); connect.Enabled=false; connect.Text="Отключение…";
   }
   try { if(session!=null) await session; } catch {}
  }
  static string FailureMessage(string state) { return SessionFault.MainMessage(state); }
 }
}
