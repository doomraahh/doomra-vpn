using System;
using System.Drawing;

namespace Luna {
 internal static partial class Dashboard {
  static void DrawBrowserBar(Graphics g,DashboardLayout l,DashboardList list,string hot,int focus) {
   var search=l.Search;
   Fill(g,search,Palette.Input,9);
   Line(g,search,list.Editing || focus==60?Muted:Palette.Border,9);
   Icon(g,new RectangleF(search.X+10,search.Y+10,16,16),"search",Muted);
   if(!list.Editing) {
    bool empty=list.Query.Length==0;
    string placeholder=search.Width>=300?"Название, страна или протокол":"Поиск";
    Label(g,empty?placeholder:list.Query,new RectangleF(search.X+34,search.Y,search.Width-(empty?42:66),36),13,empty?Muted:Text);
   }
   if(list.Query.Length>0) {
    if(focus==63) Line(g,RectangleF.Inflate(l.ClearSearch,-3,-5),Muted,6);
    Icon(g,l.ClearSearch,"close",hot=="clear-search" || focus==63?Text:Muted);
   }
   var favorites=l.OnlyFavorites;
   Fill(g,favorites,list.FavoritesOnly?Palette.Accent:(hot=="favorites"?Palette.Hover:Palette.SurfaceBottom),9);
   Line(g,favorites,focus==61?Muted:Palette.Border,9);
   Color tint=list.FavoritesOnly?Palette.OnAccent:Text;
   Icon(g,new RectangleF(favorites.X+12,favorites.Y+10,16,16),list.FavoritesOnly?"starred":"star",tint);
   Label(g,"Избранное",new RectangleF(favorites.X+36,favorites.Y,86,36),13,tint);
   var sort=l.Sort;
   Fill(g,sort,hot=="sort"?Palette.Hover:Palette.SurfaceBottom,9);
   Line(g,sort,focus==62 || list.AvailableOnly?Muted:Palette.Border,9);
   string title=list.Order==ServerOrder.Pinned?"Сортировка":DashboardList.OrderLabels[(int)list.Order];
   if(list.AvailableOnly) title="Доступные";
   Label(g,title,new RectangleF(sort.X+12,sort.Y,sort.Width-35,36),13,Text);
   Icon(g,new RectangleF(sort.Right-25,sort.Y+11,14,14),"down",Muted);
  }
  static void DrawBrowserRows(Graphics g,DashboardLayout l,DashboardList list) {
   if(list.Items.Count==0) {
    bool waiting=list.Indexing && list.Query.Trim().Length!=0;
    bool noProfile=list.Total==0;
    string title=waiting?"Ищем серверы…":noProfile?"Здесь появятся серверы":
     list.FavoritesOnly && list.Favorites.Count==0?"Нет избранных серверов":"Ничего не найдено";
    string hint=noProfile?"Добавьте подписку или файл через кнопку над поиском":list.FavoritesOnly && list.Favorites.Count==0?
     "Отключите фильтр и нажмите звезду рядом с сервером":"Измените запрос или снимите фильтры";
    float center=l.List.X+l.List.Width/2,mid=l.List.Y+l.List.Height/2;
    var chip=new RectangleF(center-22,mid-57,44,44);
    Fill(g,chip,Palette.Selection,14);
    if(noProfile) Symbol(g,RectangleF.Inflate(chip,-7,-7));
    else Icon(g,RectangleF.Inflate(chip,-11,-11),waiting?"pulse":list.FavoritesOnly && list.Favorites.Count==0?"star":"search",Text);
    var label=new RectangleF(l.List.X,mid-5,l.List.Width,28);
    Label(g,title,label,15,Text,true,true);
    label.Y+=30;
    if(!waiting) Label(g,hint,label,13,Muted,false,true);
    return;
   }
   int first=list.Scroll/DashboardList.RowPitch;
   int last=Math.Min(list.Items.Count-1,(int)(list.Scroll+l.List.Height)/DashboardList.RowPitch);
   var now=DateTimeOffset.UtcNow;
   for(int i=first;i<=last;i++) {
    float y=l.List.Y+i*DashboardList.RowPitch-list.Scroll;
    var r=new RectangleF(l.List.X,y,l.List.Width-12,DashboardList.RowHeight);
    if(r.Bottom<l.List.Top || y>l.List.Bottom) continue;
    bool chosen=i==list.Selected,hover=i==list.Hover && list.Enabled;
    if(chosen || hover) {
     Fill(g,r,chosen?Palette.Selection:Palette.Hover,8);
    } else if(i<list.Items.Count-1) using(var divider=new Pen(Palette.Border)) g.DrawLine(divider,r.X+8,r.Bottom+1,r.Right-8,r.Bottom+1);
    if(list.KeyboardCursor && i==list.CursorRow) Line(g,RectangleF.Inflate(r,-1,-1),Muted,8);
    else if(chosen) Line(g,r,Palette.SelectedBorder,8);
    var server=list.Items[i]; ServerCheckResult result; list.Checks.TryGetValue(server,out result);
    bool starred=list.Favorites.Contains(server);
    Icon(g,new RectangleF(r.X+10,y+15,16,16),starred?"starred":"star",starred && Palette.Light?Accent:starred || hover?Text:Muted);
    Flag(g,new RectangleF(r.X+42,y+14,24,18),CountryFlags.Resolve(server.Name,server.Host));
    float nameX=r.X+78,statusX=r.Right-196;
    Label(g,ServerTitle(server),new RectangleF(nameX,y+2,statusX-nameX-10,22),14,Text,chosen);
    Label(g,server.Protocol.ToUpperInvariant()+" / "+server.Transport.ToUpperInvariant(),new RectangleF(nameX,y+22,statusX-nameX-10,21),13,Muted);
    string status=result==null?"Не проверен":result.Text;
    bool complete=result!=null && result.CheckedAt.HasValue;
    bool stale=complete && result.IsStale(now);
    var ageInk=Muted;
    Color color=ageInk;
    if(stale) status=status=="Доступен"?"Был доступен":status=="Нет ответа"?"Не отвечал":"Была ошибка";
    else if(complete) color=status=="Доступен"?
     (Palette.Light?LightPalette.Available:Color.FromArgb(121,201,156)):
     (Palette.Light?LightPalette.Unavailable:Color.FromArgb(243,152,157));
    Label(g,status=="Ошибка проверки"?"Ошибка":status,new RectangleF(statusX,y+(complete?2:11),112,22),13,color,complete && !stale);
    if(complete) Label(g,result.CompactTimeLabel,new RectangleF(statusX,y+22,114,21),13,ageInk);
    bool measured=result!=null && result.LatencyMilliseconds.HasValue;
    Label(g,measured?result.LatencyLabel:"—",new RectangleF(r.Right-80,y,78,r.Height),13,measured && !stale?Text:ageInk,false,true);
   }
  }
 }
}
