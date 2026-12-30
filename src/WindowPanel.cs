using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace Luna {
 // All rectangles use the same logical coordinates as DashboardLayout.
 internal sealed class WindowPanel {
  internal const int MiniWidth=510,MiniHeight=64,MiniRadius=21;
  internal const int StatusFocus=70,PinFocus=71,SizeFocus=72,PowerFocus=73;
  internal bool Compact,Pinned,Open;
  internal float Expansion;
  internal string Address="—",Down="—",Up="—",Caption="Не подключено",Delay="";
  internal NetworkPolicy Policy;
  float width=184,target=184,fromWidth=184,fromExpansion;
  double changedAt;
  internal bool Animating { get { return width!=target || Expansion!=(Open?1:0); } }
  internal bool Overlay { get { return Open || Expansion>0; } }

  internal void Update(string state,bool online,Server server,int? tunnelLatency,double now,int attempt=0) {
   Caption=online?Dashboard.PanelServer(server):Dashboard.ConnectionText(state,false);
   if(state=="CONNECTING") Caption="Создаём туннель";
   if(state=="VERIFYING") Caption="Проверяем связь";
   if(state=="RETRYING") Caption="Восстановление · "+Math.Max(1,attempt);
   if(state.StartsWith("ERROR",StringComparison.Ordinal)) Caption="Ошибка подключения";
   Delay=online && tunnelLatency.HasValue?tunnelLatency.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)+" мс":"";
   float next=online?Math.Max(190,Math.Min(310,106+(Caption.Length+Delay.Length)*8)):Math.Max(184,Math.Min(280,76+Caption.Length*8));
   if(next!=target) { Begin(now); target=next; }
  }
  void Begin(double now) { changedAt=now; fromWidth=width; fromExpansion=Expansion; }
  internal void Expand(bool open,double now) {
   Begin(now); Open=open;
  }
  internal void Reset() { Open=false; fromExpansion=Expansion=0; fromWidth=width=target; }
  internal void Tick(double now) {
   double t=Math.Max(0,Math.Min(1,(now-changedAt)/.30));
   float k=(float)(1-Math.Pow(1-t,3));
   width=fromWidth+(target-fromWidth)*k;
   Expansion=fromExpansion+((Open?1:0)-fromExpansion)*k;
  }
  internal RectangleF Island(int w) {
   float size=width+(364-width)*Expansion;
   return new RectangleF((w-size)/2,8,size,34+238*Expansion);
  }
  internal RectangleF Summary(int w) {
   if(Compact) return new RectangleF(54,10,168,44);
   var box=Island(w); box.Height=34+14*Expansion; return box;
  }
  internal RectangleF Pin(int w) { return Compact?new RectangleF(378,13,38,38):new RectangleF(w-234,8,37,34); }
  internal RectangleF Mode(int w) { return Compact?new RectangleF(458,13,38,38):new RectangleF(w-196,8,37,34); }
  internal RectangleF Power(int w) { return Compact?new RectangleF(416,13,38,38):new RectangleF(w/2f-162,234,324,34); }
  internal string Hit(PointF point,int w) {
   if(Summary(w).Contains(point)) return "panel";
   if(Pin(w).Contains(point)) return "pin";
   if(Mode(w).Contains(point)) return "compact";
   if((Compact || (Open && Expansion>=.98f)) && Power(w).Contains(point)) return "panel-connect";
   return "";
  }
 }

 internal static partial class Dashboard {
  internal static string PanelServer(Server server) {
   if(server==null) return "Подключено";
   if(ServerNames.IsAutoSelection(server)) return "Автовыбор";
   string code=CountryFlags.Resolve(server.Name,server.Host);
   for(int i=0;i<CountryTitles.GetLength(0);i++) if(code==CountryTitles[i,2]) return CountryTitles[i,1];
   return CountryFlags.DisplayName(code)??ServerTitle(server);
  }
  static Color PanelGreen { get { return Palette.Light?LightPalette.Available:ConnectedGreen; } }
  static Color PanelStroke { get { return Palette.Light?Palette.Border:Color.FromArgb(36,Color.White); } }
  static Color PanelShade { get { return Palette.Light?Palette.Input:Palette.Gray(33); } }

  static void PanelGlyph(Graphics g,RectangleF r,string id,Color color,bool active=false) {
   var saved=g.Save();
   g.TranslateTransform(r.X+r.Width/2,r.Y+r.Height/2);
   using(var pen=new Pen(color,1.35f) { LineJoin=LineJoin.Round,StartCap=LineCap.Round,EndCap=LineCap.Round }) {
    if(id=="pin") {
     g.RotateTransform(36);
     var pin=new[]{new PointF(-3.3f,-6.5f),new PointF(3.3f,-6.5f),new PointF(3.3f,-2),new PointF(5.3f,2),new PointF(-5.3f,2),new PointF(-3.3f,-2)};
     if(active) using(var fill=new SolidBrush(color)) g.FillPolygon(fill,pin);
     g.DrawPolygon(pen,pin);g.DrawLine(pen,0,2,0,7);
    } else if(id=="compact") {
     using(var path=Round(new RectangleF(-7.5f,-6,15,12),2)) g.DrawPath(pen,path);
     using(var fill=new SolidBrush(color)) g.FillRectangle(fill,0,0,5,3.8f);
    } else if(id=="expand") {
     for(int i=0;i<2;i++) {
      g.DrawLine(pen,1,-1,6,-6);g.DrawLine(pen,2,-6,6,-6);g.DrawLine(pen,6,-6,6,-2);g.RotateTransform(180);
     }
    } else if(id=="power") {
     g.DrawArc(pen,-6.3f,-5.7f,12.6f,12.6f,-52,284);g.DrawLine(pen,0,-7,0,0);
    } else {
     if(active) g.RotateTransform(180);
     g.DrawLine(pen,-4,-1.7f,0,2);g.DrawLine(pen,0,2,4,-1.7f);
    }
   }
   g.Restore(saved);
  }
  static void PanelTool(Graphics g,RectangleF rect,string id,string icon,bool active,bool enabled,string hot,string pressed,bool focused) {
   if(active || (hot==id && enabled)) Fill(g,rect,Palette.Light?Palette.Selection:Color.FromArgb(pressed==id?46:active?32:22,Color.White),9);
   if(focused) Line(g,rect,Muted,9);
   PanelGlyph(g,rect,icon,enabled?Text:Muted,active);
  }
  static void PanelDot(Graphics g,PointF p,string state,bool online,TunnelFrame frame) {
   bool failed=state=="BLOCKED" || state.StartsWith("ERROR",StringComparison.Ordinal);
   if(!online && frame.Active && !failed) {
    using(var pen=new Pen(Muted,1.5f)) g.DrawEllipse(pen,p.X-5,p.Y-5,10,10);
    using(var pen=new Pen(Text,1.8f) { StartCap=LineCap.Round,EndCap=LineCap.Round })
     g.DrawArc(pen,p.X-5,p.Y-5,10,10,(float)(frame.Seconds*470%360),125);
    return;
   }
   Color c=online?PanelGreen:state=="CHECKING" || state=="WAITING_NETWORK"?Palette.Checking:failed?(Palette.Light?LightPalette.Unavailable:Color.FromArgb(238,113,120)):Muted;
   using(var dot=new SolidBrush(c)) g.FillEllipse(dot,p.X-4,p.Y-4,8,8);
  }
  static void StatusLine(Graphics g,float from,float to,float y,string state,bool online,TunnelFrame frame) {
   Color accent=online?PanelGreen:state=="CHECKING" || state=="WAITING_NETWORK"?Palette.Checking:state=="BLOCKED" || state.StartsWith("ERROR",StringComparison.Ordinal)
    ?(Palette.Light?LightPalette.Unavailable:Color.FromArgb(231,100,111)):Muted;
   using(var pen=new Pen(Color.FromArgb(online?90:accent==Muted?55:175,accent))) g.DrawLine(pen,from,y,to,y);
   if(!frame.Active || (online && frame.SuccessSeconds>=1.09)) return;
   double phase=online?frame.SuccessSeconds/1.09:frame.Seconds/(frame.Returning?1:1.5)%1;
   if(!online && frame.Returning) phase=1-phase;
   float radius=(to-from)*(online?.5f:.22f);
   float center=online?(from+to)/2:from-radius+(float)phase*(to-from+2*radius);
   Color wave=online?PanelGreen:Text;
   float left=Math.Max(from,center-radius),right=Math.Min(to,center+radius);
   if(right<=left) return;
   using(var brush=new LinearGradientBrush(new PointF(center-radius,y),new PointF(center+radius,y),Color.Transparent,wave)) {
    brush.InterpolationColors=new ColorBlend {
     Positions=new[]{0f,.5f,1f},
     Colors=new[]{Color.FromArgb(0,wave),Color.FromArgb(online?(int)(245*Math.Sin(phase*Math.PI)):240,wave),Color.FromArgb(0,wave)}
    };
    g.FillRectangle(brush,left,y-.5f,right-left,1.5f);
   }
  }
  static void PanelButtons(Graphics g,WindowPanel bar,int w,string hot,string pressed,int focus) {
   PanelTool(g,bar.Pin(w),"pin","pin",bar.Pinned,true,hot,pressed,focus==WindowPanel.PinFocus);
   PanelTool(g,bar.Mode(w),"compact",bar.Compact?"expand":"compact",false,true,hot,pressed,focus==WindowPanel.SizeFocus);
  }
  static void DrawTitle(Graphics g,DashboardLayout layout,string state,bool online,string hot,string pressed,int focus,DashboardDetails d) {
   int w=layout.Size.Width;
   var interpolation=g.InterpolationMode;
   g.InterpolationMode=InterpolationMode.HighQualityBicubic;
   Symbol(g,new RectangleF(23,12,26,26));
   g.InterpolationMode=interpolation;
   Label(g,"doomra",new RectangleF(59,0,56,50),15,Text,true);
   Label(g,"VPN",new RectangleF(113,0,40,50),15,Palette.Light?Muted:Palette.Gray(192),true);
   StatusLine(g,24,w-24,49,state,online,d.Tunnel);
   PanelButtons(g,d.Panel,w,hot,pressed,focus);
   using(var pen=new Pen(PanelStroke)) g.DrawLine(pen,w-151,17,w-151,33);
   if(!d.Panel.Overlay) DrawSummary(g,w,state,online,hot,focus,d);
  }
  static void DrawSummary(Graphics g,int w,string state,bool online,string hot,int focus,DashboardDetails d) {
   var bar=d.Panel;var box=bar.Island(w);var head=bar.Summary(w);
   if(bar.Overlay) {
    for(int i=1;i<=8;i++) {
     var shadow=RectangleF.Inflate(box,i*2,i*2);shadow.Y+=i;
     Fill(g,shadow,Color.FromArgb((int)((Palette.Light?4:11)*bar.Expansion),Color.Black),18+2*i);
    }
    Fill(g,box,Palette.Light?Color.White:PanelShade,18);
   } else Fill(g,box,hot=="panel"?Palette.Hover:PanelShade,17);
   Line(g,box,focus==WindowPanel.StatusFocus?Muted:PanelStroke,17);
   float cy=head.Y+head.Height/2;
   PanelDot(g,new PointF(head.X+20,cy),state,online,d.Tunnel);
   float delayWidth=bar.Delay==""?0:Math.Min(102,22+8*bar.Delay.Length);
   float captionWidth=head.Width-69-delayWidth;
   if(bar.Expansion>.6f) captionWidth=Math.Min(captionWidth,Math.Max(65,bar.Caption.Length*8.6f+6));
   Label(g,bar.Caption,new RectangleF(head.X+34,head.Y,captionWidth,head.Height),bar.Expansion>.6f?14:13,Text,bar.Expansion>.6f);
   if(delayWidth>0) Label(g,"· "+bar.Delay,new RectangleF(head.X+34+captionWidth,head.Y,delayWidth,head.Height),13,Muted);
   PanelGlyph(g,new RectangleF(head.Right-31,cy-10,20,20),"more",Muted,bar.Open);
  }
  static void DrawPanelOverlay(Graphics g,DashboardLayout layout,UiAction connect,string state,bool online,string hot,string pressed,int focus,DashboardDetails d) {
   var bar=d.Panel;
   if(!bar.Overlay || d.Dropdown) return;
   if(liveText!=null) liveText.Flush();
   int w=layout.Size.Width;
   using(var shade=new SolidBrush(Color.FromArgb((int)(64*bar.Expansion),Color.Black))) g.FillRectangle(shade,0,50,w,layout.Size.Height-50);
   DrawSummary(g,w,state,online,hot,focus,d);
   if(bar.Expansion<.5f) return;
   var saved=g.Save();
   var box=bar.Island(w);
   g.SetClip(new RectangleF(box.X+12,box.Y+48,box.Width-24,box.Height-59),CombineMode.Intersect);
   float x=w/2f-162;
   using(var line=new Pen(PanelStroke)) {
    g.DrawLine(line,x,56,x+324,56);g.DrawLine(line,x,110,x+324,110);
    g.DrawLine(line,x+162,73,x+162,93);
   }
   Label(g,"↓ "+(online?bar.Down:"—"),new RectangleF(x,56,156,54),14,Text);
   Label(g,"↑ "+(online?bar.Up:"—"),new RectangleF(x+177,56,150,54),14,Text);
   var policy=bar.Policy??d.Network;
   string[] labels={"Внешний IP","Время сеанса","Маршрутизация","Kill Switch"};
   string[] values={online?bar.Address:"—",online?d.Elapsed:"—",policy==null?"—":policy.Scope,policy==null?"—":policy.KillSwitch?"Включён":"Выключен"};
   for(int i=0;i<4;i++) {
    float y=120+i*26;
    Label(g,labels[i],new RectangleF(x,y,118,26),13,Muted);
    float right=Math.Min(204,values[i].Length*7.85f+1);
    Label(g,values[i],new RectangleF(x+324-right,y,right+3,26),13,Text);
   }
   var power=bar.Power(w);
   Fill(g,power,Palette.Light?Palette.Hover:Color.FromArgb(pressed=="panel-connect"?37:hot=="panel-connect"?29:17,Color.White),9);
   if(focus==WindowPanel.PowerFocus) Line(g,power,Muted,9);
   var color=connect.Enabled?Text:Muted;
   PanelGlyph(g,new RectangleF(w/2f-connect.Text.Length*4-18,241,20,20),"power",color);
   Label(g,connect.Text,new RectangleF(power.X+20,power.Y,power.Width-20,power.Height),13,color,false,true);
   g.Restore(saved);
  }
  internal static void DrawCompact(Graphics g,UiAction connect,string state,bool online,string hot,string pressed,int focus,DashboardDetails d) {
   Palette.Theme=d.Theme;
   var bar=d.Panel;
   const int w=WindowPanel.MiniWidth,h=WindowPanel.MiniHeight;
   g.SmoothingMode=SmoothingMode.AntiAlias;g.InterpolationMode=InterpolationMode.HighQualityBicubic;
   if(!d.KeyboardFocus) focus=-1;
   var bounds=new RectangleF(.5f,.5f,w-1,h-1);
   var mode=g.CompositingMode;
   g.CompositingMode=CompositingMode.SourceCopy;
   using(var b=new SolidBrush(Palette.Background)) g.FillRectangle(b,0,0,w+1,h+1);
   g.CompositingMode=mode;
   Fill(g,bounds,Palette.Surface,WindowPanel.MiniRadius);
   Line(g,bounds,PanelStroke,WindowPanel.MiniRadius);
   Symbol(g,new RectangleF(18,17.5f,29,29));
   if(hot=="panel") Fill(g,bar.Summary(w),Palette.Hover,10);
   if(focus==WindowPanel.StatusFocus) Line(g,bar.Summary(w),Muted,10);
   PanelDot(g,new PointF(66,32),state,online,d.Tunnel);
   string caption=state=="CONNECTING"?"Подключение…":state=="VERIFYING"?"Проверка…":
    state=="BLOCKED"?"Блокировка":state=="SWITCHING"?"Смена сервера":state=="RETRYING"?"Восстановление":bar.Caption;
   int extra=state=="CHECKING" || state=="RETRYING"?9:0;
   Label(g,caption,new RectangleF(79,10,119+extra,44),caption.Length>13?13:14,Text);
   PanelGlyph(g,new RectangleF(195+extra,22,20,20),"more",Muted);
   using(var line=new Pen(PanelStroke)) g.DrawLine(line,230,22,230,42);
   Label(g,online?"↓ "+bar.Down:state=="RETRYING"?"Попытка "+Math.Max(1,d.RecoveryAttempt):"—",new RectangleF(246,10,130,44),13,Text);
   PanelButtons(g,bar,w,hot,pressed,focus);
   PanelTool(g,bar.Power(w),"panel-connect","power",false,connect.Enabled,hot,pressed,focus==WindowPanel.PowerFocus);
   if(d.Tunnel.Active || state=="BLOCKED" || state=="CHECKING" || state=="WAITING_NETWORK") StatusLine(g,24,w-24,60,state,online,d.Tunnel);
  }
 }
}
