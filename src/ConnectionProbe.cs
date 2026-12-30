using System;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
namespace Luna {
 internal static class ConnectionProbe {
  static readonly string[] endpoints={"https://cp.cloudflare.com/generate_204","https://www.gstatic.com/generate_204"};
  // Only the dedicated worker calls this. The UI's proxy checks are independent.
  internal static ServicePoint[] BindTunnel() {
   var points=new ServicePoint[endpoints.Length];
   for(int i=0;i<points.Length;i++) {
    var point=ServicePointManager.FindServicePoint(new Uri(endpoints[i]),null);
    point.BindIPEndPointDelegate=TunnelSource;
    points[i]=point;
   }
   return points;
  }
  internal static IPEndPoint TunnelSource(ServicePoint service,IPEndPoint peer,int retry) {
   if(retry>0) throw new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.AddressNotAvailable);
   return new IPEndPoint(IPAddress.Parse(peer.AddressFamily==System.Net.Sockets.AddressFamily.InterNetwork?"172.30.87.1":"fd87:6c75:6e61::1"),0);
  }
  static readonly ConditionalWeakTable<HttpClient,Requests> clients=new ConditionalWeakTable<HttpClient,Requests>();
  internal struct Result {
   internal readonly int? Latency;
   internal readonly string Code;
   internal Result(string code,int? latency=null) {Code=code;Latency=latency;}
  }
  static readonly Result failed=new Result("PROBE_FAILED"),timeout=new Result("PROBE_TIMEOUT");
  // Framework HTTP/DNS can ignore cancellation until the OS resolver finishes.
  // Keep at most one pending request per endpoint, even across timed-out probes.
  sealed class Requests {
   sealed class Pending {internal Task<Result> Work;internal CancellationToken Token;}
   readonly Pending[] pending=new Pending[2];
   internal Task<Result> Start(HttpClient client,int endpoint,CancellationToken token) {
    lock(pending) {
     if(pending[endpoint]!=null && !pending[endpoint].Work.IsCompleted)
      return pending[endpoint].Token.IsCancellationRequested?Task.FromResult(new Result("PROBE_PENDING")):pending[endpoint].Work;
     var lifetime=CancellationTokenSource.CreateLinkedTokenSource(token);
     var requestToken=lifetime.Token;
     var request=Task.Run(async delegate {
      using(lifetime) {
       var watch=Stopwatch.StartNew();
       try {
        lifetime.Token.ThrowIfCancellationRequested();
        string url=endpoints[endpoint];
        using(var message=new HttpRequestMessage(HttpMethod.Get,url)) {
         message.Headers.ConnectionClose=true;
         message.Headers.CacheControl=new System.Net.Http.Headers.CacheControlHeaderValue {NoCache=true,NoStore=true};
         using(var response=await client.SendAsync(message,HttpCompletionOption.ResponseHeadersRead,lifetime.Token).ConfigureAwait(false))
         return !lifetime.IsCancellationRequested && response.StatusCode==HttpStatusCode.NoContent
          ?new Result("PROBE_OK",(int)Math.Max(1,watch.ElapsedMilliseconds)):failed;
        }
       } catch(HttpRequestException e) {
        var web=e.InnerException as WebException;
        if(web==null) return failed;
        if(web.Status==WebExceptionStatus.NameResolutionFailure) return new Result("PROBE_DNS");
        if(web.Status==WebExceptionStatus.TrustFailure || web.Status==WebExceptionStatus.SecureChannelFailure) return new Result("PROBE_TLS");
        return failed;
       } catch(OperationCanceledException) {return failed;}
      }
     });
     request.ContinueWith(t=> {var ignored=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);
     pending[endpoint]=new Pending {Work=request,Token=requestToken};
     return request;
    }
   }
  }
  internal static async Task<int?> Run(HttpClient client,bool startup,CancellationToken token,int budget=int.MaxValue) {
   return (await Check(client,startup,token,budget).ConfigureAwait(false)).Latency;
  }
  internal static async Task<Result> Check(HttpClient client,bool startup,CancellationToken token,int budget) {
   if(token.IsCancellationRequested || budget<=0) return failed;
   var requests=clients.GetValue(client,key=>new Requests());
   using(var attempt=CancellationTokenSource.CreateLinkedTokenSource(token)) {
    attempt.CancelAfter(Math.Min(budget,startup?3000:6000));
    // This task is independent of HTTP completion, including synchronous DNS work.
    var deadline=Task.Delay(Timeout.Infinite,attempt.Token);
    try {
     var primary=requests.Start(client,0,attempt.Token);
     await Task.WhenAny(primary,Task.Delay(startup?250:750,attempt.Token)).ConfigureAwait(false);
     if(attempt.IsCancellationRequested) return timeout;
     if(primary.IsCompleted && (await primary.ConfigureAwait(false)).Latency.HasValue) return await primary.ConfigureAwait(false);
     var backup=requests.Start(client,1,attempt.Token);
     var first=await Task.WhenAny(primary,backup,deadline).ConfigureAwait(false);
     if(first==deadline || attempt.IsCancellationRequested) return timeout;
     var completed=(Task<Result>)first;
     var result=await completed.ConfigureAwait(false);
     if(result.Latency.HasValue) return result;
     var remaining=completed==primary?backup:primary;
     if(await Task.WhenAny(remaining,deadline).ConfigureAwait(false)==deadline || attempt.IsCancellationRequested) return timeout;
     var other=await remaining.ConfigureAwait(false);
     // Only name a common cause when both endpoints agree.
     return other.Latency.HasValue || other.Code==result.Code?other:failed;
    } finally {attempt.Cancel();}
   }
  }
 }
}
