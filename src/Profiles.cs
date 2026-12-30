using System;
using System.Collections.Generic;
using System.Linq;
namespace Luna {
 public sealed class SubscriptionProfile {
  public string Id=Guid.NewGuid().ToString("N"),Name="Основной",Subscription="";
  public string DirectUrl="";
  public bool LocalImport;
  internal string SourceUrl { get { return DirectUrl==""?Subscription:DirectUrl; } }
  // Null occurs only in a legacy profile which shared the installation preference.
  public bool? SendDeviceId;
  public long WarnedExpiry;
  public int WarnedDays;
  public SubscriptionInfo Info;
  public List<Server> Servers=new List<Server>();
  public Dictionary<string,SavedServerCheck> Checks=new Dictionary<string,SavedServerCheck>();
  public List<string> Favorites=new List<string>();
  public int Selected;
 }
 internal static class ProfileStore {
  internal const int MaximumProfiles=24,MaximumServers=10000;
  internal static string CleanName(string name) {
   if(name==null || name.Any(char.IsControl)) throw new SafeException("Название не должно содержать управляющие символы.");
   name=name.Trim(); if(name.Length<1 || name.Length>48) throw new SafeException("Название профиля: от 1 до 48 символов.");
   return name;
  }
  internal static void Initialize(Settings settings) {
   if(settings.Profiles==null) settings.Profiles=new List<SubscriptionProfile>();
   if(settings.Profiles.Count==0 && !settings.ProfilesInitialized) {
    var profile=new SubscriptionProfile { Subscription=settings.Subscription??"",Info=settings.SubscriptionInfo,Servers=settings.Servers??new List<Server>(),Selected=settings.Selected };
    settings.Profiles.Add(profile); settings.ActiveProfile=profile.Id;
   }
   settings.ProfilesInitialized=true;
   if(settings.Profiles.Count>MaximumProfiles || settings.Profiles.Any(p=>p==null || p.Servers==null || p.Subscription==null || p.Id==null || !System.Text.RegularExpressions.Regex.IsMatch(p.Id,@"^[a-f0-9]{32}$")) || settings.Profiles.Select(p=>p.Id).Distinct().Count()!=settings.Profiles.Count || settings.Profiles.Sum(p=>(long)p.Servers.Count)>MaximumServers) throw new SafeException("Повреждён список профилей.");
   foreach(var profile in settings.Profiles) {
    profile.DirectUrl=profile.DirectUrl??"";
    if(!profile.SendDeviceId.HasValue)
     profile.SendDeviceId=profile.Subscription.Length!=0 && settings.SendDeviceId;
    profile.Name=CleanName(profile.Name);
    if(profile.Checks==null || profile.Checks.Count>MaximumServers) profile.Checks=new Dictionary<string,SavedServerCheck>();
    foreach(var check in profile.Checks.Values) if(check!=null) check.Trim();
    if(profile.Favorites==null || profile.Favorites.Count>MaximumServers) profile.Favorites=new List<string>();
    else profile.Favorites=profile.Favorites.Where(k=>k!=null && k.Length==44).Distinct().ToList();
    var selected=profile.Selected>=0 && profile.Selected<profile.Servers.Count?profile.Servers[profile.Selected]:null;
    bool autoSeen=false;
    if(profile.Servers.RemoveAll(s=> { if(!ServerNames.IsAutoSelection(s)) return false; if(autoSeen) return true; autoSeen=true; return false; })>0)
     profile.Selected=selected==null?0:Math.Max(0,profile.Servers.IndexOf(selected));
   }
   var current=Current(settings)??settings.Profiles.FirstOrDefault(); if(current==null) Clear(settings); else Apply(settings,current);
  }
  internal static SubscriptionProfile Current(Settings settings) { return settings.Profiles.FirstOrDefault(p=>p.Id==settings.ActiveProfile); }
  internal static void AdoptProfiles(Settings settings,Settings saved) {
   settings.Profiles=saved.Profiles; settings.ProfilesInitialized=true;
   Apply(settings,Current(saved));
  }
  static void Clear(Settings settings) { settings.ActiveProfile=""; settings.Subscription=""; settings.SubscriptionInfo=null; settings.Servers=new List<Server>(); settings.Selected=0; }
  static void Apply(Settings settings,SubscriptionProfile profile) {
   settings.ActiveProfile=profile.Id; settings.Subscription=profile.Subscription; settings.SubscriptionInfo=profile.Info; settings.Servers=profile.Servers; settings.Selected=profile.Selected;
  }
  internal static void Capture(Settings settings) {
   if(settings.Profiles==null || settings.Profiles.Count==0) { if(!settings.ProfilesInitialized) Initialize(settings); else Clear(settings); return; }
   var current=Current(settings); if(current==null) throw new SafeException("Текущий профиль не найден.");
   current.Subscription=settings.Subscription; current.Info=settings.SubscriptionInfo; current.Servers=settings.Servers; current.Selected=settings.Selected;
  }
  internal static void Switch(Settings settings,string id) {
   var profile=settings.Profiles.FirstOrDefault(p=>p.Id==id); if(profile==null) throw new SafeException("Профиль не найден.");
   Capture(settings); Apply(settings,profile);
  }
  internal static void Remove(Settings settings,string id) {
   var target=settings.Profiles.FirstOrDefault(p=>p.Id==id); if(target==null) throw new SafeException("Профиль не найден.");
   Capture(settings); int index=settings.Profiles.IndexOf(target); bool active=settings.ActiveProfile==id;
   if(settings.AppRules!=null) settings.AppRules.RemoveAll(rule=>rule!=null && rule.Profile==id);
   settings.Profiles.Remove(target); settings.ProfilesInitialized=true;
   if(settings.Profiles.Count==0) Clear(settings); else if(active) Apply(settings,settings.Profiles[Math.Min(index,settings.Profiles.Count-1)]);
  }
  internal static void Rename(Settings settings,string id,string name) {
   string clean=CleanName(name); var profile=settings.Profiles.FirstOrDefault(p=>p.Id==id); if(profile==null) throw new SafeException("Профиль не найден.");
   profile.Name=clean;
  }
  internal static bool Upsert(Settings settings,string id,string name,string url,SubscriptionInfo info,List<Server> servers,string directUrl="",bool localImport=false,Dictionary<Server,ServerCheckResult> restored=null,List<Server> restoredFavorites=null,Dictionary<Server,SavedServerCheck> quality=null) {
   string clean=CleanName(name); Capture(settings);
   var profile=id==null?null:settings.Profiles.FirstOrDefault(p=>p.Id==id);
   if(id!=null && profile==null) throw new SafeException("Профиль не найден.");
   if(profile==null && settings.Profiles.Count>=MaximumProfiles) throw new SafeException("Можно добавить до 24 профилей.");
   if(servers==null || settings.Profiles.Where(p=>p!=profile).Sum(p=>(long)p.Servers.Count)+servers.Count>MaximumServers) throw new SafeException("Слишком много серверов во всех профилях.");
   if(profile==null) { profile=new SubscriptionProfile { SendDeviceId=false }; settings.Profiles.Add(profile); }
   // A list index is not an identity. A rename or reorder must not move a live tunnel.
   bool refresh=url.Length!=0 && profile.Subscription==url;
   int selected=refresh && profile.Servers.Count>0?-1:0;
   string previous=profile.Selected>=0 && profile.Selected<profile.Servers.Count?profile.Servers[profile.Selected].CheckKey():null;
   bool matched=false;
   if(previous!=null || profile.Checks.Count>0 || profile.Favorites.Count>0) {
    var kept=new Dictionary<string,SavedServerCheck>();
    var favorites=new HashSet<string>(profile.Favorites);
    var retained=new List<string>();
    for(int i=0;i<servers.Count;i++) {
     string key=servers[i].CheckKey();
     if(favorites.Remove(key)) {
      retained.Add(key);
      if(restoredFavorites!=null) restoredFavorites.Add(servers[i]);
     }
     if(!matched && key==previous) { selected=i; matched=true; }
     SavedServerCheck check;
     if(!profile.Checks.TryGetValue(key,out check) || check==null) continue;
     kept[key]=check;
     if(quality!=null) quality[servers[i]]=check;
     if(restored!=null) { var result=check.Read(); if(result!=null) restored[servers[i]]=result; }
    }
    profile.Checks=kept;
    profile.Favorites=retained;
   }
   if(!refresh || info==null || profile.Info==null || info.Expire!=profile.Info.Expire) {profile.WarnedExpiry=0;profile.WarnedDays=0;}
   profile.Name=clean; profile.Subscription=url; profile.DirectUrl=directUrl;
   profile.LocalImport=localImport;
   profile.Info=info; profile.Servers=servers; profile.Selected=selected; Apply(settings,profile);
   return matched;
  }
 }
}
