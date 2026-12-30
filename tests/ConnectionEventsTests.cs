using System;
using System.Net;
namespace Luna {
 internal static class ConnectionEventsTests {
  internal static void Run(Action<string,Action> test,Action<bool> assert) {
   test("Connection events separate both diagnostic formats from session states",delegate {
    foreach(string frame in new[]{"DIAG CONFIG_READY","DIAG2 1 shell 0 CONFIG_CHECK","DIAG2 2 Xray 200 BOOTSTRAP_FAILED","DIAG2 3 sing-box 5 DNS"}) {
     var status=ConnectionEvent.Parse(frame);
     assert(status.IsDiagnostic && status.Diagnostic==DiagnosticEvents.Message(frame));
     assert(status.Category=="" && status.ExitSuffix=="" && !status.Terminal && !status.ProbeReady.HasValue);
    }
    foreach(string frame in new[]{"CONNECTING","SWITCHING","VERIFYING","RETRYING"}) {
     var status=ConnectionEvent.Parse(frame);
     assert(!status.IsDiagnostic && status.Category==frame && !status.Terminal && !status.ProbeReady.HasValue);
    }
   });
   test("Connection events preserve only validated errors and exit codes",delegate {
    foreach(string frame in new[]{"ERROR_NETWORK","ERROR_TUN:5","ERROR_CORE:-2147483648","ERROR_WORKER","ERROR_STOP","STOPPED",
     "ERROR_SERVICE","ERROR_WFP","ERROR_SING_VERIFY","ERROR_XRAY_VERIFY","ERROR_SING_START","ERROR_XRAY_START"}) {
     var status=ConnectionEvent.Parse(frame);
     assert(status.Terminal && status.ProbeReady==false && !status.IsDiagnostic);
     assert(status.Category==frame.Split(':')[0] && status.ExitSuffix==CoreFailure.ExitSuffix(frame));
    }
    var blocked=ConnectionEvent.Parse("BLOCKED");
    assert(!blocked.Terminal && blocked.ProbeReady==false);
   });
   test("Invalid IPC never exposes raw input, promotes diagnostics or confirms a connection",delegate {
    foreach(string frame in new[]{null,"","secret.invalid:123","CONNECTED:1","CONNECTED\n","CONNECTED\0","ERROR_TLS:0\n","ERROR_CORE:2147483648",
     "DIAG2 1 shell 0 CONFIG_CHECK secret.invalid","DIAG2 1 secret.invalid 50 PROBE_OK","DIAG UNKNOWN","ERROR_UNKNOWN:5",new string('x',65536)}) {
     var status=ConnectionEvent.Parse(frame);
     assert(status.Category=="ERROR_WORKER" && status.Diagnostic=="" && status.ExitSuffix=="");
     assert(status.Terminal && status.ProbeReady==false);
     var probe=new NetworkProbe.Readiness();
     assert(probe.Observe(frame)=="ERROR_WORKER" && probe.Ready.IsCompleted && !probe.Ready.Result);
    }
   });
   test("NetworkProbe waits past real worker diagnostics until CONNECTED",delegate {
    var probe=new NetworkProbe.Readiness();
    var trace=new AttemptDiagnostics(1,frame=>probe.Observe(frame));
    trace.Emit("CONFIG_CHECK"); trace.Emit("CONFIG_READY"); trace.Emit("TUN_START");
    probe.Observe("CONNECTING"); trace.Emit("TUN_READY"); probe.Observe("VERIFYING");
    trace.Emit("PROBE_START"); trace.Emit("PROBE_FAILED"); probe.Observe("RETRYING");
    probe.Observe("DIAG CONFIG_READY");trace.Emit("PROBE_START"); trace.Emit("PROBE_OK");
    assert(!probe.Ready.IsCompleted && !probe.Connected);
    probe.Observe("CONNECTED");
    assert(probe.Ready.IsCompleted && probe.Ready.Result && probe.Connected && !probe.CleanStop);
    probe.Observe("DIAG2 1 shell 10 PROBE_OK");
    assert(probe.Connected);
    probe.Observe("STOPPED");
    assert(!probe.Connected && probe.CleanStop);
   });
   test("NetworkProbe rejects early termination, blocking and errors during cleanup",delegate {
    foreach(string frame in new[]{"ERROR_AUTH:1","ERROR_WORKER","BLOCKED","STOPPED"}) {
     var probe=new NetworkProbe.Readiness();
     probe.Observe("DIAG2 1 shell 0 CONFIG_CHECK"); probe.Observe(frame);
     assert(probe.Ready.IsCompleted && !probe.Ready.Result && !probe.Connected);
    }
    var late=new NetworkProbe.Readiness();
    late.Observe("CONNECTED"); late.Observe("ERROR_STOP"); late.Observe("STOPPED");
    assert(!late.Connected && !late.CleanStop);
   });
   test("NetworkProbe HTTP listener requires a live core and a successful bounded loopback connection",delegate {
    var listener=new System.Net.Sockets.TcpListener(IPAddress.Loopback,0);
    try {
     listener.Start();
     int port=((IPEndPoint)listener.LocalEndpoint).Port;
     assert(!NetworkProbe.WaitForHttpListener(port,()=>true,0));
     assert(!NetworkProbe.WaitForHttpListener(port,()=>false,3000));
     assert(!listener.Pending());
     assert(NetworkProbe.WaitForHttpListener(port,()=>true,3000));
     var accepted=listener.AcceptTcpClientAsync();
     assert(accepted.Wait(3000));
     using(var peer=accepted.Result) {
      peer.ReceiveTimeout=3000;
      assert(peer.GetStream().ReadByte()==-1);
     }
     int checks=0;
     assert(!NetworkProbe.WaitForHttpListener(port,()=>++checks==1,3000));
     assert(checks>=2);
    } finally {listener.Stop();}
   });
   test("NetworkProbe requires an explicit row and canonical expected IPv4 for targeted checks",delegate {
    int row; IPAddress expected;
    const string file="synthetic.bin";
    assert(NetworkProbe.TryParseArguments(new[]{"--check-profile",file},out row,out expected) && row==0 && expected==null);
    foreach(string mode in new[]{"--check-xray-http","--check-singbox-http","--i-accept-network-change"}) {
     assert(!NetworkProbe.TryParseArguments(new[]{mode,file},out row,out expected));
     assert(NetworkProbe.TryParseArguments(new[]{mode,file,"--server","2","--expected-ipv4","192.0.2.9"},out row,out expected));
     assert(row==2 && expected.Equals(IPAddress.Parse("192.0.2.9")));
     foreach(string invalid in new[]{"::1","localhost","127.1","1","192.0.2.9\n","192.0.2.999",""}) {
      assert(!NetworkProbe.TryParseArguments(new[]{mode,file,"--server","1","--expected-ipv4",invalid},out row,out expected));
      assert(row==0 && expected==null);
     }
     foreach(string invalid in new[]{"0","-1","1.5","123456789012345","x"}) {
      assert(!NetworkProbe.TryParseArguments(new[]{mode,file,"--server",invalid,"--expected-ipv4","192.0.2.9"},out row,out expected));
     }
    }
    assert(!NetworkProbe.TryParseArguments(new[]{"--unknown",file,"--server","1","--expected-ipv4","192.0.2.9"},out row,out expected));
   });
  }
 }
}
