using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;

namespace Luna {
 internal static class SessionDiagnosticsTests {
  internal static void Run(Action<string,Action> test,Action<bool> assert) {
   test("VPN errors share actionable advice with validated diagnostic frames",delegate {
    foreach(var item in new Dictionary<string,string> {
     {"ERROR_DNS","другую сеть"},{"ERROR_TLS","дату и время"},{"ERROR_AUTH","срок действия"},
     {"ERROR_TUN","другие VPN"},{"ERROR_SERVICE","DoomraVpn"}
    }) {
     string code=SessionFault.Diagnostic(item.Key);
     string advice=SessionFault.Advice(item.Key);
     assert(advice.Contains(item.Value) && SessionFault.MainMessage(item.Key).Contains(advice));
     assert(DiagnosticEvents.Message("DIAG2 1 shell 12 "+code).Contains(advice));
     assert(DiagnosticEvents.Message("DIAG "+code).Contains(advice));
    }
    foreach(string code in new[]{"QUIC_HANDSHAKE_FAILED","QUIC_IDLE_TIMEOUT","QUIC_UNCONFIRMED"}) {
     string message=DiagnosticEvents.Message("DIAG2 1 sing-box 120 "+code);
     assert(message.Contains("UDP") && message.Contains("TCP"));
    }
    assert(DiagnosticEvents.Message("DIAG QUIC_AUTH_REJECTED").Contains("срок действия"));
    assert(DiagnosticEvents.Message("DIAG PROBE_DNS").Contains("другую сеть"));
    assert(SessionFault.Advice("DNS secret.invalid")=="" && SessionFault.Advice("PROBE_OK")=="");
   });
   test("Provider device and access errors explain real actions without an HWID toggle",delegate {
    foreach(var status in new[]{HttpStatusCode.OK,HttpStatusCode.Forbidden,HttpStatusCode.Unauthorized})
     using(var response=new HttpResponseMessage(status)) {
      if(status==HttpStatusCode.OK) response.Headers.Add("x-hwid-not-supported","true");
      try { Subscriptions.ValidateResponseHeaders(response); assert(false); }
      catch(SafeException e) {
       if(status==HttpStatusCode.OK) assert(e.Message.Contains("HWID") && e.Message.Contains("автоматически") && !e.Message.Contains("Включите"));
       else assert(e.Message.Contains("срок действия") && e.Message.Contains("HTTP "+(int)status));
      }
     }
   });
   test("Subscription DNS and TLS advice never includes exception URLs or credentials",delegate {
    foreach(var status in new[]{WebExceptionStatus.NameResolutionFailure,WebExceptionStatus.TrustFailure,WebExceptionStatus.SecureChannelFailure}) {
     var error=new HttpRequestException("password=hidden",new WebException("https://secret.invalid/profile",status));
     var safe=Subscriptions.DownloadError(error);
     assert(safe.InnerException==null && !safe.Message.Contains("secret") && !safe.Message.Contains("hidden"));
     assert(status==WebExceptionStatus.NameResolutionFailure?safe.Message.Contains("DNS"):safe.Message.Contains("TLS"));
    }
   });
   test("Only the first confirmed HTTPS connection completes the total startup timer",delegate {
    var timing=new ConnectionTiming();
    timing.Begin(100,false);
    foreach(string frame in new[]{"DIAG2 1 shell 55 IPC_READY","CONNECTING","DIAG2 1 Xray 200 BOOTSTRAP_OK","VERIFYING","RETRYING",
     "DIAG2 2 shell 2 PROBE_OK"}) assert(timing.Observe(ConnectionEvent.Parse(frame).Category,500)=="");
    string total=timing.Observe("CONNECTED",15300);
    assert(total.Contains("15200 мс") && total.Contains("HTTPS"));
    assert(timing.Observe("RETRYING",16000)=="" && timing.Observe("CONNECTED",22000)=="");
    timing.Begin(22500,true);
    assert(timing.Observe("CONNECTED",22499)=="");
    assert(timing.Observe("SWITCHING",22600)=="");
    assert(timing.Observe("CONNECTED",24000).Contains("Смена сервера до подтверждения HTTPS за 1500 мс"));
    foreach(string terminal in new[]{"ERROR_SERVICE","ERROR_XRAY_START","BLOCKED","STOPPED"}) {
     timing.Begin(0,false);
     assert(timing.Observe(terminal,8)=="" && timing.Observe("CONNECTED",10)=="");
    }
   });
   test("Session stages carry safe non-transient reasons through IPC and presentation",delegate {
    var codes=new[]{"ERROR_SERVICE","ERROR_WFP","ERROR_SING_VERIFY","ERROR_XRAY_VERIFY","ERROR_SING_START","ERROR_XRAY_START","ERROR_CONFIG","ERROR_XRAY_CONFIG","ERROR_WORKER","ERROR_STOP"};
    var distinct=new HashSet<string>();
    foreach(string category in codes) {
     try {
      SessionFault.During("ERROR_WORKER",delegate {
       SessionFault.During(category,delegate {throw new IOException("https://secret.invalid/profile");});
      });
      assert(false);
     } catch(SessionFault e) {
      assert(SessionFault.Code(e,"ERROR_WORKER")==category && !e.Message.Contains("secret") && distinct.Add(e.Message));
      var frame=ConnectionEvent.Parse(e.Category);
      assert(frame.Category==category && frame.Terminal && !ConnectionRecovery.IsTransient(frame.Category));
      string diagnostic=DiagnosticEvents.Message("DIAG2 1 shell 42 "+SessionFault.Diagnostic(e.Category));
      assert(diagnostic.Length>0 && !diagnostic.Contains("secret"));
      var log=new Diagnostics();log.Add(diagnostic);
      assert(DiagnosticsPresentation.Read(log.Report())[0].Failure);
     }
    }
    var core=new CoreFailure();core.Observe("FATAL WFP error configuring tun secret.invalid");
    assert(CoreFailure.Category(core.Status(1))=="ERROR_WFP");
   });
   test("Core verification preserves cancellation and cleanup errors across stage boundaries",delegate {
    using(var cancelled=new CancellationTokenSource()) {
     cancelled.Cancel();
     try { SessionFault.During("ERROR_SING_VERIFY",()=>Configuration.OpenCore("missing.exe",cancelled.Token));assert(false); }
     catch(OperationCanceledException) {}
    }
    try { SessionFault.During("ERROR_XRAY_START",delegate {throw new CoreStopException("test");});assert(false); }
    catch(CoreStopException e) { assert(SessionFault.Code(e,"ERROR_XRAY_START")=="ERROR_STOP"); }
    try { SessionFault.During("ERROR_SING_VERIFY",()=>Configuration.OpenCore(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,Guid.NewGuid()+".exe"),CancellationToken.None));assert(false); }
    catch(SessionFault e) { assert(e.Category=="ERROR_SING_VERIFY"); }
   });
   test("Broker rejection is attributed to the Windows service without copying its response",delegate {
    const string name="LunaVPN-0123456789abcdef0123456789abcdef";
    foreach(string response in new[]{"ERROR","0","secret.invalid","4711"}) using(var duplex=new MemoryStream()) {
     duplex.Position=4+Encoding.UTF8.GetByteCount(name);
     Wire.Send(duplex,response);duplex.Position=0;
     try { uint pid=Connection.RequestWorker(duplex,name);assert(response=="4711" && pid==4711); }
     catch(SessionFault e) { assert(response!="4711" && e.Category=="ERROR_SERVICE" && !e.Message.Contains("secret")); }
    }
   });
   test("Startup measurements are diagnostics and cannot complete a readiness wait",delegate {
    var frames=new List<string>();
    var events=new AttemptDiagnostics(1,frames.Add);
    events.Emit("IPC_READY");
    events.Emit("SING_VERIFY_START","sing-box");events.Emit("SING_VERIFY_OK","sing-box");
    events.Emit("XRAY_START");events.Emit("XRAY_VERIFY_START","Xray");events.Emit("XRAY_VERIFY_OK","Xray");
    events.Emit("XRAY_CONFIG_CHECK","Xray");events.Emit("XRAY_CONFIG_READY","Xray");events.Emit("XRAY_READY");
    assert(frames.Count==9 && frames[6]=="DIAG2 1 Xray 0 XRAY_CONFIG_CHECK");
    foreach(string frame in frames) {
     var parsed=ConnectionEvent.Parse(frame);
     assert(parsed.IsDiagnostic && !parsed.ProbeReady.HasValue && !parsed.Terminal);
    }
   });
  }
 }
}
