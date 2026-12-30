using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
namespace Luna {
 // Explicit operator tool using the production worker and core lifecycle.
 static class NetworkProbe {
  static readonly string report=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"network-probe-safe.txt");
  static void Log(string text) { lock(report) File.AppendAllText(report,text+"\r\n"); }
  static bool Tun() {return NetworkInterface.GetAllNetworkInterfaces().Any(n=>n.Name==Configuration.InterfaceName && n.OperationalStatus==OperationalStatus.Up);}
  // Never infer an exit address from the server host. They can differ at the provider.
  internal static bool TryParseArguments(string[] args,out int row,out IPAddress expected) {
   row=0; expected=null;
   if(args==null || args.Length<2 || string.IsNullOrWhiteSpace(args[1])) return false;
   if(args[0]=="--check-profile") return args.Length==2;
   if(args[0]!="--check-xray-http" && args[0]!="--check-singbox-http" && args[0]!="--i-accept-network-change") return false;
   if(args.Length!=6 || args[2]!="--server" || args[4]!="--expected-ipv4") return false;
   int number; IPAddress address;
   if(!int.TryParse(args[3],NumberStyles.None,CultureInfo.InvariantCulture,out number) || number<1 ||
      string.IsNullOrEmpty(args[5]) || !IPAddress.TryParse(args[5],out address) ||
      address.AddressFamily!=System.Net.Sockets.AddressFamily.InterNetwork || address.ToString()!=args[5]) return false;
   row=number; expected=address; return true;
  }
  internal sealed class Readiness {
   readonly TaskCompletionSource<bool> ready=new TaskCompletionSource<bool>();
   volatile bool connected,failed,stopped;
   internal Task<bool> Ready { get {return ready.Task;} }
   internal bool Connected { get {return connected && !failed && !stopped;} }
   internal bool CleanStop { get {return stopped && !failed;} }
   internal string Observe(string frame) {
    var status=ConnectionEvent.Parse(frame);
    if(status.IsDiagnostic) return status.Diagnostic;
    connected=status.Category=="CONNECTED";
    if(status.Category=="STOPPED") stopped=true;
    else if(status.ProbeReady==false) failed=true;
    if(status.ProbeReady.HasValue) ready.TrySetResult(status.ProbeReady.Value);
    return status.Category+status.ExitSuffix;
   }
  }
  [STAThread] static int Main(string[] args) {
   ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
   if(args.Length==3 && args[0]=="--worker") {int pid;return int.TryParse(args[2],out pid)?Worker.Run(args[1],pid):1;}
   if(args.Length>0 && args[0]=="--lab-observe") {
    if(Environment.GetEnvironmentVariable("DOOMRA_ISOLATED_LAB")!="1" || !ValidLab(args)) return 2;
    try {return ObserveLab(args).GetAwaiter().GetResult();}
    catch {return 1;}
   }
   int row; IPAddress expected;
   if(!TryParseArguments(args,out row,out expected)) return 2;
   try {
    File.WriteAllText(report,"Safe network verification; no credentials, addresses or raw core output.\r\n");
    byte[] plain=ProtectedData.Unprotect(File.ReadAllBytes(args[1]),null,DataProtectionScope.CurrentUser); ImportResult result;
    try {result=Subscriptions.Parse(System.Text.Encoding.UTF8.GetString(plain));} finally {Array.Clear(plain,0,plain.Length);}
    Log("Imported="+result.Servers.Count+"; rejected="+result.Errors.Count);
    if(result.Errors.Count!=0 || result.Servers.Count==0) return 1;
    if(args[0]=="--check-profile") return Check(result).GetAwaiter().GetResult();
    if(row>result.Servers.Count) {Log("Requested server row unavailable.");return 2;}
    var target=result.Servers[row-1];
    if(args[0]=="--i-accept-network-change") return Run(target,expected).GetAwaiter().GetResult();
    return CheckHttp(target,args[0]=="--check-singbox-http",expected).GetAwaiter().GetResult();
   } catch {try {Log("Verification failed; sensitive details suppressed.");} catch {} return 1;}
  }
  internal static bool WaitForHttpListener(int port,Func<bool> alive,int timeoutMilliseconds) {
   var clock=System.Diagnostics.Stopwatch.StartNew();
   while(clock.ElapsedMilliseconds<timeoutMilliseconds && alive()) {
    using(var client=new TcpClient()) {
     Task pending=null;
     try {
      pending=client.ConnectAsync(IPAddress.Loopback,port);
      int wait=(int)Math.Min(100,timeoutMilliseconds-clock.ElapsedMilliseconds);
      if(wait<=0) return false;
      if(pending.Wait(wait) && client.Connected) return alive() && clock.ElapsedMilliseconds<timeoutMilliseconds;
     } catch(AggregateException error) {error.Handle(e=>e is SocketException);}
     catch(SocketException) {}
     finally {
      // Disposing a timed-out socket can fault its pending connect asynchronously.
      if(pending!=null) pending.ContinueWith(t=> {var ignored=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);
     }
    }
    int pause=(int)Math.Min(50,timeoutMilliseconds-clock.ElapsedMilliseconds);
    if(pause<=0 || !alive()) return false;
    Thread.Sleep(pause);
   }
   return false;
  }
  static async Task<int> CheckHttp(Server server,bool singbox,IPAddress expected) {
   var listener=new System.Net.Sockets.TcpListener(IPAddress.Loopback,0);listener.Start();int port=((IPEndPoint)listener.LocalEndpoint).Port;listener.Stop();
   var credentials=new NetworkCredential(Guid.NewGuid().ToString("N"),Guid.NewGuid().ToString("N"));
   string json;
   if(singbox) json=ServerCheck.Build(server,port,Configuration.BuildOutbound(server),credentials);
   else {
    var config=Json.Read<System.Collections.Generic.Dictionary<string,object>>(XrayConfig.Build(server,port,credentials.UserName,credentials.Password));
    config["log"]=Configuration.Obj("loglevel","info");
    config["inbounds"]=new object[]{Configuration.Obj("listen","127.0.0.1","port",port,"protocol","http","settings",Configuration.Obj("accounts",new object[]{Configuration.Obj("user",credentials.UserName,"pass",credentials.Password)}))};
    json=Json.Write(config);
   }
   string singboxPath=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"sing-box.exe");
   var info=singbox?Configuration.StartInfo(singboxPath,"run"):new System.Diagnostics.ProcessStartInfo(XrayBridge.CorePath,"run -format json -config stdin:") {UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true};
   string label=singbox?"sing-box":"Xray";
   using(var lease=singbox?Configuration.OpenCore(singboxPath,CancellationToken.None):VerifiedCore.Acquire(XrayBridge.CorePath,XrayBridge.Hash,"Missing Xray.","Unexpected Xray.",CancellationToken.None))
   using(var core=new System.Diagnostics.Process {StartInfo=info}) {
    if(singbox) Configuration.Check(lease,json,CancellationToken.None);else XrayBridge.Check(lease,json,CancellationToken.None);
    Action<string> observe=line=> {string code=DiagnosticEvents.FromCore(line);if(code!="") {try {Log(label+" event: "+code);} catch {}}};
    core.OutputDataReceived+=(o,e)=>observe(e.Data);core.ErrorDataReceived+=(o,e)=>observe(e.Data);
    IDisposable job=null;
    try {
     core.Start();job=Native.GuardChild(core);core.BeginOutputReadLine();core.BeginErrorReadLine();
     await CoreProcess.WriteInput(core,json,CancellationToken.None,10000,"Core input timed out.");
     if(!WaitForHttpListener(port,()=>!core.HasExited,6000)) {Log(label+" HTTP listener unavailable.");return 1;}
     var proxy=new WebProxy("http://127.0.0.1:"+port) {Credentials=credentials};
     bool ok=expected.Equals(await Ip(proxy)) && !core.HasExited;
     Log(label+" HTTPS target IPv4="+ok);return ok?0:1;
    } finally {
     if(!CoreProcess.Stop(core,job)) {lease.KeepLockedUntilExit(core);throw new SafeException("Core cleanup failed.");}
    }
   }
  }
  static async Task<int> Check(ImportResult imported) {
   int failures=0,index=0;
   foreach(var server in imported.Servers) {
    index++;
    try {
     bool bridge=XrayBridge.Required(server);
     if(bridge) XrayBridge.Check(XrayConfig.Build(server,10808,"validation","synthetic-validation"));
     Configuration.Check(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"sing-box.exe"),Configuration.Build(server,bridge?XrayBridge.Socks(10808,"validation","synthetic-validation"):null));
     Log("Config "+index+": accepted; bridge="+bridge);
     if(imported.Servers.Count==1 || System.Text.RegularExpressions.Regex.IsMatch(server.Name,"каскад|cascade",System.Text.RegularExpressions.RegexOptions.IgnoreCase)) {
      int? latency=await ServerCheck.Run(server,CancellationToken.None);
      Log("HTTPS through proxy "+index+": "+(latency.HasValue?"PASS":"FAIL"));if(!latency.HasValue) failures++;
     }
    } catch {failures++;Log("Config "+index+": failed; details hidden.");}
   }
   return failures==0?0:1;
  }
  static async Task<bool> Dns() {
   try {var task=System.Net.Dns.GetHostAddressesAsync("www.microsoft.com");return await Task.WhenAny(task,Task.Delay(10000))==task && (await task).Length>0;} catch {return false;}
  }
  static async Task<IPAddress> Ip(IWebProxy proxy=null) {
   using(var handler=new HttpClientHandler {Proxy=proxy,UseProxy=proxy!=null,UseCookies=false,AllowAutoRedirect=false})
   using(var http=new HttpClient(handler) {Timeout=TimeSpan.FromSeconds(15),MaxResponseContentBufferSize=1024}) {
    string text=(await http.GetStringAsync("https://api4.ipify.org")).Trim();IPAddress address;
    if(!IPAddress.TryParse(text,out address) || address.AddressFamily!=System.Net.Sockets.AddressFamily.InterNetwork || address.ToString()!=text) throw new InvalidDataException();
    return address;
   }
  }
  internal static bool ValidLab(string[] args) {
   IPAddress v4,v6,dns;
   return args!=null && args.Length==6 && args[0]=="--lab-observe" &&
    new[]{"before","vpn","direct","blocked","after"}.Contains(args[1]) &&
    IPAddress.TryParse(args[2],out v4) && v4.AddressFamily==AddressFamily.InterNetwork &&
    IPAddress.TryParse(args[3],out v6) && v6.AddressFamily==AddressFamily.InterNetworkV6 &&
    args[4].Length<180 && Uri.CheckHostName(args[4])==UriHostNameType.Dns && args[4].Contains(".") &&
    IPAddress.TryParse(args[5],out dns);
  }
  static async Task<IPAddress> Family(bool six) {
   using(var handler=new HttpClientHandler {UseProxy=false,UseCookies=false,AllowAutoRedirect=false})
   using(var http=new HttpClient(handler) {Timeout=TimeSpan.FromSeconds(10),MaxResponseContentBufferSize=1024}) {
    try {
     IPAddress ip;
     var text=await http.GetStringAsync(six?"https://api6.ipify.org":"https://api4.ipify.org");
     if(IPAddress.TryParse(text.Trim(),out ip) && ip.AddressFamily==(six?AddressFamily.InterNetworkV6:AddressFamily.InterNetwork)) return ip;
    } catch {}
    return null;
   }
  }
  static async Task<int> ObserveLab(string[] args) {
   bool before=Tun();
   var v4=Family(false); var v6=Family(true);
   string unique=Guid.NewGuid().ToString("N")+"."+args[4];
   bool resolved=false;
   try {
    var dns=System.Net.Dns.GetHostAddressesAsync(unique);
    resolved=await Task.WhenAny(dns,Task.Delay(10000))==dns && (await dns).Contains(IPAddress.Parse(args[5]));
   } catch {}
   IPAddress a=await v4,b=await v6;
   bool after=Tun(),match4=IPAddress.Parse(args[2]).Equals(a),match6=IPAddress.Parse(args[3]).Equals(b);
   bool blocked=args[1]=="blocked";
   bool expectedTun=args[1]=="vpn" || args[1]=="direct";
   bool ok=blocked?a==null && b==null:match4 && match6 && resolved && before==expectedTun && after==expectedTun;
   // A negative observation is inconclusive without packet capture and a working
   // control client. Never turn failed DNS/HTTP into a successful leak test.
   Log("Lab "+args[1]+" TUN-start="+before+" TUN-end="+after+" IPv4-response="+(a!=null)+" IPv6-response="+(b!=null)+
    " expected-v4="+match4+" expected-v6="+match6+" DNS-answer="+resolved+" result="+(!ok?"FAIL":blocked?"INCONCLUSIVE":"MATCH"));
   return !ok?1:blocked?3:0;
  }
  static async Task<int> Run(Server server,IPAddress expected) {
   if(Tun()) {Log("Existing VPN TUN detected; test skipped.");return 1;}
   bool beforeDns=await Dns();IPAddress before=await Ip();Log("Before: DNS="+beforeDns+"; HTTPS IPv4=PASS");
   if(!beforeDns || expected.Equals(before)) {Log("Baseline unavailable or indistinguishable from expected exit; skipped.");return 1;}
   bool tunnel=false,dns=false,clean=false;
   using(var connection=new Connection(false)) {
    var probe=new Readiness();
    connection.Status+=frame=>Log(probe.Observe(frame));
    Task session=connection.Start(server,false,new NetworkPolicy {Mode="all",KillSwitch=false});
    try {
     var done=await Task.WhenAny(probe.Ready,session,Task.Delay(65000));
     if(done==probe.Ready && await probe.Ready && probe.Connected && !session.IsCompleted) {
      tunnel=expected.Equals(await Ip()) && Tun() && probe.Connected;
      Log("Tunnel HTTPS IPv4 matches expected="+tunnel);
      dns=await Dns() && probe.Connected && !session.IsCompleted;
      Log("Tunnel system DNS resolved="+dns);
     } else Log("Tunnel readiness failed or timed out.");
    } catch {Log("Traffic verification failed; details hidden.");}
    finally {connection.Stop();}
    if(await Task.WhenAny(session,Task.Delay(35000))!=session) Log("Worker cleanup timed out.");
    else {try {await session;clean=probe.CleanStop;} catch {Log("Session failure; details hidden.");}}
   }
   for(int i=0;i<20 && Tun();i++) await Task.Delay(250);
   bool removed=!Tun(),afterDns=await Dns(),restored=before.Equals(await Ip());
   Log("After: clean stop="+clean+"; TUN removed="+removed+"; DNS="+afterDns+"; HTTPS original IPv4 restored="+restored);
   bool ok=tunnel && dns && clean && removed && afterDns && restored;
   Log("Result="+(ok?"PASS":"FAIL"));return ok?0:1;
  }
 }
}
