using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Luna {
 internal enum SettingsSection { General,Connection,Routing,Protection,Subscriptions,Automation,Speed,Diagnostics,About }
 public sealed partial class MainForm {
  static readonly string[] PageTitles={"Общие","Подключение","Раздельный VPN","Защита","Подписки","Авто-VPN","Speedtest","Диагностика","О программе"};
  static readonly string[] RouteActions={"route-all","route-apps-include","route-apps-exclude","route-sites-include","route-sites-exclude"};
  static readonly string[] RouteTitles={"Весь трафик","Только выбранные приложения","Все, кроме выбранных приложений","Только выбранные сайты","Все, кроме выбранных сайтов"};
  SettingsSection section;
  string pageMessage="";
  long lastPageTick;
  DateTime? lastProbe,lastBlock;
  bool? inspectedProtection;
  bool browseSites,sortRoutes;
  int listTop,listMax;
  string routeQuery="",journalQuery="";
  bool errorsOnly;
  readonly HashSet<string> selectedRoutes=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  List<string> BrowseEntries {get {return browseSites?settings.Network.Domains:settings.Network.Applications;}}
  string RouteId {get {return settings.Network.Mode=="all"?"route-all":"route-"+(settings.Network.ByDomain?"sites-":"apps-")+settings.Network.Mode;}}
  void BrowseSites(bool sites) {
   browseSites=sites;routeQuery="";selectedRoutes.Clear();listTop=0;Invalidate();
  }
  void SelectSection(SettingsSection page,bool keyboard=false) {
   EndPageInput();section=page;details.DiagnosticsPage=page==SettingsSection.Diagnostics;
   listTop=listMax=0;pageMessage="";selectedRoutes.Clear();
   if(page==SettingsSection.Routing) BrowseSites(settings.Network.ByDomain);
   if(page==SettingsSection.About) ReadInstallationStatus();
   UpdateDiagnosticsView();FocusAction("nav-"+(int)page,keyboard);Invalidate();
  }
  // One description supplies the actual drawing, mouse targets, Tab order and MSAA tree.
  sealed class Sheet {
   internal readonly Graphics G;
   internal readonly NetworkSettingsLayout L;
   internal readonly List<Node> Nodes=new List<Node>();
   internal readonly string Hot,Pressed;
   internal readonly int Focus;
   internal readonly float X,Y,W,H;
   internal Sheet(Graphics g,DashboardLayout layout,string hot,string pressed,int focus) {
    L=new NetworkSettingsLayout(layout);G=g;Hot=hot;Pressed=pressed;Focus=focus;
    X=L.Body.X;Y=L.Body.Y;W=L.Body.Width;H=L.Body.Height;
   }
   internal RectangleF R(float x,float y,float w,float h) {return new RectangleF(X+x,Y+y,w,h);}
   internal void Label(string text,RectangleF r,float size=13,bool strong=false,Color? color=null,bool wrap=false) {
    if(G!=null) Dashboard.Label(G,text??"",r,size,color??(strong?Palette.Text:Palette.Muted),strong,false,wrap);
   }
   internal void Section(string title,float y,float height) {
    if(G!=null) NetworkSettingsView.Section(G,R(0,y,W,height),title);
   }
   internal void Define(string id,string name,RectangleF r,bool enabled=true,AccessibleRole role=AccessibleRole.PushButton,bool check=false,string hint=null) {
    Nodes.Add(new Node{Id=id,Name=name,Bounds=r,Enabled=enabled,Role=role,Checked=check,Description=hint});
   }
   internal void Empty(int icon,string title,string hint,float top,float bottom) {
    var area=R(0,top,W,Math.Max(76,bottom-top));
    Define("empty-"+icon,title+". "+hint,area,true,AccessibleRole.StaticText);
    if(G==null) return;
    float mid=area.Y+area.Height/2;
    Dashboard.Fill(G,area,Palette.SurfaceBottom,12);
    Dashboard.Line(G,area,Palette.Border,12);
    var mark=new RectangleF(area.X+18,mid-20,40,40);
    Dashboard.Fill(G,mark,Palette.Selection,11);
    NavIcon(G,icon,mark.X+20,mid,Palette.Text);
    Label(title,new RectangleF(area.X+72,mid-30,W-88,24),15,true);
    Label(hint,new RectangleF(area.X+72,mid-5,W-88,40),13,false,Palette.Muted,true);
   }
   internal void Notice(string text,float y,float h=28,bool warning=false) {
    var r=R(0,y,W,h);
    Label(text,r,13,false,warning?Palette.Checking:Palette.Muted,true);
    Define("note-"+Nodes.Count,text,r,true,AccessibleRole.StaticText);
   }
   internal void Button(string id,string title,RectangleF r,bool enabled=true,bool primary=false,string name=null) {
    Define(id,name??title,r,enabled);
    if(G==null) return;
    Dashboard.Button(G,r,new UiAction(title){Enabled=enabled},id,Hot,Pressed,-1,primary);
    Ring(id,r);
   }
   internal void Ring(string id,RectangleF r) {
    if(G!=null && Focus==FocusId(id)) Dashboard.Line(G,RectangleF.Inflate(r,2,2),Palette.Text,10);
   }
   internal void Toggle(string id,string title,RectangleF r,bool value,bool enabled=true) {
    Define(id,title,r,enabled,AccessibleRole.CheckButton,value);
    if(G!=null) NetworkSettingsView.Toggle(G,r,title,value,enabled && Hot==id,Focus==FocusId(id));
   }
   internal void Line(string name,string value,float y,bool highlight=false) {
    float offset=Math.Min(W*.41f,242);
    Label(name,R(18,y,offset-20,31));Label(value,R(offset,y,W-offset-16,31),14,true,highlight?Palette.Checking:Palette.Text);
    Define("info-"+Nodes.Count,name+". "+value,R(16,y,W-32,31),true,AccessibleRole.StaticText);
   }
   internal void Row(string id,RectangleF r,string name,bool on,bool enabled=true,string hint=null) {
    Define(id,name,r,enabled,AccessibleRole.CheckButton,on,hint);
    if(G==null) return;
    Dashboard.Fill(G,r,on?Palette.Selection:Hot==id?Palette.Hover:Palette.Input,8);
    if(on) Dashboard.Line(G,r,Palette.SelectedBorder,8);
    Ring(id,r);
   }
  }
  List<Node> NetworkSettingsNodes() {return MakePage(null,LayoutNow,"","",-1);}
  void PaintPage(Graphics g,DashboardLayout d,string hotId,string pressedId,int active) {
   MakePage(g,d,hotId,pressedId,active);
  }
  List<Node> MakePage(Graphics g,DashboardLayout d,string hotId,string pressedId,int active) {
   var v=new Sheet(g,d,hotId,pressedId,active);
   var p=d.SettingsPage;var l=v.L;
   if(g!=null) {
    Dashboard.Button(g,d.Back,new UiAction("← К серверам"){Enabled=true},"back",hotId,pressedId,active,false);
    using(var pen=new Pen(Palette.Border)) g.DrawLine(pen,p.Left+196,p.Top+16,p.Left+196,p.Bottom-16);
    v.Label(PageTitles[(int)section],v.R(0,-56,v.W,40),22,true);
    if(details.PolicyChanged && section!=SettingsSection.Routing && section!=SettingsSection.Protection)
     v.Label("Есть отложенные правила",v.R(v.W-221,-51,220,32),13,false,Palette.Checking);
   }
   for(int i=0;i<l.Nav.Length;i++) {
    var r=l.Nav[i]; string id="nav-"+i;bool current=i==(int)section;
    v.Define(id,PageTitles[i],r,true,AccessibleRole.PushButton,current);
    if(g==null) continue;
    if(i==0 || i==4 || i==6) v.Label(i==0?"ОСНОВНЫЕ":i==4?"ПРОФИЛИ":"ИНСТРУМЕНТЫ",new RectangleF(r.X+10,r.Y-24,158,20),11,true,Palette.Muted);
    if(current || hotId==id) {
     Dashboard.Fill(g,r,current?Palette.Selection:Palette.Hover,9);
    }
    if(current) Dashboard.Fill(g,new RectangleF(r.X+1,r.Y+8,3,20),Palette.Text,1.5f);
    NavIcon(g,i,r.X+21,r.Y+18,current?Palette.Text:Palette.Muted);
    v.Label(PageTitles[i],new RectangleF(r.X+39,r.Y,132,36),14,current,Palette.Text);
    v.Ring(id,r);
   }
   v.Label("doomraVPN  1.06",new RectangleF(p.X+22,p.Bottom-35,166,22),12);
   bool enabled=details.NetworkEditAllowed;
   switch(section) {
    case SettingsSection.General: GeneralPage(v,enabled);break;
    case SettingsSection.Connection: ConnectionPage(v,enabled);break;
    case SettingsSection.Routing: RoutingPage(v,enabled && applying==null);break;
    case SettingsSection.Protection: ProtectionPage(v,enabled && applying==null);break;
    case SettingsSection.Subscriptions: SubscriptionPage(v,enabled);break;
    case SettingsSection.Automation: AutomationPage(v,enabled);break;
    case SettingsSection.Speed: SpeedPage(v,enabled);break;
    case SettingsSection.Diagnostics: JournalPage(v,d);break;
    case SettingsSection.About: AboutPage(v);break;
   }
   return v.Nodes;
  }
  static void NavIcon(Graphics g,int index,float x,float y,Color color) {
   var state=g.Save();
   try {
    g.TranslateTransform(x,y);
    using(var p=new Pen(color,1.45f)) {
     p.LineJoin=System.Drawing.Drawing2D.LineJoin.Round;
     switch(index) {
      case 0:
       for(int i=-1;i<=1;i++) {int a=i==0?3:-3;g.DrawLine(p,-8,i*6,a-2,i*6);g.DrawEllipse(p,a-2,i*6-2,4,4);g.DrawLine(p,a+2,i*6,8,i*6);}break;
      case 1:g.DrawArc(p,-7,-6,14,14,-56,292);g.DrawLine(p,0,-8,0,0);break;
      case 2:g.DrawLines(p,new[]{new Point(-7,7),new Point(-7,2),new Point(5,-6)});g.DrawLines(p,new[]{new Point(0,-6),new Point(6,-6),new Point(6,0)});g.DrawLine(p,0,2,6,7);break;
      case 3:g.DrawPolygon(p,new[]{new Point(0,-8),new Point(7,-5),new Point(6,3),new Point(0,8),new Point(-6,3),new Point(-7,-5)});break;
      case 4:g.DrawRectangle(p,-8,-6,16,12);g.DrawLine(p,-8,-2,8,-2);g.DrawLine(p,-5,2,-1,2);break;
      case 5:g.DrawArc(p,-8,-8,16,16,-65,295);g.DrawPolygon(p,new[]{new Point(-2,-4),new Point(4,0),new Point(-2,4)});break;
      case 6:g.DrawArc(p,-8,-6,16,16,155,230);g.DrawLine(p,0,2,5,-3);g.DrawLine(p,-7,6,7,6);break;
      case 7:g.DrawLines(p,new[]{new Point(-9,0),new Point(-5,0),new Point(-2,-7),new Point(2,7),new Point(5,0),new Point(9,0)});break;
      case 8:g.DrawEllipse(p,-8,-8,16,16);g.DrawLine(p,0,-1,0,5);g.DrawLine(p,0,-5,0,-3);break;
     }
    }
   } finally {g.Restore(state);}
  }
  void GeneralPage(Sheet v,bool enabled) {
   var l=v.L;v.Section("Оформление",0,l.General.Height);
   if(v.G!=null) NetworkSettingsView.DrawThemePicker(v.G,l,details,v.Hot,v.Pressed,v.Focus);
   for(int i=0;i<l.Themes.Length;i++) v.Define(NetworkSettingsLayout.ThemeActions[i],NetworkSettingsLayout.ThemeTitles[i]+" тема",l.Themes[i],enabled,AccessibleRole.RadioButton,i==(int)settings.Theme);
   if(installed) {
    v.Toggle("launch-at-login","Запуск при входе в Windows",l.LaunchAtLogin,launchAtLogin,enabled);
    v.Toggle("connect-at-login","Подключать VPN при автозапуске",l.ConnectAtLogin,settings.ConnectAtLogin,enabled);
   } else v.Label("Автозапуск при входе в Windows доступен после установки.",v.R(18,96,v.W-36,68),13,false,null,true);
   float behavior=l.General.Height+14;
   v.Section("Поведение приложения",behavior,218);
   v.Toggle("pref-hidden","Запускать в трее",v.R(14,behavior+44,v.W-28,36),settings.StartHidden,enabled);
   v.Toggle("pref-exit","Завершать приложение при закрытии окна",v.R(14,behavior+86,v.W-28,36),settings.ExitOnClose,enabled);
   v.Toggle("pref-motion","Уменьшить движение",v.R(14,behavior+128,v.W-28,36),settings.ReduceMotion,enabled);
   v.Toggle("pref-notify","Показывать уведомления в трее",v.R(14,behavior+170,v.W-28,36),settings.TrayNotifications,enabled);
  }
  void ConnectionPage(Sheet v,bool enabled) {
   v.Section("Восстановление связи",0,156);
   v.Toggle("pref-reconnect","Автопереподключение при обрыве",v.R(14,42,v.W-28,39),settings.AutoReconnect,enabled);
   v.Label("Изменение вступает в силу при следующем подключении. После сна и смены сети клиент проверяет туннель автоматически.",v.R(18,87,v.W-36,62),13,false,null,true);
   v.Section("Текущий сеанс",170,267);
   var s=Selected();bool live=details.NetworkSessionActive && s!=null;
   v.Line("Состояние",Dashboard.ConnectionText(state,headerOnline,details.RecoveryAttempt),209);
   v.Line("Сервер",live?Dashboard.ServerTitle(s):"—",240);
   v.Line("Протокол и ядро",live?s.Protocol.ToUpperInvariant()+" · "+(XrayBridge.Required(s)?"Xray + sing-box":"sing-box"):"—",271);
   v.Line("Время сеанса",live?details.Elapsed:"—",302);
   v.Line("Задержка через TUN",live && headerOnline && tunnelLatency.HasValue?tunnelLatency+" мс":"—",333);
   v.Line("Последний успех HTTPS",live && lastProbe.HasValue?lastProbe.Value.ToString("dd.MM.yyyy HH:mm:ss"):"—",364);
   v.Line("Защита",details.ProtectionStatus,395);
  }
  void PolicyFooter(Sheet v) {
   if(!details.PolicyChanged || activeNetwork==null) return;
   float y=v.H-38;
   string change=activeNetwork.Scope==settings.Network.Scope && activeNetwork.KillSwitch==settings.Network.KillSwitch?
    "Состав списка изменён. Сравните правила перед переподключением.":
    activeNetwork.Scope==settings.Network.Scope?"Kill Switch будет "+(settings.Network.KillSwitch?"включён":"выключен")+" после переподключения.":
    activeNetwork.Scope+" → "+settings.Network.Scope+(activeNetwork.KillSwitch==settings.Network.KillSwitch?"":" · Изменится защита");
   v.Notice(change,y-43,40,true);
   v.Button("compare-policy","Сравнить",v.L.Compare);
   v.Button("pref-revert","Отменить изменения",v.R(120,y,v.W-408,38),!busy && applying==null);
   v.Button("apply-policy",applying==null?"Применить и переподключиться":"Применяем…",v.R(v.W-278,y,278,38),details.CanApply,true);
  }
  void ProtectionPage(Sheet v,bool enabled) {
   bool live=details.NetworkSessionActive;
   var p=settings.Network;
   v.Section("Защита соединения",0,215);
   v.Toggle("kill","Kill Switch",v.L.Kill,p.KillSwitch,enabled);
   string fact=details.Leftover?(inspectedProtection==true?"Остались правила блокировки":"Нужна проверка правил"):live?details.ProtectionStatus:inspectedProtection==false?"Активных правил нет":"Состояние правил не подтверждено";
   v.Line("Правила WFP сейчас",fact,89,details.Leftover);
   v.Line(live?"После переподключения":"При подключении",p.KillSwitch?"Kill Switch будет включён":"Kill Switch будет выключен",121,live && activeNetwork!=null && activeNetwork.KillSwitch!=p.KillSwitch);
   v.Label(p.ByDomain && p.Mode!="all"?"Для правил по сайтам при обрыве блокируется весь интернет.":p.Mode=="include"?"При обрыве блокируется трафик выбранных приложений.":"При обрыве блокируется трафик, направленный через VPN.",v.R(18,154,v.W-36,49),13,false,null,true);
   v.Line("Область действия",(activeNetwork??p).Scope,221);
   v.Line("Последнее срабатывание",lastBlock.HasValue?lastBlock.Value.ToString("dd.MM.yyyy HH:mm:ss"):"Нет данных за этот запуск",253);
   if(details.PolicyChanged) {PolicyFooter(v);return;}
   v.Section("Восстановление доступа",291,146);
   v.Label(live?"Снятие правил доступно после отключения VPN.":"Удаляются только правила блокировки doomraVPN.",v.R(18,330,v.W-36,42),13,false,details.Leftover?Palette.Checking:Palette.Muted,true);
   v.Button("network-recover","Восстановить интернет",v.L.Recovery,NetworkActionEnabled("network-recover"),details.Leftover);
  }
 }
}
