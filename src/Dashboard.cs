using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Drawing.Imaging;
using System.Windows.Forms;
using System.Text.RegularExpressions;
namespace Luna {
 internal sealed class UiAction { internal string Text; internal bool Enabled; internal UiAction(string text) { Text=text; } }
 internal sealed class DashboardDetails {
  internal Action<Graphics,DashboardLayout,string,string,int> DrawPage;
  internal DiagnosticJournal Journal;
  internal bool DiagnosticChecks { get { return Journal==DiagnosticJournal.Checks; } }
  internal bool DiagnosticHistory { get { return Journal==DiagnosticJournal.History; } }
  internal bool SendId;
  internal int RecoveryAttempt;
  internal bool NoServers,CheckingSubscription,SubscriptionIssue;
  internal ThemeMode Theme;
  internal string ProtectionText="";
  internal bool PolicyChanged,CanApply,Leftover;
  internal NetworkPolicy Applied;
  internal string ProtectionStatus="";
  internal int DiagnosticCount,DropCount; internal bool DiagnosticsPaused,JournalFiltered; internal string DiagnosticVersion; internal NetworkPolicy Network; internal bool NetworkEditAllowed=true,NetworkSessionActive,Installed,LaunchAtLogin,ConnectAtLogin; internal SubscriptionInfo Subscription; internal string Elapsed="00:00:00",Upload="—",Download="—",Speed=MetricText.Speed(null,null),Notice="Из личного кабинета провайдера"; internal TunnelFrame Tunnel; internal readonly WindowPanel Panel=new WindowPanel(); internal bool SubscriptionVisible,SubscriptionHasValue,LocalProfile,DirectProfile,CanRefresh,Dropdown,KeyboardFocus,NewProfile,SettingsPage,DiagnosticsPage; internal string Menu="",ProfileName="Основной"; internal readonly ProfilePicker Profiles=new ProfilePicker(); internal string DeleteName=""; }
 internal sealed class UiSelection { internal string Text="Не выбран"; }
 internal sealed partial class DashboardList {
  internal List<Server> Items=new List<Server>(); internal Dictionary<Server,ServerCheckResult> Checks=new Dictionary<Server,ServerCheckResult>();
  internal const int RowHeight=45,RowPitch=47;
  internal int Selected=-1,Hover=-1,Scroll,Viewport=400; internal bool Enabled=true,CanChoose=true;
  internal event Action<int> SelectedChanged;
  internal int MaxScroll { get { return Math.Max(0,Math.Max(0,Items.Count*RowPitch-(RowPitch-RowHeight))-Viewport); } }
  internal void ScrollTo(int offset) { Scroll=Math.Max(0,Math.Min(MaxScroll,offset)); }
  internal void RevealSelection() {
   if(Selected<0 || Selected>=Items.Count) return;
   int y=Selected*RowPitch;
   if(y<Scroll) ScrollTo(y);
   else if(y+RowHeight>Scroll+Viewport) ScrollTo(y+RowHeight-Viewport);
  }
  internal void Choose(int index) {
   if(!Enabled || !CanChoose || index<0 || index>=Items.Count) return;
   bool changed=index!=Selected;
   CursorRow=Selected=index; active=Items[index]; RevealSelection();
   var callback=SelectedChanged; if(changed && callback!=null) callback(index);
  }
 }
 internal sealed class DashboardLayout {
  internal RectangleF ConnectCard,SelectedCard,ServersCard,Connect,Add,Check,List,Footer,RefreshProfile,Popup,Input,Submit,Dismiss,NameInput,SubscriptionEye,SubscriptionCopy,ImportFile,ImportText,Settings,SettingsPage,Back,Delete,Minimize,Maximize,Close;
  internal readonly Size Size;
  internal readonly RectangleF ProtectionLabel,ConnectionLogo,ConnectionStatus;
  internal RectangleF Search,ClearSearch,OnlyFavorites,Sort,SendId,ExplainId;
  internal DashboardLayout(Size size) {
   Size=size; float width=size.Width,height=size.Height,left=280,gap=24,pad=24,top=76;
   ConnectCard=new RectangleF(pad,top,left,280);
   ProtectionLabel=new RectangleF(pad+6,top+28,left-12,18);
   ConnectionStatus=new RectangleF(pad+16,top+144,left-32,32);
   const float logoGap=2;
   float diameter=ConnectionStatus.Top-ProtectionLabel.Bottom-2*logoGap;
   ConnectionLogo=new RectangleF(pad+(left-diameter)/2,ProtectionLabel.Bottom+logoGap,diameter,diameter);
   SelectedCard=new RectangleF(pad,ConnectCard.Bottom+20,left,height-ConnectCard.Bottom-44);
   ServersCard=new RectangleF(pad+left+gap,top,width-left-gap-pad*2,height-top-pad);
   Connect=new RectangleF(pad+24,ConnectCard.Bottom-64,left-48,44);
   Add=new RectangleF(ServersCard.X+22,top+17,324,50);
   Check=new RectangleF(ServersCard.Right-24-40,top+22,40,40);
   RefreshProfile=new RectangleF(Check.X-48,Check.Y,40,40);
   Settings=new RectangleF(RefreshProfile.X-48,Check.Y,40,40);
   SettingsPage=new RectangleF(pad,top,width-pad*2,height-top-pad);
   Back=new RectangleF(pad+12,top+12,172,40);
   Delete=new RectangleF(ServersCard.Right-84,top+88,40,32);
   Footer=new RectangleF(ServersCard.X+24,ServersCard.Bottom-112,ServersCard.Width-48,104);
   Sort=new RectangleF(ServersCard.Right-24-166,top+84,166,36);
   OnlyFavorites=new RectangleF(Sort.X-8-126,Sort.Y,126,36);
   Search=RectangleF.FromLTRB(ServersCard.X+24,Sort.Y,OnlyFavorites.X-8,Sort.Bottom);
   ClearSearch=new RectangleF(Search.Right-32,Search.Y,32,Search.Height);
   float listTop=Sort.Bottom+10;
   List=new RectangleF(ServersCard.X+24,listTop,ServersCard.Width-48,Footer.Y-listTop-16);
   Popup=new RectangleF(ServersCard.Right-Math.Min(448,ServersCard.Width-48)-24,top+76,Math.Min(448,ServersCard.Width-48),388);

   NameInput=new RectangleF(Popup.X+20,Popup.Y+80,Popup.Width-40,40);
   Input=new RectangleF(Popup.X+20,Popup.Y+152,Popup.Width-40,40);
   SubscriptionEye=new RectangleF(Input.Right-80,Input.Y+4,32,32);
   SubscriptionCopy=new RectangleF(Input.Right-40,Input.Y+4,32,32);
   ImportFile=new RectangleF(Popup.X+20,Popup.Y+204,(Popup.Width-52)/2,36);
   ImportText=new RectangleF(ImportFile.Right+12,ImportFile.Y,ImportFile.Width,36);
   SendId=new RectangleF(Popup.X+20,Popup.Y+250,Popup.Width-164,34);
   ExplainId=new RectangleF(SendId.Right+12,SendId.Y,112,34);
   Submit=new RectangleF(Popup.X+20,Popup.Bottom-60,Popup.Width-164,40);
   Dismiss=new RectangleF(Submit.Right+12,Submit.Y,112,40);
   Close=new RectangleF(width-48,0,48,48); Maximize=new RectangleF(width-96,0,48,48); Minimize=new RectangleF(width-144,0,48,48);
  }
  internal RectangleF MenuRect(string mode) { return new RectangleF(Popup.X,Popup.Y,Popup.Width,mode=="delete"?224:388); }
  internal RectangleF MenuClose(string mode) { var r=MenuRect(mode); return new RectangleF(r.Right-132,r.Bottom-60,112,40); }
  internal RectangleF MenuSubmit(string mode) { var r=MenuRect(mode); return new RectangleF(r.X+20,r.Bottom-60,r.Width-164,40); }
  internal string Hit(PointF point) {
   if(Close.Contains(point)) return "close"; if(Maximize.Contains(point)) return "max"; if(Minimize.Contains(point)) return "min";
   if(Search.Contains(point)) return "search"; if(OnlyFavorites.Contains(point)) return "favorites"; if(Sort.Contains(point)) return "sort";
   if(Connect.Contains(point)) return "connect"; if(Add.Contains(point)) return "add"; if(Check.Contains(point)) return "check"; if(RefreshProfile.Contains(point)) return "refresh-profile"; if(Settings.Contains(point)) return "settings"; return "";
  }
 }
 internal static partial class Dashboard {
  internal const int WindowRadius=14;
  [ThreadStatic] static TextCanvas.Batch liveText;
  internal static Color Text { get { return Palette.Text; } }
  internal static Color Muted { get { return Palette.Muted; } }
  internal static Color Accent { get { return Palette.Accent; } }
  internal static string ConnectionText(string state,bool online,int attempt=0) {
   if(online) return "Подключено";
   switch(state) {
    case "BLOCKED": return "Трафик заблокирован";
    case "VERIFYING": return "Проверяем связь…";
    case "WAITING_NETWORK": return "Ожидание сети";
    case "CHECKING": return "Проверяем связь";
    case "SWITCHING": return "Меняем сервер…";
    case "CONNECTING": return "Запускаем VPN…";
    case "RETRYING": return "Восстановление соединения"+(attempt>0?" · попытка "+attempt:"");
    case "STOPPING": return "Отключение…";
    default: return "Не подключено";
   }
  }
  internal static GraphicsPath Round(RectangleF rect,float radius) {
   var path=new GraphicsPath(); float d=Math.Max(1,Math.Min(radius*2,Math.Min(rect.Width,rect.Height)));
   path.AddArc(rect.X,rect.Y,d,d,180,90); path.AddArc(rect.Right-d,rect.Y,d,d,270,90); path.AddArc(rect.Right-d,rect.Bottom-d,d,d,0,90); path.AddArc(rect.X,rect.Bottom-d,d,d,90,90); path.CloseFigure(); return path;
  }
  internal static void Fill(Graphics g,RectangleF r,Color color,float radius=14) { using(var path=Round(r,radius)) using(var brush=new SolidBrush(color)) g.FillPath(brush,path); }
  internal static void Line(Graphics g,RectangleF r,Color color,float radius=14) { using(var path=Round(r,radius)) using(var pen=new Pen(color,1)) g.DrawPath(pen,path); }
  internal static void DrawCloseButton(Graphics g,RectangleF bounds,bool highlighted) {
   if(highlighted) Fill(g,RectangleF.Inflate(bounds,-4,-6),Color.FromArgb(100,78,78,78),7);
   Icon(g,bounds,"close",Text);
  }
  internal static void Label(Graphics g,string text,RectangleF r,float size,Color color,bool bold=false,bool center=false,bool wrap=false) {
   if(string.IsNullOrEmpty(text)) return;
   var flags=TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis;
   flags|=center?TextFormatFlags.HorizontalCenter:TextFormatFlags.Left;
   flags|=wrap?TextFormatFlags.WordBreak:TextFormatFlags.SingleLine;
   if(liveText!=null) { liveText.Add(text,r,size,color,bold,flags); return; }
   using(var transform=g.Transform) {
    var points=new[]{new PointF(r.X,r.Y),new PointF(r.Right,r.Bottom)}; transform.TransformPoints(points);
    float scale=(float)Math.Sqrt(transform.Elements[2]*transform.Elements[2]+transform.Elements[3]*transform.Elements[3]);
    var bounds=Rectangle.FromLTRB((int)Math.Round(points[0].X),(int)Math.Round(points[0].Y),(int)Math.Round(points[1].X),(int)Math.Round(points[1].Y));
    using(var clip=g.Clip) {
     clip.Transform(transform); var saved=g.Save(); g.ResetTransform(); g.ResetClip();
     try {
      float pixels=Math.Max(13,size)*scale;
      using(var font=UiFonts.Get(pixels,bold)) TextCanvas.Draw(g,clip,text,font,bounds,color,flags);
     } finally { g.Restore(saved); }
    }
   }
  }
  static readonly Image Logo=RasterArtwork("Logo",256,256,new Rectangle(30,30,1194,1194));
  static Image LoadArtwork(string name) {
   using(var stream=typeof(Dashboard).Assembly.GetManifestResourceStream("Doomra."+name))
   using(var image=Image.FromStream(stream)) return new Bitmap(image);
  }
  static Bitmap RasterArtwork(string name,int width,int height,Rectangle crop) {
   var result=new Bitmap(width,height,PixelFormat.Format32bppPArgb);
   using(var source=LoadArtwork(name))
   using(var g=Graphics.FromImage(result)) {
    g.InterpolationMode=InterpolationMode.HighQualityBicubic;
    g.DrawImage(source,new Rectangle(0,0,width,height),crop,GraphicsUnit.Pixel);
   }
   return result;
  }
  static void DrawBackdrop(Graphics g,DashboardLayout layout,bool settings=false) {
   // Replace antialiased edge pixels too when only the animated title is repainted.
   var mode=g.CompositingMode;
   g.CompositingMode=CompositingMode.SourceCopy;
   using(var background=new SolidBrush(Palette.Background)) g.FillRectangle(background,new Rectangle(Point.Empty,layout.Size));
   g.CompositingMode=mode;
   if(settings) Card(g,layout.SettingsPage);
   else {
    if(g.IsVisible(layout.ServersCard)) Card(g,layout.ServersCard);
    if(g.IsVisible(layout.SelectedCard)) Card(g,layout.SelectedCard);
    if(g.IsVisible(layout.ConnectCard)) Card(g,layout.ConnectCard);
   }
  }
  internal static void Symbol(Graphics g,RectangleF rect) {
   g.DrawImage(Logo,rect);
  }
  static void Card(Graphics g,RectangleF r) {
   Fill(g,r,Palette.Surface,16);
   Line(g,r,Palette.Border,16);
  }
  internal static void Button(Graphics g,RectangleF r,UiAction action,string id,string hot,string pressed,int focus,bool primary) {
   bool hover=hot==id && action.Enabled,down=pressed==id && action.Enabled;
   Color color=hover?Palette.Hover:Palette.SurfaceBottom;
   if(primary) {
    if(!action.Enabled) color=Palette.Light?LightPalette.Background:Palette.Gray(72);
    else if(Palette.Light) color=down?LightPalette.AccentDown:hover?LightPalette.AccentHover:Accent;
    else color=down?Palette.Gray(185):Accent;
   }
   Fill(g,r,color,10);
   if(!primary) Line(g,r,Palette.Border,10);
   var label=r;
   Color onAccent=Palette.OnAccent;
   Color ink=action.Enabled?(primary?onAccent:Text):Muted;
   Label(g,action.Text,label,id=="connect"?16:14,ink,true,true);
   int index=id=="refresh-profile"?16:id=="connect"?0:(id=="add"?1:(id=="check"?2:(id=="save"?10:(id=="new"?14:(id=="back"?17:(id=="confirm-delete"?19:11))))));
   if(id=="import-file") index=20; if(id=="import-text") index=21;
   if(focus==index) {
    if(id=="connect") using(var pen=new Pen(onAccent,2)) g.DrawLine(pen,r.X+r.Width/2-24,r.Bottom-6,r.X+r.Width/2+24,r.Bottom-6);
    else Line(g,RectangleF.Inflate(r,3,3),Palette.Muted,12);
   }
  }
  internal static void Icon(Graphics g,RectangleF r,string id,Color color) {
   ButtonIcons.Draw(g,r,id,color);
  }
  static void IconButton(Graphics g,RectangleF r,string id,bool enabled,string hot,string pressed,bool focused,string glyph=null) {
   Fill(g,r,hot==id && enabled?Palette.Hover:Palette.SurfaceBottom,10);
   Icon(g,r,glyph??(id=="check"?"pulse":(id=="refresh-profile"?"refresh":id)),enabled?Text:Muted);
   if(focused) Line(g,RectangleF.Inflate(r,3,3),Muted,12);
  }
  static readonly string[,] CountryTitles={
   {"germany|deutschland|DE","Германия","DE"},{"netherlands|holland|NL","Нидерланды","NL"},
   {"united states|usa|US","США","US"},{"united kingdom|great britain|uk|GB","Великобритания","GB"},
   {"canada|CA","Канада","CA"},{"finland|FI","Финляндия","FI"},{"france|FR","Франция","FR"},
   {"japan|JP","Япония","JP"},{"singapore|SG","Сингапур","SG"},{"switzerland|CH","Швейцария","CH"},
   {"sweden|SE","Швеция","SE"},{"norway|NO","Норвегия","NO"},{"spain|ES","Испания","ES"},
   {"poland|PL","Польша","PL"},{"austria|AT","Австрия","AT"},{"russia|RU","Россия","RU"}
  };
  sealed class CachedTitle {
   internal string Name,Host,Title;
  }
  static readonly Regex[] titlePrefixes=TitlePrefixes();
  static Regex[] TitlePrefixes() {
   var patterns=new Regex[CountryTitles.GetLength(0)];
   for(int i=0;i<patterns.Length;i++) {
    string aliases=string.Join("|",Array.ConvertAll(CountryTitles[i,0].Split('|'),alias=>alias.Length==2?"(?-i:"+Regex.Escape(alias.ToUpperInvariant())+")":Regex.Escape(alias)));
    patterns[i]=new Regex("^("+aliases+@")(?![\p{L}\p{N}])",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
   }
   return patterns;
  }
  static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Server,CachedTitle> ServerTitles=new System.Runtime.CompilerServices.ConditionalWeakTable<Server,CachedTitle>();
  internal static string ServerTitle(Server server) {
   var cached=ServerTitles.GetValue(server,key=>new CachedTitle());
   if(cached.Title==null || cached.Name!=server.Name || cached.Host!=server.Host) {
    cached.Name=server.Name; cached.Host=server.Host; cached.Title=FormatServerTitle(server);
   }
   return cached.Title;
  }
  static string FormatServerTitle(Server server) {
   string text=Regex.Replace(ServerNames.Display(server),@"\s*·\s*(VLESS|VMESS|TROJAN|SS|SHADOWSOCKS)\s*/.*$","",RegexOptions.IgnoreCase);
   text=Regex.Replace(text,@"[\uD83C][\uDDE6-\uDDFF][\uD83C][\uDDE6-\uDDFF]","");
   text=Regex.Replace(text,@"[^\p{L}\p{N}\s#.,_()\-+/]","").Replace('_',' ');
   text=Regex.Replace(text,@"\s+"," ").Trim();
   if(text.StartsWith("EU ",StringComparison.Ordinal)) text=text.Substring(3);
   for(int i=0;i<CountryTitles.GetLength(0);i++) {
    var match=titlePrefixes[i].Match(text);
    if(!match.Success) continue;
    string suffix=text.Substring(match.Length).Trim();
    suffix=Regex.Replace(suffix,@"(?:^|\s)"+CountryTitles[i,2]+@"$","",RegexOptions.IgnoreCase).Trim();
    if(suffix.Length==0) return CountryTitles[i,1];
    if(suffix.Equals(CountryTitles[i,1],StringComparison.OrdinalIgnoreCase) || suffix.StartsWith(CountryTitles[i,1]+" ",StringComparison.OrdinalIgnoreCase)) return suffix;
    return CountryTitles[i,1]+" · "+suffix;
   }
   return text;
  }
  static void Flag(Graphics g,RectangleF r,string code) {
   var image=CountryFlags.Get(code);
   if(image!=null) {
    float factor=Math.Min(r.Width/image.Width,r.Height/image.Height),w=image.Width*factor,h=image.Height*factor;
    var fit=new RectangleF(r.X+(r.Width-w)/2,r.Y+(r.Height-h)/2,w,h);
    var save=g.Save(); using(var clip=Round(fit,2)) g.SetClip(clip,CombineMode.Intersect);
    g.DrawImage(image,fit); g.Restore(save);
   } else using(var pen=new Pen(Muted,1.2f)) { float x=r.X+r.Width/2,y=r.Y+r.Height/2; g.DrawEllipse(pen,x-8,y-8,16,16); g.DrawEllipse(pen,x-3,y-8,6,16); g.DrawLine(pen,x-8,y,x+8,y); }
  }
  internal static void DrawConnection(Graphics g,DashboardLayout layout,UiAction connect,string state,bool online,string hot,string pressed,int focus,DashboardDetails details,bool repaintBackground=true,bool hasSelection=false) {
   Palette.Theme=details.Theme;
   if(!details.KeyboardFocus) focus=-1;
   g.SmoothingMode=SmoothingMode.AntiAlias; g.InterpolationMode=liveText==null?InterpolationMode.HighQualityBicubic:InterpolationMode.Low;
   if(repaintBackground) {
    var saved=g.Save();
    g.SetClip(RectangleF.Inflate(layout.ConnectCard,2,2),CombineMode.Intersect);
    DrawBackdrop(g,layout);
    g.Restore(saved);
   }
   var c=layout.ConnectCard;
   var connectedColor=Palette.Light?LightPalette.Available:ConnectedGreen;
   if(online) Line(g,c,connectedColor,16);
   else if(state=="CHECKING" || state=="WAITING_NETWORK") Line(g,c,Palette.Checking,16);
   var policy=details.Applied??details.Network??new NetworkPolicy();
   Label(g,policy.CardScope,new RectangleF(c.X+8,c.Y+9,c.Width-16,19),12,Text,false,true);
   Label(g,details.ProtectionStatus+(details.PolicyChanged?" · Отложено":""),layout.ProtectionLabel,12,details.Leftover?Palette.Checking:Muted,false,true);
   Tunnel.Draw(g,layout.ConnectionLogo,details.Tunnel,connectedColor);
   string status=ConnectionText(state,online);
   Label(g,status,layout.ConnectionStatus,state=="RETRYING"?15:20,Text,false,true);
   string hint=hasSelection?"Готово к подключению":details.NoServers?"Добавьте профиль":"Выберите сервер в списке";
   if(online) hint=details.Speed;
   else if(state=="WAITING_NETWORK") hint="Проверим связь автоматически";
   else if(state=="CHECKING") hint="Повторяем проверку HTTPS";
   else if(state=="VERIFYING") hint="Проверяем доступ через VPN";
   else if(state=="CONNECTING" || state=="SWITCHING") hint="Настраиваем сетевой адаптер";
   if(state=="BLOCKED") hint="Сработал Kill switch";
   else if(state=="RETRYING") hint="Попытка "+Math.Max(1,details.RecoveryAttempt);
   else if(state=="STOPPING") hint="Завершаем сеанс…";
   else if(!online && !details.NetworkSessionActive && details.Network!=null && details.Network.NeedsSelection)
    hint=details.Network.ByDomain?"Список сайтов пуст":"Список приложений пуст";
   Label(g,hint,new RectangleF(c.X+16,c.Y+180,c.Width-32,24),13,online?Text:Muted,false,true);
   Button(g,layout.Connect,connect,"connect",hot,pressed,focus,true);
  }
  internal static void DrawServerViewport(Graphics g,DashboardLayout layout,DashboardList list,ThemeMode theme) {
   Palette.Theme=theme;
   g.SmoothingMode=SmoothingMode.AntiAlias; g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit; g.InterpolationMode=InterpolationMode.HighQualityBicubic;
   var saved=g.Save();
   g.SetClip(layout.List,CombineMode.Intersect);
   DrawBackdrop(g,layout);
   DrawServerRows(g,layout,list);
   g.Restore(saved);
  }
  static void DrawServerRows(Graphics g,DashboardLayout layout,DashboardList list) {
   var clipState=g.Save(); g.SetClip(layout.List,CombineMode.Intersect);
   if(liveText!=null) liveText.Clip=liveText.Pixels(layout.List);
   DrawBrowserRows(g,layout,list);
   g.Restore(clipState);
   if(liveText!=null) liveText.Clip=null;
   if(list.MaxScroll>0) {
    float track=layout.List.Height-8,thumb=Math.Max(24,track*layout.List.Height/Math.Max(1,list.Items.Count*DashboardList.RowPitch));
    Fill(g,new RectangleF(layout.List.Right-5,layout.List.Y+4+(track-thumb)*list.Scroll/list.MaxScroll,3,thumb),Color.FromArgb(105,149,149,149),1.5f);
   }
  }
  internal static void DrawSessionFooter(Graphics g,DashboardLayout layout,DashboardDetails details,bool repaintBackground=false) {
   if(repaintBackground) {
    Palette.Theme=details.Theme; g.SmoothingMode=SmoothingMode.AntiAlias;
    var saved=g.Save();
    g.SetClip(RectangleF.Inflate(layout.Footer,2,2),CombineMode.Intersect);
    DrawBackdrop(g,layout);
    g.Restore(saved);
   }
   var footer=layout.Footer;
   using(var line=new Pen(Palette.Border)) g.DrawLine(line,footer.X,footer.Y,footer.Right,footer.Y);
   float column=footer.Width/3;
   Label(g,"Время сеанса",new RectangleF(footer.X,footer.Y+8,column-12,24),12,Muted);
   Label(g,details.Elapsed,new RectangleF(footer.X,footer.Y+32,column-12,24),16,Text);
   Label(g,"Получено",new RectangleF(footer.X+column,footer.Y+8,column-12,24),12,Muted);
   Label(g,details.Download,new RectangleF(footer.X+column,footer.Y+32,column-12,24),16,Text);
   Label(g,"Отправлено",new RectangleF(footer.X+column*2,footer.Y+8,column-4,24),12,Muted);
   Label(g,details.Upload,new RectangleF(footer.X+column*2,footer.Y+32,column-4,24),16,Text);
   Label(g,"За текущее подключение · TUN",new RectangleF(footer.X,footer.Y+84,footer.Width,20),12,Muted);
  }
  internal static void DrawLive(Graphics g,DashboardLayout layout,DashboardList list,UiAction connect,UiAction add,UiAction check,string state,bool online,string hot,string pressed,int focus,bool maximized,DashboardDetails details) {
   using(var batch=new TextCanvas.Batch(g)) {
    liveText=batch;
    try { Draw(g,layout,list,connect,add,check,state,online,hot,pressed,focus,maximized,details); batch.Flush(); }
    finally { liveText=null; }
   }
  }
  internal static void Draw(Graphics g,DashboardLayout layout,DashboardList list,UiAction connect,UiAction add,UiAction check,string state,bool online,string hot,string pressed,int focus,bool maximized,DashboardDetails details) {
   Palette.Theme=details.Theme;
   if(!details.KeyboardFocus) focus=-1;
   g.SmoothingMode=SmoothingMode.AntiAlias; g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit; g.InterpolationMode=liveText==null?InterpolationMode.HighQualityBicubic:InterpolationMode.Low;
   DrawBackdrop(g,layout,details.SettingsPage);
   DrawWindowBar(g,layout,state,online,hot,pressed,focus,maximized,details);
   DrawMainContent(g,layout,list,connect,add,check,state,online,hot,pressed,focus,details);
  }
  internal static void DrawWindowBar(Graphics g,DashboardLayout layout,string state,bool online,string hot,string pressed,int focus,bool maximized,DashboardDetails details,bool repaint=false) {
   if(repaint) {
    Palette.Theme=details.Theme;
    if(!details.KeyboardFocus) focus=-1;
    g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
    DrawBackdrop(g,layout,details.SettingsPage);
   }
   if(!maximized) Line(g,new RectangleF(.5f,.5f,layout.Size.Width-1,layout.Size.Height-1),Color.FromArgb(55,150,150,150),WindowRadius);
   DrawTitle(g,layout,state,online,hot,pressed,focus,details);
   foreach(string id in new[]{"min","max","close"}) {
    RectangleF r=id=="min"?layout.Minimize:(id=="max"?layout.Maximize:layout.Close);
    if(id=="close") { DrawCloseButton(g,r,hot==id); continue; }
    if(hot==id) Fill(g,new RectangleF(r.X+4,r.Y+6,r.Width-8,r.Height-12),Color.FromArgb(40,119,119,119),7);
    Icon(g,r,id=="max" && maximized?"restore":id,Text);
   }
  }
  static void DrawMainContent(Graphics g,DashboardLayout layout,DashboardList list,UiAction connect,UiAction add,UiAction check,string state,bool online,string hot,string pressed,int focus,DashboardDetails details) {
   if(details.SettingsPage) {
    NetworkSettingsView.Draw(g,layout,details,hot,pressed,focus);
    DrawPanelOverlay(g,layout,connect,state,online,hot,pressed,focus,details); return;
   }
   var selected=list.Current;
   DrawConnection(g,layout,connect,state,online,hot,pressed,focus,details,false,selected!=null);
   var c=layout.SelectedCard;
   Color cardMuted=Palette.Theme==ThemeMode.Dark?Palette.Gray(205):Muted;
   Label(g,list.SelectionTitle,new RectangleF(c.X+24,c.Y+16,c.Width-48,24),12,cardMuted);
   if(selected!=null) {
    Flag(g,new RectangleF(c.X+24,c.Y+56,32,24),CountryFlags.Resolve(selected.Name,selected.Host));
    Label(g,ServerTitle(selected),new RectangleF(c.X+68,c.Y+44,c.Width-92,48),14,Text,false,false,true);
    Label(g,selected.Protocol.ToUpperInvariant()+" / "+selected.Transport.ToUpperInvariant(),new RectangleF(c.X+24,c.Y+104,c.Width-48,24),12,cardMuted);
   } else Label(g,"Не выбран",new RectangleF(c.X+24,c.Y+48,c.Width-48,48),16,Text);
   float billing=layout.Footer.Y,half=(c.Width-48)/2;
   using(var line=new Pen(Palette.Border)) g.DrawLine(line,c.X+24,billing,c.Right-24,billing);
   if(details.NoServers && !details.LocalProfile && !details.DirectProfile && details.Subscription==null) {
    Label(g,"Как добавить серверы",new RectangleF(c.X+24,billing+9,c.Width-44,24),14,Text,true);
    Label(g,"Нажмите кнопку над поиском. Добавьте ссылку или файл подписки.",new RectangleF(c.X+24,billing+34,c.Width-42,70),13,cardMuted,false,false,true);
   } else if(details.DirectProfile || details.LocalProfile) {
    Label(g,"Источник профиля",new RectangleF(c.X+24,billing+8,c.Width-48,24),12,cardMuted);
    Label(g,details.LocalProfile?"Локальный импорт":"Прямая ссылка на сервер",new RectangleF(c.X+24,billing+32,c.Width-48,24),14,Text);
   } else {
    var days=SubscriptionStatus.Days(details.Subscription,DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    var expiry=MetricText.Expiry(details.Subscription);
    string until=SubscriptionStatus.Duration(days)+" · "+expiry;
    Label(g,until,new RectangleF(c.X+24,billing+6,c.Width-42,22),12,days<=7?Palette.Checking:Text,true);
    Label(g,"Использовано",new RectangleF(c.X+24,billing+31,half,20),12,cardMuted);
    Label(g,"Доступно",new RectangleF(c.X+24+half,billing+31,half,20),12,cardMuted);
    var used=details.Subscription==null?null:details.Subscription.Used;
    Label(g,used.HasValue?MetricText.Bytes(used.Value):"Нет данных",new RectangleF(c.X+24,billing+52,half,23),13,Text);
    Label(g,SubscriptionStatus.Remaining(details.Subscription),new RectangleF(c.X+24+half,billing+52,half,23),13,Text);
    string updated=details.CheckingSubscription?"Проверяем подписку…":details.SubscriptionIssue?"Проверьте «Подписки»":MetricText.Updated(details.Subscription);
    Label(g,updated,new RectangleF(c.X+24,billing+80,c.Width-48,22),12,details.SubscriptionIssue?Palette.Checking:cardMuted);
   }
   if(details.Menu!="profiles") DrawProfileHeader(g,layout.Add,details,list,add,hot,pressed,focus);
   IconButton(g,layout.Settings,"settings",true,hot,pressed,focus==12);
   IconButton(g,layout.RefreshProfile,"refresh-profile",details.CanRefresh,hot,pressed,focus==16);
   IconButton(g,layout.Check,"check",check.Enabled,hot,pressed,focus==2);
   if(check.Text=="Остановить" || check.Text.StartsWith("Стоп")) { Fill(g,layout.Check,Palette.Hover,10); Icon(g,layout.Check,"stop",Text); }
   DrawBrowserBar(g,layout,list,hot,focus);
   DrawServerRows(g,layout,list);
   DrawSessionFooter(g,layout,details);
   DrawPanelOverlay(g,layout,connect,state,online,hot,pressed,focus,details);
   if(details.Dropdown) {
    if(liveText!=null) liveText.Flush();

    if(details.Menu=="profiles") {
     DrawProfilePicker(g,layout,details,list,add,hot,pressed,focus);
     return;
    }
    var panel=layout.MenuRect(details.Menu);
    if(Palette.Light) {
     var tint=Color.FromArgb(43,LightPalette.Text);
     using(var shade=new SolidBrush(tint)) g.FillRectangle(shade,new Rectangle(Point.Empty,layout.Size));
    }
    Fill(g,panel,Palette.Surface,16); Line(g,panel,Palette.Border,16);
    string title=details.Menu=="delete"?"Удалить профиль?":(details.NewProfile?"Новый профиль":"Редактировать профиль");
    Label(g,title,new RectangleF(panel.X+20,panel.Y+12,panel.Width-40,28),18,Text);
    if(details.Menu=="delete") {
     Label(g,details.DeleteName,new RectangleF(panel.X+20,panel.Y+56,panel.Width-40,28),16,Text);
     Label(g,"Ссылка и серверы этого профиля будут удалены",new RectangleF(panel.X+20,panel.Y+92,panel.Width-40,48),13,Muted,false,false,true);
     Button(g,layout.MenuSubmit(details.Menu),new UiAction("Удалить") { Enabled=true },"confirm-delete",hot,pressed,focus,true);
    } else {
     if(!details.NewProfile) { var trash=new RectangleF(panel.Right-60,panel.Y+12,40,32); Icon(g,trash,"trash",Text); if(focus==18) Line(g,trash,Muted,8); }
     Label(g,"Название",new RectangleF(panel.X+20,panel.Y+52,panel.Width-40,24),13,Muted);
     Label(g,"Ссылка на сервер или подписку",new RectangleF(panel.X+20,panel.Y+124,panel.Width-40,24),13,Muted);

     Fill(g,layout.NameInput,Palette.Input,7); Line(g,layout.NameInput,Palette.Border,7);
     Fill(g,layout.Input,Palette.Input,7); Line(g,layout.Input,Palette.Border,7);
     IconButton(g,layout.SubscriptionEye,"toggle-subscription",details.SubscriptionHasValue,hot,pressed,focus==22,details.SubscriptionVisible?"eye-off":"eye");
     IconButton(g,layout.SubscriptionCopy,"copy-subscription",details.SubscriptionHasValue,hot,pressed,focus==23);
     Button(g,layout.ImportFile,new UiAction("Из файла…") {Enabled=true},"import-file",hot,pressed,focus,false);
     Button(g,layout.ImportText,new UiAction("Вставить текст…") {Enabled=true},"import-text",hot,pressed,focus,false);
     NetworkSettingsView.Toggle(g,layout.SendId,"Передавать HWID",details.SendId,hot=="profile-id",focus==76);
     Button(g,layout.ExplainId,new UiAction("Зачем?") {Enabled=true},"explain-id",hot,pressed,-1,false);
     if(focus==77) Line(g,RectangleF.Inflate(layout.ExplainId,2,2),Muted,10);
     Label(g,details.Notice,new RectangleF(panel.X+20,panel.Y+286,panel.Width-40,40),12,Muted,false,false,true);
     Button(g,layout.Submit,new UiAction("Сохранить") { Enabled=true },"save",hot,pressed,focus,true);
    }
    Button(g,layout.MenuClose(details.Menu),new UiAction(details.Menu=="delete"?"Отмена":"Закрыть") { Enabled=true },"dismiss",hot,pressed,focus,false);
   }
  }
 }
}
