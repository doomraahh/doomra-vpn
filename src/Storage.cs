using System;
using System.Collections.Generic;
using System.IO;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
namespace Luna {
 public class Settings {
  public List<SubscriptionProfile> Profiles=new List<SubscriptionProfile>();
  public string ActiveProfile="";
  public bool ProfilesInitialized;
  public bool LightTheme;
  // Migration only. Encode writes just LightTheme.
  public bool GlassTheme,LiveGlassTheme,AppleTheme;
  internal ThemeMode Theme {
   get { return (LightTheme || AppleTheme) && !GlassTheme && !LiveGlassTheme?ThemeMode.Light:ThemeMode.Dark; }
   set { LightTheme=value==ThemeMode.Light; GlassTheme=LiveGlassTheme=AppleTheme=false; }
  }
  public NetworkPolicy Network=new NetworkPolicy();
  public string Subscription="";
  public SubscriptionInfo SubscriptionInfo;
  public bool SendDeviceId=true;
  public string DeviceId="";
  public List<Server> Servers=new List<Server>();
  public int Selected=0;
  public bool AutoReconnect=true,ExpiryAlerts=true,CheckOnLaunch=true;
  public bool ConnectAtLogin,StartHidden,ExitOnClose,ReduceMotion;
  public bool AutomationEnabled=true,TrayNotifications=true;
  public List<ApplicationRule> AppRules=new List<ApplicationRule>();
  public int AppStopSeconds=60;
 }
 internal sealed class ProfileSizeException : SafeException {
  internal ProfileSizeException() : base("Настройки слишком велики. Уменьшите список серверов или число профилей и повторите попытку.") {}
 }
 public static class Storage {
  const int FileLimit=16*1024*1024;
  // Only private DPAPI files get the larger budget. Network JSON stays bounded separately.
  static System.Web.Script.Serialization.JavaScriptSerializer SettingsCodec() {
   return new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength=FileLimit,RecursionLimit=32 };
  }
  static byte[] Encode(Settings settings) {
   ProfileStore.Capture(settings);
   foreach(var profile in settings.Profiles)
    if((profile.Subscription??"").Length>Subscriptions.Limit || (profile.DirectUrl??"").Length>Subscriptions.Limit) throw new ProfileSizeException();
   // The former top-level Servers/Subscription/Selected fields are runtime mirrors.
   // Load still accepts the old representation and Initialize reconstructs the mirrors.
   string json;
   try {
    json=SettingsCodec().Serialize(new {
     settings.Profiles,settings.ProfilesInitialized,settings.ActiveProfile,LightTheme=settings.Theme==ThemeMode.Light,
     settings.Network,settings.SendDeviceId,settings.DeviceId,settings.AutoReconnect,settings.ExpiryAlerts,settings.CheckOnLaunch,settings.ConnectAtLogin,settings.StartHidden,settings.ExitOnClose,settings.ReduceMotion,settings.AutomationEnabled,settings.TrayNotifications,settings.AppRules,settings.AppStopSeconds
    });
   } catch(InvalidOperationException) { throw new ProfileSizeException(); }
   if(Encoding.UTF8.GetByteCount(json)>FileLimit) throw new ProfileSizeException();
   return Encoding.UTF8.GetBytes(json);
  }
  // Called by the UI owner before handing data to the serial writer. Strings
  // are immutable; every mutable part of the settings graph is copied directly.
  internal static Settings Snapshot(Settings settings) {
   ProfileStore.Capture(settings);
   var servers=new Dictionary<Server,Server>();
   var lists=new Dictionary<List<Server>,List<Server>>();
   var copy=new Settings {
    ActiveProfile=settings.ActiveProfile,ProfilesInitialized=settings.ProfilesInitialized,Theme=settings.Theme,
    Subscription=settings.Subscription,SubscriptionInfo=CopyInfo(settings.SubscriptionInfo),SendDeviceId=settings.SendDeviceId,
    DeviceId=settings.DeviceId,Selected=settings.Selected,AutoReconnect=settings.AutoReconnect,ExpiryAlerts=settings.ExpiryAlerts,CheckOnLaunch=settings.CheckOnLaunch,ConnectAtLogin=settings.ConnectAtLogin,
    Servers=CopyServers(settings.Servers,servers,lists),Network=CopyNetwork(settings.Network)
   };
   copy.StartHidden=settings.StartHidden;copy.ExitOnClose=settings.ExitOnClose;
   copy.ReduceMotion=settings.ReduceMotion;copy.AutomationEnabled=settings.AutomationEnabled;copy.TrayNotifications=settings.TrayNotifications;
   copy.AppStopSeconds=settings.AppStopSeconds;
   copy.AppRules=ApplicationRule.Copy(settings.AppRules);
   foreach(var profile in settings.Profiles) {
    var p=new SubscriptionProfile { Id=profile.Id,Name=profile.Name,Subscription=profile.Subscription,DirectUrl=profile.DirectUrl,
     SendDeviceId=profile.SendDeviceId,WarnedDays=profile.WarnedDays,WarnedExpiry=profile.WarnedExpiry,
     LocalImport=profile.LocalImport,Info=CopyInfo(profile.Info),Selected=profile.Selected,Servers=CopyServers(profile.Servers,servers,lists) };
    if(profile.Favorites!=null) p.Favorites.AddRange(profile.Favorites);
    if(profile.Checks!=null) foreach(var item in profile.Checks) {
     var check=item.Value;
     p.Checks[item.Key]=check==null?null:check.Copy();
    }
    copy.Profiles.Add(p);
   }
   return copy;
  }
  static NetworkPolicy CopyNetwork(NetworkPolicy policy) {
   if(policy==null) return new NetworkPolicy();
   return new NetworkPolicy { Mode=policy.Mode,ByDomain=policy.ByDomain,KillSwitch=policy.KillSwitch,
    Applications=policy.Applications==null?null:new List<string>(policy.Applications),Domains=policy.Domains==null?null:new List<string>(policy.Domains) };
  }
  static SubscriptionInfo CopyInfo(SubscriptionInfo info) {
   return info==null?null:new SubscriptionInfo { Upload=info.Upload,Download=info.Download,Total=info.Total,Expire=info.Expire,UpdatedAt=info.UpdatedAt };
  }
  static List<Server> CopyServers(List<Server> source,Dictionary<Server,Server> servers,Dictionary<List<Server>,List<Server>> lists) {
   if(source==null) return null;
   List<Server> copy; if(lists.TryGetValue(source,out copy)) return copy;
   copy=new List<Server>(source.Count); lists.Add(source,copy);
   foreach(var server in source) copy.Add(CopyServer(server,servers,0));
   return copy;
  }
  static Server CopyServer(Server server,Dictionary<Server,Server> copies,int depth) {
   if(server==null) return null;
   Server copy; if(copies.TryGetValue(server,out copy)) return copy;
   if(depth>32) throw new SafeException("Слишком сложная цепочка серверов в профиле.");
   copy=new Server {
    Name=server.Name,Protocol=server.Protocol,Host=server.Host,Password=server.Password,Uuid=server.Uuid,Method=server.Method,
    Security=server.Security,Sni=server.Sni,Fingerprint=server.Fingerprint,PublicKey=server.PublicKey,ShortId=server.ShortId,
    Flow=server.Flow,Transport=server.Transport,Path=server.Path,TransportHost=server.TransportHost,ServiceName=server.ServiceName,Cipher=server.Cipher,
    XhttpMode=server.XhttpMode,Obfs=server.Obfs,ObfsPassword=server.ObfsPassword,XhttpPadding=server.XhttpPadding,
    XhttpPostBytes=server.XhttpPostBytes,XhttpPostInterval=server.XhttpPostInterval,
    XhttpMux=server.XhttpMux==null?null:new Dictionary<string,string>(server.XhttpMux),XhttpNoGrpcHeader=server.XhttpNoGrpcHeader,
    GrpcPermitWithoutStream=server.GrpcPermitWithoutStream,GrpcIdleSeconds=server.GrpcIdleSeconds,GrpcPingSeconds=server.GrpcPingSeconds,
    GrpcAuthority=server.GrpcAuthority,GrpcUserAgent=server.GrpcUserAgent,GrpcMultiMode=server.GrpcMultiMode,
    GrpcInitialWindow=server.GrpcInitialWindow,CongestionControl=server.CongestionControl,UdpRelayMode=server.UdpRelayMode,
    Alpn=server.Alpn==null?null:(string[])server.Alpn.Clone(),Port=server.Port
   };
   copies.Add(server,copy); copy.Dialer=CopyServer(server.Dialer,copies,depth+1); return copy;
  }
  internal static bool ValidDeviceId(string id) {
   return !string.IsNullOrEmpty(id) && System.Text.RegularExpressions.Regex.IsMatch(id,@"^[a-zA-Z0-9=-]{10,64}\z");
  }
  internal static void EnsureDeviceId(Settings settings) {
   if(string.IsNullOrEmpty(settings.DeviceId)) settings.DeviceId="Luna-"+Guid.NewGuid().ToString("N");
   if(!ValidDeviceId(settings.DeviceId)) throw new SafeException("Сохранённый ID установки повреждён. Автоматическая смена HWID отключена, чтобы не создавать новые устройства у провайдера.");
  }
  public static string Folder { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LunaVPN"); } }
  public static void PrivateDirectory(string path) {
   Directory.CreateDirectory(path);
   var acl=new DirectorySecurity(); acl.SetAccessRuleProtection(true,false);
   acl.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User,FileSystemRights.FullControl,InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
   acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid,null),FileSystemRights.FullControl,InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
   Directory.SetAccessControl(path,acl);
  }
  static byte[] Protect(Settings settings) {
   byte[] plain=Encode(settings); byte[] encrypted;
   try { encrypted=ProtectedData.Protect(plain,null,DataProtectionScope.CurrentUser); } finally { Array.Clear(plain,0,plain.Length); }
   if(encrypted.Length>FileLimit) throw new ProfileSizeException();
   return encrypted;
  }
  internal static string Backup(string path) { return path+".bak"; }
  static void Publish(string temp,string target) {
   if(File.Exists(target)) File.Replace(temp,target,null);
   else File.Move(temp,target);
  }
  static void Stage(string temp,byte[] encrypted) {
   using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
    stream.Write(encrypted,0,encrypted.Length);
    stream.Flush(true);
   }
  }
  public static void Save(string path,Settings settings) {
   PrivateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
   byte[] encrypted;
   try { encrypted=Protect(settings); }
   catch(ProfileSizeException) {
    // Drop optional observations before rejecting a previously usable profile.
    var compact=Snapshot(settings); bool trimmed=false;
    foreach(var p in compact.Profiles) foreach(var item in p.Checks.Values)
     if(item!=null && (item.Previous!=null || item.Sessions!=null)) {
      item.Previous=item.Sessions=null; trimmed=true;
     }
    try {
     if(!trimmed) throw new ProfileSizeException();
     encrypted=Protect(compact);
    } catch(ProfileSizeException) {
     // Latest probe results are also expendable. Never truncate profile data.
     bool any=false;
     foreach(var p in compact.Profiles) if(p.Checks.Count!=0) { p.Checks.Clear();any=true; }
     if(!any) throw;
     encrypted=Protect(compact);
    }
   }
   string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp",mirror=temp+".bak.tmp";
   try {
    Stage(temp,encrypted);
    // Verify the exact encrypted candidate with the normal reader. Publish a
    // current mirror first so a committed deletion can never revive old secrets.
    Load(temp);
    Stage(mirror,encrypted);
    // A read-only or exclusively locked primary must not advance the backup.
    using(var primary=File.Exists(path)?new FileStream(path,FileMode.Open,FileAccess.Write,FileShare.Read|FileShare.Delete):null) {
     Publish(mirror,Backup(path));
     Publish(temp,path);
    }
   } finally { File.Delete(temp); File.Delete(mirror); }
  }
  internal static Settings Recover(string path,Func<DateTime,bool> confirm) {
   var backup=Backup(path);
   if(!File.Exists(backup)) throw new SafeException("Резервная копия не найдена.");
   // Deny replacement or edits between validation, dated consent and restore.
   using(var locked=new FileStream(backup,FileMode.Open,FileAccess.Read,FileShare.Read)) {
    var verified=Load(backup);
    if(!confirm(File.GetLastWriteTime(backup))) return null;
    PrivateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
    string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
    try {
     Stage(temp,File.ReadAllBytes(backup));
     Publish(temp,path);return verified;
    } finally { File.Delete(temp); }
   }
  }
  public static Settings Load(string path) {
   if(!File.Exists(path)) {
    if(File.Exists(Backup(path))) throw new SafeException("Основной файл настроек отсутствует.");
    return new Settings();
   }
   return ReadVerified(path);
  }
  internal static Settings ReadVerified(string path) {
   try {
    // Read a single file generation, without delaying a concurrent atomic replacement.
    byte[] encrypted;
    using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete)) {
     if(file.Length==0 || file.Length>FileLimit) throw new Exception();
     encrypted=new byte[(int)file.Length];
     for(int position=0;position<encrypted.Length;) {
      int n=file.Read(encrypted,position,encrypted.Length-position);
      if(n==0) throw new EndOfStreamException();
      position+=n;
     }
    }
    byte[] plain=ProtectedData.Unprotect(encrypted,null,DataProtectionScope.CurrentUser);
    try {
     var settings=SettingsCodec().Deserialize<Settings>(Encoding.UTF8.GetString(plain));
     if(settings==null || settings.Servers==null || settings.Servers.Count>ProfileStore.MaximumServers) throw new Exception();
     if(settings.GlassTheme || settings.LiveGlassTheme) settings.Theme=ThemeMode.Dark;
     else if(settings.AppleTheme) settings.Theme=ThemeMode.Light;
     settings.Network=(settings.Network??new NetworkPolicy()).Snapshot();
     settings.AppRules=ApplicationRule.Copy(settings.AppRules);
     settings.AppStopSeconds=Math.Max(5,Math.Min(3600,settings.AppStopSeconds));
     ProfileStore.Initialize(settings);
     foreach(var profile in settings.Profiles) foreach(var s in profile.Servers) Subscriptions.Validate(s);
     return settings;
    }
    finally { Array.Clear(plain,0,plain.Length); }
   } catch { throw new SafeException("Не удалось прочитать защищённые настройки. Файл сохранён; восстановите резервную копию или переименуйте settings.dat."); }
  }
 }
 public class Diagnostics {
  internal const int MaximumEntries=200;
  internal readonly ConnectionHistory History=new ConnectionHistory();
  readonly List<string> connectionEntries=new List<string>(MaximumEntries);
  readonly List<string> checkEntries=new List<string>(MaximumEntries);
  int consecutive;
  bool probeStarted;
  public void Add(string safeMessage) {
   lock(connectionEntries) {
    consecutive=0; probeStarted=false;
    Append(connectionEntries,safeMessage);
   }
  }
  internal void AddEvent(ConnectionEvent item) {
   lock(connectionEntries) {
    // Keep an in-progress probe out of the bounded queue once a run begins.
    // Failures and unrelated events always terminate the run.
    if(item.Code=="PROBE_START" && consecutive>0) return;
    if(item.Code!="PROBE_OK") {
     consecutive=0; probeStarted=item.Code=="PROBE_START";
     Append(connectionEntries,item.Diagnostic);
     return;
    }
    if(probeStarted || consecutive>0) connectionEntries.RemoveAt(connectionEntries.Count-1);
    probeStarted=false;
    consecutive++;
    Append(connectionEntries,item.Diagnostic+(consecutive>1?" Успешных проверок подряд — "+consecutive+".":""));
   }
  }
  public void AddCheck(string safeMessage) { lock(checkEntries) Append(checkEntries,safeMessage); }
  static void Append(List<string> entries,string safeMessage) {
   if(entries.Count==MaximumEntries) entries.RemoveAt(0);
   entries.Add(DateTime.Now.ToString("HH:mm:ss",System.Globalization.CultureInfo.InvariantCulture)+"  "+safeMessage);
  }
  public void Clear() { Clear(false); }
  public void Clear(bool checks) {
   var entries=checks?checkEntries:connectionEntries;
   lock(entries) { entries.Clear(); if(!checks) { consecutive=0; probeStarted=false; } }
  }
  public string Report() { return Report(false); }
  public string Report(bool checks) {
   var entries=checks?checkEntries:connectionEntries;
   string[] snapshot;
   lock(entries) snapshot=entries.ToArray();
   string title=checks?"Журнал проверок":"Журнал подключений";
   return FormatReport(title,snapshot);
  }
  internal static string FormatReport(string title,IEnumerable<string> snapshot) {
   return "VPN 1.06 | sing-box "+Configuration.CoreVersion+" | Xray "+XrayBridge.Version+" | Windows "+Environment.OSVersion.Version+
    "\r\n"+title+"\r\nБез URI, имён серверов, адресов, паролей и ключей. Сырые логи ядра не сохраняются.\r\n\r\n"+string.Join("\r\n",snapshot);
  }
 }
}
