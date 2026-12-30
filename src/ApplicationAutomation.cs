using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
namespace Luna {
 public sealed class ApplicationRule {
  public string Executable,Profile;
  public bool Disabled;
  internal static List<ApplicationRule> Copy(List<ApplicationRule> source) {
   var copy=new List<ApplicationRule>();
   if(source!=null) foreach(var rule in source.Take(64)) {
    if(rule==null || string.IsNullOrEmpty(rule.Profile)) continue;
    try { copy.Add(new ApplicationRule {Executable=NetworkPolicy.NormalizePath(rule.Executable),Profile=rule.Profile,Disabled=rule.Disabled}); }
    catch(SafeException) {}
   }
   return copy;
  }
  internal static string Running(List<ApplicationRule> rules,Action<string> matched=null) {
   // Null means the inventory is incomplete. Never infer closure on access denied.
   bool uncertain=false;
   int session;
   using(var self=Process.GetCurrentProcess()) session=self.SessionId;
   foreach(var rule in rules) {
    if(rule.Disabled) continue;
    var p=new NetworkPolicy(); p.Applications.Add(rule.Executable);
    foreach(var path in p.ApplicationPaths()) {
     var candidates=Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path));
     try {
      foreach(var process in candidates) {
       try {
        if(process.SessionId==session && string.Equals(process.MainModule.FileName,path,StringComparison.OrdinalIgnoreCase))
         { if(matched!=null) matched(Path.GetFileName(rule.Executable));return rule.Profile; }
       } catch(InvalidOperationException) {uncertain=true;}
       catch(System.ComponentModel.Win32Exception) {uncertain=true;}
      }
     } finally {foreach(var process in candidates) process.Dispose();}
    }
   }
   return uncertain?null:"";
  }
 }
 internal sealed class ApplicationControl {
  Connection owned;
  bool suppressed;
  long emptySince=-1;
  internal bool Owns(Connection current) { return current!=null && current==owned; }
  internal long Remaining(long now,int seconds) {return emptySince<0?-1:Math.Max(0,seconds-(now-emptySince)/1000);}
  internal void Manual() { owned=null; suppressed=true; emptySince=-1; }
  internal void Own(Connection current) {owned=current; suppressed=false; emptySince=-1;}
  internal string Decide(Connection current,string active,string match,long now,int seconds,bool healthy) {
   if(owned!=null && current!=owned) Manual();
   if(match==null) { emptySince=-1; return null; }
   if(match!="") {
    emptySince=-1;
    if(suppressed || current!=null && (current!=owned || !healthy || current.Cancelled || active==match)) return null;
    return match;
   }
   suppressed=false;
   if(current==null || current!=owned || current.Cancelled || !healthy) {emptySince=-1;return null;}
   if(emptySince<0) emptySince=now;
   return now-emptySince>=Math.Max(5,Math.Min(3600,seconds))*1000L?"stop":null;
  }
 }
 public sealed partial class MainForm {
  readonly ApplicationControl appControl=new ApplicationControl();
  bool scanning,toolsOpen;
  long scanAfter;
  string autoSource="";
  bool CanScan {get {return !transient && !closing && !IsDisposed && !busy && !initializing && !toolsOpen && !choosingServer &&
   settings.AutomationEnabled && !sleeping && !dropdown && !details.Leftover && storageReady && !awaitingSwitch && settings.AppRules!=null && settings.AppRules.Count>0;}}
  async void PollApplications() {
   if(scanning || !CanScan || tickClock.ElapsedMilliseconds<scanAfter) return;
   scanning=true;
   var prior=connection; var source=settings.AppRules;
   try {
    var rules=ApplicationRule.Copy(source);
    if(rules.Count==0) return;
    string matched=""; string match=await Task.Run(()=>ApplicationRule.Running(rules,name=>matched=name));
    if(!CanScan || prior!=connection || source!=settings.AppRules) return;
    var action=appControl.Decide(connection,settings.ActiveProfile,match,tickClock.ElapsedMilliseconds,settings.AppStopSeconds,headerOnline);
    if(action==null) return;
    if(action!="stop") autoSource=matched;
    if(action=="stop") {await EndConnection(true);return;}
    var profile=settings.Profiles.FirstOrDefault(p=>p.Id==action);
    if(profile==null || profile.Selected<0 || profile.Selected>=profile.Servers.Count || settings.Network.NeedsSelection) return;
    if(connection!=null) {
     connection.SwitchServer(profile.Servers[profile.Selected]);
     awaitingSwitch=true; state="SWITCHING";
     log.History.End(true,DateTime.Now,tickClock.ElapsedMilliseconds);
     connectionTiming.Begin(tickClock.ElapsedMilliseconds,true);
    }
    ProfileStore.Switch(settings,action); ResetSession(); checks.Clear(); Save(); FillServers();
    if(connection==null) {
     var start=ToggleSession(true);
     ObserveAutoStart(start);
    }
   } catch { appControl.Manual(); log.Add("Авто-VPN приостановлен. Проверьте выбранное приложение и профиль."); }
   finally {scanning=false;scanAfter=tickClock.ElapsedMilliseconds+2000;}
  }
  async void ObserveAutoStart(Task start) {
   try {await start;} catch { appControl.Manual(); }
  }
 }
}
