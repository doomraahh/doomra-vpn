using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Threading;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
namespace Luna {
 internal static class XrayPreparationTests {
  static Dictionary<string,object> O(params object[] pairs) {return Configuration.Obj(pairs);}
  static string Header(System.IO.Stream stream) {var text=new StringBuilder();while(!text.ToString().EndsWith("\r\n\r\n",StringComparison.Ordinal) && text.Length<8192) {int b=stream.ReadByte();if(b<0) break;text.Append((char)b);}return text.ToString();}
  internal static void Run(Action<string,Action> test,Action<bool> assert) {
   test("Xray preparation input is authenticated loopback and retains SOCKS and server identity",delegate {
    var server=Subscriptions.Parse("vless://11111111-1111-4111-8111-111111111111@example.invalid:443?type=grpc&serviceName=unit&security=tls&sni=certificate.invalid").Servers[0];
    string original=XrayConfig.Build(server,27100,"unit","synthetic");
    var method=typeof(XrayConfig).GetMethod("WithHttpProbe",BindingFlags.NonPublic|BindingFlags.Static);
    string json=method==null?original:(string)method.Invoke(null,new object[]{original,27101,"unit","synthetic"});
    var root=Json.Read<Dictionary<string,object>>(json);var inputs=((IEnumerable)root["inbounds"]).Cast<Dictionary<string,object>>().ToList();
    assert(inputs.Count==2 && (string)inputs[0]["protocol"]=="socks" && (int)inputs[0]["port"]==27100);
    assert((string)inputs[1]["protocol"]=="http" && (string)inputs[1]["listen"]=="127.0.0.1" && (int)inputs[1]["port"]==27101);
    var accounts=(ArrayList)((Dictionary<string,object>)inputs[1]["settings"])["accounts"];
    assert((string)((Dictionary<string,object>)accounts[0])["user"]=="unit" && (string)((Dictionary<string,object>)accounts[0])["pass"]=="synthetic");
    assert(json.Contains("example.invalid") && json.Contains("certificate.invalid") && !json.Contains("allowInsecure\":true"));
    XrayBridge.Check(json);
   });
   test("Preparation status messages use fixed codes without endpoint or credentials",delegate {
    foreach(string code in new[]{"BOOTSTRAP_START","BOOTSTRAP_OK","BOOTSTRAP_FAILED"}) assert(DiagnosticEvents.Message("DIAG2 1 shell 15 "+code)!="");
    assert(DiagnosticEvents.Message("DIAG2 1 shell 15 BOOTSTRAP_OK secret.invalid")=="");
   });
   test("Xray preparation is needed for domain endpoints and domain cascade hops only",delegate {
    var ip=new Server {Host="127.0.0.1"};assert(!XrayBridge.NeedsPreparation(ip));
    ip.Host="::1";assert(!XrayBridge.NeedsPreparation(ip));
    ip.Dialer=new Server {Host="endpoint.invalid"};assert(XrayBridge.NeedsPreparation(ip));
    assert(XrayBridge.NeedsPreparation(new Server {Host="endpoint.invalid"}));
   });
   test("Preparation HTTP input rejects anonymous access and transfers bytes through the same Xray",delegate {
    const string id="11111111-1111-4111-8111-111111111111";int port=TransportRoundtripTests.Port();
    string remote=Json.Write(O("log",O("loglevel","none"),"inbounds",new object[]{O("listen","127.0.0.1","port",port,"protocol","vless","settings",O("decryption","none","clients",new object[]{O("id",id)}),"streamSettings",O("network","grpc","security","none","grpcSettings",O("serviceName","unit")))},"outbounds",new object[]{O("protocol","freedom","settings",O("finalRules",new object[]{O("action","allow","network","tcp","ip",new[]{"127.0.0.1/32"})}))}));
    var server=new Server {Protocol="vless",Host="127.0.0.1",Port=port,Uuid=id,Security="none",Transport="grpc",ServiceName="unit"};
    using(var core=new TransportRoundtripTests.Core(remote,true,port)) using(var bridge=new XrayBridge(server,CancellationToken.None,null,true)) {
     assert(bridge.HttpProbePort>0 && bridge.HttpProbePort!=bridge.Port);
     using(var denied=new TcpClient()) {
      denied.ReceiveTimeout=4000;denied.Connect(IPAddress.Loopback,bridge.HttpProbePort);
      using(var stream=denied.GetStream()) {
       byte[] request=Encoding.ASCII.GetBytes("CONNECT 127.0.0.1:1 HTTP/1.1\r\nHost: 127.0.0.1:1\r\n\r\n");stream.Write(request,0,request.Length);
       assert(Header(stream).StartsWith("HTTP/1.1 407",StringComparison.Ordinal));
      }
     }
     var origin=new TcpListener(IPAddress.Loopback,0);origin.Start();int target=((IPEndPoint)origin.LocalEndpoint).Port;
     var serving=Task.Run(delegate {using(var accepted=origin.AcceptTcpClient()) using(var stream=accepted.GetStream()) {accepted.ReceiveTimeout=5000;Header(stream);byte[] reply=Encoding.ASCII.GetBytes("HTTP/1.1 204 No Content\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");stream.Write(reply,0,reply.Length);}});
     serving.ContinueWith(t=> {var ignored=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);
     try {using(var tcp=new TcpClient()) {
      tcp.ReceiveTimeout=5000;tcp.Connect(IPAddress.Loopback,bridge.HttpProbePort);
      using(var stream=tcp.GetStream()) {
       string authority="127.0.0.1:"+target,auth=Convert.ToBase64String(Encoding.ASCII.GetBytes(bridge.Username+":"+bridge.Password));
       byte[] request=Encoding.ASCII.GetBytes("CONNECT "+authority+" HTTP/1.1\r\nHost: "+authority+"\r\nProxy-Authorization: Basic "+auth+"\r\n\r\n");stream.Write(request,0,request.Length);
       assert(Header(stream).StartsWith("HTTP/1.1 200",StringComparison.Ordinal));
       request=Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\nHost: localhost\r\n\r\n");stream.Write(request,0,request.Length);
       assert(Header(stream).StartsWith("HTTP/1.1 204",StringComparison.Ordinal));
      }
     }assert(serving.Wait(5000));}finally {origin.Stop();}
     assert(CoreFailure.Category(bridge.FailureStatus)=="ERROR_CORE");
     using(var stop=new CancellationTokenSource()) {stop.Cancel();var watch=System.Diagnostics.Stopwatch.StartNew();assert(!bridge.Prepare(stop.Token).GetAwaiter().GetResult() && watch.ElapsedMilliseconds<500);}
    }
   });
  }
 }
}
