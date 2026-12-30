using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
namespace Luna {
 internal static class ServerCheckBatch {
  internal const int MaximumBatch=128;
  static Dictionary<string,object> O(params object[] pairs) {return Configuration.Obj(pairs);}
  static List<Dictionary<string,object>> Rows(object value) {return ((IEnumerable)value).Cast<object>().Cast<Dictionary<string,object>>().ToList();}
  internal static string[] Build(IList<Server> servers,int[] ports,int[] bridges,NetworkCredential credentials) {
   if(servers.Count==0 || servers.Count>MaximumBatch || ports.Length!=servers.Count || bridges.Length!=servers.Count) throw new ArgumentException("Invalid probe batch");
   var inputs=new List<object>();var outputs=new List<object>();var dns=new List<object>();var rules=new List<object>();
   var xinputs=new List<object>();var xoutputs=new List<object>();var xrules=new List<object>();
   Dictionary<string,object> root=null,xroot=null;
   for(int i=0;i<servers.Count;i++) {
    string tag="server-"+i,remote="dns-"+i;
    bool bridge=XrayBridge.Required(servers[i]);
    var single=Json.Read<Dictionary<string,object>>(ServerCheck.Build(servers[i],ports[i],bridge?XrayBridge.Socks(bridges[i],credentials.UserName,credentials.Password):null,credentials));
    if(root==null) {root=single;dns.Add(Rows(((Dictionary<string,object>)single["dns"])["servers"])[1]);}
    var input=Rows(single["inbounds"])[0];input["tag"]=tag;inputs.Add(input);
    var output=Rows(single["outbounds"])[0];output["tag"]=tag;outputs.Add(output);
    var resolver=Rows(((Dictionary<string,object>)single["dns"])["servers"])[0];resolver["tag"]=remote;resolver["detour"]=tag;dns.Add(resolver);
    // Resolve each probe's target through its own proxy, never through another
    // tested server. Bootstrap resolution of server addresses remains direct DoH.
    rules.Add(O("inbound",new[]{tag},"action","resolve","server",remote,"strategy","prefer_ipv4"));
    rules.Add(O("inbound",new[]{tag},"action","route","outbound",tag));
    if(!bridge) continue;
    var x=Json.Read<Dictionary<string,object>>(XrayConfig.Build(servers[i],bridges[i],credentials.UserName,credentials.Password));
    if(xroot==null) xroot=x;
    var xin=Rows(x["inbounds"])[0];xin["tag"]=tag;xinputs.Add(xin);
    foreach(var item in Rows(x["outbounds"])) {
     item["tag"]=tag+"-"+(string)item["tag"];
     var sock=(Dictionary<string,object>)((Dictionary<string,object>)item["streamSettings"])["sockopt"];
     if(sock.ContainsKey("dialerProxy")) sock["dialerProxy"]=tag+"-"+(string)sock["dialerProxy"];
     xoutputs.Add(item);
    }
    xrules.Add(O("type","field","inboundTag",new[]{tag},"outboundTag",tag+"-hop-0"));
   }
   root["inbounds"]=inputs.ToArray();root["outbounds"]=outputs.ToArray();
   root["dns"]=O("servers",dns.ToArray(),"final","bootstrap","strategy","prefer_ipv4","independent_cache",true);
   root["route"]=O("auto_detect_interface",true,"default_domain_resolver","bootstrap","rules",rules.ToArray(),"final","server-0");
   if(xroot!=null) {xroot["inbounds"]=xinputs.ToArray();xroot["outbounds"]=xoutputs.ToArray();xroot["routing"]=O("domainStrategy","AsIs","rules",xrules.ToArray());}
   return new[]{Json.Write(root),xroot==null?null:Json.Write(xroot)};
  }
  sealed class Rejected : Exception {}
  sealed class XrayUnavailable : Exception {}
  // One verified executable lease for each core in the batch, held until its
  // guarded process has definitely exited. Configurations stay on stdin only.
  sealed class Core : IDisposable {
   Process process;IDisposable job;VerifiedCore lease;
   internal bool Alive {get {return process!=null && !process.HasExited;}}
   internal Core(string json,bool xray,int[] readyPorts,CancellationToken token) {
    string path=xray?XrayBridge.CorePath:Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"sing-box.exe");
    try {
     lease=xray?VerifiedCore.Acquire(path,XrayBridge.Hash,"Не найден Xray.","Контрольная сумма Xray не совпадает.",token):Configuration.OpenCore(path,token);
     var check=Info(path,xray,true);
     try {CoreProcess.Check(lease,check,json,token,10000,"Проверка общей конфигурации превысила 10 с.","BATCH_REJECTED");}
     catch(SafeException e) {if(e.Message=="BATCH_REJECTED") throw new Rejected();throw;}
     token.ThrowIfCancellationRequested();
     process=new Process {StartInfo=Info(path,xray,false)};
     process.OutputDataReceived+=delegate{};process.ErrorDataReceived+=delegate{};
     process.Start();job=Native.GuardChild(process);process.BeginOutputReadLine();process.BeginErrorReadLine();
     CoreProcess.WriteInput(process,json,token,10000,"Ядро проверки не приняло конфигурацию.").GetAwaiter().GetResult();
     var clock=Stopwatch.StartNew();
     foreach(int readyPort in readyPorts) {
      bool ready=false;
      while(clock.ElapsedMilliseconds<6000 && Alive) {
       token.ThrowIfCancellationRequested();
       using(var client=new TcpClient()) {
        var connecting=client.ConnectAsync(IPAddress.Loopback,readyPort);
        try {if(connecting.Wait(100) && client.Connected) {ready=true;break;}}catch(AggregateException) {}
        finally {connecting.ContinueWith(t=> {var ignored=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);}
       }
       token.WaitHandle.WaitOne(50);
      }
      if(!ready) throw new SafeException("Не удалось запустить общую проверку серверов.");
     }
     if(!Alive) throw new SafeException("Ядро общей проверки завершилось.");
    } catch {Dispose();throw;}
   }
   static ProcessStartInfo Info(string path,bool xray,bool check) {
    return xray?new ProcessStartInfo(path,check?"run -test -format json -config stdin:":"run -format json -config stdin:") {UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(path)}:Configuration.StartInfo(path,check?"check":"run");
   }
   public void Dispose() {
    bool stopped=CoreProcess.Stop(process,job);job=null;
    if(!stopped && lease!=null && process!=null) lease.KeepLockedUntilExit(process);
    if(process!=null) {process.Dispose();process=null;}
    if(lease!=null) {lease.Dispose();lease=null;}
    if(!stopped) throw new CoreStopException("Не удалось подтвердить остановку общего ядра проверки.");
   }
  }
  internal sealed class Session : IDisposable {
   internal readonly NetworkCredential Credentials=new NetworkCredential(Guid.NewGuid().ToString("N"),Guid.NewGuid().ToString("N"));
   internal readonly int[] Ports;
   Core sing,xray;
   internal bool Alive(Server server) {return sing!=null && sing.Alive && (!XrayBridge.Required(server) || xray!=null && xray.Alive);}
   internal Session(IList<Server> servers,CancellationToken token) {
    Ports=new int[servers.Count];var bridges=new int[servers.Count];var reservations=new List<TcpListener>();
    try {
     for(int i=0;i<servers.Count;i++) {
      Ports[i]=Reserve(reservations);
      if(XrayBridge.Required(servers[i])) bridges[i]=Reserve(reservations);
     }
     string[] configs;
     try {configs=Build(servers,Ports,bridges,Credentials);}catch(SafeException) {throw new Rejected();}
     foreach(var listener in reservations) listener.Stop();reservations.Clear();
     if(configs[1]!=null) {
      try {xray=new Core(configs[1],true,bridges.Where(p=>p!=0).ToArray(),token);}
      catch(OperationCanceledException) {throw;}
      catch(Rejected) {throw;}
      catch(CoreStopException) {throw;}
      catch {throw new XrayUnavailable();}
     }
     sing=new Core(configs[0],false,Ports,token);
    }catch {Dispose();throw;}
    finally {foreach(var listener in reservations) listener.Stop();}
   }
   static int Reserve(List<TcpListener> reservations) {var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();reservations.Add(listener);return ((IPEndPoint)listener.LocalEndpoint).Port;}
   public void Dispose() {try {if(sing!=null) sing.Dispose();}finally {sing=null;try {if(xray!=null) xray.Dispose();}finally {xray=null;}}}
  }
  static async Task<int?> ProbeEndpoint(int port,NetworkCredential credentials,CancellationToken token) {
   using(var handler=new HttpClientHandler {UseProxy=true,Proxy=new WebProxy("http://127.0.0.1:"+port) {Credentials=credentials},UseCookies=false,AllowAutoRedirect=false})
   using(var client=new HttpClient(handler)) return await Worker.ProbeLatency(client,false,token);
  }
  internal static Task Run(IList<Server> servers,Action<int,ServerCheckResult> progress,CancellationToken token) {return Run(servers,progress,token,ProbeEndpoint);}
  internal static async Task Run(IList<Server> servers,Action<int,ServerCheckResult> progress,CancellationToken token,Func<int,NetworkCredential,CancellationToken,Task<int?>> probe) {
   for(int start=0;start<servers.Count;start+=MaximumBatch) {
    var valid=new List<int>();
    for(int i=start;i<Math.Min(start+MaximumBatch,servers.Count);i++) {
     token.ThrowIfCancellationRequested();progress(i,new ServerCheckResult("Проверка…"));
     try {Subscriptions.Validate(servers[i]);Subscriptions.CheckProviderNotice(servers[i].Name);valid.Add(i);}
     catch(SafeException) {progress(i,new ServerCheckResult("Ошибка проверки",DateTimeOffset.Now));}
    }
    if(valid.Count>0) await RunGroup(servers,valid,progress,token,probe);
   }
  }
  static async Task RunGroup(IList<Server> servers,List<int> indices,Action<int,ServerCheckResult> progress,CancellationToken token,Func<int,NetworkCredential,CancellationToken,Task<int?>> probe) {
   Session session=null;bool rejected=false,xrayUnavailable=false;
   try {session=await Task.Run(()=>new Session(indices.Select(i=>servers[i]).ToList(),token));}
   catch(OperationCanceledException) {throw;}
   catch(Rejected) {rejected=true;}
   catch(XrayUnavailable) {xrayUnavailable=true;}
   catch(CoreStopException) {throw;}
   catch {
    token.ThrowIfCancellationRequested();
    foreach(int index in indices) progress(index,new ServerCheckResult("Ошибка проверки",DateTimeOffset.Now));
    return;
   }
   if(xrayUnavailable) {
    token.ThrowIfCancellationRequested();
    foreach(int index in indices.Where(i=>XrayBridge.Required(servers[i]))) progress(index,new ServerCheckResult("Ошибка проверки",DateTimeOffset.Now));
    var native=indices.Where(i=>!XrayBridge.Required(servers[i])).ToList();
    if(native.Count>0) await RunGroup(servers,native,progress,token,probe);
    return;
   }
   if(rejected) {
    token.ThrowIfCancellationRequested();
    if(indices.Count==1) progress(indices[0],new ServerCheckResult("Ошибка проверки",DateTimeOffset.Now));
    else {
     int half=indices.Count/2;
     await RunGroup(servers,indices.Take(half).ToList(),progress,token,probe);
     await RunGroup(servers,indices.Skip(half).ToList(),progress,token,probe);
    }
    return;
   }
   Exception failure=null;
   try {await Task.WhenAll(indices.Select((index,slot)=>ProbeOne(session,servers[index],slot,index,progress,token,probe)).ToArray());}
   catch(Exception e) {failure=e;}
   await Task.Run(()=>session.Dispose());
   if(failure!=null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
  }
  static async Task ProbeOne(Session session,Server server,int slot,int index,Action<int,ServerCheckResult> progress,CancellationToken token,Func<int,NetworkCredential,CancellationToken,Task<int?>> probe) {
   int? latency=null;string status;
   try {
    using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(token)) {
     timeout.CancelAfter(12000);latency=await probe(session.Ports[slot],session.Credentials,timeout.Token);
     if(!session.Alive(server)) throw new SafeException("Ядро проверки завершилось.");
     status=latency.HasValue?"Доступен":"Нет ответа";
    }
   }catch(OperationCanceledException) {token.ThrowIfCancellationRequested();latency=null;status="Нет ответа";}
   catch {token.ThrowIfCancellationRequested();latency=null;status="Ошибка проверки";}
   token.ThrowIfCancellationRequested();progress(index,new ServerCheckResult(status,DateTimeOffset.Now,latency));
  }
 }
}
