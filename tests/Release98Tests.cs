using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
namespace Luna {
 internal static class Release98Tests {
  internal static void Run(Action<string,Action> test,Action<bool> assert) {
   test("One hundred duplicate network events invalidate the old probe and allow exactly one new owner",delegate {
    var signals=new NetworkSignals(); int sends=0;
    using(var old=new CancellationTokenSource()) using(var next=new CancellationTokenSource()) {
     assert(signals.Begin(0,old));
     for(int i=0;i<100;i++) signals.Change(i);
     assert(old.IsCancellationRequested && !signals.Ready(748) && signals.Ready(749));
     signals.Publish(0,()=>sends++); assert(sends==0 && !signals.Begin(signals.Version,next));
     signals.End();assert(signals.Begin(signals.Version,next));
     signals.Publish(signals.Version,()=>sends++);assert(sends==1);signals.End();
    }
   });
   test("Sleeping adapter rejects probes until wake and network events settle",delegate {
    var signals=new NetworkSignals(); signals.Change(1,true); signals.Change(500);
    assert(signals.Suspended && !signals.Ready(100000));
    signals.Change(100000,false);signals.Change(100100,false);
    assert(!signals.Suspended && !signals.Ready(100101) && signals.Ready(101000));
   });
   test("Offline wait does not consume remaining retry budget and requires fresh HTTPS",delegate {
    var h=new ConnectionRecovery();h.BeginAttempt();h.Sample(true,true,1);
    h.Sample(true,false,17000);h.Sample(true,false,22000);h.Recheck();
    assert(h.Checking && h.Sample(true,true,900)=="CONNECTED");
    int delay;assert(h.TryRetry("ERROR_NETWORK",out delay));h.BeginAttempt();
    for(int i=0;i<100;i++) {
     assert(h.HoldForNetwork(false,false,false) && h.HoldForNetwork(true,true,true));
     h.Recheck();
    }
    assert(!h.HoldForNetwork(true,false,true) && h.RetryNumber==1);
    assert(h.Sample(true,true,200)=="CONNECTED" && h.RetryNumber==0);
    using(var stop=new CancellationTokenSource()) {stop.Cancel();assert(!Worker.WaitForRetry(8000,stop.Token));}
   });
   test("Only loss of an already verified TUN is retryable, never initial setup or WFP failure",delegate {
    var state=new ConnectionRecovery();state.BeginAttempt();
    assert(state.ClassifyLoss("ERROR_TUN:1",false)=="ERROR_TUN:1");
    state.Sample(true,true,100);state.Recheck();
    assert(state.ClassifyLoss("ERROR_TUN:1",false)=="ERROR_NETWORK");
    assert(state.ClassifyLoss("ERROR_TUN:1",true)=="ERROR_TUN:1" && state.ClassifyLoss("ERROR_WFP",false)=="ERROR_WFP");
    state.BeginAttempt();assert(state.ClassifyLoss("ERROR_TUN",false)=="ERROR_TUN");
   });
   test("VPN probe uses explicit IPv4 and IPv6 TUN addresses and forbids fallback binding",delegate {
    assert(ConnectionProbe.TunnelSource(null,new IPEndPoint(IPAddress.Loopback,443),0).Address.ToString()=="172.30.87.1");
    assert(ConnectionProbe.TunnelSource(null,new IPEndPoint(IPAddress.IPv6Loopback,443),0).Address.ToString()=="fd87:6c75:6e61::1");
    bool denied=false; try {ConnectionProbe.TunnelSource(null,null,1);}catch(System.Net.Sockets.SocketException) {denied=true;} assert(denied);
   });
   test("Manual ownership, manual cancellation and delayed auto stop remain distinct",delegate {
    using(var auto=new Connection(false)) using(var manual=new Connection(false)) {
     var control=new ApplicationControl();
     assert(control.Decide(manual,"a","b",0,10,true)==null && control.Decide(manual,"a","",999999,10,true)==null);
     assert(control.Decide(null,"a","b",0,10,false)=="b");control.Own(auto);
     assert(control.Decide(auto,"b","a",0,10,true)=="a");
     assert(control.Decide(auto,"b","",100,10,true)==null && control.Decide(auto,"b","",10099,10,true)==null);
     assert(control.Decide(auto,"b",null,10100,10,true)==null && control.Decide(auto,"b","",12000,10,true)==null);
     assert(control.Decide(auto,"b","",22000,10,true)=="stop");
     assert(control.Decide(auto,"b","",32000,10,false)==null);
     control.Manual(); assert(control.Decide(null,"b","b",34000,10,true)==null);
     control.Decide(null,"b","",36000,10,false);assert(control.Decide(null,"b","b",38000,10,false)=="b");
     control.Own(auto);assert(control.Decide(manual,"a","",100,5,true)==null && control.Decide(manual,"a","",10100,5,true)==null);
    }
   });
   test("App rule snapshot and profile settings are independent and reject nonlocal paths",delegate {
    var s=new Settings {AppStopSeconds=37}; ProfileStore.Initialize(s);
    s.AppRules.Add(new ApplicationRule {Executable=@"C:\Test\Discord.exe",Profile=s.ActiveProfile});
    s.AppRules.Add(new ApplicationRule {Executable=@"\\remote\app.exe",Profile=s.ActiveProfile});
    var copy=Storage.Snapshot(s);s.AppRules[0].Profile="changed";
    assert(copy.AppRules.Count==1 && copy.AppStopSeconds==37 && copy.AppRules[0].Profile==copy.ActiveProfile);
   });
   test("App automation opt-in survives a DPAPI roundtrip without touching user settings",delegate {
    var s=new Settings {AppStopSeconds=85};ProfileStore.Initialize(s);
    s.AppRules.Add(new ApplicationRule {Executable=@"C:\Test\Browser.exe",Profile=s.ActiveProfile});
    var folder=Path.Combine(Environment.CurrentDirectory,"test-output","1.06","auto-"+Guid.NewGuid().ToString("N"));
    var file=Path.Combine(folder,"synthetic.dat");
    try {
     Storage.Save(file,s);var read=Storage.Load(file);
     assert(read.AppStopSeconds==85 && read.AppRules.Count==1 && read.AppRules[0].Profile==read.ActiveProfile);
     assert(!System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(file)).Contains("Browser.exe"));
    } finally {File.Delete(Storage.Backup(file)); if(File.Exists(file)) File.Delete(file);if(Directory.Exists(folder)) Directory.Delete(folder);}
   });
   test("Pending list changes remain visible even with equal counts and a fixed live scope",delegate {
    var live=new NetworkPolicy {ByDomain=true,Mode="include",Domains=new List<string>{"one.example"}};
    var pending=live.Snapshot();pending.Domains[0]="two.example";
    assert(!live.SameRules(pending) && live.CardScope=="Только выбранные сайты" && live.Domains[0]=="one.example");
    pending.Mode="exclude";assert(pending.CardScope.Contains("кроме"));
    var layout=new DashboardLayout(new System.Drawing.Size(900,640));var n=new NetworkSettingsLayout(layout);
    assert(!n.AutoApps.IntersectsWith(new DiagnosticsLayout(layout).Diagnostics) && !n.Speed.IntersectsWith(n.AutoApps) && !n.Compare.IntersectsWith(n.Routing));
   });
   test("Manual speed measurement uses a bounded payload and overlapping latency without external requests",delegate {
    using(var transport=new SyntheticSpeed()) using(var http=new HttpClient(transport)) {
     var result=SpeedTest.Measure(http,2,CancellationToken.None).GetAwaiter().GetResult();
     assert(result.Loaded.HasValue && result.Down>0 && result.Up>0 && transport.Bytes==2*SpeedTest.Payload(2) && transport.Pings==2);
     assert(result.Comparison(result).Contains("Мбит/с") && SpeedTest.Rate(1000000,TimeSpan.FromSeconds(1))==8);
     foreach(int size in new[]{2,8,16,32}) assert(SpeedTest.Payload(size)*2+SpeedTest.Reserve==size*1024*1024);
    }
   });
   test("Speedtest rejects oversized traffic, truncated responses and pre-cancelled runs",delegate {
    bool denied=false; try {SpeedTest.Payload(33);}catch(ArgumentOutOfRangeException){denied=true;} assert(denied);
    using(var transport=new SyntheticSpeed {Truncate=true}) using(var http=new HttpClient(transport)) {
     denied=false;try {SpeedTest.Measure(http,2,new CancellationToken(true)).GetAwaiter().GetResult();}catch(OperationCanceledException){denied=true;}
     assert(denied && transport.Pings==0);
     denied=false;try {SpeedTest.Measure(http,2,CancellationToken.None).GetAwaiter().GetResult();}catch(InvalidDataException){denied=true;}
     assert(denied && transport.Bytes<2*SpeedTest.Payload(2));
    }
   });
   test("Lab arguments require explicit dual stack expectations and a controlled DNS domain",delegate {
    string[] args={"--lab-observe","before","192.0.2.1","2001:db8::1","lab.example","192.0.2.5"};
    assert(NetworkProbe.ValidLab(args));args[1]="blocked";assert(NetworkProbe.ValidLab(args));
    args[3]=args[2];assert(!NetworkProbe.ValidLab(args));args[3]="2001:db8::1";args[4]="https://private.example/path";assert(!NetworkProbe.ValidLab(args));
   });
  }
  sealed class SyntheticSpeed:HttpMessageHandler {
   internal int Bytes,Pings;internal bool Truncate;
   protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage message,CancellationToken token) {
    if(message.RequestUri.Host!="speed.cloudflare.com" || message.RequestUri.Scheme!="https") throw new InvalidDataException();
    int count=0;
    if(message.Method==HttpMethod.Post) Bytes+=(int)message.Content.Headers.ContentLength.Value;
    else if(message.RequestUri.Query.StartsWith("?bytes=0&")) Pings++;
    else {count=SpeedTest.Payload(2)-(Truncate?1:0); Bytes+=count;}
    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {Content=new ByteArrayContent(new byte[count])});
   }
  }
 }
}
