using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
namespace Luna {
 internal sealed class XrayBridge : IDisposable {
  internal const string Version="26.10.31";
  internal const string Hash="d5b558191cccb1e92a5772b68b8cab67717b26f634b0f15153215f65ae982a7e";
  Process process; VerifiedCore coreLock; IDisposable job;
  readonly CoreFailure failure=new CoreFailure();
  internal bool RealityRejected { get {return CoreFailure.Category(failure.Status(0))=="ERROR_REALITY";} }
  internal string FailureStatus { get {int code=0;try {if(process!=null && process.HasExited) code=process.ExitCode;} catch {} return failure.Status(code);} }
  internal readonly int Port;
  internal readonly int HttpProbePort;
  internal readonly string Username=Guid.NewGuid().ToString("N"),Password=Guid.NewGuid().ToString("N");
  internal bool Alive { get { try { return process!=null && !process.HasExited; } catch { return false; } } }
  internal static string CorePath { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"xray.exe"); } }
  internal static bool Required(Server s) { return s.Dialer!=null || s.Transport=="xhttp" || s.Transport=="grpc" || s.Transport=="httpupgrade" || (s.Protocol=="vless" && s.Security=="reality"); }
  internal static bool NeedsPreparation(Server server) {for(var s=server;s!=null;s=s.Dialer) {IPAddress address;if(!IPAddress.TryParse(s.Host,out address)) return true;}return false;}
  static VerifiedCore OpenCore(CancellationToken token) {
   return VerifiedCore.Acquire(CorePath,Hash,"Требуется xray.exe из полного архива VPN.","Контрольная сумма Xray не совпадает. Подключение отменено.",token);
  }
  static ProcessStartInfo StartInfo(string path) { return new ProcessStartInfo(path,"run -format json -config stdin:") {UseShellExecute=false,RedirectStandardInput=true,RedirectStandardError=true,RedirectStandardOutput=true,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(path)}; }
  internal static void Check(string config) { Check(config,CancellationToken.None); }
  internal static void Check(string config,CancellationToken token) {
   using(var core=OpenCore(token)) Check(core,config,token);
  }
  internal static void Check(VerifiedCore core,string config,CancellationToken token) {
   var info=StartInfo(core.Path); info.Arguments="run -test -format json -config stdin:";
   CoreProcess.Check(core,info,config,token,10000,"Проверка Xray превысила 10 с.","Xray отклонил конфигурацию. Параметры и ключи скрыты.");
  }
  internal XrayBridge(Server server,CancellationToken token) : this(server,token,null) {}
  internal XrayBridge(Server server,CancellationToken token,Action<string> trace) : this(server,token,trace,false) {}
  internal XrayBridge(Server server,CancellationToken token,Action<string> trace,bool prepare) {
   var listener=new TcpListener(IPAddress.Loopback,0);TcpListener probe=null;
   try {
    listener.Start();Port=((IPEndPoint)listener.LocalEndpoint).Port;
    if(prepare) {probe=new TcpListener(IPAddress.Loopback,0);probe.Start();HttpProbePort=((IPEndPoint)probe.LocalEndpoint).Port;}
   }finally {listener.Stop();if(probe!=null) probe.Stop();}
   try {
    if(trace!=null) trace("XRAY_VERIFY_START");
    coreLock=SessionFault.During("ERROR_XRAY_VERIFY",()=>OpenCore(token));
    if(trace!=null) trace("XRAY_VERIFY_OK");
    if(trace!=null) trace("XRAY_CONFIG_CHECK");
    string config=SessionFault.During("ERROR_XRAY_CONFIG",delegate {
     string value=XrayConfig.Build(server,Port,Username,Password);
     if(HttpProbePort!=0) value=XrayConfig.WithHttpProbe(value,HttpProbePort,Username,Password);
     Check(coreLock,value,token);
     return value;
    });
    if(trace!=null) trace("XRAY_CONFIG_READY");
    token.ThrowIfCancellationRequested();
    Action<string> observe=line=> { failure.Observe(line); string code=DiagnosticEvents.FromCore(line); if(trace!=null && code!="") trace(code); };
    process=new Process {StartInfo=StartInfo(CorePath)}; process.OutputDataReceived+=(o,e)=>observe(e.Data); process.ErrorDataReceived+=(o,e)=>observe(e.Data);
    process.Start(); job=Native.GuardChild(process); process.BeginOutputReadLine(); process.BeginErrorReadLine();
    CoreProcess.WriteInput(process,config,token,10000,"Передача конфигурации Xray превысила 10 с.").GetAwaiter().GetResult();
    WaitForPort(Port,token);
    if(HttpProbePort!=0) WaitForPort(HttpProbePort,token);
   } catch {Dispose(); throw;}
  }
  void WaitForPort(int port,CancellationToken token) {
    bool ready=false;
    for(int i=0;i<60 && Alive;i++) {
     token.ThrowIfCancellationRequested();
     using(var client=new TcpClient()) {
      Task pending=null;
      try {pending=client.ConnectAsync(IPAddress.Loopback,port);if(pending.Wait(100) && client.Connected) {ready=true;break;}} catch {}
      finally {if(pending!=null) pending.ContinueWith(t=> {var ignored=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);}
     }
     token.WaitHandle.WaitOne(50);
    }
    if(!ready || !Alive) throw new SafeException("Не удалось запустить мост Xray. Проверьте параметры сервера.");
  }
  internal async Task<bool> Prepare(CancellationToken token) {
   if(HttpProbePort==0) return true;
   // This request goes through this same Xray process before TUN changes the
   // routes. It warms its server-name cache and transport, not Windows DNS.
   using(var handler=new HttpClientHandler {UseProxy=true,Proxy=new WebProxy("http://127.0.0.1:"+HttpProbePort) {Credentials=new NetworkCredential(Username,Password)},UseCookies=false,AllowAutoRedirect=false})
   using(var client=new HttpClient(handler)) return (await Worker.ProbeLatency(client,true,token).ConfigureAwait(false)).HasValue && Alive;
  }
  internal Dictionary<string,object> Outbound { get { return Socks(Port,Username,Password); } }
  internal static Dictionary<string,object> Socks(int port,string username,string password) { return Configuration.Obj("type","socks","tag","proxy","server","127.0.0.1","server_port",port,"version","5","username",username,"password",password); }
  public void Dispose() {
   if(!CoreProcess.Stop(process,job)) {
    if(coreLock!=null) coreLock.KeepLockedUntilExit(process);
    throw new CoreStopException("Не удалось подтвердить остановку моста Xray.");
   }
   job=null;
   if(process!=null) {process.Dispose();process=null;}
   if(coreLock!=null) {coreLock.Dispose();coreLock=null;}
  }
 }
}
