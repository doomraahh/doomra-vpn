using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Luna {
 internal sealed class VpnTrayRenderer : ToolStripRenderer {
  internal const int HeaderTextLeft=22,HeaderTextRight=10;
  internal ThemeMode Theme;
  internal bool Online,Checking;
  bool Light { get { return Theme==ThemeMode.Light; } }
  internal ToolStripLabel Header;
  Color Text { get { return Light?LightPalette.Text:Palette.Gray(238); } }
  Color Muted { get { return Light?LightPalette.Muted:Palette.Gray(167); } }
  Color Border { get { return Light?LightPalette.Border:Palette.Gray(66); } }
  protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) {
   e.Graphics.Clear(Light?LightPalette.Surface:Palette.Gray(26));
  }
  protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) {
   using(var pen=new Pen(Border)) e.Graphics.DrawRectangle(pen,0,0,e.ToolStrip.Width-1,e.ToolStrip.Height-1);
  }
  protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e) {
   if(!e.Item.Enabled || !e.Item.Selected) return;
   var saved=e.Graphics.Save();
   e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
   var r=new RectangleF(3,1,e.Item.Width-6,e.Item.Height-2);
   Dashboard.Fill(e.Graphics,r,
    Light?LightPalette.Selection:Color.FromArgb(200,59,59,59),7);
   e.Graphics.Restore(saved);
  }
  protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e) {
   using(var pen=new Pen(Border)) e.Graphics.DrawLine(pen,10,e.Item.Height/2,e.Item.Width-10,e.Item.Height/2);
  }
  protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e) {
   Dashboard.Icon(e.Graphics,e.ImageRectangle,"tick",Text);
  }
  protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e) {
   e.ArrowColor=Text; base.OnRenderArrow(e);
  }
  protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) {
   bool header=e.Item==Header;
   e.TextColor=header || !e.Item.Enabled?Muted:Text;
   if(header) {
    var saved=e.Graphics.Save();
    e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
    using(var dot=new SolidBrush(Online?(Light?LightPalette.Available:Color.FromArgb(104,200,135)):Checking?Palette.CheckingColor(Light):Muted))
     e.Graphics.FillEllipse(dot,9,(e.Item.Height-6)/2f,6,6);
    e.Graphics.Restore(saved);
    var text=new Rectangle(HeaderTextLeft,0,e.Item.Width-HeaderTextLeft-HeaderTextRight,e.Item.Height);
    TextRenderer.DrawText(e.Graphics,e.Text,e.TextFont,text,e.TextColor,
     TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis);
    return;
   }
   base.OnRenderItemText(e);
  }
 }

 internal static class LoginStartup {
  const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
  const string Name="doomra VPN";
  internal static string Command { get { return "\""+Assembly.GetExecutingAssembly().Location+"\" --autostart"; } }
  internal static bool Enabled {
   get {
    using(var key=Registry.CurrentUser.OpenSubKey(RunKey))
     return key!=null && string.Equals(key.GetValue(Name) as string,Command,StringComparison.OrdinalIgnoreCase);
   }
  }
  internal static void Set(bool enabled) {
   using(var key=Registry.CurrentUser.CreateSubKey(RunKey)) {
    if(enabled) key.SetValue(Name,Command);
    else if(string.Equals(key.GetValue(Name) as string,Command,StringComparison.OrdinalIgnoreCase)) key.DeleteValue(Name,false);
   }
  }
  internal static void RemoveFor(string sid) {
   using(var key=Registry.Users.OpenSubKey(sid+"\\"+RunKey,true))
    if(key!=null && string.Equals(key.GetValue(Name) as string,Command,StringComparison.OrdinalIgnoreCase)) key.DeleteValue(Name,false);
  }
 }

 public sealed partial class MainForm {
  static readonly int ShowMessage=RegisterWindowMessage("doomraVPN.Show.v1");
  static readonly int TaskbarButtonCreated=RegisterWindowMessage("TaskbarButtonCreated");
  NotifyIcon tray;
  ContextMenuStrip trayMenu;
  Action updateTrayHeader;
  Icon connectedTrayIcon,taskbarBadge;
  bool taskbarButtonReady;
  bool exitRequested,installed,launchAtLogin;

  internal static void RequestShow() { if(ShowMessage!=0) PostMessage(new IntPtr(0xffff),ShowMessage,IntPtr.Zero,IntPtr.Zero); }
  void InitializeTray(bool atLogin) {
   installed=VpnService.IsInstalled;
   launchAtLogin=installed && LoginStartup.Enabled;
   UpdateControls();
   trayMenu=CreateTrayMenu();
   tray=new NotifyIcon { Text="VPN",Icon=Icon,ContextMenuStrip=trayMenu,Visible=true };
   tray.DoubleClick+=delegate { ShowFromTray(); };
   initializing=true; UpdateControls();
   Shown+=async delegate {
    if((atLogin && installed || settings.StartHidden) && storageReady) Hide();
    try { await CheckProtection(); } finally {initializing=false; if(!closing && !IsDisposed) UpdateControls();}
    if(closing || IsDisposed || details.Leftover) return;
    var startup=CheckStartupSubscription(Subscriptions.DownloadDetails);
    if(!atLogin || !installed || connection!=null) {await startup;return;}
    if(launchAtLogin && settings.ConnectAtLogin && storageReady && Selected()!=null) {
     if(settings.Network.NeedsSelection) {
      if(settings.TrayNotifications) tray.ShowBalloonTip(6000,"VPN не подключён",settings.Network.SelectionHint+" в настройках VPN.",ToolTipIcon.Warning);
     } else await Toggle();
    }
   };
  }
  ContextMenuStrip NewMenu(bool checks=false) {
   var menuFont=UiFonts.Native(10);
   int pad=(int)Math.Round(5*scale);
   var menu=new ContextMenuStrip { ShowImageMargin=false,ShowCheckMargin=checks,Font=menuFont,
    Padding=new Padding(pad),BackColor=Palette.Surface,ForeColor=Palette.Text,
    Renderer=new VpnTrayRenderer {Theme=settings.Theme} };
   menu.Disposed+=delegate {menuFont.Dispose();};
   menu.ItemAdded+=delegate(object sender,ToolStripItemEventArgs e) {
    if(e.Item is ToolStripMenuItem) e.Item.Padding=new Padding(2*pad,pad,2*pad,pad);
   };
   return menu;
  }
  ContextMenuStrip CreateTrayMenu() {
   var menu=NewMenu();
   var status=new ToolStripLabel("VPN") { AutoSize=false,TextAlign=ContentAlignment.MiddleLeft };
   var renderer=(VpnTrayRenderer)menu.Renderer;renderer.Header=status;
   menu.Items.Add(status);
   var scope=new ToolStripLabel { Padding=new Padding(9,0,9,3),TextAlign=ContentAlignment.MiddleLeft };
   menu.Items.Add(scope);
   menu.Items.Add(new ToolStripSeparator());
   menu.Items.Add("Открыть VPN",null,delegate { ShowFromTray(); });
   var connectItem=new ToolStripMenuItem("Подключить",null,async delegate { await Toggle(); });
   menu.Items.Add(connectItem);
   var favorites=new ToolStripMenuItem("Избранное");
   favorites.DropDown.Renderer=renderer;
   favorites.DropDown.Font=menu.Font;
   favorites.DropDown.ItemAdded+=delegate(object sender,ToolStripItemEventArgs e) {
    if(e.Item is ToolStripMenuItem) e.Item.Padding=connectItem.Padding;
   };
   menu.Items.Add(favorites);
   menu.Items.Add("Выход",null,delegate { exitRequested=true; Close(); });
   updateTrayHeader=delegate {
    renderer.Theme=settings.Theme; renderer.Online=headerOnline; renderer.Checking=state=="CHECKING" || state=="WAITING_NETWORK";
    status.Text=TrayStatus;
    scope.Text=details.ProtectionText;
    connectItem.Text=connect.Text; connectItem.Enabled=connect.Enabled;
    var textSize=TextRenderer.MeasureText(status.Text,status.Font,Size.Empty,TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix);
    status.Size=new Size(textSize.Width+VpnTrayRenderer.HeaderTextLeft+VpnTrayRenderer.HeaderTextRight,textSize.Height+8);
    menu.MinimumSize=new Size(status.Width+menu.Padding.Horizontal+2,0);
   };
   menu.Opening+=delegate { updateTrayHeader(); FillTrayFavorites(favorites); };
   return menu;
  }
  internal string TrayStatus { get { return "VPN · "+Dashboard.ConnectionText(state,headerOnline,details.RecoveryAttempt); } }
  void RefreshTrayStatus() {
   if(tray==null) return;
   tray.Text=TrayStatus;
   if(trayMenu.Visible) updateTrayHeader();
  }
  internal void FillTrayFavorites(ToolStripMenuItem menu) {
   while(menu.DropDownItems.Count>0) menu.DropDownItems[0].Dispose();
   menu.Visible=servers.Favorites.Count!=0;
   if(servers.Favorites.Count==0) return;
   foreach(var favorite in settings.Servers.Where(servers.Favorites.Contains).Take(10)) {
    var target=favorite;
    var item=new ToolStripMenuItem(Dashboard.ServerTitle(target).Replace("&","&&")) {
     Checked=target==Selected(),Enabled=servers.CanChoose && !dropdown,AutoToolTip=false
    };
    item.Click+=delegate { ChooseTrayFavorite(target); };
    menu.DropDownItems.Add(item);
   }
   menu.DropDownItems.Add(new ToolStripSeparator());
   menu.DropDownItems.Add("Все избранные",null,delegate {
    if(closing || busy) return;
    ShowFromTray(); HideSubscription(); if(details.SettingsPage) BackToMain();
    servers.Query=""; servers.FavoritesOnly=true; servers.AvailableOnly=false;
    RefreshRows(false); FocusAction("list",true);
   });
  }
  internal void ChooseTrayFavorite(Server server) {
   if(closing || busy || dropdown || !servers.CanChoose || !servers.Favorites.Contains(server) || !settings.Servers.Contains(server)) return;
   if(!servers.Items.Contains(server)) {
    EndSearch(); servers.Query=""; servers.FavoritesOnly=servers.AvailableOnly=false;
    RefreshRows(false);
   }
   servers.Choose(servers.Items.IndexOf(server)); Invalidate();
  }
  void ShowFromTray() {
   if(closing) return;
   Show();
   if(WindowState==FormWindowState.Minimized) WindowState=FormWindowState.Normal;
   if(Panel.Compact) SetCompact(false);
   Activate();
  }
  void DisposeTray() {
   CancelStartupCheck();
   if(tray!=null) { tray.Visible=false; tray.Dispose(); }
   if(trayMenu!=null) trayMenu.Dispose();
   if(connectedTrayIcon!=null) connectedTrayIcon.Dispose();
   if(taskbarBadge!=null) taskbarBadge.Dispose();
  }
  void RefreshConnectionBadge() {
   if(tray==null) return;
   if(headerOnline && connectedTrayIcon==null) connectedTrayIcon=ConnectionBadge.LoadTrayIcon(SystemInformation.SmallIconSize.Width);
   tray.Icon=headerOnline?connectedTrayIcon:Icon;
   RefreshTaskbarBadge();
  }
  void RefreshTaskbarBadge() {
   if(tray==null || !taskbarButtonReady || !IsHandleCreated) return;
   if(headerOnline && taskbarBadge==null) taskbarBadge=ConnectionBadge.Create();
   ConnectionBadge.SetTaskbarOverlay(Handle,headerOnline?taskbarBadge:null);
  }
  protected override void OnHandleDestroyed(EventArgs e) {
   taskbarButtonReady=false;
   base.OnHandleDestroyed(e);
  }
  [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int RegisterWindowMessage(string text);
  [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window,int message,IntPtr wParam,IntPtr lParam);
 }
}
