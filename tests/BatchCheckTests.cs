using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Diagnostics;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
namespace Luna {
 internal static class BatchCheckTests {
  static Dictionary<string,object> Obj(object value) {return (Dictionary<string,object>)value;}
  static List<Dictionary<string,object>> Rows(object value) {return ((IEnumerable)value).Cast<object>().Select(Obj).ToList();}
  static Dictionary<string,object> O(params object[] pairs) {return Configuration.Obj(pairs);}
  static HashSet<int> CoreIds() {
   var result=new HashSet<int>();
   foreach(string name in new[]{"sing-box","xray"}) foreach(var process in Process.GetProcessesByName(name)) using(process) result.Add(process.Id);
   return result;
  }
  sealed class Origin : IDisposable {
   readonly TcpListener listener=new TcpListener(IPAddress.Loopback,0);
   internal readonly int Port;
   internal Origin() {
    listener.Start();Port=((IPEndPoint)listener.LocalEndpoint).Port;
    Task.Run(async delegate {
     try {while(true) using(var client=await listener.AcceptTcpClientAsync()) using(var stream=client.GetStream()) {
      client.ReceiveTimeout=4000;var header=new StringBuilder();
      while(!header.ToString().EndsWith("\r\n\r\n",StringComparison.Ordinal) && header.Length<8192) {int b=stream.ReadByte();if(b<0) break;header.Append((char)b);}
      byte[] reply=Encoding.ASCII.GetBytes("HTTP/1.1 204 No Content\r\nConnection: close\r\nContent-Length: 0\r\n\r\n");
      await stream.WriteAsync(reply,0,reply.Length);
     }}catch(ObjectDisposedException) {}catch(SocketException) {}
    }).ContinueWith(t=> {var ignored=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);
   }
   public void Dispose() {listener.Stop();}
  }
  static Server Shadow(int port,string password) {return new Server {Protocol="ss",Host="127.0.0.1",Port=port,Method="aes-128-gcm",Password=password};}
  sealed class ReservedPorts : IDisposable {
   readonly List<TcpListener> listeners=new List<TcpListener>();
   readonly List<UdpClient> datagrams=new List<UdpClient>();
   internal int Next() {
    // The synthetic Shadowsocks server binds both transports on the same port.
    for(int attempt=0;attempt<64;attempt++) {
     var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();listeners.Add(listener);
     var endpoint=(IPEndPoint)listener.LocalEndpoint;
     try {datagrams.Add(new UdpClient(endpoint));return endpoint.Port;} catch(SocketException) {}
    }
    throw new Exception("No dual TCP/UDP loopback test port available");
   }
   public void Dispose() {
    foreach(var listener in listeners) listener.Stop();listeners.Clear();
    foreach(var udp in datagrams) udp.Close();datagrams.Clear();
   }
  }
  static async Task<byte[]> Read(System.IO.Stream stream,int count,CancellationToken token) {
   var bytes=new byte[count];int offset=0;
   while(offset<count) {int n=await stream.ReadAsync(bytes,offset,count-offset,token);if(n==0) throw new System.IO.IOException("Synthetic proxy EOF");offset+=n;}
   return bytes;
  }
  // Use the actual authenticated mixed proxy, avoiding Framework HttpClient's
  // unconditional loopback-target proxy bypass in isolated localhost tests.
  static async Task<int?> Fetch(int port,NetworkCredential credentials,int origin,CancellationToken token) {
   using(var tcp=new TcpClient()) using(var stop=CancellationTokenSource.CreateLinkedTokenSource(token)) {
    stop.CancelAfter(3000);
    using(stop.Token.Register(()=>tcp.Close())) {
     try {
      await tcp.ConnectAsync(IPAddress.Loopback,port);
      using(var stream=tcp.GetStream()) {
       await stream.WriteAsync(new byte[]{5,1,2},0,3,stop.Token);
       var greeting=await Read(stream,2,stop.Token);if(greeting[1]!=2) return null;
       byte[] user=Encoding.ASCII.GetBytes(credentials.UserName),password=Encoding.ASCII.GetBytes(credentials.Password);
       var auth=new List<byte>{1,(byte)user.Length};auth.AddRange(user);auth.Add((byte)password.Length);auth.AddRange(password);
       await stream.WriteAsync(auth.ToArray(),0,auth.Count,stop.Token);if((await Read(stream,2,stop.Token))[1]!=0) return null;
       byte[] request={5,1,0,1,127,0,0,1,(byte)(origin>>8),(byte)origin};
       await stream.WriteAsync(request,0,request.Length,stop.Token);
       var reply=await Read(stream,4,stop.Token);if(reply[1]!=0) return null;
       int size=reply[3]==1?4:reply[3]==4?16:(await Read(stream,1,stop.Token))[0];
       await Read(stream,size+2,stop.Token);
       byte[] get=Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n");
       await stream.WriteAsync(get,0,get.Length,stop.Token);
       var header=new StringBuilder();
       while(!header.ToString().EndsWith("\r\n\r\n",StringComparison.Ordinal) && header.Length<8192) header.Append((char)(await Read(stream,1,stop.Token))[0]);
       return header.ToString().StartsWith("HTTP/1.1 204",StringComparison.Ordinal)?(int?)42:null;
      }
     }catch(Exception) {token.ThrowIfCancellationRequested();return null;}
    }
   }
  }
  static string[] Build(IList<Server> servers,int[] ports,int[] bridges) {
   var type=typeof(ServerCheck).Assembly.GetType("Luna.ServerCheckBatch");
   if(type==null) return new[]{ServerCheck.Build(servers[0],ports[0]),(string)null};
   try {return (string[])type.GetMethod("Build",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{servers,ports,bridges,new NetworkCredential("unit","synthetic")});}
   catch(TargetInvocationException e) {throw e.InnerException;}
  }
  internal static void Run(Action<string,Action> test,Action<bool> assert) {
   test("Batch config isolates every native server and its DNS without TUN",delegate {
    var servers=Enumerable.Range(0,17).Select(i=>new Server {Protocol="trojan",Host="127.0.0.1",Port=22000+i,Password="synthetic",Security="tls"}).ToList();
    var configs=Build(servers,Enumerable.Range(23000,17).ToArray(),new int[17]);
    var root=Obj(Json.Read<Dictionary<string,object>>(configs[0]));
    var inbound=Rows(root["inbounds"]);var outbound=Rows(root["outbounds"]);
    assert(inbound.Count==17 && outbound.Count==17 && configs[1]==null);
    var rules=Rows(Obj(root["route"])["rules"]);var dns=Rows(Obj(root["dns"])["servers"]);
    assert(rules.Count==34 && dns.Count==18 && (bool)Obj(root["dns"])["independent_cache"]);
    for(int i=0;i<17;i++) {
     string tag=(string)outbound[i]["tag"];
     assert((int)inbound[i]["listen_port"]==23000+i && (string)inbound[i]["listen"]=="127.0.0.1" && inbound[i].ContainsKey("users"));
     assert((string)rules[i*2]["action"]=="resolve" && (string)rules[i*2+1]["outbound"]==tag);
     assert((string)dns[i+1]["detour"]==tag);
    }
    Configuration.Check(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"sing-box.exe"),configs[0]);
   });
   test("Batch Xray maps distinct inputs and preserves namespaced cascade hops",delegate {
    var servers=new List<Server>();
    for(int i=0;i<3;i++) {
     var server=Subscriptions.Parse("vless://11111111-1111-4111-8111-111111111111@127.0.0.1:24443?type=grpc&serviceName=unit").Servers[0];
     if(i==1) server.Dialer=Subscriptions.Parse("trojan://synthetic@127.0.0.1:24444?security=tls").Servers[0];
     servers.Add(server);
    }
    var configs=Build(servers,new[]{25001,25002,25003},new[]{26001,26002,26003});
    assert(configs[1]!=null);
    var xray=Obj(Json.Read<Dictionary<string,object>>(configs[1]));var outs=Rows(xray["outbounds"]);var ins=Rows(xray["inbounds"]);
    assert(ins.Count==3 && outs.Count==4 && outs.Select(o=>(string)o["tag"]).Distinct().Count()==4);
    var rules=Rows(Obj(xray["routing"])["rules"]);
    for(int i=0;i<3;i++) assert((string)rules[i]["outboundTag"]=="server-"+i+"-hop-0");
    var parent=outs.Single(o=>(string)o["tag"]=="server-1-hop-0");
    assert((string)Obj(Obj(parent["streamSettings"])["sockopt"])["dialerProxy"]=="server-1-hop-1");
    Configuration.Check(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"sing-box.exe"),configs[0]);
    XrayBridge.Check(configs[1]);
   });
   test("Seventeen real batch proxies run together in one core and isolate a failed row",delegate {
    using(var reservations=new ReservedPorts()) using(var origin=new Origin()) {
    var servers=new List<Server>();var inbounds=new List<object>();
    for(int i=0;i<17;i++) {
     int remotePort=reservations.Next();string password="synthetic-"+i;
     servers.Add(Shadow(remotePort,i==8?"wrong-secret":password));
     inbounds.Add(O("type","shadowsocks","tag","remote-"+i,"listen","127.0.0.1","listen_port",remotePort,"method","aes-128-gcm","password",password));
    }
    string remote=Json.Write(O("log",O("level","fatal"),"inbounds",inbounds.ToArray(),"outbounds",new object[]{O("type","direct","tag","direct")}));
    reservations.Dispose();
    using(var core=new TransportRoundtripTests.Core(remote,false,servers[0].Port)) using(var timeout=new CancellationTokenSource(15000)) {
     var before=CoreIds();var ready=new TaskCompletionSource<bool>();int started=0,completed=0,available=0,extra=0;
     var results=new Dictionary<int,ServerCheckResult>();
     Func<int,NetworkCredential,CancellationToken,Task<int?>> probe=async (port,credentials,token)=> {
      if(Interlocked.Increment(ref started)==17) {extra=CoreIds().Count(id=>!before.Contains(id));ready.TrySetResult(true);}
      if(await Task.WhenAny(ready.Task,Task.Delay(4000,token))!=ready.Task) throw new Exception("Not all probes started together");
      
      try {return await Fetch(port,credentials,origin.Port,token);}
      catch(HttpRequestException) {return null;}
     };
     var clock=Stopwatch.StartNew();
     ServerCheckBatch.Run(servers,(index,result)=> {if(result.CheckedAt.HasValue) {lock(results) {assert(!results.ContainsKey(index));results.Add(index,result);completed++;if(result.LatencyMilliseconds.HasValue) available++;}}},timeout.Token,probe).GetAwaiter().GetResult();
     Console.WriteLine("  batch17 elapsed="+clock.ElapsedMilliseconds+"ms extra cores="+extra+" available="+available);
     assert(started==17 && completed==17 && extra==1 && available==16 && results[8].Text=="Нет ответа");
     assert(!CoreIds().Any(id=>!before.Contains(id)));
    }
    }
   });
   test("Mixed native and Xray batch uses two cores and preserves real proxy traffic",delegate {
    int nativePort=TransportRoundtripTests.Port(),xrayPort=TransportRoundtripTests.Port();
    string native=Json.Write(O("log",O("level","fatal"),"inbounds",new object[]{O("type","shadowsocks","listen","127.0.0.1","listen_port",nativePort,"method","aes-128-gcm","password","synthetic")},"outbounds",new object[]{O("type","direct")}));
    string remote=Json.Write(O("log",O("loglevel","none"),"inbounds",new object[]{O("listen","127.0.0.1","port",xrayPort,"protocol","vless","settings",O("decryption","none","clients",new object[]{O("id","11111111-1111-4111-8111-111111111111")}),"streamSettings",O("network","grpc","security","none","grpcSettings",O("serviceName","unit")))},"outbounds",new object[]{O("protocol","freedom","settings",O("finalRules",new object[]{O("action","allow","network","tcp","ip",new[]{"127.0.0.1/32"})}))}));
    var grpc=new Server {Protocol="vless",Host="127.0.0.1",Port=xrayPort,Uuid="11111111-1111-4111-8111-111111111111",Security="none",Transport="grpc",ServiceName="unit"};
    using(var origin=new Origin()) using(var n=new TransportRoundtripTests.Core(native,false,nativePort)) using(var x=new TransportRoundtripTests.Core(remote,true,xrayPort)) using(var timeout=new CancellationTokenSource(15000)) {
     var before=CoreIds();int available=0,extra=0;
     ServerCheckBatch.Run(new[]{Shadow(nativePort,"synthetic"),grpc},(index,result)=> {if(result.LatencyMilliseconds.HasValue) Interlocked.Increment(ref available);},timeout.Token,async (port,credentials,token)=> {
      extra=Math.Max(extra,CoreIds().Count(id=>!before.Contains(id)));
      return await Fetch(port,credentials,origin.Port,token);
     }).GetAwaiter().GetResult();
     assert(available==2 && extra==2 && !CoreIds().Any(id=>!before.Contains(id)));
    }
   });
   test("Cancelling a batch stops all pending checks and releases its shared core",delegate {
    var servers=Enumerable.Range(0,17).Select(i=>Shadow(24443,"synthetic")).ToList();
    using(var stop=new CancellationTokenSource(8000)) {
     var before=CoreIds();int started=0,completed=0;bool cancelled=false;
     var clock=Stopwatch.StartNew();
     try {ServerCheckBatch.Run(servers,(index,result)=> {if(result.CheckedAt.HasValue) Interlocked.Increment(ref completed);},stop.Token,async (port,credentials,token)=> {
      if(Interlocked.Increment(ref started)==17) stop.Cancel();
      await Task.Delay(Timeout.Infinite,token);return (int?)null;
     }).GetAwaiter().GetResult();}catch(OperationCanceledException) {cancelled=true;}
     assert(cancelled && started==17 && completed==0 && clock.ElapsedMilliseconds<4000 && !CoreIds().Any(id=>!before.Contains(id)));
    }
   });
   test("Rejected configuration and provider notice do not disable valid batch rows",delegate {
    var invalid=Shadow(24443,"synthetic");invalid.Method="unsupported-synthetic";
    var notice=Shadow(24443,"synthetic");notice.Name="Приложение не поддерживается :(";
    var results=new Dictionary<int,ServerCheckResult>();
    using(var timeout=new CancellationTokenSource(15000)) {
     ServerCheckBatch.Run(new[]{Shadow(24443,"synthetic"),invalid,Shadow(24443,"synthetic"),notice},(index,result)=> {if(result.CheckedAt.HasValue) results.Add(index,result);},timeout.Token,(port,credentials,token)=>Task.FromResult<int?>(42)).GetAwaiter().GetResult();
     assert(results.Count==4 && results[0].LatencyMilliseconds==42 && results[2].LatencyMilliseconds==42 && results[1].Text=="Ошибка проверки" && results[3].Text=="Ошибка проверки");
    }
   });
   test("Missing optional Xray fails only dependent rows and preserves native checks",delegate {
    string path=XrayBridge.CorePath,backup=path+".batch-test-"+Guid.NewGuid().ToString("N");
    var grpc=new Server {Protocol="vless",Host="127.0.0.1",Port=24443,Uuid="11111111-1111-4111-8111-111111111111",Security="none",Transport="grpc",ServiceName="unit"};
    var results=new Dictionary<int,ServerCheckResult>();
    System.IO.File.Move(path,backup);
    try {using(var timeout=new CancellationTokenSource(10000)) {
     ServerCheckBatch.Run(new[]{Shadow(24443,"synthetic"),grpc},(index,result)=> {if(result.CheckedAt.HasValue) results.Add(index,result);},timeout.Token,(port,credentials,token)=>Task.FromResult<int?>(42)).GetAwaiter().GetResult();
     assert(results.Count==2 && results[0].LatencyMilliseconds==42 && results[1].Text=="Ошибка проверки");
    }}finally {System.IO.File.Move(backup,path);}
   });
   test("All 128 batch listeners are ready before real probes begin",delegate {
    using(var origin=new Origin()) {
     // Select a free TCP port after binding the origin. Fetch uses TCP only,
     // and an unrelated UDP listener may already own the same port number.
     int remotePort=TransportRoundtripTests.Port();
     string native=Json.Write(O("log",O("level","fatal"),"inbounds",new object[]{O("type","shadowsocks","network","tcp","listen","127.0.0.1","listen_port",remotePort,"method","aes-128-gcm","password","synthetic")},"outbounds",new object[]{O("type","direct")}));
     using(var remote=new TransportRoundtripTests.Core(native,false,remotePort)) using(var timeout=new CancellationTokenSource(20000)) {
      int available=0;var before=CoreIds();
      ServerCheckBatch.Run(Enumerable.Range(0,128).Select(i=>Shadow(remotePort,"synthetic")).ToList(),(index,result)=> {if(result.LatencyMilliseconds.HasValue) Interlocked.Increment(ref available);},timeout.Token,async (port,credentials,token)=> {
       return await Fetch(port,credentials,origin.Port,token);
      }).GetAwaiter().GetResult();
      assert(available==128 && !CoreIds().Any(id=>!before.Contains(id)));
     }
    }
   });
   test("Locked optional Xray file does not disable native batch rows",delegate {
    var grpc=new Server {Protocol="vless",Host="127.0.0.1",Port=24443,Uuid="11111111-1111-4111-8111-111111111111",Security="none",Transport="grpc",ServiceName="unit"};
    var results=new Dictionary<int,ServerCheckResult>();
    using(var locked=new System.IO.FileStream(XrayBridge.CorePath,System.IO.FileMode.Open,System.IO.FileAccess.Read,System.IO.FileShare.None))
    using(var timeout=new CancellationTokenSource(10000)) {
     ServerCheckBatch.Run(new[]{Shadow(24443,"synthetic"),grpc},(index,result)=> {if(result.CheckedAt.HasValue) results.Add(index,result);},timeout.Token,(port,credentials,token)=>Task.FromResult<int?>(42)).GetAwaiter().GetResult();
     assert(results.Count==2 && results[0].LatencyMilliseconds==42 && results[1].Text=="Ошибка проверки");
    }
   });
  }
 }
}
