using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
namespace Luna {
 public static class Configuration {
  public const string CoreVersion="1.14.4";
  public const string CoreHash="8f30682ee198855440d2a7fe070d5d3653793b2d01bb8c85eea88f93bbe7c8b9";
  public const string InterfaceName="doomraVPN-TUN";
  internal const string AlternateDns="1.0.0.1";
  internal static Dictionary<string,object> DnsOverHttps(string tag,string address,bool throughProxy) {
   var server=Obj("type","https","tag",tag,"server",address,"path","/dns-query","tls",Obj("enabled",true,"server_name","cloudflare-dns.com"));
   if(throughProxy) server["detour"]="proxy";
   return server;
  }
  internal static string AlternateHysteriaBootstrap(string config) {
   var root=Json.Read<Dictionary<string,object>>(config);
   var proxy=(Dictionary<string,object>)((System.Collections.ArrayList)root["outbounds"])[0];
   IPAddress address;
   if((string)proxy["type"]!="hysteria2" || IPAddress.TryParse((string)proxy["server"],out address)) return config;
   // Only the VPN server name uses this direct lookup. Leave tunnel DNS and
   // the shared Windows resolver of application include mode unchanged.
   var dns=(Dictionary<string,object>)root["dns"];
   ((System.Collections.ArrayList)dns["servers"]).Add(DnsOverHttps("bootstrap-alt",AlternateDns,false));
   ((Dictionary<string,object>)proxy["domain_resolver"])["server"]="bootstrap-alt";
   return Json.Write(root);
  }
  public static Dictionary<string,object> Obj(params object[] pairs) { var d=new Dictionary<string,object>(); for(int i=0;i<pairs.Length;i+=2) d.Add((string)pairs[i],pairs[i+1]); return d; }
  public static string Build(Server s) { return Build(s,null); }
  public static string Build(Server s,Dictionary<string,object> proxyOverride) {
   Subscriptions.Validate(s);
   Subscriptions.CheckProviderNotice(s.Name);
   var proxy=proxyOverride??BuildOutbound(s);
   var dns=Obj("servers",new object[]{
    DnsOverHttps("remote","1.1.1.1",true),
    DnsOverHttps("bootstrap","1.1.1.1",false)
   },"final","remote","strategy","prefer_ipv4");
   var tun=Obj("type","tun","tag","tun-in","interface_name",InterfaceName,"address",new[]{"172.30.87.1/30","fd87:6c75:6e61::1/126"},"mtu",1500,"auto_route",true,"strict_route",true,"dns_mode","hijack","stack","mixed");
   var bypass=new System.Collections.Generic.List<string>();
   for(var hop=s;hop!=null;hop=hop.Dialer) { IPAddress ip; if(IPAddress.TryParse(hop.Host,out ip)) bypass.Add(ip+ (ip.AddressFamily==System.Net.Sockets.AddressFamily.InterNetwork?"/32":"/128")); }
   if(bypass.Count>0) tun["route_exclude_address"]=bypass.Distinct().ToArray();
   return Json.Write(Obj("log",Obj("level","warn","timestamp",false),"dns",dns,
    "inbounds",new object[]{tun},
    "outbounds",new object[]{proxy,Obj("type","direct","tag","direct")},
    "route",Obj("auto_detect_interface",true,"default_domain_resolver","remote","rules",new object[]{Obj("port",53,"action","hijack-dns")},"final","proxy")));
  }
  public static Dictionary<string,object> BuildOutbound(Server s) {
   Subscriptions.Validate(s); if(s.Transport=="xhttp" || s.Transport=="httpupgrade" || s.Dialer!=null || s.GrpcMultiMode || s.GrpcAuthority!="" || s.GrpcUserAgent!="" || s.GrpcInitialWindow!=0) throw new SafeException("Сервер требует локальный мост Xray.");
   var proxy=Obj("type",s.Protocol=="ss"?"shadowsocks":s.Protocol,"tag","proxy","server",s.Host,"server_port",s.Port,"domain_resolver",Obj("server","bootstrap","strategy","prefer_ipv4"));
   if(s.Protocol=="vless" || s.Protocol=="vmess") proxy["uuid"]=s.Uuid; else proxy["password"]=s.Password;
   if(s.Protocol=="tuic") {proxy["uuid"]=s.Uuid;proxy["congestion_control"]=s.CongestionControl;proxy["udp_relay_mode"]=s.UdpRelayMode;}
   if(s.Protocol=="vmess") { proxy["security"]=s.Cipher; proxy["alter_id"]=0; }
   if(s.Protocol=="ss") proxy["method"]=s.Method;
   if(s.Flow!="") proxy["flow"]=s.Flow;
   if(s.Security=="tls" || s.Security=="reality") {
    var tls=Obj("enabled",true,"server_name",s.Sni==""?s.Host:s.Sni);
    if(s.Alpn.Length>0) tls["alpn"]=s.Alpn;
    if(s.Fingerprint!="" || s.Security=="reality") tls["utls"]=Obj("enabled",true,"fingerprint",s.Fingerprint==""?"chrome":s.Fingerprint);
    if(s.Security=="reality") tls["reality"]=Obj("enabled",true,"public_key",s.PublicKey,"short_id",s.ShortId);
    proxy["tls"]=tls;
   }
   if(s.Transport=="ws") {
    var transport=Obj("type","ws","path",s.Path==""?"/":s.Path);
    if(s.TransportHost!="") transport["headers"]=Obj("Host",s.TransportHost);
    proxy["transport"]=transport;
   }
   if(s.Transport=="grpc") {
    var grpc=Obj("type","grpc","service_name",s.ServiceName);
    if(s.GrpcIdleSeconds>0) grpc["idle_timeout"]=Math.Max(10,s.GrpcIdleSeconds)+"s";
    if(s.GrpcPingSeconds>0) grpc["ping_timeout"]=s.GrpcPingSeconds+"s";
    if(s.GrpcPermitWithoutStream) grpc["permit_without_stream"]=true;
    proxy["transport"]=grpc;
   }
   if(s.Protocol=="hysteria2" && s.Obfs!="") proxy["obfs"]=Obj("type",s.Obfs,"password",s.ObfsPassword);
   return proxy;
  }
  internal static VerifiedCore OpenCore(string path,System.Threading.CancellationToken token) {
   return VerifiedCore.Acquire(path,CoreHash,"Не найден sing-box.exe рядом с приложением. Запустите tools/fetch-core.ps1.","Контрольная сумма sing-box.exe не совпадает. Подключение отменено.",token);
  }
  public static void VerifyCore(string path) { using(OpenCore(path,System.Threading.CancellationToken.None)) {} }
  // No plaintext configuration files: sing-box accepts a JSON stream as -c stdin.
  public static ProcessStartInfo StartInfo(string path,string verb) {
   return new ProcessStartInfo(path,verb+" -c stdin") { UseShellExecute=false,RedirectStandardInput=true,RedirectStandardError=true,RedirectStandardOutput=true,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(Path.GetFullPath(path)) };
  }
  public static void Check(string path,string config) { Check(path,config,System.Threading.CancellationToken.None); }
  public static void Check(string path,string config,System.Threading.CancellationToken token) {
   using(var core=OpenCore(path,token)) Check(core,config,token);
  }
  internal static void Check(VerifiedCore core,string config,System.Threading.CancellationToken token) {
   CoreProcess.Check(core,StartInfo(core.Path,"check"),config,token,10000,"Проверка конфигурации превысила 10 с.","sing-box отклонил конфигурацию. Проверьте поддержку параметров сервера.");
  }
 }
}

