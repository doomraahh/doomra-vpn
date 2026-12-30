using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace Luna {
 internal static class TunnelDnsTests {
  static Dictionary<string,object> O(params object[] entries) {return Configuration.Obj(entries);}
  static Dictionary<string,object> Config(NetworkPolicy policy) {
   var s=Subscriptions.Parse("hy2://unit@example.net:443").Servers[0];
   string config=NetworkPolicy.Apply(Configuration.Build(s),policy,@"C:\VPN\doomraVPN.exe");
   Configuration.Check(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"sing-box.exe"),config);
   return Json.Read<Dictionary<string,object>>(config);
  }
  static Dictionary<string,object>[] Items(object items) {
   return ((IEnumerable)items).Cast<Dictionary<string,object>>().ToArray();
  }
  internal static void Run(Action<string,Action> test,Action<bool> assert) {
   test("Alternate bootstrap changes only native Hysteria2 host resolution and retains TLS and routing",delegate {
    foreach(string mode in new[]{"all","include"}) {
     var policy=new NetworkPolicy {Mode=mode,KillSwitch=true};policy.Applications.Add(@"C:\Apps\Unit.exe");
     var original=Config(policy);
     string alternate=Configuration.AlternateHysteriaBootstrap(Json.Write(original));
     Configuration.Check(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"sing-box.exe"),alternate);
     var modified=Json.Read<Dictionary<string,object>>(alternate);
     var dns=(Dictionary<string,object>)modified["dns"];
     var resolvers=(ArrayList)dns["servers"];
     var extra=(Dictionary<string,object>)resolvers[resolvers.Count-1];
     assert((string)extra["tag"]=="bootstrap-alt" && (string)extra["server"]=="1.0.0.1" &&
      (string)extra["type"]=="https" && !extra.ContainsKey("detour") && (bool)((Dictionary<string,object>)extra["tls"])["enabled"]);
     var lookup=(Dictionary<string,object>)Items(modified["outbounds"])[0]["domain_resolver"];
     assert((string)lookup["server"]=="bootstrap-alt");
     lookup["server"]="bootstrap";resolvers.Remove(extra);
     assert(Json.Write(original)==Json.Write(modified));
    }
    foreach(string uri in new[]{"hy2://unit@192.0.2.1:443","trojan://unit@example.net:443"}) {
     string original=Configuration.Build(Subscriptions.Parse(uri).Servers[0]);
     assert(Configuration.AlternateHysteriaBootstrap(original)==original);
    }
   });
   test("Tunnel DoH fallback cannot use direct bootstrap or override split DNS rules",delegate {
    foreach(string mode in new[]{"include","exclude","all"}) foreach(bool sites in new[]{true,false}) {
     var policy=new NetworkPolicy {Mode=mode,ByDomain=sites,KillSwitch=true};
     policy.Domains.Add("example.org");policy.Applications.Add(@"C:\Apps\Unit.exe");
     var dns=(Dictionary<string,object>)Config(policy)["dns"];
     var servers=Items(dns["servers"]);
     if(mode=="include" && !sites) {
      assert((string)dns["final"]=="bootstrap" && !dns.ContainsKey("rules") && servers.Length==2);
      continue;
     }
     var rules=Items(dns["rules"]);
     var primary=servers.Single(s=>(string)s["tag"]=="remote");
     var backup=servers.Single(s=>(string)s["tag"]=="remote-alt");
     assert((string)primary["server"]!=(string)backup["server"]);
     foreach(var resolver in new[]{primary,backup}) {
      var tls=(Dictionary<string,object>)resolver["tls"];
      assert((string)resolver["type"]=="https" && (string)resolver["detour"]=="proxy" &&
       (bool)tls["enabled"] && (string)tls["server_name"]=="cloudflare-dns.com" && !tls.ContainsKey("insecure"));
     }
     if(sites && mode!="all") assert((string)rules[0]["server"]=="site-dns");
     assert((string)dns["final"]=="remote" && (string)rules.Last()["server"]=="remote-alt");
     assert(!rules.Any(r=>r.ContainsKey("server") && (string)r["server"]=="bootstrap"));
    }
   });
   test("Pinned sing-box uses backup DNS on timeout or SERVFAIL and respects NOERROR and NXDOMAIN",delegate {
    var config=Config(new NetworkPolicy());
    var dns=(Dictionary<string,object>)config["dns"];
    // Keep the production rule chain. Only substitute local transports and a
    // loopback DNS listener, so no adapter or external resolver is needed.
    using(var primary=new Resolver(false)) using(var backup=new Resolver(true)) {
     int port;
     using(var lease=new UdpClient(new IPEndPoint(IPAddress.Loopback,0))) port=((IPEndPoint)lease.Client.LocalEndPoint).Port;
     dns["servers"]=new[]{primary.Server("remote"),backup.Server("remote-alt")};
     string local=Json.Write(O("dns",dns,"log",O("disabled",true),
      "inbounds",new[]{O("type","direct","listen","127.0.0.1","listen_port",port,"network","udp")},
      "route",O("default_domain_resolver","remote","rules",new[]{O("action","hijack-dns")})));
     using(var core=new TransportRoundtripTests.Core(local,false,0)) {
      // On a cold start the process may exist before its UDP socket is bound.
      // Do not consume a DNS response or change the resolver counts in setup.
      var network=IPGlobalProperties.GetIPGlobalProperties();
      assert(SpinWait.SpinUntil(()=>network.GetActiveUdpListeners().Any(e=>e.Port==port && IPAddress.Loopback.Equals(e.Address)),5000));
      assert(Query(port,'a')==1 && backup.Count==0);
      assert(Query(port,'n')==-3 && backup.Count==0);
      assert(Query(port,'s')==2 && backup.Count==1);
      assert(Query(port,'t')==2 && backup.Count==2 && primary.Count>=4);
     }
    }
   });
  }
  static int Query(int port,char label) {
   using(var socket=new UdpClient(AddressFamily.InterNetwork)) {
    socket.Connect(IPAddress.Loopback,port);socket.Client.ReceiveTimeout=6000;
    byte[] query={0x12,0x34,1,0,0,1,0,0,0,0,0,0,1,(byte)label,4,116,101,115,116,0,0,1,0,1};
    socket.Send(query,query.Length);IPEndPoint from=null;
    byte[] response=socket.Receive(ref from);
    int code=response[3]&15;
    return code==0?response[response.Length-1]:-code;
   }
  }
  sealed class Resolver : IDisposable {
   readonly UdpClient socket=new UdpClient(new IPEndPoint(IPAddress.Loopback,0));
   readonly Task loop;
   internal int Count;
   internal Dictionary<string,object> Server(string tag) {
    return O("type","udp","tag",tag,"server","127.0.0.1","server_port",((IPEndPoint)socket.Client.LocalEndPoint).Port);
   }
   internal Resolver(bool backup) {
    loop=Task.Run(async delegate {
     try {
      while(true) {
       var packet=await socket.ReceiveAsync().ConfigureAwait(false);
       Interlocked.Increment(ref Count);
       char label=(char)packet.Buffer[13];
       if(!backup && label=='t') continue;
       byte rcode=backup?(byte)0:label=='n'?(byte)3:label=='s'?(byte)2:(byte)0;
       // Echo the single question and optionally return 192.0.2.1 or .2.
       var reply=new List<byte>(packet.Buffer.Take(24));
       reply[2]=0x81;reply[3]=(byte)(0x80|rcode);reply[10]=reply[11]=0;
       if(rcode==0) {
        reply[7]=1;
        reply.AddRange(new byte[]{0xc0,12,0,1,0,1,0,0,0,30,0,4,192,0,2,backup?(byte)2:(byte)1});
       }
       socket.Send(reply.ToArray(),reply.Count,packet.RemoteEndPoint);
      }
     } catch(ObjectDisposedException) {} catch(SocketException) {}
    });
   }
   public void Dispose() {socket.Close();loop.Wait(2000);}
  }
 }
}
