using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
namespace Luna {
 internal sealed class NetworkSettingsLayout {
  internal RectangleF LaunchAtLogin,ConnectAtLogin,Kill,Recovery,AutoApps,Speed,Compare;
  internal readonly RectangleF[] Nav=new RectangleF[9];
  internal static readonly string[] ThemeActions={"theme-dark","theme-light"};
  internal static readonly string[] ThemeTitles={"Тёмная","Светлая"};
  internal readonly RectangleF[] Themes=new RectangleF[ThemeActions.Length];
  internal const int ThemeFocus=64;
  internal RectangleF ThemePicker,General,Protection,Routing,Body;
  internal RectangleF ThemeLabel(int i) {
   var r=Themes[i];return new RectangleF(r.X+33,r.Y,r.Width-55,r.Height);
  }
  internal NetworkSettingsLayout(DashboardLayout d) {
   var p=d.SettingsPage;
   float x=p.X+218,w=p.Width-240,y=p.Y+70;
   Body=RectangleF.FromLTRB(x,y,x+w,p.Bottom-20);
   for(int i=0;i<Nav.Length;i++)
    Nav[i]=new RectangleF(p.X+12,p.Y+85+i*39+(i>=4?30:0)+(i>=6?30:0),172,36);
   AutoApps=Nav[5]; Speed=Nav[6];
   General=new RectangleF(x,y,w,180);
   ThemePicker=new RectangleF(x+14,y+42,w-28,42);
   float half=(ThemePicker.Width-11)/2;
   Themes[0]=new RectangleF(ThemePicker.X+3,ThemePicker.Y+3,half,ThemePicker.Height-6);
   Themes[1]=new RectangleF(Themes[0].Right+5,Themes[0].Y,half,Themes[0].Height);
   LaunchAtLogin=new RectangleF(x+14,y+90,w-28,38);
   ConnectAtLogin=new RectangleF(x+14,y+134,w-28,38);
   Routing=new RectangleF(x,y,w,Body.Height-85);
   Protection=new RectangleF(x,y,w,216);
   Kill=new RectangleF(x+14,y+43,w-28,40);
   Recovery=new RectangleF(x+16,y+380,252,38);
   Compare=new RectangleF(x,Body.Bottom-38,110,38);
  }
 }
 internal static class NetworkSettingsView {
  internal static void Draw(Graphics g,DashboardLayout d,DashboardDetails details,string hot,string pressed,int focus) {
   if(details.DrawPage!=null) details.DrawPage(g,d,hot,pressed,focus);
   else DrawThemePicker(g,new NetworkSettingsLayout(d),details,hot,pressed,focus);
  }
  internal static void DrawThemePicker(Graphics g,NetworkSettingsLayout l,DashboardDetails details,string hot,string pressed,int focus) {
   Dashboard.Fill(g,l.ThemePicker,Palette.Input,10); Dashboard.Line(g,l.ThemePicker,Palette.Border,10);
   for(int i=0;i<l.Themes.Length;i++) {
    var r=l.Themes[i]; var id=NetworkSettingsLayout.ThemeActions[i];
    bool selected=i==(int)details.Theme,hover=hot==id && details.NetworkEditAllowed,down=pressed==id && details.NetworkEditAllowed;
    if(selected || hover || down) Dashboard.Fill(g,r,down?Palette.Selection:selected?Palette.Accent:Palette.Hover,7);
    var ink=selected && !down?Palette.OnAccent:Palette.Text;
    ThemeSwatch(g,new RectangleF(r.X+8,r.Y+(r.Height-18)/2,18,18),(ThemeMode)i);
    Dashboard.Label(g,NetworkSettingsLayout.ThemeTitles[i],l.ThemeLabel(i),13,ink,selected);
    if(selected) Dashboard.Icon(g,new RectangleF(r.Right-20,r.Y,14,r.Height),"tick",ink);
    if(focus==NetworkSettingsLayout.ThemeFocus+i) Dashboard.Line(g,RectangleF.Inflate(r,2,2),Palette.Text,9);
   }
  }
  static void ThemeSwatch(Graphics g,RectangleF r,ThemeMode theme) {
   bool light=theme==ThemeMode.Light;
   var sample=light?LightPalette.Surface:Palette.Gray(52);
   Dashboard.Fill(g,r,sample,4);
   Dashboard.Line(g,r,light && Palette.Light?LightPalette.Border:Palette.Gray(light?168:108),4);
   var ink=light?(Palette.Light?LightPalette.Accent:Color.Black):Color.White;
   Dashboard.Fill(g,new RectangleF(r.X+4,r.Y+5,10,2),Color.FromArgb(215,ink),1);
   Dashboard.Fill(g,new RectangleF(r.X+4,r.Y+10,6,2),Color.FromArgb(135,ink),1);
  }
  internal static void Section(Graphics g,RectangleF r,string title) {
   Dashboard.Fill(g,r,Palette.SurfaceBottom,13); Dashboard.Line(g,r,Palette.Border,13);
   Dashboard.Label(g,title,new RectangleF(r.X+16,r.Y+9,r.Width-32,30),16,Palette.Text,true);
  }
  internal static void RouteOption(Graphics g,RectangleF r,string title,bool selected,bool enabled,bool hover,bool focus) {
   Dashboard.Fill(g,r,selected?Palette.Selection:(hover&&enabled?Palette.Hover:Palette.Input),8);
   if(focus || selected) Dashboard.Line(g,r,focus?Palette.Muted:Palette.SelectedBorder,8);
   var dot=new RectangleF(r.X+13,r.Y+(r.Height-14)/2,14,14);
   var ink=Palette.Light?Palette.Accent:Palette.Text;
   using(var pen=new Pen(selected?ink:Palette.Muted)) g.DrawEllipse(pen,dot);
   if(selected) using(var brush=new SolidBrush(ink)) g.FillEllipse(brush,RectangleF.Inflate(dot,-4,-4));
   Dashboard.Label(g,title,new RectangleF(r.X+37,r.Y,r.Width-50,r.Height),14,enabled||selected?Palette.Text:Palette.Muted);
  }
  internal static void Toggle(Graphics g,RectangleF r,string title,bool value,bool hover,bool focus) {
   Dashboard.Fill(g,r,hover?Palette.Hover:Palette.SurfaceBottom,10); Dashboard.Line(g,r,Palette.Border,10);
   Dashboard.Label(g,title,new RectangleF(r.X+12,r.Y,r.Width-71,r.Height),14,Palette.Text);
   var t=new RectangleF(r.Right-53,r.Y+(r.Height-22)/2,42,22);
   Dashboard.Fill(g,t,value?Palette.Accent:Palette.Light?Palette.Border:Palette.Selection,11);
   using(var b=new SolidBrush(value?Palette.OnAccent:Palette.Text)) g.FillEllipse(b,t.X+(value?23:3),t.Y+3,16,16);
   if(focus) Dashboard.Line(g,RectangleF.Inflate(t,3,3),Palette.Muted,16);
  }
 }
 public sealed partial class MainForm {
  bool IsNetworkAction(string id) { return id=="compare-policy" || id=="apply-policy" || id.StartsWith("route-") || id.StartsWith("app-remove:") || id=="split-apps" || id=="split-sites" || id=="app-add" || id=="kill" || id=="network-recover" || id=="launch-at-login" || id=="connect-at-login"; }
  string NetworkSettingsHit(PointF point) {
   var item=NetworkSettingsNodes().FirstOrDefault(n=>n.Bounds.Contains(point) && n.Role!=AccessibleRole.StaticText);
   return item==null?"":item.Id;
  }
  bool NetworkActionEnabled(string id) {
   if(!details.SettingsPage) return false;
   if(id=="apply-policy") return details.CanApply;
   if(id=="split-sites" || id=="split-apps") return true;
   if(id=="app-add" && BrowseEntries.Count>=64) return false;
   if(applying!=null && (id=="kill" || id=="app-add" || id.StartsWith("app-remove:") || id.StartsWith("route-"))) return false;
   if(id=="launch-at-login" || id=="connect-at-login") return installed && !busy && !closing && storageReady;
   if(id=="network-recover") return connection==null && !busy && !closing;
   return !busy && !closing && storageReady;
  }
  async Task NetworkSettingsAction(string id) {
   if(!NetworkActionEnabled(id)) return;
   if(id=="compare-policy" && activeNetwork!=null) { using(var dialog=new ToolWindow("Правила VPN")) {dialog.Compare(activeNetwork,settings.Network);dialog.ShowDialog(this);} return; }
   if(id=="apply-policy") { ApplyPolicy(); return; }
   if(id=="launch-at-login") { LoginStartup.Set(!launchAtLogin); launchAtLogin=LoginStartup.Enabled; }
   else if(id=="connect-at-login") settings.ConnectAtLogin=!settings.ConnectAtLogin;
   else if(id=="split-apps" || id=="split-sites") { BrowseSites(id=="split-sites"); return; }
   else if(id.StartsWith("route-")) {
    var mode=id.Substring(6);
    if(mode.StartsWith("sites-") || mode.StartsWith("apps-")) {
     settings.Network.ByDomain=mode.StartsWith("sites-");mode=mode.Substring(mode.IndexOf('-')+1);
     BrowseSites(settings.Network.ByDomain);
    } else if(mode!="all") settings.Network.ByDomain=browseSites;
    settings.Network.Mode=mode;
   }
   else if(id=="kill") settings.Network.KillSwitch=!settings.Network.KillSwitch;
   else if(id.StartsWith("app-remove:")) {
    int index;
    if(!int.TryParse(id.Substring(11),out index) || index<0 || index>=BrowseEntries.Count) return;
    selectedRoutes.Remove(BrowseEntries[index]);BrowseEntries.RemoveAt(index);
   }
   else if(id=="app-add" && browseSites) {
    if(!AddSite()) return;
   }
   else if(id=="app-add") using(var picker=new RoutingPicker(settings.Network.Applications)) {
    if(picker.ShowDialog(this)!=DialogResult.OK || !NetworkActionEnabled(id)) return;
    try {
     var copy=settings.Network.Snapshot();
     foreach(string path in picker.SelectedPaths) {
      string normalized=NetworkPolicy.NormalizePath(path);
      if(!copy.Applications.Contains(normalized,StringComparer.OrdinalIgnoreCase)) copy.Applications.Add(normalized);
     }
     settings.Network=copy.Snapshot();
    } catch(SafeException e) { Error(e.Message); return; }
   }
   else if(id=="network-recover") { await RecoverNetwork(); return; }
   settings.Network=settings.Network.Snapshot(); Save(); UpdateControls(); NotifyAccess();
  }
  bool AddSite() {
   if(settings.Network.Domains.Count>=64) { Error("Можно выбрать до 64 сайтов."); return false; }
   using(var dialog=new RoutingPicker(settings.Network.Domains,sites:true)) {
    if(dialog.ShowDialog(this)!=DialogResult.OK || !NetworkActionEnabled("app-add")) return false;
    settings.Network.Domains.AddRange(dialog.SelectedDomains);
    return true;
   }
  }
  async Task RecoverNetwork() {
   if(connection!=null || busy) return;
   if(!NoticeDialog.Confirm(this,"Восстановить интернет","Снять правила блокировки doomraVPN? Интернет сможет работать вне VPN. Правила других программ сохранятся.","Снять блокировку",true) || connection!=null || busy) return;
   busy=true; UpdateControls();
   try {
    int result=await Task.Run(()=> {
     if(installed) return VpnService.Recover();
     using(var process=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location,"--recover-network") {UseShellExecute=true,Verb="runas",WindowStyle=System.Diagnostics.ProcessWindowStyle.Hidden})) {process.WaitForExit(); return process.ExitCode;}
    });
    if(result!=0) throw new SafeException("Не удалось снять правила VPN. Повторите восстановление с правами администратора.");
    MarkProtection(false); inspectedProtection=false;details.Leftover=false;
    Error("Правила блокировки VPN сняты. Остальные правила Windows не изменены.");
   } catch(System.ComponentModel.Win32Exception) { Error("Восстановление отменено: Windows не предоставила права администратора."); }
   finally {busy=false;UpdateControls();}
  }
 }
}
