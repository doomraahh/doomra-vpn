using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;
namespace Luna {
 public static class Wire {
  // Bounded framing prevents a peer from forcing an unbounded ReadLine allocation.
  public static string Read(Stream stream) {
   byte[] size=new byte[4]; Exact(stream,size,4); int count=BitConverter.ToInt32(size,0);
   if(count<0 || count>65536) throw new SafeException("Неверный размер сообщения IPC.");
   byte[] data=new byte[count]; Exact(stream,data,count); return new UTF8Encoding(false,true).GetString(data);
  }
  static void Exact(Stream stream,byte[] data,int count) { int offset=0; while(offset<count) { int n=stream.Read(data,offset,count-offset); if(n==0) throw new EndOfStreamException(); offset+=n; } }
  public static void Send(Stream stream,string value) { byte[] data=Encoding.UTF8.GetBytes(value); if(data.Length>65536) throw new SafeException("Слишком большой профиль IPC."); lock(stream) { byte[] size=BitConverter.GetBytes(data.Length); stream.Write(size,0,4); stream.Write(data,0,data.Length); stream.Flush(); } }
 }
 public sealed class Connection : IDisposable {
  readonly bool useInstalledService;
  public Connection() : this(true) {}
  internal Connection(bool useService) { useInstalledService=useService; }
  NamedPipeServerStream pipe;
  Process worker;
  volatile bool stopping,started;
  internal bool Power(bool asleep) {
   if(stopping || !started) return false;
   try { Wire.Send(pipe,asleep?"SUSPEND":"RESUME"); return true; } catch {return false;}
  }
  internal void ApplyNetwork(NetworkPolicy policy) {
   policy=policy.Snapshot(); policy.RequireSelection();
   if(stopping || !started) throw new SafeException("Соединение уже завершается.");
   Wire.Send(pipe,"APPLY "+Json.Write(policy));
  }
  public bool Cancelled { get { return stopping; } }
  public event Action<string> Status;
  void Emit(string status) { var handler=Status; if(handler!=null) handler(status); }
  public Task Start(Server server,bool autoReconnect) { return Start(server,autoReconnect,new NetworkPolicy()); }
  public async Task Start(Server server,bool autoReconnect,NetworkPolicy network) {
   network=(network??new NetworkPolicy()).Snapshot();
   network.RequireSelection();
   Subscriptions.Validate(server);
   if(stopping) return;
   string name="LunaVPN-"+Guid.NewGuid().ToString("N");
   var security=new PipeSecurity(); security.SetAccessRuleProtection(true,false); security.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User,PipeAccessRights.FullControl,AccessControlType.Allow));
   security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid,null),PipeAccessRights.FullControl,AccessControlType.Allow));
   bool installed=useInstalledService && VpnService.IsInstalled;
   if(installed) security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null),PipeAccessRights.FullControl,AccessControlType.Allow));
   pipe=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous,4096,4096,security);
   Exception failure=null; NamedPipeClientStream broker=null;
   var startup=new AttemptDiagnostics(1,Emit);
   try {
    uint expected;
    if(installed) {
     try {
      broker=await Task.Run(()=>VpnService.Connect());
      var service=broker;
      expected=await Task.Run(()=>RequestWorker(service,name));
     } catch {
      if(!stopping) startup.Emit("SERVICE_FAILED");
      throw new SessionFault("ERROR_SERVICE");
     }
    } else {
     worker=Process.Start(new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location,"--worker "+name+" "+Process.GetCurrentProcess().Id) { UseShellExecute=true,Verb="runas",WorkingDirectory=AppDomain.CurrentDomain.BaseDirectory,WindowStyle=ProcessWindowStyle.Hidden });
     expected=(uint)worker.Id;
    }
    var waiting=Task.Factory.FromAsync(pipe.BeginWaitForConnection,pipe.EndWaitForConnection,null);
    if(await Task.WhenAny(waiting,Task.Delay(30000))!=waiting) throw new SafeException("Процесс TUN не ответил за 30 с.");
    await waiting;
    uint peer; if(!Native.GetNamedPipeClientProcessId(pipe.SafePipeHandle,out peer) || peer!=expected) throw new SafeException("Проверка процесса TUN не пройдена.");
    if(stopping) throw new SafeException("Подключение отменено.");
    startup.Emit("IPC_READY");
    Wire.Send(pipe,Json.Write(new ConnectRequest { Server=server,AutoReconnect=autoReconnect,Network=network }));
    started=true;
    await Task.Run(()=>ReadStatuses());
   } catch(System.ComponentModel.Win32Exception) { failure=new SafeException("Повышение прав отменено или процесс TUN не запущен."); }
   catch(Exception e) { failure=e; }
   finally { if(pipe!=null) pipe.Dispose(); }
   if(broker!=null) {
    using(broker) {
     var done=Task.Run(()=>broker.ReadByte());
     if(await Task.WhenAny(done,Task.Delay(25000))==done) { try { await done; } catch(IOException) {} }
     else Emit("ERROR_STOP");
    }
   }
   if(worker!=null) {
    try {
     Task exiting=Task.Run(()=>worker.WaitForExit());
     if(await Task.WhenAny(exiting,Task.Delay(25000))!=exiting) Emit("ERROR_STOP");
     await exiting; // Never release the session while the elevated helper can still own TUN.
    } finally { worker.Dispose(); }
   }
   if(failure!=null) throw failure;
  }
  internal static uint RequestWorker(Stream service,string name) {
   Wire.Send(service,name);
   uint id;
   if(!uint.TryParse(Wire.Read(service),out id) || id==0) throw new SessionFault("ERROR_SERVICE");
   return id;
  }
  void ReadStatuses() {
   try {
    while(true) {
     string frame=Wire.Read(pipe);
     if(frame=="POWER_OK") { Emit(frame); continue; }
     var item=ConnectionEvent.Parse(frame);
     Emit(item.Category=="ERROR_WORKER"?"ERROR_WORKER":frame);
     if(item.Terminal) break;
    }
   }
   catch { if(!stopping) Emit("ERROR_WORKER"); }
  }
  public void Stop() { Stop(false); }
  internal void Stop(bool automatic) { stopping=true; try { if(pipe!=null) { if(pipe.IsConnected) Wire.Send(pipe,automatic?"AUTO_STOP":"STOP"); else pipe.Dispose(); } } catch {} }
  internal void SwitchServer(Server server) {
   Subscriptions.Validate(server);
   if(stopping || pipe==null || !pipe.IsConnected) throw new SafeException("Соединение уже завершается.");
   Wire.Send(pipe,"SWITCH "+Json.Write(server));
  }
  public void Dispose() { Stop(); if(pipe!=null) pipe.Dispose(); }
 }
 public class ConnectRequest { public Server Server; public bool AutoReconnect; public NetworkPolicy Network=new NetworkPolicy(); }
 public static class Worker {
  static readonly Native.ConsoleHandler handler=delegate(uint code) { return true; };
  internal static bool OwnTunPresent() {
   try { return NetworkInterface.GetAllNetworkInterfaces().Any(n=>n.Name==Configuration.InterfaceName && n.OperationalStatus==OperationalStatus.Up && n.GetIPProperties().UnicastAddresses.Any(a=>a.Address.ToString()=="172.30.87.1")); } catch { return false; }
  }
  static ulong OwnTunLuid() {
   try { var adapter=NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n=>n.Name==Configuration.InterfaceName && n.OperationalStatus==OperationalStatus.Up && n.GetIPProperties().UnicastAddresses.Any(a=>a.Address.ToString()=="172.30.87.1")); if(adapter==null) return 0; Guid id; ulong luid; if(!Guid.TryParse(adapter.Id,out id) || Native.ConvertInterfaceGuidToLuid(ref id,out luid)!=0) return 0; return luid; } catch {return 0;}
  }
  public static int RecoverNetwork() { if(!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)) return 1; try { RecoverIdle(null);return 0;} catch {return 1;} }
  internal static void RecoverIdle(string sid) {
   using(NetworkLease.Acquire()) {
    if(OwnTunPresent()) throw new InvalidOperationException();
    KillSwitchSession.RecoverOwned(sid);
   }
  }
  internal static async Task<bool> Probe(HttpClient client,bool startup,CancellationToken token) {
   return (await ProbeLatency(client,startup,token).ConfigureAwait(false)).HasValue;
  }
  internal static Task<int?> ProbeLatency(HttpClient client,bool startup,CancellationToken token) {return ConnectionProbe.Run(client,startup,token);}
  public static int Run(string name,int uiPid) { return Run(name,uiPid,null); }
  internal static int Run(string name,int uiPid,string ownerSid) {
   if(!System.Text.RegularExpressions.Regex.IsMatch(name,@"^LunaVPN-[a-f0-9]{32}$")) return 1;
   if(!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)) return 1;
   NetworkLease exclusive;
   try { exclusive=NetworkLease.Acquire(); } catch {return 1;}
   using(var lease=exclusive)
   using(var pipe=new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.Asynchronous)) {
    Process core=null; XrayBridge bridge=null; KillSwitchSession protection=null; VerifiedCore coreLock=null; int deliberateStop=0;
    AttemptDiagnostics diagnostics=null;
    string shutdownFailure=null;
    try {
     pipe.Connect(15000);
     uint peer; if(!Native.GetNamedPipeServerProcessId(pipe.SafePipeHandle,out peer) || peer!=(uint)uiPid) return 1;
     using(var ui=Process.GetProcessById(uiPid)) if(!string.Equals(ui.MainModule.FileName,System.Reflection.Assembly.GetExecutingAssembly().Location,StringComparison.OrdinalIgnoreCase)) return 1;
     // The helper holds no persistent administrator service or arbitrary command API.
     var first=Task.Run(()=>Wire.Read(pipe)); if(!first.Wait(15000)) return 1;
     var request=Json.Read<ConnectRequest>(first.Result); request.Network=(request.Network??new NetworkPolicy()).Snapshot();
     string corePath=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"sing-box.exe");
     diagnostics=new AttemptDiagnostics(1,frame=>Wire.Send(pipe,frame));
     diagnostics.Emit("SING_VERIFY_START","sing-box");
     coreLock=SessionFault.During("ERROR_SING_VERIFY",()=>Configuration.OpenCore(corePath,CancellationToken.None));
     diagnostics.Emit("SING_VERIFY_OK","sing-box");
     {
      if(OwnTunPresent()) { Wire.Send(pipe,"ERROR_TUN"); return 1; }
      // Enrol the helper before spawning the core. Its children inherit the job;
      // OS closes this handle on helper termination, killing orphan core processes.
      Native.EnrolJob();
      if(!Native.AllocConsole()) throw new SafeException("Не удалось создать консоль ядра.");
      Native.ShowWindow(Native.GetConsoleWindow(),0); Native.SetConsoleCtrlHandler(handler,true);
      bool switching=false; int attemptNumber=0;
      var bindings=ConnectionProbe.BindTunnel();
      using(var network=new WindowsNetwork())
      while(true) using(var stop=new CancellationTokenSource()) {
       NetworkPolicy update=null; bool automaticStop=false;
       var command=Task.Run(()=> {
        try {
         string message;
         while(true) {
          message=Wire.Read(pipe);
          if(message!="SUSPEND" && message!="RESUME") break;
          network.Power(message=="SUSPEND");
          Wire.Send(pipe,"POWER_OK");
         }
         if(message.StartsWith("APPLY ",StringComparison.Ordinal)) {
          update=Json.Read<NetworkPolicy>(message.Substring(6)).Snapshot();
          update.RequireSelection();
          return request.Server;
         }
         if(message=="AUTO_STOP") automaticStop=true;
         if(message=="STOP") Interlocked.Exchange(ref deliberateStop,1);
         return ReadSwitchServer(message);
        } catch { return null; }
        finally { try { stop.Cancel(); } catch(ObjectDisposedException) {} }
       });
       if(switching) Wire.Send(pipe,"SWITCHING");
       string config=null,alternateConfig=null;
       if(++attemptNumber>1) diagnostics=new AttemptDiagnostics(attemptNumber,frame=>Wire.Send(pipe,frame));
       Action<string> trace=code=>diagnostics.Emit(code);
       trace("CONFIG_CHECK");
       try {
        var paths=XrayBridge.Required(request.Server)?new[]{corePath,XrayBridge.CorePath}:new[]{corePath};
        config=NetworkPolicy.Apply(Configuration.Build(request.Server,paths.Length>1?XrayBridge.Socks(10808,"check","synthetic-check"):null),request.Network,System.Reflection.Assembly.GetExecutingAssembly().Location);
        if(CheckForAttempt(coreLock,config,stop.Token)) trace("CONFIG_READY"); else { trace("ATTEMPT_CANCELLED"); config=null; }
        if(!stop.IsCancellationRequested && request.Network.KillSwitch) {
         if(protection==null) protection=SessionFault.During("ERROR_WFP",()=>KillSwitchSession.ArmWithStore(request.Network,paths,()=>new WfpKillSwitchStore(ownerSid)));
         else SessionFault.During("ERROR_WFP",()=>protection.PrepareSwitch(paths,request.Network));
        } else if(!stop.IsCancellationRequested && protection!=null) {
         // Only APPLY can turn the active policy off. Old cores are stopped
         // and the new configuration has passed validation at this point.
         SessionFault.During("ERROR_WFP",protection.Release);
         protection.Dispose(); protection=null;
        }
        if(!stop.IsCancellationRequested) Wire.Send(pipe,protection!=null?"POLICY_ON":"POLICY_OFF");
       } catch(CoreStopException) { throw; }
       catch(SafeException e) {
        string reason=SessionFault.Code(e,"ERROR_CONFIG");
        trace(SessionFault.Diagnostic(reason));
        if(protection==null) { Wire.Send(pipe,reason); return 1; }
        config=null;
        if(!stop.IsCancellationRequested) { Wire.Send(pipe,"BLOCKED"); WaitProtected(protection,stop.Token); }
       }
       bool hysteria=request.Server.Protocol=="hysteria2" && !XrayBridge.Required(request.Server);
       var recovery=new ConnectionRecovery(hysteria); bool retrying=false;
       while(config!=null && !stop.IsCancellationRequested) {
        var attemptTrace=diagnostics;
        string failure="ERROR_CORE";
        bool waited=false;
        if(!network.WaitForAdapter(stop.Token,protection,value=> {waited=true; Wire.Send(pipe,value);})) break;
        if(waited && retrying) Wire.Send(pipe,"RETRYING "+recovery.RetryNumber.ToString(System.Globalization.CultureInfo.InvariantCulture));
        recovery.BeginAttempt();
        if(XrayBridge.Required(request.Server)) {
         try {
          trace("XRAY_START");
          bridge=SessionFault.During("ERROR_XRAY_START",()=>new XrayBridge(request.Server,stop.Token,code=>attemptTrace.Emit(code,"Xray"),XrayBridge.NeedsPreparation(request.Server)));
          trace("XRAY_READY");
          if(bridge.HttpProbePort!=0) {
           trace("BOOTSTRAP_START");bool prepared=bridge.Prepare(stop.Token).GetAwaiter().GetResult();
           if(stop.IsCancellationRequested) {trace("ATTEMPT_CANCELLED");bridge.Dispose();bridge=null;break;}
           trace(prepared?"BOOTSTRAP_OK":"BOOTSTRAP_FAILED");
          }
         }
         catch(OperationCanceledException) { if(stop.IsCancellationRequested) break; throw; }
         catch(CoreStopException) { throw; }
         catch(SafeException e) {
          string reason=SessionFault.Code(e,"ERROR_XRAY_START");
          attemptTrace.Emit(SessionFault.Diagnostic(reason),"Xray");
          if(protection==null) { Wire.Send(pipe,reason); return 1; }
          if(!stop.IsCancellationRequested) { Wire.Send(pipe,"BLOCKED"); WaitProtected(protection,stop.Token); }
          break;
         }
         trace("FINAL_CONFIG_CHECK");
         try {
          config=NetworkPolicy.Apply(Configuration.Build(request.Server,bridge.Outbound),request.Network,System.Reflection.Assembly.GetExecutingAssembly().Location);
          if(!CheckForAttempt(coreLock,config,stop.Token)) { trace("ATTEMPT_CANCELLED"); bridge.Dispose(); bridge=null; break; }
         } catch(CoreStopException) { throw; }
         catch(SafeException) { trace("FINAL_CONFIG_FAILED"); throw new SessionFault("ERROR_CONFIG"); }
         trace("FINAL_CONFIG_READY");
        }
        string attemptConfig=config;
        if(recovery.AlternateBootstrap) {
         if(alternateConfig==null) {
          var candidate=Configuration.AlternateHysteriaBootstrap(config);
          if(candidate!=config) {
           trace("CONFIG_CHECK");
           try {
            if(!CheckForAttempt(coreLock,candidate,stop.Token)) { trace("ATTEMPT_CANCELLED"); break; }
            trace("CONFIG_READY");
           } catch(CoreStopException) { throw; }
           catch(SafeException) { trace("CONFIG_FAILED"); candidate=config; }
          }
          alternateConfig=candidate;
         }
         attemptConfig=alternateConfig;
         if(attemptConfig!=config) trace("DNS_BOOTSTRAP_ALT");
        }
        if(protection!=null) SessionFault.During("ERROR_WFP",protection.VerifyIntegrity);
        core=new Process { StartInfo=Configuration.StartInfo(corePath,"run") }; core.StartInfo.CreateNoWindow=false;
        var coreFailure=new CoreFailure();
        Action<string> observe=line=> {
         coreFailure.Observe(line);
         string code=DiagnosticEvents.FromCore(line);
         if(code!="") attemptTrace.Emit(code,"sing-box");
         if(hysteria) {
          string quic=DiagnosticEvents.FromHysteriaCore(line);
          if(quic!="") attemptTrace.Emit(quic,"sing-box");
         }
        };
        core.OutputDataReceived+=(sender,e)=>observe(e.Data); core.ErrorDataReceived+=(sender,e)=>observe(e.Data);
        trace("TUN_START");
        try {
         SessionFault.During("ERROR_SING_START",delegate {
          core.Start(); core.BeginOutputReadLine(); core.BeginErrorReadLine();
          CoreProcess.WriteInput(core,attemptConfig,stop.Token,10000,"Ядро TUN не приняло конфигурацию за 10 с.").GetAwaiter().GetResult();
         });
        }
        catch(OperationCanceledException) {
         if(!stop.IsCancellationRequested) throw;
         trace("ATTEMPT_CANCELLED"); StopAttempt(ref core,ref bridge,protection); break;
        }
        if(!retrying) Wire.Send(pipe,"CONNECTING");
        int observed=network.Signals.Version;
        bool waiting=false,offlineHold=false;
        ulong lastLuid=0;
        bool checking=false, fastStartupExpired=false; var readyClock=Stopwatch.StartNew(); long next=0,nextAudit=5000;
        using(var probeHandler=new HttpClientHandler { UseProxy=false,AllowAutoRedirect=false,UseCookies=false })
        using(var client=new HttpClient(probeHandler))
        while(!stop.IsCancellationRequested && !core.HasExited && (bridge==null || bridge.Alive)) {
         network.Poll();
         int version=network.Signals.Version;
         bool changed=version!=observed;
         if(changed) { network.Poll(true); observed=version; }
         ulong luid=OwnTunLuid();
         bool replaced=lastLuid!=0 && luid!=lastLuid;
         lastLuid=luid;
         if(protection!=null) {
           // An adapter can disappear and return between scheduled HTTPS checks.
           if(SetProtectedTunnel(protection,luid,trace) && recovery.CheckLink()!=null) Wire.Send(pipe,"CHECKING");
           if(changed || readyClock.ElapsedMilliseconds>=nextAudit) { SessionFault.During("ERROR_WFP",protection.VerifyIntegrity); nextAudit=readyClock.ElapsedMilliseconds+5000; }
         }
         if(!network.Available || network.Signals.Suspended) {
          if(!waiting) Wire.Send(pipe,"WAITING_NETWORK");
          waiting=true; stop.Token.WaitHandle.WaitOne(250); continue;
         }
         if(changed || waiting || replaced) {
          recovery.Recheck(); readyClock.Restart(); nextAudit=5000; next=0;
          waiting=offlineHold=false;
          if(!recovery.Checking) checking=false;
          Wire.Send(pipe,recovery.Checking?"CHECKING":"VERIFYING");
         }
         if(!network.Ready) {stop.Token.WaitHandle.WaitOne(150);continue;}
         if(readyClock.ElapsedMilliseconds>=Math.Min(next,recovery.StartupDeadline)) {
          bool tunReady=luid!=0;
          if(tunReady && !checking) {
           checking=true; recovery.TunnelReady(readyClock.ElapsedMilliseconds);
           trace("TUN_READY"); Wire.Send(pipe,"VERIFYING");
           if(hysteria) trace("QUIC_START");
          }
          bool wasConnected=recovery.Connected;
          long started=readyClock.ElapsedMilliseconds;
          int budget=recovery.ProbeBudget(started);
          bool probing=tunReady && budget>0;
          bool ok=false,pending=false;
          if(probing) {
           trace("PROBE_START");
           ConnectionProbe.Result result;
           using(var probe=CancellationTokenSource.CreateLinkedTokenSource(stop.Token)) {
            if(!network.Signals.Begin(observed,probe)) continue;
            try {result=ConnectionProbe.Check(client,!wasConnected,probe.Token,budget).GetAwaiter().GetResult();}
            finally {network.Signals.End();}
           }
           network.Poll(true);
           if(network.Signals.Version!=observed) continue;
           if(stop.IsCancellationRequested) break;
           pending=result.Code=="PROBE_PENDING";
           if(result.Latency.HasValue) {
            tunReady=OwnTunLuid()==luid;
            ok=tunReady && !core.HasExited && (bridge==null || bridge.Alive);
           }
           if(ok && protection!=null && readyClock.ElapsedMilliseconds>=nextAudit) {
            SessionFault.During("ERROR_WFP",protection.VerifyIntegrity);
            nextAudit=readyClock.ElapsedMilliseconds+5000;
           }
           if(ok) network.Signals.Publish(observed,()=>attemptTrace.Emit("PROBE_OK","shell",result.Latency));
           else trace(result.Latency.HasValue?"PROBE_FAILED":result.Code);
          }
          if(offlineHold && !ok && tunReady && WindowsNetwork.ReportsOffline()) {
           next=readyClock.ElapsedMilliseconds+5000; continue;
          }
          if(offlineHold && !ok) Wire.Send(pipe,"CHECKING");
          offlineHold=false;
          if(!tunReady && wasConnected) trace("TUN_LOST");
          string change=recovery.Sample(tunReady,ok,readyClock.ElapsedMilliseconds,pending);
          if(hysteria && ok && !wasConnected) trace("QUIC_CONFIRMED");
          if(change!=null) network.Signals.Publish(observed,()=>Wire.Send(pipe,change));
          if(recovery.ShouldRestart) {
           if(network.Signals.Version!=observed) continue;
           if(request.AutoReconnect && recovery.HoldForNetwork(network.Available,WindowsNetwork.ReportsOffline(),tunReady)) {
            Wire.Send(pipe,"WAITING_NETWORK"); offlineHold=true;
            recovery.Recheck(); readyClock.Restart(); nextAudit=5000; next=5000; continue;
           }
           fastStartupExpired=recovery.StartupDeadline<=readyClock.ElapsedMilliseconds;
           if(fastStartupExpired) trace("QUIC_UNCONFIRMED");
           failure="ERROR_NETWORK"; break;
          }
          next=recovery.NextProbeAt(started,readyClock.ElapsedMilliseconds,tunReady);
         }
         if(!ConnectionRecovery.IsTransient(coreFailure.Status(0)) || bridge!=null && !ConnectionRecovery.IsTransient(bridge.FailureStatus)) break;
         stop.Token.WaitHandle.WaitOne(150);
        }
        bool exited=core.HasExited;
        if(exited) core.WaitForExit();
        if(!stop.IsCancellationRequested && recovery.CheckLink()!=null) Wire.Send(pipe,"CHECKING");
        if(stop.IsCancellationRequested && automaticStop && !exited && (bridge==null || bridge.Alive) &&
           recovery.Connected && !recovery.Checking && !waiting && !offlineHold && lastLuid!=0 && OwnTunLuid()==lastLuid &&
           observed==network.Signals.Version) Interlocked.Exchange(ref deliberateStop,1);
        if(bridge!=null && !bridge.Alive) trace("XRAY_STOPPED");
        failure=ResolveFailure(failure,coreFailure.Status(exited?core.ExitCode:0),exited,bridge==null?null:bridge.FailureStatus,bridge!=null && !bridge.Alive);
        if(!stop.IsCancellationRequested && CoreFailure.Category(failure)=="ERROR_TUN") {
         failure=recovery.ClassifyLoss(failure,OwnTunPresent());
         if(failure=="ERROR_NETWORK") trace("TUN_LOST");
        }
        bool canRetry=request.AutoReconnect && !stop.IsCancellationRequested && ConnectionRecovery.IsTransient(failure);
        trace("CORE_STOP"); StopAttempt(ref core,ref bridge,protection,fastStartupExpired && canRetry,stop.IsCancellationRequested?null:trace);
        if(stop.IsCancellationRequested) break;
        if(canRetry && !network.WaitForAdapter(stop.Token,protection,value=>Wire.Send(pipe,value))) break;
        int delay=0;
        bool retry=request.AutoReconnect && !stop.IsCancellationRequested && recovery.TryRetry(failure,out delay);
        if(retry) {
         string retryCategory=CoreFailure.Category(failure);
         trace(retryCategory=="ERROR_NETWORK"?"RETRY_NETWORK":retryCategory=="ERROR_DNS"?"RETRY_DNS":"RETRY_CORE");
         Wire.Send(pipe,"RETRYING "+recovery.RetryNumber.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        if(stop.IsCancellationRequested) break;
        if(!retry) {
         trace("RETRY_DENIED"); Wire.Send(pipe,DiagnosticFailure(failure,attemptNumber));
         if(request.Network.KillSwitch) { Wire.Send(pipe,"BLOCKED"); WaitProtected(protection,stop.Token); } else Wire.Send(pipe,failure); break;
        }
        if(!WaitForRetry(delay,stop.Token,protection)) break;
        retrying=true; diagnostics=new AttemptDiagnostics(++attemptNumber,frame=>Wire.Send(pipe,frame));
       }
       if(!stop.IsCancellationRequested) break;
       var replacement=command.GetAwaiter().GetResult();
       if(replacement==null) break;
       request.Server=replacement;
       if(update!=null) request.Network=update;
       switching=true;
      }
      GC.KeepAlive(bindings);
      if(protection!=null && Interlocked.CompareExchange(ref deliberateStop,0,0)==1) { SessionFault.During("ERROR_WFP",protection.Release); protection.Dispose(); protection=null; }
      try { Wire.Send(pipe,protection!=null?"ERROR_WFP":"STOPPED"); } catch {}
     }
     return 0;
    } catch(Exception e) {
     string reason=SessionFault.Code(e,"ERROR_WORKER");
     shutdownFailure=reason;
     if(diagnostics!=null && reason!="ERROR_CONFIG") diagnostics.Emit(SessionFault.Diagnostic(reason),reason=="ERROR_SING_VERIFY" || reason=="ERROR_SING_START"?"sing-box":"shell");
     try { Wire.Send(pipe,reason); } catch {}
     return 1;
    }
    finally {
     bool coresStopped=true;
     if(core!=null) {
      coresStopped=StopCore(core);
      if(!coresStopped && coreLock!=null) coreLock.KeepLockedUntilExit(core);
      core.Dispose();
     }
     if(bridge!=null) { try { bridge.Dispose(); } catch { coresStopped=false; } }
     if(protection!=null) {
      try { FinishProtection(protection,Interlocked.CompareExchange(ref deliberateStop,0,0)==1,coresStopped,shutdownFailure); }
      catch(CoreStopException) { try { Wire.Send(pipe,"ERROR_STOP"); } catch {} }
      catch { try { Wire.Send(pipe,"ERROR_WFP"); } catch {} }
      finally { protection.Dispose(); }
     }
     if(coreLock!=null) coreLock.Dispose();
    }
   }
  }
  internal static void FinishProtection(KillSwitchSession protection,bool stopRequested,bool coresStopped,string failure) {
   // A check or bridge constructor may have reported an unconfirmed child exit
   // before returning any process handle to the worker. Keep the persistent rules.
   if(!stopRequested || failure=="ERROR_STOP") return;
   if(!coresStopped) throw new CoreStopException("Остановка сетевого ядра не подтверждена.");
   protection.Release();
  }
  internal static Server ReadSwitchServer(string command) {
   if(!command.StartsWith("SWITCH ",StringComparison.Ordinal)) return null;
   var server=Json.Read<Server>(command.Substring(7));
   Subscriptions.Validate(server);
   return server;
  }
  internal static bool WaitForRetry(int milliseconds,CancellationToken token,KillSwitchSession protection=null) {
   var clock=Stopwatch.StartNew();
   while(clock.ElapsedMilliseconds<milliseconds) {
    int remaining=(int)Math.Min(5000,milliseconds-clock.ElapsedMilliseconds);
    if(token.WaitHandle.WaitOne(Math.Max(0,remaining))) return false;
    if(protection!=null) SessionFault.During("ERROR_WFP",protection.VerifyIntegrity);
   }
   return !token.IsCancellationRequested;
  }
  internal static bool CheckForAttempt(VerifiedCore core,string config,CancellationToken token) {
   try { Configuration.Check(core,config,token); return true; }
   catch(OperationCanceledException) { if(!token.IsCancellationRequested) throw; return false; }
  }
  internal static string ResolveFailure(string pending,string coreStatus,bool coreExited,string bridgeStatus,bool bridgeExited) {
   if(coreExited || !ConnectionRecovery.IsTransient(coreStatus)) pending=coreStatus;
   if(bridgeStatus!=null && (!ConnectionRecovery.IsTransient(bridgeStatus) || bridgeExited && ConnectionRecovery.IsTransient(pending))) pending=bridgeStatus;
   return pending;
  }
  internal static bool SetProtectedTunnel(KillSwitchSession protection,ulong luid,Action<string> trace) {
   bool blocking=protection.HasTunnel && luid==0;
   try { protection.SetTunnelLuid(luid); }
   catch { throw new SessionFault("ERROR_WFP"); }
   if(blocking && trace!=null) trace("KILL_SWITCH_BLOCK");
   return blocking;
  }
  static void StopAttempt(ref Process core,ref XrayBridge bridge,KillSwitchSession protection,bool fastRetry=false,Action<string> trace=null) {
   if(protection!=null) SetProtectedTunnel(protection,0,trace);
   if(core!=null) {
    if(!StopCore(core,fastRetry)) throw new CoreStopException("Ядро ещё работает; защитные правила сохранены.");
    core.Dispose(); core=null;
   }
   if(bridge!=null) { bridge.Dispose(); bridge=null; }
  }
  static void WaitProtected(KillSwitchSession protection,CancellationToken token) {
   while(!token.WaitHandle.WaitOne(5000)) if(protection!=null) SessionFault.During("ERROR_WFP",protection.VerifyIntegrity);
  }
  static string DiagnosticFailure(string failure,int attempt) {
   string category=CoreFailure.Category(failure);
   string code=SessionFault.Diagnostic(category);
   if(code=="WORKER_FAILED") code="RETRY_DENIED";
   return "DIAG2 "+attempt.ToString(System.Globalization.CultureInfo.InvariantCulture)+" shell 0 "+code;
  }
  internal static bool StopCore(Process process,bool fastRetry=false) {
   try {
    if(process.HasExited) return true;
    Native.GenerateConsoleCtrlEvent(1,0);
    if(process.WaitForExit(fastRetry?750:8000)) return true;
    try { process.Kill(); }
    catch(InvalidOperationException) { if(!process.HasExited) throw; }
    return process.WaitForExit(3000);
   } catch { return false; }
  }
 }
 internal static class Native {
  [DllImport("iphlpapi.dll")] internal static extern uint ConvertInterfaceGuidToLuid(ref Guid guid,out ulong luid);
  public delegate bool ConsoleHandler(uint code);
  [DllImport("kernel32.dll",SetLastError=true)] public static extern bool GetNamedPipeClientProcessId(SafePipeHandle handle,out uint pid);
  [DllImport("kernel32.dll",SetLastError=true)] public static extern bool GetNamedPipeServerProcessId(SafePipeHandle handle,out uint pid);
  [DllImport("kernel32.dll")] public static extern bool AllocConsole();
  [DllImport("kernel32.dll")] public static extern IntPtr GetConsoleWindow();
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr handle,int command);
  [DllImport("kernel32.dll")] public static extern bool SetConsoleCtrlHandler(ConsoleHandler callback,bool add);
  [DllImport("kernel32.dll")] public static extern bool GenerateConsoleCtrlEvent(uint code,uint group);
  [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr attributes,string name);
  [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job,int info,IntPtr data,uint length);
  [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job,IntPtr process);
  [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
  [StructLayout(LayoutKind.Sequential)] struct BasicLimit { public long ProcessTime,JobTime; public uint Flags; public UIntPtr MinWorkingSet,MaxWorkingSet; public uint ActiveProcesses; public UIntPtr Affinity; public uint Priority,Scheduling; }
  [StructLayout(LayoutKind.Sequential)] struct IoCounters { public ulong ReadOperations,WriteOperations,OtherOperations,ReadBytes,WriteBytes,OtherBytes; }
  [StructLayout(LayoutKind.Sequential)] struct ExtendedLimit { public BasicLimit Basic; public IoCounters Io; public UIntPtr ProcessMemory,JobMemory,PeakProcessMemory,PeakJobMemory; }
  static IntPtr jobHandle;
  sealed class ChildJob : IDisposable {
   IntPtr handle;
   internal ChildJob(IntPtr value) { handle=value; }
   public void Dispose() { if(handle!=IntPtr.Zero) { CloseHandle(handle); handle=IntPtr.Zero; } }
  }
  internal static IDisposable GuardChild(Process process) {
   IntPtr job=CreateJobObject(IntPtr.Zero,null); if(job==IntPtr.Zero) throw new SafeException("Не удалось защитить процесс проверки.");
   var info=new ExtendedLimit(); info.Basic.Flags=0x2000; int size=Marshal.SizeOf(info); IntPtr ptr=Marshal.AllocHGlobal(size);
   try {
    Marshal.StructureToPtr(info,ptr,false);
    if(!SetInformationJobObject(job,9,ptr,(uint)size) || !AssignProcessToJobObject(job,process.Handle)) { CloseHandle(job); throw new SafeException("Не удалось защитить процесс проверки."); }
    return new ChildJob(job);
   } finally { Marshal.FreeHGlobal(ptr); }
  }
  public static void EnrolJob() {
   IntPtr job=CreateJobObject(IntPtr.Zero,null); if(job==IntPtr.Zero) throw new SafeException("Job Object недоступен.");
   var info=new ExtendedLimit(); info.Basic.Flags=0x2000; int size=Marshal.SizeOf(info); IntPtr ptr=Marshal.AllocHGlobal(size);
   try { Marshal.StructureToPtr(info,ptr,false); if(!SetInformationJobObject(job,9,ptr,(uint)size) || !AssignProcessToJobObject(job,Process.GetCurrentProcess().Handle)) { CloseHandle(job); throw new SafeException("Не удалось защитить жизненный цикл ядра."); } jobHandle=job; }
   finally { Marshal.FreeHGlobal(ptr); }
  }
 }
}
