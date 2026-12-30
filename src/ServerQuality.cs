using System;
using System.Collections.Generic;
using System.Linq;
namespace Luna {
 internal enum CheckScope { Selected, Favorites, Visible, Profile, Failed }
 internal enum SessionOutcome { None, Connected, Failed, Dropped }
 internal sealed class SessionEvidence {
  bool connected,disrupted,finished,waiting;
  internal void Reset() { connected=disrupted=finished=waiting=false; }
  internal SessionOutcome Observe(string state) {
   if(state=="SWITCHING") Reset();
   if(finished) return SessionOutcome.None;
   if(state=="WAITING_NETWORK") waiting=true;
   if(state=="CONNECTED") {
    waiting=false;
    if(connected) return SessionOutcome.None;
    connected=true; disrupted=false;
    return SessionOutcome.Connected;
   }
   if(state=="STOPPED") {finished=true;return SessionOutcome.None;}
   if(state=="RETRYING" || state=="BLOCKED" || state.StartsWith("ERROR_",StringComparison.Ordinal)) {
    if(state!="RETRYING") finished=true;
    if(disrupted || waiting) return SessionOutcome.None;
    if(connected) {
     connected=false; disrupted=true;
     return SessionOutcome.Dropped;
    }
    // A refused UAC prompt, local service or WFP error says nothing about a server.
    if(state=="ERROR_AUTH" || state=="ERROR_NETWORK" || state=="ERROR_TLS" || state=="ERROR_DNS" ||
       state=="ERROR_REALITY" || state=="BLOCKED") return SessionOutcome.Failed;
   }
   return SessionOutcome.None;
  }
 }
 public sealed partial class SavedServerCheck {
  // Flat pairs (UTC seconds, result) avoid another object and repeated JSON
  // property names per observation. Latest check retains the legacy format.
  public long[] Previous,Sessions;
  internal const int Limit=5;
  static long[] Bound(long[] old,int count) {
   if(old==null || old.Length<2 || old.Length%2!=0) return null;
   var result=new long[Math.Min(old.Length,count*2)];
   Array.Copy(old,result,result.Length);return result;
  }
  internal void Trim() { Previous=Bound(Previous,Limit-1);Sessions=Bound(Sessions,Limit); }
  internal SavedServerCheck Copy() {
   return new SavedServerCheck { Status=Status,UnixSeconds=UnixSeconds,LatencyMilliseconds=LatencyMilliseconds,
    Previous=Bound(Previous,Limit-1),Sessions=Bound(Sessions,Limit) };
  }
  static long[] Push(long[] earlier,int count,long time,long value) {
   int length=earlier==null?0:Math.Min(earlier.Length,(count-1)*2);
   var next=new long[length+2]; next[0]=time;next[1]=value;
   if(length>0) Array.Copy(earlier,0,next,2,length);return next;
  }
  internal void Record(ServerCheckResult result) {
   if(result==null || !result.CheckedAt.HasValue) return;
   if(Read()!=null) Previous=Push(Previous,Limit-1,UnixSeconds,Status=="Доступен"?Math.Max(0,LatencyMilliseconds??0):Status=="Нет ответа"?-1:-2);
   Status=result.Text;UnixSeconds=result.CheckedAt.Value.ToUnixTimeSeconds();
   LatencyMilliseconds=Status=="Доступен"?result.LatencyMilliseconds:null;
  }
  internal void Record(SessionOutcome result,long time) {
   if(result!=SessionOutcome.None) Sessions=Push(Sessions,Limit,time,(long)result);
  }
  internal IEnumerable<ServerCheckResult> Results() {
   var latest=Read();if(latest!=null) yield return latest;
   if(Previous==null) yield break;
   for(int i=0;i+1<Previous.Length && i<2*(Limit-1);i+=2) {
    long v=Previous[i+1];
    if(v< -2 || v>int.MaxValue || Previous[i]<1 || Previous[i]>253402300799L) continue;
    yield return new ServerCheckResult(v==-2?"Ошибка проверки":v==-1?"Нет ответа":"Доступен",
     DateTimeOffset.FromUnixTimeSeconds(Previous[i]),v>0?(int?)v:null);
   }
  }
 }
 internal sealed class Recommendation {
  internal Server Server;
  internal int Success,Failures,Drops,Checks,Answers;
  internal double Median;
  internal DateTimeOffset CheckedAt;
  // Unknown session history has its own tier, never a fictitious percentage.
  int Tier {get {return Success>0 && Failures==0?0:Success+Failures==0?1:2;}}
  internal string Evidence {
   get {
    return "Прокси · "+Median.ToString("0.#")+" мс (медиана), ответов "+Answers+" из "+Checks+
     "\r\nVPN за 7 дней · "+(Success+Failures==0?"нет данных о подключениях":Success+" из "+(Success+Failures)+" успешных")+
     ", обрывов "+Drops+"\r\nПоследняя проверка · "+CheckedAt.ToLocalTime().ToString("dd.MM HH:mm:ss");
   }
  }
  internal static Recommendation Pick(IEnumerable<Server> servers,IDictionary<Server,SavedServerCheck> data,DateTimeOffset now) {
   int total=0,tested=0;
   var candidates=new List<Recommendation>();
   var seen=new HashSet<Server>();
   foreach(var server in servers) {
    if(!seen.Add(server) || ServerNames.IsAutoSelection(server)) continue;
    total++;
    SavedServerCheck saved;
    if(!data.TryGetValue(server,out saved) || saved==null) continue;
    var current=saved.Read();
    if(current==null || current.IsStale(now) || current.Text=="Ошибка проверки") continue;
    if(current.Text=="Нет ответа") {tested++;continue;}
    if(!current.LatencyMilliseconds.HasValue) continue;
    tested++;
    var fresh=saved.Results().Where(c=>!c.IsStale(now) && c.Text!="Ошибка проверки").ToArray();
    var samples=fresh.Where(c=>c.LatencyMilliseconds.HasValue).Select(c=>c.LatencyMilliseconds.Value).OrderBy(n=>n).ToArray();
    int mid=samples.Length/2;
    var row=new Recommendation { Server=server,CheckedAt=current.CheckedAt.Value,Checks=fresh.Length,
     Answers=fresh.Count(r=>r.Text=="Доступен"),Median=((double)samples[mid]+samples[(samples.Length-1)/2])/2 };
    long end=now.ToUnixTimeSeconds(),start=end-7*86400;
    var history=saved.Sessions;
    if(history!=null) for(int i=0;i+1<history.Length && i<2*SavedServerCheck.Limit;i+=2) {
     if(history[i]<start || history[i]>end) continue;
     switch((SessionOutcome)history[i+1]) {
      case SessionOutcome.Connected: row.Success++; break;
      case SessionOutcome.Failed: row.Failures++; break;
      case SessionOutcome.Dropped: row.Drops++; break;
     }
    }
    candidates.Add(row);
   }
   if(tested<Math.Min(2,total)) return null;
   // Lexicographic comparison: no conversion of drops into arbitrary milliseconds.
   return candidates.OrderBy(c=>c.Drops).ThenBy(c=>c.Tier)
    .ThenByDescending(c=>c.Success/(double)Math.Max(1,c.Success+c.Failures))
    .ThenByDescending(c=>(double)c.Answers/c.Checks).ThenBy(c=>c.Median)
    .ThenByDescending(c=>c.CheckedAt).FirstOrDefault();
  }
 }
 internal sealed partial class DashboardList {
  internal List<Server> Targets(CheckScope scope,Server target) {
   var all=source??Items;
   if(scope==CheckScope.Selected) return target!=null && all.Contains(target)?new List<Server>{target}:new List<Server>();
   if(scope==CheckScope.Favorites) return all.Where(Favorites.Contains).ToList();
   if(scope==CheckScope.Visible) return Indexing?new List<Server>():Items.ToList();
   if(scope==CheckScope.Failed) return all.Where(s=>Availability(s)==2).ToList();
   return new List<Server>(all);
  }
 }
}
