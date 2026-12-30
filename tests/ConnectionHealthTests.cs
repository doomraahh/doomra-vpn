using System;
using System.Collections.Generic;
using System.IO.Pipes;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace Luna {
 internal static class ConnectionHealthTests {
  const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
  static object Get(MainForm form,string name) { return typeof(MainForm).GetField(name,Hidden).GetValue(form); }
  static void WithSession(ThemeMode theme,Action<MainForm,Connection,DashboardDetails,Diagnostics> run) {
   var context=SynchronizationContext.Current; var saved=Palette.Theme;
   try {
    var settings=new Settings { Theme=theme,Selected=0,Subscription="https://secret.invalid/profile",
     Servers=Subscriptions.Parse("trojan://fake-password@secret.invalid:443#DE\ntrojan://other@192.0.2.1:443#NL").Servers };
    settings.Network.KillSwitch=true;
    using(var form=new MainForm(settings)) using(var current=new Connection(false)) {
     var handle=form.Handle;
     typeof(MainForm).GetField("connection",Hidden).SetValue(form,current);
     typeof(MainForm).GetField("activeNetwork",Hidden).SetValue(form,settings.Network.Snapshot());
     run(form,current,(DashboardDetails)Get(form,"details"),(Diagnostics)Get(form,"log"));
    }
   } finally { SynchronizationContext.SetSynchronizationContext(context); Palette.Theme=saved; }
  }
  sealed class Response : HttpMessageHandler {
   internal int Requests;
   internal bool FailTls;
   protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage message,CancellationToken token) {
    Interlocked.Increment(ref Requests);
    if(FailTls) throw new HttpRequestException("secret.invalid",new WebException("fake-password",WebExceptionStatus.TrustFailure));
    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
   }
  }
  internal static void Run(Action<string,Action> test,Action<bool> assert) {
   test("Policy stays pending until the worker confirms its snapshot and a fresh probe turns green",delegate {
    WithSession(ThemeMode.Dark,(form,current,details,log)=> {
     form.ReceiveConnectionStatus(current,"POLICY_ON");form.ReceiveConnectionStatus(current,"CONNECTED");
     var settings=(Settings)Get(form,"settings");
     settings.Network.KillSwitch=false;settings.Network.ByDomain=true;settings.Network.Mode="include";settings.Network.Domains.Add("a.example");
     typeof(MainForm).GetMethod("UpdateControls",Hidden).Invoke(form,null);
     assert(details.PolicyChanged && details.CanApply && details.Applied.KillSwitch);
     typeof(MainForm).GetField("applying",Hidden).SetValue(form,settings.Network.Snapshot());
     settings.Network.Domains.Add("b.example");
     form.ReceiveConnectionStatus(current,"SWITCHING");
     assert(details.Applied.KillSwitch && !(bool)Get(form,"headerOnline"));
     form.ReceiveConnectionStatus(current,"POLICY_OFF");
     assert(!details.Applied.KillSwitch && details.Applied.Domains.Count==1 && details.PolicyChanged && !(bool)Get(form,"headerOnline"));
     form.ReceiveConnectionStatus(current,"CONNECTED");assert((bool)Get(form,"headerOnline"));
    });
   });
   test("Suspend, duplicate wake and manual cancellation suppress stale online and latency in all themes",delegate {
    foreach(ThemeMode theme in Enum.GetValues(typeof(ThemeMode))) WithSession(theme,(form,current,details,log)=> {
     Action<bool> power=value=>typeof(MainForm).GetMethod("PowerEvent",Hidden).Invoke(form,new object[]{value});
     Action<string> send=frame=>form.ReceiveConnectionStatus(current,frame);
     send("POLICY_ON");send("CONNECTED");assert((bool)Get(form,"headerOnline"));
     power(true); send("CONNECTED"); assert(!(bool)Get(form,"headerOnline") && form.TrayStatus.Contains("Ожидание сети"));
     power(false);power(false);
     typeof(MainForm).GetField("powerPending",Hidden).SetValue(form,2);
     send("POWER_OK"); send("DIAG2 1 shell 222 PROBE_OK 55"); send("CONNECTED");
     assert(!(bool)Get(form,"headerOnline") && Get(form,"tunnelLatency")==null);
     send("POWER_OK");send("WAITING_NETWORK");assert(details.Panel.Caption=="Ожидание сети");
     send("CHECKING");send("DIAG2 1 shell 223 PROBE_OK 45");send("CONNECTED");
     assert((bool)Get(form,"headerOnline") && details.Panel.Delay=="45 мс" && details.ProtectionStatus.Contains("включён"));
     send("RETRYING 1");current.Stop();power(false);send("CONNECTED");
     assert(!(bool)Get(form,"headerOnline") && current.Cancelled);
    });
   });
   test("A successful HTTPS probe supplies latency without a second request or a readiness signal",delegate {
    using(var handler=new Response()) using(var http=new HttpClient(handler)) {
     var probe=ConnectionProbe.Check(http,false,CancellationToken.None,6000).GetAwaiter().GetResult();
     assert(probe.Latency.HasValue && handler.Requests==1);
     ConnectionEvent item=null;
     var trace=new AttemptDiagnostics(3,frame=>item=ConnectionEvent.Parse(frame));
     trace.Emit("PROBE_START"); trace.Emit(probe.Code,"shell",probe.Latency);
     assert(item.Code=="PROBE_OK" && item.TunnelLatency==probe.Latency && !item.ProbeReady.HasValue && !item.Terminal);
     var watch=new NetworkProbe.Readiness();
     watch.Observe("DIAG2 1 shell 780 PROBE_OK 30");
     assert(!watch.Connected && !watch.Ready.IsCompleted);
     handler.FailTls=true;
     var tls=ConnectionProbe.Check(http,false,CancellationToken.None,6000).GetAwaiter().GetResult();
     assert(tls.Code=="PROBE_TLS" && !tls.Latency.HasValue && handler.Requests==3);
     trace.Emit(tls.Code);
     assert(item.Diagnostic.Contains("TLS") && item.Diagnostic.Contains("время Windows") && !item.Diagnostic.Contains("secret"));
    }
   });
   test("IPC accepts only bounded shell probe timing and canonical retry numbers",delegate {
    foreach(string frame in new[]{"DIAG2 2 shell 781 PROBE_OK 0","DIAG2 1 shell 1 PROBE_OK -1","DIAG2 1 shell 10 PROBE_OK 60001",
     "DIAG2 1 shell 5 PROBE_OK 012","DIAG2 1 Xray 0 PROBE_OK 10","DIAG2 1 shell 12 PROBE_TIMEOUT 1",
     "DIAG2 1 shell 1 PROBE_OK 5 https://secret.invalid","RETRYING 0","RETRYING 4","RETRYING 02","RETRYING 1\n","CHECKING:1"}) {
     var item=ConnectionEvent.Parse(frame);
     assert(item.Category=="ERROR_WORKER" && item.Terminal && !item.TunnelLatency.HasValue && item.RetryNumber==0 && !item.IsDiagnostic);
    }
    assert(!ConnectionEvent.Parse("DIAG2 1 shell 843 PROBE_OK").TunnelLatency.HasValue);
    assert(ConnectionEvent.Parse("RETRYING 3").RetryNumber==3);
   });
   test("Single timeout, skipped lookup and successful recheck keep the original tunnel and session",delegate {
    foreach(ThemeMode theme in Enum.GetValues(typeof(ThemeMode))) WithSession(theme,(form,current,details,log)=> {
     var health=new ConnectionRecovery(); health.BeginAttempt();
     Action<string> send=frame=>form.ReceiveConnectionStatus(current,frame);
     var list=(DashboardList)Get(form,"servers");
     var stored=new ServerCheckResult("Доступен",DateTimeOffset.UtcNow.AddDays(-1),999);
     list.Checks[list.Current]=stored;
     send("VERIFYING"); send("DIAG2 1 shell 790 PROBE_OK 40");
     assert(details.Panel.Delay=="" && !(bool)Get(form,"headerOnline"));
     send(health.Sample(true,true,1000));
     assert(details.Panel.Delay=="40 мс" && (bool)Get(form,"headerOnline"));
     send("DIAG2 1 shell 31 PROBE_OK 29");
     assert(details.Panel.Delay=="29 мс" && list.Checks[list.Current]==stored);
     var policy=Get(form,"activeNetwork"); var meter=(SessionMeter)Get(form,"meter");
     details.Panel.Address="203.0.113.42";
     send("DIAG2 1 shell 6000 PROBE_TIMEOUT"); send(health.Sample(true,false,17000));
     assert(health.Connected && health.Checking && !health.ShouldRestart && !current.Cancelled);
     assert(details.Panel.Caption=="Проверяем связь" && form.TrayStatus.Contains("Проверяем связь") && details.Panel.Delay=="");
     assert(meter.Active && !(bool)Get(form,"headerOnline") && list.CanChoose && ((UiAction)Get(form,"connect")).Text=="Отключить");
     assert(policy==Get(form,"activeNetwork") && details.Panel.Policy.KillSwitch && details.Panel.Address=="203.0.113.42");
     assert(health.Sample(true,false,18000,true)==null);
     send("DIAG2 1 shell 75 PROBE_OK 72"); send(health.Sample(true,true,19100));
     assert(health.Connected && !health.Checking && (bool)Get(form,"headerOnline") && details.Panel.Delay=="72 мс");
     assert(log.History.Report().Contains("без перезапуска") && log.History.Report().Contains("Kill Switch не срабатывал"));
     assert(health.Sample(true,true,29200)==null && health.ProbeBudget(39200)==6000);
    });
   });
   test("Three scheduled timeouts confirm a break and each recovery has its own attempt number",delegate {
    var h=new ConnectionRecovery(true); h.BeginAttempt(); h.TunnelReady(500);
    assert(h.Sample(true,true,1000)=="CONNECTED");
    long next=h.NextProbeAt(500,1000,true);
    for(int i=0;i<3;i++) {
     long end=next+h.ProbeBudget(next);
     string state=h.Sample(true,false,end);
     assert(state==(i==0?"CHECKING":null) && h.ShouldRestart==(i==2));
     if(i==2) assert(end==27000 && !h.Connected && !h.Checking);
     next=h.NextProbeAt(next,end,true);
    }
    int delay;
    assert(h.TryRetry("ERROR_NETWORK",out delay) && delay==2000 && h.RetryNumber==1);
    h.BeginAttempt(); h.TunnelReady(500); assert(h.StartupDeadline==16500);
    h.Sample(true,false,16500);
    assert(h.TryRetry("ERROR_NETWORK",out delay) && h.RetryNumber==2);
    h.BeginAttempt(); assert(h.Sample(true,true,500)=="CONNECTED" && h.RetryNumber==0);
    assert(h.TryRetry("ERROR_CORE",out delay) && delay==8000 && h.RetryNumber==1);
    assert(!h.TryRetry("ERROR_CORE",out delay));
   });
   test("Retry remains visible during TUN verification, cancellation discards queued results and resets metrics",delegate {
    foreach(ThemeMode theme in Enum.GetValues(typeof(ThemeMode))) WithSession(theme,(form,current,d,log)=> {
     Action<string> send=value=>form.ReceiveConnectionStatus(current,value);
     send("CONNECTED"); send("DIAG2 1 shell 49 PROBE_OK 46"); send("CHECKING"); send("RETRYING 1");
     send("DIAG2 1 shell 0 KILL_SWITCH_BLOCK"); send("VERIFYING"); send("RETRYING 2"); send("VERIFYING");
     assert(d.RecoveryAttempt==2 && (string)Get(form,"state")=="RETRYING" && d.Tunnel.Returning && !d.Tunnel.Confirmed);
     assert(form.TrayStatus.Contains("Восстановление соединения · попытка 2") && d.Panel.Caption.Contains("2"));
     assert(((UiAction)Get(form,"connect")).Text=="Отменить" && d.Panel.Delay=="");
     d.Elapsed="00:04:23"; d.Upload="54 МБ";
     ((Task)typeof(MainForm).GetMethod("Disconnect",Hidden).Invoke(form,null)).GetAwaiter().GetResult();
     assert(current.Cancelled && d.RecoveryAttempt==0 && !d.Tunnel.Active && d.Upload=="—" && d.Elapsed=="00:00:00");
     string history=log.History.Report();
     send("DIAG2 3 shell 50 PROBE_OK 42"); send("CONNECTED"); send("STOPPED");
     assert(history==log.History.Report() && history.Contains("Восстановление отменено") && history.Contains("Ручное отключение"));
     assert(d.Panel.Delay=="" && !(bool)Get(form,"headerOnline") && !log.Report().Contains("42 мс"));
    });
   });
   test("Switch command clears old metrics immediately and ignores in-flight frames before SWITCHING",delegate {
    WithSession(ThemeMode.Dark,(form,current,d,log)=> {
     string name="doomra-health-"+Guid.NewGuid().ToString("N");
     using(var pipe=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous,4096,4096))
     using(var peer=new NamedPipeClientStream(".",name,PipeDirection.InOut)) {
      var ready=Task.Factory.FromAsync(pipe.BeginWaitForConnection,pipe.EndWaitForConnection,null);
      peer.Connect(2000); assert(ready.Wait(2000));
      typeof(Connection).GetField("pipe",Hidden).SetValue(current,pipe);
      Action<string> send=value=>form.ReceiveConnectionStatus(current,value);
      var list=(DashboardList)Get(form,"servers");
      send("CONNECTED"); send("DIAG2 1 shell 760 PROBE_OK 10");
      assert(d.Panel.Delay=="10 мс" && list.Checks.Count==0);
      d.Panel.Address="203.0.113.42"; d.Elapsed="00:11:12"; d.Download="7 МБ";
      var command=Task.Run(()=>Wire.Read(peer));
      list.Choose(1);
      assert(command.Wait(3000) && Worker.ReadSwitchServer(command.Result).Host=="192.0.2.1");
      assert(d.Panel.Delay=="" && d.Panel.Address=="—" && d.Elapsed=="00:00:00" && d.Download=="—");
      send("DIAG2 1 shell 200 PROBE_OK 190"); send("CONNECTED");
      assert((string)Get(form,"state")=="SWITCHING" && d.Panel.Delay=="" && !log.Report().Contains("190 мс"));
      send("SWITCHING"); send("CONNECTING"); send("VERIFYING"); send("DIAG2 2 shell 90 PROBE_OK 82"); send("CONNECTED");
      assert(d.Panel.Delay=="82 мс" && list.Checks.Count==0 && !current.Cancelled);
      var report=log.Report()+log.History.Report();
      assert(report.Contains("Смена сервера") && !report.Contains("Непредвиденный обрыв"));
      foreach(string secret in new[]{"fake-password","secret.invalid","192.0.2.1","203.0.113.42","https://","trojan://"}) assert(!report.Contains(secret));
     }
    });
   });
   test("History measures the entire incident from first detection and retains it after 100 successful probes",delegate {
    var now=new DateTime(2026,12,29,14,30,0); var log=new Diagnostics(); var history=log.History;
    Action<string,int> receive=(frame,tick)=> {
     var item=ConnectionEvent.Parse(frame);
     history.Observe(item,now.AddMilliseconds(tick),tick);
     if(item.IsDiagnostic) log.AddEvent(item); else log.Add(item.Category);
    };
    receive("CONNECTED",0); receive("DIAG2 1 shell 6000 PROBE_TIMEOUT",16000); receive("CHECKING",16000);
    receive("DIAG2 1 shell 4000 PROBE_TIMEOUT",21000); receive("DIAG2 1 shell 4000 PROBE_TIMEOUT",26000);
    receive("RETRYING 1",26000); receive("DIAG2 1 shell 0 KILL_SWITCH_BLOCK",26001);
    receive("VERIFYING",29000); receive("RETRYING 2",46000); receive("VERIFYING",51000);
    receive("DIAG2 3 shell 322 PROBE_OK 320",51322); receive("CONNECTED",51322);
    for(int i=0;i<100;i++) {
     receive("DIAG2 3 shell 0 PROBE_START",62000+i*11000);
     receive("DIAG2 3 shell 750 PROBE_OK "+(i+1),63000+i*11000);
    }
    string report=history.Report();
    foreach(string value in new[]{"14:30:00","14:30:16","тайм-аут HTTPS","Попыток восстановления — 2","35,322 с",
     "Соединение восстановлено","Kill Switch сработал","подряд — 100","задержка 100 мс"}) assert(report.Contains(value));
    assert(DiagnosticsPresentation.Read(report).Count==3);
    assert(log.Report().Contains("PROBE_TIMEOUT") && log.Report().Contains("подряд — 100"));
    assert(!log.Report().Contains("PROBE_START"));
    assert(DiagnosticsPresentation.Read(log.Report()).Count(r=>r.Message.Contains("подряд"))==1);
    receive("DIAG2 3 shell 123 PROBE_DNS",1200000); receive("CHECKING",1200000); receive("ERROR_NETWORK",1210000);
    assert(history.Report().Contains("ошибка DNS") && history.Report().Contains("Связь не восстановлена"));
   });
   test("History prefers a specific QUIC signal, forgets it on success and uses monotonic elapsed time",delegate {
    var h=new ConnectionHistory(); DateTime now=DateTime.Now;
    h.Observe(ConnectionEvent.Parse("CONNECTED"),now,0);
    h.Observe(ConnectionEvent.Parse("DIAG QUIC_IDLE_TIMEOUT"),now.AddSeconds(1),1000);
    h.Observe(ConnectionEvent.Parse("DIAG PROBE_TIMEOUT"),now.AddSeconds(16),16000);
    h.Observe(ConnectionEvent.Parse("CHECKING"),now.AddSeconds(16),16000);
    h.Observe(ConnectionEvent.Parse("CONNECTED"),now.AddHours(-1),17650);
    var first=h.Report(); assert(first.Contains("сбой QUIC") && first.Contains("1,65 с"));
    h.Observe(ConnectionEvent.Parse("DIAG PROBE_TIMEOUT"),now,28000);
    var last=DiagnosticsPresentation.Read(h.Report()).Last();
    assert(last.Message.Contains("тайм-аут HTTPS") && !last.Message.Contains("QUIC"));
   });
   test("History distinguishes first login, fatal authentication with blocking, manual release and cancelled startup",delegate {
    var h=new ConnectionHistory(); DateTime now=DateTime.Now;
    h.Observe(ConnectionEvent.Parse("RETRYING 1"),now,0);
    h.Observe(ConnectionEvent.Parse("CONNECTED"),now.AddSeconds(1),1000);
    assert(h.Report().Contains("VPN подключён") && !h.Report().Contains("Соединение восстановлено"));
    h.Observe(ConnectionEvent.Parse("DIAG PROBE_TIMEOUT"),now.AddSeconds(11),11000);
    h.Observe(ConnectionEvent.Parse("DIAG AUTH"),now.AddSeconds(12),12000);
    h.Observe(ConnectionEvent.Parse("BLOCKED"),now.AddSeconds(13),13000);
    h.End(false,now.AddSeconds(15),15000);
    assert(h.Report().Contains("отказ аутентификации") && h.Report().Contains("Kill Switch сработал") && h.Report().Contains("Ручное отключение"));
    h.Begin(); h.End(false,now,16000); assert(h.Report().Contains("Подключение отменено"));
    for(int i=0;i<220;i++) h.Observe(ConnectionEvent.Parse("ERROR_WORKER"),now,17000+i);
    assert(DiagnosticsPresentation.Read(h.Report()).Count==Diagnostics.MaximumEntries);
   });
  }
 }
}
