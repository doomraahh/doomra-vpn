using System;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
namespace Luna {
 internal static class ConnectionReliabilityTests {
  internal static void Run(Action<string,Action> test,Action<bool> assert) {
   test("A fresh probe cannot wait again on cancelled unfinished DNS requests",delegate {
    using(var handler=new UncancellableProbeHandler()) using(var client=new HttpClient(handler)) {
     try {
      using(var stop=new CancellationTokenSource(350)) assert(!Worker.Probe(client,true,stop.Token).GetAwaiter().GetResult());
      int count=handler.Requests;var watch=Stopwatch.StartNew();
      assert(!Worker.Probe(client,true,CancellationToken.None).GetAwaiter().GetResult());
      Console.WriteLine("  cancelled DNS reuse elapsed="+watch.ElapsedMilliseconds+"ms");
      assert(count>0 && handler.Requests==count && watch.ElapsedMilliseconds<500);
     }finally {handler.Release.TrySetResult(true);}
    }
   });
   test("Startup probe deadline rejects a late success even if DNS ignores cancellation",delegate {
    using(var handler=new UncancellableProbeHandler()) using(var client=new HttpClient(handler)) {
     var watch=Stopwatch.StartNew();
     try {
      bool connected=Worker.Probe(client,true,CancellationToken.None).GetAwaiter().GetResult();
      Console.WriteLine("  startup deadline elapsed="+watch.ElapsedMilliseconds+"ms connected="+connected);
      assert(!connected && watch.ElapsedMilliseconds<4200);
     } finally {handler.Release.TrySetResult(true);}
    }
   });
   test("Synchronous primary DNS work cannot delay the backup probe",delegate {
    using(var handler=new BlockingPrimaryProbeHandler()) using(var client=new HttpClient(handler)) {
     var watch=Stopwatch.StartNew();
     assert(Worker.Probe(client,true,CancellationToken.None).GetAwaiter().GetResult());
     Console.WriteLine("  blocked primary backup elapsed="+watch.ElapsedMilliseconds+"ms");
     assert(watch.ElapsedMilliseconds<800);
    }
   });
   test("Cancelled probes return promptly without accumulating pending endpoint requests",delegate {
    using(var handler=new UncancellableProbeHandler()) using(var client=new HttpClient(handler)) {
     try {
      for(int i=0;i<3;i++) using(var stop=new CancellationTokenSource(350)) {
       var watch=Stopwatch.StartNew();
       assert(!Worker.Probe(client,true,stop.Token).GetAwaiter().GetResult());
       assert(watch.ElapsedMilliseconds<1000);
      }
      assert(handler.Requests<=2);
     } finally {handler.Release.TrySetResult(true);}
    }
   });
   test("Cleanup cannot authorize protection release for a process whose exit is unconfirmed",delegate {
    using(var process=new Process()) assert(!Worker.StopCore(process));
   });
   test("Canceled attempt configuration returns to STOP or SWITCH command handling",delegate {
    using(var core=Configuration.OpenCore(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"sing-box.exe"),CancellationToken.None))
    using(var stop=new CancellationTokenSource()) {
     stop.Cancel(); assert(!Worker.CheckForAttempt(core,"{}",stop.Token));
     assert(Worker.ReadSwitchServer("STOP")==null);
     var server=Subscriptions.Parse("trojan://synthetic@example.com:443").Servers[0];
     assert(Worker.ReadSwitchServer("SWITCH "+Json.Write(server))!=null);
    }
   });
   test("Live core authentication failure outranks failed HTTPS probes and transient companion exit",delegate {
    var core=new CoreFailure(); core.Observe("authentication failed for synthetic.invalid");
    string failure=Worker.ResolveFailure("ERROR_NETWORK",core.Status(0),false,"ERROR_CORE:1",true);
    int delay; assert(failure=="ERROR_AUTH:0" && !new ConnectionRecovery().TryRetry(failure,out delay));
    assert(Worker.ResolveFailure("ERROR_NETWORK","ERROR_CORE:0",false,"ERROR_REALITY:0",false)=="ERROR_REALITY:0");
    assert(Worker.ResolveFailure("ERROR_NETWORK","ERROR_CORE:0",false,null,false)=="ERROR_NETWORK");
   });
   test("A single failed probe preserves a verified connection; three failures restart",delegate {
    var recovery=new ConnectionRecovery(); recovery.BeginAttempt(); recovery.Sample(true,true,1000);
    recovery.Sample(true,false,11000); assert(recovery.Connected && !recovery.ShouldRestart);
    recovery.Sample(true,false,21000); assert(recovery.Connected && !recovery.ShouldRestart);
    recovery.Sample(true,false,31000); assert(!recovery.Connected && recovery.ShouldRestart);
    recovery.BeginAttempt(); recovery.Sample(false,false,1000); recovery.Sample(false,false,2000); recovery.Sample(false,false,3000);
    assert(!recovery.ShouldRestart); recovery.Sample(false,false,40000); assert(recovery.ShouldRestart);
   });
   test("First Hysteria2 startup retries promptly and the next attempt allows a slow handshake",delegate {
    var recovery=new ConnectionRecovery(true); recovery.BeginAttempt();
    assert(recovery.StartupDeadline==long.MaxValue);
    recovery.TunnelReady(640);
    recovery.Sample(true,false,3640); recovery.Sample(true,false,7640); recovery.Sample(true,false,8639);
    assert(!recovery.ShouldRestart && recovery.StartupDeadline==8640);
    recovery.Sample(true,false,8640);
    int delay;
    assert(recovery.ShouldRestart && recovery.TryRetry("ERROR_NETWORK",out delay) && delay==500);
    recovery.BeginAttempt(); recovery.TunnelReady(640);
    recovery.Sample(true,false,3640); recovery.Sample(true,false,7640); recovery.Sample(true,false,8640);
    assert(!recovery.ShouldRestart && recovery.StartupDeadline==long.MaxValue);
    recovery.Sample(true,true,12000); assert(recovery.Connected);
   });
   test("Successful Hysteria2 startup retires the fast deadline for health checks",delegate {
    var recovery=new ConnectionRecovery(true); recovery.BeginAttempt(); recovery.TunnelReady(640);
    recovery.Sample(true,true,8639);
    assert(recovery.Connected && recovery.StartupDeadline==long.MaxValue);
    recovery.Sample(true,false,19000); recovery.Sample(true,false,29000);
    assert(recovery.Connected && !recovery.ShouldRestart);
    recovery.Sample(true,false,39000);
    int delay;
    assert(recovery.ShouldRestart && recovery.TryRetry("ERROR_NETWORK",out delay) && delay==2000);
   });
   test("A stalled HTTPS probe is capped by the remaining Hysteria2 startup budget",delegate {
    using(var handler=new UncancellableProbeHandler()) using(var client=new HttpClient(handler)) {
     var watch=Stopwatch.StartNew();
     try {
      assert(!ConnectionProbe.Run(client,true,CancellationToken.None,350).GetAwaiter().GetResult().HasValue);
      Console.WriteLine("  capped Hysteria2 probe elapsed="+watch.ElapsedMilliseconds+"ms");
      assert(watch.ElapsedMilliseconds<1200 && handler.Requests>0);
     } finally {handler.Release.TrySetResult(true);}
    }
   });
   test("Transient retries are bounded and reset only after sustained successful probes",delegate {
    var recovery=new ConnectionRecovery(); int delay;
    assert(recovery.TryRetry("ERROR_NETWORK",out delay) && delay==2000);
    recovery.BeginAttempt(); recovery.Sample(true,true,1000); recovery.Sample(true,true,50000);
    recovery.Sample(true,false,51000); recovery.Sample(true,true,52000); recovery.Sample(true,true,61000);
    assert(recovery.TryRetry("ERROR_DNS:1",out delay) && delay==4000);
    assert(recovery.TryRetry("ERROR_CORE:1",out delay) && delay==8000);
    assert(!recovery.TryRetry("ERROR_NETWORK",out delay));
    recovery.BeginAttempt(); recovery.Sample(true,true,1000); recovery.Sample(true,true,61000);
    assert(recovery.TryRetry("ERROR_NETWORK",out delay) && delay==2000);
   });
   test("Configuration authentication permissions and TUN failures are never retried",delegate {
    foreach(string failure in new[]{"ERROR_CONFIG","ERROR_REALITY","ERROR_AUTH","ERROR_PERMISSION","ERROR_BIND","ERROR_TUN","ERROR_TLS","ERROR_WORKER"}) {
     int delay; assert(!new ConnectionRecovery().TryRetry(failure,out delay));
    }
    var f=new CoreFailure(); f.Observe("authentication failed for synthetic.invalid password=hidden");
    f.Observe("FATAL shutdown after connection closed");
    assert(CoreFailure.Category(f.Status(1))=="ERROR_AUTH");
   });
   test("Retry wait is immediately cancellable",delegate {
    using(var stop=new CancellationTokenSource()) {
     stop.Cancel(); var watch=Stopwatch.StartNew();
     assert(!Worker.WaitForRetry(8000,stop.Token) && watch.ElapsedMilliseconds<500);
    }
   });
   test("Endpoint failure is cross checked and probe cancellation releases pending requests",delegate {
    using(var handler=new ProbeHandler()) using(var client=new HttpClient(handler)) {
     assert(Worker.Probe(client,true,CancellationToken.None).GetAwaiter().GetResult());
     assert(handler.BackupUsed);
    }
    using(var handler=new ProbeHandler { Stall=true }) using(var client=new HttpClient(handler)) using(var stop=new CancellationTokenSource(100)) {
     var watch=Stopwatch.StartNew(); assert(!Worker.Probe(client,true,stop.Token).GetAwaiter().GetResult()); assert(watch.ElapsedMilliseconds<1500);
    }
   });
  }
  sealed class ProbeHandler : HttpMessageHandler {
   internal bool BackupUsed,Stall;
   protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage message,CancellationToken token) {
    if(Stall) await Task.Delay(Timeout.Infinite,token);
    bool backup=message.RequestUri.Host=="www.gstatic.com"; if(backup) BackupUsed=true;
    return new HttpResponseMessage(backup?HttpStatusCode.NoContent:HttpStatusCode.ServiceUnavailable);
   }
  }
  sealed class UncancellableProbeHandler : HttpMessageHandler {
   internal readonly TaskCompletionSource<bool> Release=new TaskCompletionSource<bool>();
   internal int Requests;
   protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage message,CancellationToken token) {
    Interlocked.Increment(ref Requests);
    await Task.WhenAny(Release.Task,Task.Delay(5500));
    return new HttpResponseMessage(HttpStatusCode.NoContent);
   }
  }
  sealed class BlockingPrimaryProbeHandler : HttpMessageHandler {
   protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage message,CancellationToken token) {
    if(message.RequestUri.Host=="cp.cloudflare.com") Thread.Sleep(1200);
    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
   }
  }
 }
}
