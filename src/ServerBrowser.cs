using System;
using System.Collections.Generic;
using System.Linq;

namespace Luna {
 internal enum ServerOrder { Pinned, Latency, Availability, Name, Provider }

 // Rows are references to the original servers. Only a deliberate selection may
 // translate a visible row into an index in the provider's list.
 internal sealed partial class DashboardList {
  internal static readonly string[] OrderLabels={"Избранные сверху","По задержке","По доступности","По названию","Как в подписке"};
  internal ServerOrder Order;
  internal string Query="";
  internal bool FavoritesOnly,AvailableOnly,Editing,Indexing,KeyboardCursor;
  internal int CursorRow=-1;
  internal readonly HashSet<Server> Favorites=new HashSet<Server>();
  List<Server> source;
  Server active;
  internal Dictionary<Server,string> SearchIndex;
  internal Server Current { get { return source==null?(Selected>=0 && Selected<Items.Count?Items[Selected]:null):active; } }
  internal string SelectionTitle { get { return Current!=null && Selected<0?"Выбран, но скрыт фильтром":"Выбранный сервер"; } }
  internal int Total { get { return source==null?Items.Count:source.Count; } }
  internal string CountLabel { get { return Items.Count==Total?Total.ToString():Items.Count+" из "+Total; } }
  internal bool UsesChecks { get { return Order==ServerOrder.Availability || Order==ServerOrder.Latency || AvailableOnly; } }
  internal void Assign(List<Server> items,Dictionary<Server,ServerCheckResult> checks,int selected,IEnumerable<Server> favorites,bool reset) {
   source=items; Checks=checks; SearchIndex=null; Indexing=false; Favorites.Clear();
   if(reset) { Query=""; FavoritesOnly=AvailableOnly=false; Order=ServerOrder.Pinned; }
   if(favorites!=null) Favorites.UnionWith(favorites);
   active=selected>=0 && selected<source.Count?source[selected]:null;
   Items=new List<Server>(); CursorRow=-1;
   Rebuild(false); RevealSelection();
  }
  internal void SetCurrent(Server server) {
   active=server; CursorRow=Selected=Items.IndexOf(server); RevealSelection();
  }
  internal void ToggleFavorite(SubscriptionProfile profile,Server server) {
   string key=server.CheckKey();
   if(Favorites.Remove(server)) profile.Favorites.Remove(key);
   else { Favorites.Add(server); if(!profile.Favorites.Contains(key)) profile.Favorites.Add(key); }
   Rebuild(true);
  }
  internal static Dictionary<Server,string> BuildIndex(IEnumerable<Server> servers,System.Threading.CancellationToken token) {
   var result=new Dictionary<Server,string>();
   foreach(var s in servers) {
    token.ThrowIfCancellationRequested();
    var country=CountryFlags.Resolve(s.Name,s.Host);
    result[s]=(s.Name+" "+CountryFlags.SearchNames(country)+" "+s.Protocol+"/"+s.Transport+
     (s.Protocol=="ss"?" shadowsocks":s.Protocol=="hysteria2"?" hy2":"")).ToLowerInvariant().Replace('ё','е');
   }
   return result;
  }
  int Availability(Server server) {
   ServerCheckResult r;
   if(!Checks.TryGetValue(server,out r) || !r.CheckedAt.HasValue) return 1;
   return r.Text=="Доступен"?0:2;
  }
  int Latency(Server server) {
   ServerCheckResult r;
   return Checks.TryGetValue(server,out r) && r.Text=="Доступен" && r.LatencyMilliseconds.HasValue?r.LatencyMilliseconds.Value:int.MaxValue;
  }
  bool Stale(Server server,DateTimeOffset now) {
   ServerCheckResult r;
   return Checks.TryGetValue(server,out r) && r.IsStale(now);
  }
  internal void Rebuild(bool keepCursor) {
   var cursor=keepCursor && CursorRow>=0 && CursorRow<Items.Count?Items[CursorRow]:null;
   IEnumerable<Server> rows=source;
   if(FavoritesOnly) rows=rows.Where(Favorites.Contains);
   if(AvailableOnly) rows=rows.Where(s=>Availability(s)==0);
   string[] terms=Query.ToLowerInvariant().Replace('ё','е').Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
   if(terms.Length>0) {
    if(SearchIndex==null) rows=Enumerable.Empty<Server>();
    else rows=rows.Where(s=>terms.All(term=>SearchIndex[s].Contains(term)));
   }
   // Take one snapshot for the whole sort, even on a large subscription.
   var now=DateTimeOffset.UtcNow;
   switch(Order) {
    case ServerOrder.Pinned: if(Favorites.Count>0) rows=rows.OrderByDescending(Favorites.Contains); break;
    case ServerOrder.Latency: rows=rows.OrderBy(s=>Stale(s,now)).ThenBy(Latency).ThenBy(Availability); break;
    case ServerOrder.Availability: rows=rows.OrderBy(s=>Stale(s,now)).ThenBy(Availability).ThenBy(Latency); break;
    case ServerOrder.Name: rows=rows.OrderBy(Dashboard.ServerTitle,StringComparer.CurrentCultureIgnoreCase); break;
   }
   Items=rows.ToList(); Selected=Items.IndexOf(active); Hover=-1;
   CursorRow=cursor==null?-1:Items.IndexOf(cursor);
   if(CursorRow<0) CursorRow=Selected>=0?Selected:(Items.Count==0?-1:0);
   ScrollTo(keepCursor?Scroll:0);
  }
  internal void MoveCursor(int index) {
   if(Items.Count==0) { CursorRow=-1; return; }
   CursorRow=Math.Max(0,Math.Min(Items.Count-1,index));
   int y=CursorRow*RowPitch;
   if(y<Scroll) ScrollTo(y);
   else if(y+RowHeight>Scroll+Viewport) ScrollTo(y+RowHeight-Viewport);
  }
 }
}
