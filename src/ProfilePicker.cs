using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace Luna {
 // Only display data and a session-local list of IDs. Never retain subscription
 // URLs, credentials or server objects in the menu.
 internal sealed class ProfilePicker {
  internal const int QuickLimit=3,PageSize=6;
  internal sealed class Entry {
   internal string Name,Kind,Icon,Count;
   internal string Description { get { return Name+". "+Kind+". "+Count; } }
  }
  readonly List<string> recent=new List<string>();
  string active="";
  internal Entry[] Entries=new Entry[0];
  internal int[] Quick=new int[0];
  internal int Current=-1,First;
  internal bool All,RecentOnly;
  internal int MaxFirst { get { return Math.Max(0,Entries.Length-PageSize); } }
  internal static string ServerCount(int n) {
   int last=n%10;
   string unit=n%100>=11 && n%100<=14?"серверов":last==1?"сервер":last>=2 && last<=4?"сервера":"серверов";
   return n+" "+unit;
  }
  internal void Update(Settings settings) {
   var profiles=settings.Profiles;
   if(active!=settings.ActiveProfile && active!="") recent.Insert(0,active);
   active=settings.ActiveProfile;
   recent.RemoveAll(id=>id==active || !profiles.Any(p=>p.Id==id));
   if(recent.Count>QuickLimit) recent.RemoveRange(QuickLimit,recent.Count-QuickLimit);
   Current=profiles.FindIndex(p=>p.Id==active);
   Entries=profiles.Select(p=>new Entry {
    Name=p.Name,Count=ServerCount(p.Servers.Count),
    Icon=p.LocalImport?"file":p.DirectUrl!=""?"link":p.Subscription!=""?"web":"stack",
    Kind=p.LocalImport?"Локальный импорт":p.DirectUrl!=""?"Прямая ссылка":p.Subscription!=""?"Подписка":"Профиль"
   }).ToArray();
   Quick=recent.Select(id=>profiles.FindIndex(p=>p.Id==id)).Concat(Enumerable.Range(0,profiles.Count))
    .Where(i=>i!=Current).Distinct().Take(QuickLimit).ToArray();
   RecentOnly=Quick.Length>0 && recent.Count==Quick.Length;
   First=Math.Min(First,MaxFirst);
  }
  internal void Reveal(int index) {
   if(index<First) First=index;
   else if(index>=First+PageSize) First=index-PageSize+1;
   First=Math.Max(0,Math.Min(MaxFirst,First));
  }
 }

 // The drawing, mouse, keyboard and accessibility paths use the same controls.
 internal sealed class ProfileMenuLayout {
  internal sealed class Part {
   internal string Id,Name;
   internal int Index;
   internal RectangleF Bounds;
   internal bool Enabled;
  }
  internal readonly List<Part> Parts=new List<Part>();
  internal readonly RectangleF Panel,Warning,Heading,Scroll;
  internal readonly string Title;
  void Add(string id,string name,RectangleF bounds,int index=-1,bool enabled=true) {
   Parts.Add(new Part { Id=id,Name=name,Bounds=bounds,Index=index,Enabled=enabled });
  }
  internal ProfileMenuLayout(DashboardLayout layout,DashboardDetails details) {
   var picker=details.Profiles;
   var anchor=layout.Add;
   float x=anchor.X,y=anchor.Y,w=picker.All?Math.Min(384,layout.Settings.Left-anchor.X-12):anchor.Width;
   int count=picker.Entries.Length;
   float top=y+54;
   if(picker.All) {
    Add("profiles-back","К быстрому выбору",new RectangleF(x+6,y+5,42,44));
    bool pages=count>ProfilePicker.PageSize;
    Heading=new RectangleF(x+51,y+5,pages?w-188:w-104,44);
    int end=Math.Min(count,picker.First+ProfilePicker.PageSize);
    Title=pages?"Профили "+(picker.First+1)+"–"+end+" / "+count:"Все профили  "+count;
    if(pages) {
     Add("profiles-prev","Предыдущие профили",new RectangleF(x+w-132,y+5,42,44),-1,picker.First>0);
     Add("profiles-next","Следующие профили",new RectangleF(x+w-90,y+5,42,44),-1,picker.First<picker.MaxFirst);
     Scroll=new RectangleF(x+w-7,top+4,3,44*(end-picker.First)-8);
    }
    Add("dismiss","Закрыть меню",new RectangleF(x+w-48,y+5,42,44));
    for(int i=picker.First;i<end;i++,top+=44) {
     var row=picker.Entries[i];
     Add("profile:"+i,row.Description,new RectangleF(x+10,top,w-66,44),i);
     Add("edit:"+i,"Редактировать "+row.Name,new RectangleF(x+w-56,top,44,44),i);
    }
   } else {
    Add("dismiss","Свернуть меню профилей. "+details.ProfileName,anchor);
    if(picker.Quick.Length>0) {
     Title=picker.RecentOnly?"Недавние":"Другие профили";
     Heading=new RectangleF(x+17,top,w-34,26);
     top+=28;
     foreach(int i in picker.Quick) {
      Add("profile:"+i,picker.Entries[i].Description,new RectangleF(x+9,top,w-18,44),i);
      top+=44;
     }
    }
   }
   if(details.NetworkSessionActive && count>1) {
    Warning=new RectangleF(x+16,top,w-32,30);
    top+=30;
   }
   if(!picker.All && count>0) {
    var left=new RectangleF(x+13,top+16,w-80,42);
    if(count==1) Add("edit:0","Изменить профиль",left,0);
    else Add("profiles-all","Все профили · "+count,left);
    Add("new","Добавить профиль",new RectangleF(x+w-57,top+16,44,42),-1,count<ProfileStore.MaximumProfiles);
   } else Add("new","Добавить профиль",new RectangleF(x+13,top+16,w-26,42),-1,count<ProfileStore.MaximumProfiles);
   Panel=new RectangleF(x,y,w,top+71-y);
  }
  internal string Hit(PointF point) {
   var part=Parts.FirstOrDefault(p=>p.Bounds.Contains(point));
   return part==null?"":part.Id;
  }
 }

 public sealed partial class MainForm {
  void ShowAllProfiles(int index) {
   var picker=details.Profiles;
   picker.All=true;
   picker.First=0;
   picker.Reveal(index);
   ClearPickerHover();
   FocusAction("profile:"+index,details.KeyboardFocus);
  }
  void BackToQuickProfiles() {
   details.Profiles.All=false;
   ClearPickerHover();
   FocusAction("profiles-all",details.KeyboardFocus);
  }
  void ClearPickerHover() {
   hot="";tipText="";nameTip.Hide(this);nameTip.SetToolTip(this,null);
  }
  void ScrollProfiles(int delta) {
   var picker=details.Profiles;
   int first=Math.Max(0,Math.Min(picker.MaxFirst,picker.First+delta));
   if(first==picker.First) return;
   picker.First=first;
   ClearPickerHover();
   var menu=new ProfileMenuLayout(LayoutNow,details);
   if(!menu.Parts.Any(p=>p.Enabled && FocusId(p.Id)==focus))
    FocusAction("profile:"+first,details.KeyboardFocus);
   else { NotifyAccess();Invalidate(); }
  }
  bool ProfileKey(Keys key) {
   var picker=details.Profiles;
   if(picker.All && (key==Keys.Escape || key==Keys.Left)) { BackToQuickProfiles();return true; }
   if(busy || picker.Current<0) return false;
   if(!picker.All && key==Keys.Right && picker.Entries.Length>1) {
    ShowAllProfiles(picker.Current);return true;
   }
   if(key!=Keys.Down && key!=Keys.Up && key!=Keys.Home && key!=Keys.End && key!=Keys.PageUp && key!=Keys.PageDown) return false;
   if(!picker.All) {
    var parts=new ProfileMenuLayout(LayoutNow,details).Parts.Where(p=>p.Enabled).ToList();
    int current=parts.FindIndex(p=>FocusId(p.Id)==focus);
    int next=key==Keys.Home || key==Keys.PageUp?0:key==Keys.End || key==Keys.PageDown?parts.Count-1:current+(key==Keys.Down?1:-1);
    FocusAction(parts[Math.Max(0,Math.Min(parts.Count-1,next))].Id,true);
   } else {
    bool row=focus>=100 && focus<100+picker.Entries.Length*2;
    int index=row?(focus-100)/2:picker.First;
    if(key==Keys.Home) index=0;
    else if(key==Keys.End) index=picker.Entries.Length-1;
    else if(key==Keys.PageUp || key==Keys.PageDown) index+=key==Keys.PageUp?-ProfilePicker.PageSize:ProfilePicker.PageSize;
    else if(row) index+=key==Keys.Down?1:-1;
    index=Math.Max(0,Math.Min(picker.Entries.Length-1,index));
    picker.Reveal(index);
    FocusAction((row && focus%2!=0?"edit:":"profile:")+index,true);
   }
   return true;
  }
 }

 internal static partial class Dashboard {
  static void ProfileIcon(Graphics g,string icon,float x,float y,Color ink) {
   using(var p=new Pen(ink,1.35f) {StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round}) {
    if(icon=="stack") {
     g.DrawPolygon(p,new[]{new PointF(x-9,y-4),new PointF(x,y-9),new PointF(x+9,y-4),new PointF(x,y+1)});
     for(int i=1;i<=2;i++) g.DrawLines(p,new[]{new PointF(x-9,y-4+i*4),new PointF(x,y+1+i*4),new PointF(x+9,y-4+i*4)});
    } else if(icon=="web") {
     g.DrawEllipse(p,x-9,y-9,18,18);g.DrawEllipse(p,x-4,y-9,8,18);g.DrawLine(p,x-9,y,x+9,y);
    } else if(icon=="file") {
     g.DrawPolygon(p,new[]{new PointF(x-7,y-9),new PointF(x+2,y-9),new PointF(x+7,y-4),new PointF(x+7,y+9),new PointF(x-7,y+9)});
     g.DrawLines(p,new[]{new PointF(x+2,y-9),new PointF(x+2,y-4),new PointF(x+7,y-4)});
     g.DrawLine(p,x-3,y,x+3,y);g.DrawLine(p,x-3,y+4,x+2,y+4);
    } else if(icon=="link") {
     var state=g.Save();
     g.TranslateTransform(x,y);g.RotateTransform(-45);
     using(var a=Round(new RectangleF(-11,-4,12,8),4)) g.DrawPath(p,a);
     using(var a=Round(new RectangleF(-1,-4,12,8),4)) g.DrawPath(p,a);
     g.DrawLine(p,-4,0,4,0);g.Restore(state);
    } else if(icon=="plus") {
     g.DrawLine(p,x-6,y,x+6,y);g.DrawLine(p,x,y-6,x,y+6);
    } else if(icon=="right" || icon=="left") {
     int dir=icon=="right"?1:-1;
     g.DrawLines(p,new[]{new PointF(x-dir*2,y-5),new PointF(x+dir*3,y),new PointF(x-dir*2,y+5)});
    } else {
     int dir=icon=="up"?-1:1;
     g.DrawLines(p,new[]{new PointF(x-5,y-dir*2),new PointF(x,y+dir*3),new PointF(x+5,y-dir*2)});
    }
   }
  }
  static Color PickerEdge { get { return Palette.Gray(Palette.Light?191:79); } }
  static void DrawProfileHeader(Graphics g,RectangleF r,DashboardDetails d,DashboardList list,UiAction action,string hot,string pressed,int focus) {
   bool open=d.Menu=="profiles",empty=d.Profiles.Current<0;
   var ink=action.Enabled?Text:Muted;
   if(open) Fill(g,RectangleF.Inflate(r,-5,-4),Palette.Selection,9);
   else {
    Fill(g,r,pressed=="add"?Palette.Selection:hot=="add"?Palette.Hover:Palette.SurfaceBottom,12);
    Line(g,r,PickerEdge,12);
   }
   var cy=r.Y+r.Height/2;
   ProfileIcon(g,empty?"plus":"stack",r.X+25,cy,ink);
   bool loading=action.Text=="Загрузка…";
   string name=loading?action.Text:empty?"Добавить профиль":d.ProfileName;
   bool showCount=!empty && !loading;
   Label(g,name,new RectangleF(r.X+48,r.Y,r.Width-(showCount?207:88),r.Height),18,ink,true);
   if(showCount) Label(g,list.Total==list.Items.Count?ProfilePicker.ServerCount(list.Total):list.CountLabel,
    new RectangleF(r.Right-158,r.Y,119,r.Height),13,Muted,false,true);
   if(!empty || open) ProfileIcon(g,open?"up":"down",r.Right-24,cy,ink);
   if(focus==(open?11:1)) Line(g,RectangleF.Inflate(r,open?-3:3,open?-3:3),Muted,12);
  }
  static void DrawProfilePicker(Graphics g,DashboardLayout layout,DashboardDetails d,DashboardList list,UiAction action,string hot,string pressed,int focus) {
   var picker=d.Profiles;
   var menu=new ProfileMenuLayout(layout,d);
   var panel=menu.Panel;
   Fill(g,layout.ServersCard,Color.FromArgb(Palette.Light?22:68,Color.Black),16);
   for(int i=12;i>0;i-=2) {
    var shadow=RectangleF.Inflate(panel,i*.64f,i*.46f);shadow.Y+=5;
    Fill(g,shadow,Color.FromArgb(Palette.Light?5:13,Color.Black),13+i*.6f);
   }
   Fill(g,panel,Palette.Light?Color.White:Palette.Gray(32),13); Line(g,panel,PickerEdge,13);
   if(!picker.All) DrawProfileHeader(g,layout.Add,d,list,action,hot,pressed,focus);
   Label(g,menu.Title,menu.Heading,picker.All?(menu.Heading.Width<185?14:15):13,picker.All?Text:Muted,picker.All);
   if(!menu.Warning.IsEmpty) Label(g,"Смена профиля отключит VPN",menu.Warning,13,Palette.Checking);
   using(var rule=new Pen(Palette.Border)) g.DrawLine(rule,panel.X+16,panel.Bottom-65,panel.Right-16,panel.Bottom-65);
   foreach(var part in menu.Parts) {
    var r=part.Bounds;string id=part.Id;
    if(id=="dismiss" && !picker.All) continue;
    bool hover=part.Enabled && hot==id;
    bool down=part.Enabled && pressed==id;
    var ink=part.Enabled?Text:Muted;
    float cy=r.Top+r.Height/2;
    if(id.StartsWith("profile:")) {
     bool selected=part.Index==picker.Current;
     var row=picker.Entries[part.Index];
     if(selected || hover || down) Fill(g,RectangleF.Inflate(r,0,-1),selected || down?Palette.Selection:Palette.Hover,8);
     if(selected) Icon(g,new RectangleF(r.X+10,r.Y,16,r.Height),"tick",Text);
     else ProfileIcon(g,row.Icon,r.X+18,cy,Muted);
     Label(g,row.Name,new RectangleF(r.X+41,r.Y,r.Width-165,r.Height),14,Text,selected);
     Label(g,row.Count,new RectangleF(r.Right-123,r.Y,121,r.Height),13,Muted,false,true);
    } else if(id=="new") {
     bool compact=r.Width<60;
     Fill(g,r,!part.Enabled?Palette.Input:down?Palette.Selection:hover?Palette.Hover:compact?Palette.Accent:Palette.SurfaceBottom,9);
     if(!compact) Line(g,r,Palette.Border,9);
     if(compact) ProfileIcon(g,"plus",r.X+r.Width/2,cy,part.Enabled && !hover && !down?Palette.OnAccent:ink);
     else Label(g,part.Enabled?"+ Добавить профиль":"Достигнут лимит · 24 профиля",r,14,ink,true,true);
    } else if(id=="profiles-all" || (!picker.All && id.StartsWith("edit:"))) {
     Fill(g,r,down?Palette.Selection:hover?Palette.Hover:Palette.SurfaceBottom,9);Line(g,r,Palette.Border,9);
     if(id=="profiles-all") {
      Label(g,"Все профили",new RectangleF(r.X+15,r.Y,128,r.Height),14,Text,true);
      Label(g,picker.Entries.Length.ToString(),new RectangleF(r.X+138,r.Y,40,r.Height),13,Muted,false,true);
      ProfileIcon(g,"right",r.Right-21,cy,Muted);
     } else {
      Icon(g,new RectangleF(r.X+13,r.Y,16,r.Height),"edit",Muted);
      Label(g,part.Name,new RectangleF(r.X+42,r.Y,r.Width-46,r.Height),14,Text,true);
     }
    } else {
     if(hover || down) Fill(g,RectangleF.Inflate(r,-3,-3),down?Palette.Selection:Palette.Hover,8);
     if(id=="dismiss" || id.StartsWith("edit:")) Icon(g,r,id=="dismiss"?"close":"edit",hover?Text:Muted);
     else ProfileIcon(g,id=="profiles-back"?"left":id=="profiles-prev"?"up":"down",r.X+r.Width/2,cy,ink);
    }
    if(focus==MainForm.FocusId(id)) Line(g,RectangleF.Inflate(r,-1,-1),Muted,9);
   }
   if(!menu.Scroll.IsEmpty) {
    var r=menu.Scroll;
    float step=r.Height/picker.Entries.Length;
    Fill(g,new RectangleF(r.X,r.Y+step*picker.First,r.Width,step*ProfilePicker.PageSize),Muted,1.5f);
   }
  }
 }
}
