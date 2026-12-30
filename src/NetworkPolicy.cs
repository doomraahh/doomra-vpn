using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Net;
namespace Luna {
 public sealed class NetworkPolicy {
  public string Mode="all";
  public List<string> Applications=new List<string>();
  public List<string> Domains=new List<string>();
  public bool ByDomain;
  public bool KillSwitch;
  internal List<string> RoutingEntries { get { return ByDomain?Domains:Applications; } }
  internal bool NeedsSelection { get { return Mode=="include" && RoutingEntries.Count==0; } }
  internal string SelectionHint { get { return ByDomain?"Добавьте хотя бы один сайт":"Добавьте хотя бы одно приложение"; } }
  internal string Scope {
   get {
    string scope="Весь трафик";
    if(Mode=="include") scope=(ByDomain?"Только сайты":"Только приложения")+" ("+RoutingEntries.Count+")";
    if(Mode=="exclude" && RoutingEntries.Count>0) scope=(ByDomain?"Все сайты, кроме ":"Все приложения, кроме ")+RoutingEntries.Count;
    if(NeedsSelection) scope=ByDomain?"Не выбраны сайты":"Не выбраны приложения";
    return scope;
   }
  }
  internal string CardScope {
   get {
    if(Mode=="all" || (Mode=="exclude" && RoutingEntries.Count==0)) return "Весь трафик";
    if(Mode=="exclude") return ByDomain?"Все, кроме выбранных сайтов":"Все, кроме выбранных приложений";
    return ByDomain?"Только выбранные сайты":"Только выбранные приложения";
   }
  }
  internal string Brief {
   get {
    string area=Mode=="all" || (Mode=="exclude" && RoutingEntries.Count==0)?"Весь трафик":
     (Mode=="include"?"Только ":"Кроме ")+RoutingEntries.Count+(ByDomain?" сайт.":" прил.");
    return area+" · KS "+(KillSwitch?"вкл.":"выкл.");
   }
  }
  internal string Summary {
   get {
    return Scope+"  ·  Kill switch "+(KillSwitch?"вкл.":"выкл.");
   }
  }
  internal bool SameRules(NetworkPolicy other) {
   return other!=null && Mode==other.Mode && KillSwitch==other.KillSwitch &&
    (Mode=="all" || (ByDomain==other.ByDomain && RoutingEntries.SequenceEqual(other.RoutingEntries,StringComparer.OrdinalIgnoreCase)));
  }
  internal void RequireSelection() {
   if(NeedsSelection) throw new SafeException(SelectionHint+" или включите VPN для всего трафика.");
  }
  public NetworkPolicy Snapshot() {
   if(Mode!="all" && Mode!="include" && Mode!="exclude") throw new SafeException("Неизвестный режим маршрутизации.");
   if(Applications==null || Applications.Count>64) throw new SafeException("Можно выбрать до 64 приложений.");
   if(Domains==null || Domains.Count>64) throw new SafeException("Можно выбрать до 64 сайтов.");
   var copy=new NetworkPolicy { Mode=Mode,KillSwitch=KillSwitch,ByDomain=ByDomain };
   foreach(string path in Applications) {
    string normalized=NormalizePath(path);
    if(!copy.Applications.Contains(normalized,StringComparer.OrdinalIgnoreCase)) copy.Applications.Add(normalized);
   }
   foreach(string domain in Domains) {
    string normalized=NormalizeDomain(domain);
    if(!copy.Domains.Contains(normalized,StringComparer.OrdinalIgnoreCase)) copy.Domains.Add(normalized);
   }
   return copy;
  }
  internal static string NormalizeDomain(string value) {
   const string message="Введите домен сайта или ссылку HTTP/HTTPS.";
   string input=(value??"").Trim();
   if(input.Length==0 || input.Length>2048 || input.Any(char.IsWhiteSpace) || input.Any(char.IsControl))
    throw new SafeException(message);
   Uri uri;
   if(!Uri.TryCreate(input.Contains("://")?input:"https://"+input,UriKind.Absolute,out uri) ||
      (uri.Scheme!="http" && uri.Scheme!="https") || uri.HostNameType!=UriHostNameType.Dns || uri.UserInfo.Length!=0 ||
      input.IndexOfAny(new[]{'*','\\','@'})>=0) throw new SafeException(message);
   string domain;
   try { domain=new IdnMapping { UseStd3AsciiRules=true }.GetAscii(uri.Host.TrimEnd('.')).ToLowerInvariant(); }
   catch(ArgumentException) { throw new SafeException(message); }
   IPAddress address;
   if(domain.Length>253 || !domain.Contains(".") || IPAddress.TryParse(domain,out address) ||
      domain.Split('.').Any(label=>label.Length==0 || label.Length>63)) throw new SafeException(message);
   return domain;
  }
  public static string NormalizePath(string path) {
   if(string.IsNullOrWhiteSpace(path) || path.Length>260 || path.Any(char.IsControl) || path.IndexOfAny(new[]{'*','?','"'})>=0 || path.StartsWith(@"\\") || path.Length<4 || !char.IsLetter(path[0]) || path.IndexOf(':',2)>=0 || path[1]!=':' || (path[2]!='\\' && path[2]!='/') || !path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)) throw new SafeException("Выберите локальный исполняемый файл .exe по полному пути.");
   try { return Path.GetFullPath(path); } catch { throw new SafeException("Некорректный путь приложения."); }
  }
  public bool UsesVpn(string path) {
   bool selected=ApplicationPaths().Contains(path,StringComparer.OrdinalIgnoreCase);
   return Mode=="all" || (Mode=="include"?selected:!selected);
  }
  internal string[] ApplicationPaths() {
   var paths=new HashSet<string>(Applications,StringComparer.OrdinalIgnoreCase);
   foreach(string selected in Applications) {
    string path=NormalizePath(selected);
    string directory=Path.GetDirectoryName(path),file=Path.GetFileName(path);
    Version version;
    string folder=Path.GetFileName(directory);
    if(folder.StartsWith("app-",StringComparison.OrdinalIgnoreCase) && Version.TryParse(folder.Substring(4),out version))
     directory=Path.GetDirectoryName(directory);
    string product=Path.GetFileName(directory);
    if(!new[]{"Discord","DiscordPTB","DiscordCanary"}.Contains(product,StringComparer.OrdinalIgnoreCase) ||
       (!string.Equals(file,product+".exe",StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(file,"Update.exe",StringComparison.OrdinalIgnoreCase))) continue;
    // Squirrel shortcuts point at a launcher; traffic comes from app-<version>.
    // Resolve installed versions at connection time, keeping exact paths for WFP too.
    try {
     if(!Directory.Exists(directory) || (File.GetAttributes(directory)&FileAttributes.ReparsePoint)!=0) continue;
     foreach(string name in new[]{product+".exe","Update.exe"}) {
      string launcher=Path.Combine(directory,name);
      if(File.Exists(launcher)) paths.Add(launcher);
     }
     foreach(string child in Directory.GetDirectories(directory,"app-*")) {
      if(!Version.TryParse(Path.GetFileName(child).Substring(4),out version) ||
         (File.GetAttributes(child)&FileAttributes.ReparsePoint)!=0) continue;
      string executable=Path.Combine(child,product+".exe");
      if(File.Exists(executable)) paths.Add(executable);
     }
    } catch(IOException) { }
    catch(UnauthorizedAccessException) { }
   }
   return paths.ToArray();
  }
  internal static string Apply(string json,NetworkPolicy policy,string workerPath) {
   var p=(policy??new NetworkPolicy()).Snapshot();
   p.RequireSelection();
   var config=Json.Read<Dictionary<string,object>>(json);
   if(!p.ByDomain && p.Mode=="include") {
    // Windows DNS Client is shared by selected and direct applications. Do not
    // make every application's name resolution depend on the proxy, or block
    // DNS bound to the physical adapter with sing-tun's global WFP filter.
    if(config.ContainsKey("dns")) ((Dictionary<string,object>)config["dns"])["final"]="bootstrap";
    if(config.ContainsKey("inbounds")) foreach(Dictionary<string,object> inbound in (System.Collections.IEnumerable)config["inbounds"])
     if((string)inbound["type"]=="tun") inbound["strict_route"]=false;
   }
   var route=(Dictionary<string,object>)config["route"];
   var rules=new List<object>();
   rules.Add(Configuration.Obj("process_path",new[]{XrayBridge.CorePath},"action","route","outbound","direct"));
   rules.Add(Configuration.Obj("port",53,"action","hijack-dns"));
   // Health probe belongs to our elevated worker and must never take the direct fallback.
   if(!string.IsNullOrEmpty(workerPath)) rules.Add(Configuration.Obj("process_path",new[]{Path.GetFullPath(workerPath)},"action","route","outbound","proxy"));
   if(p.Mode!="all" && p.RoutingEntries.Count>0) {
    string outbound=p.Mode=="include"?"proxy":"direct";
    if(p.ByDomain) {
     rules.Add(Configuration.Obj("action","sniff","sniffer",new[]{"http","tls","quic"}));
     rules.Add(Configuration.Obj("domain_suffix",p.Domains.ToArray(),"action","route","outbound",outbound));
    } else rules.Add(Configuration.Obj("process_path",p.ApplicationPaths(),"action","route","outbound",outbound));
   }
   route["rules"]=rules.ToArray(); route["final"]=p.Mode=="include"?"direct":"proxy";
   if(config.ContainsKey("dns")) ConfigureTunnelDns((Dictionary<string,object>)config["dns"],p);
   return Json.Write(config);
  }
  static void ConfigureTunnelDns(Dictionary<string,object> dns,NetworkPolicy policy) {
   if((string)dns["final"]!="remote") return;
   var servers=((System.Collections.IEnumerable)dns["servers"]).Cast<object>().ToList();
   var rules=new List<object>();
   if(policy.ByDomain && policy.Mode!="all" && policy.Domains.Count>0) {
    servers.Add(Configuration.Obj("type","fakeip","tag","site-dns","inet4_range","198.18.0.0/15","inet6_range","fd87:6c75:6e62::/48"));
    rules.Add(Configuration.Obj("domain_suffix",policy.Domains.ToArray(),"query_type",new[]{"A","AAAA"},"action","route","server","site-dns","rewrite_ttl",1));
   }
   // Both DoH endpoints go through the same VPN. Never fall back to bootstrap
   // for tunnel queries or retry a valid negative answer on the other address.
   servers.Add(Configuration.DnsOverHttps("remote-alt",Configuration.AlternateDns,true));
   rules.Add(Configuration.Obj("action","evaluate","server","remote","timeout","2s"));
   rules.Add(Configuration.Obj("match_response",true,"response_rcode","NOERROR","action","respond"));
   rules.Add(Configuration.Obj("match_response",true,"response_rcode","NXDOMAIN","action","respond"));
   rules.Add(Configuration.Obj("action","route","server","remote-alt","timeout","3s"));
   dns["servers"]=servers.ToArray();
   dns["rules"]=rules.ToArray();
  }
 }
}
