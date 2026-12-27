using System;
using System.Diagnostics;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
namespace Luna {
 internal static class ConnectionProbe {
  static readonly ConditionalWeakTable<HttpClient,Requests> clients=new ConditionalWeakTable<HttpClient,Requests>();
  // Framework HTTP/DNS can ignore cancellation until the OS resolver finishes.
  // Keep at most one pending request per endpoint, even across timed-out probes.
  sealed class Requests {
   sealed class Pending {internal Task<int?> Work;internal CancellationToken Token;}
   readonly Pending[] pending=new Pending[2];
   internal Task<int?> Start(HttpClient client,int endpoint,CancellationToken token) {
    lock(pending) {
     if(pending[endpoint]!=null && !pending[endpoint].Work.IsCompleted)
      return pending[endpoint].Token.IsCancellationRequested?Task.FromResult<int?>(null):pending[endpoint].Work;
     var lifetime=CancellationTokenSource.CreateLinkedTokenSource(token);
     var requestToken=lifetime.Token;
     var request=Task.Run(async delegate {
      using(lifetime) {
       var watch=Stopwatch.StartNew();
       try {
        lifetime.Token.ThrowIfCancellationRequested();
        string url=endpoint==0?"https://cp.cloudflare.com/generate_204":"https://www.gstatic.com/generate_204";
        using(var response=await client.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,lifetime.Token).ConfigureAwait(false))
         return !lifetime.IsCancellationRequested && (int)response.StatusCode==204?(int?)Math.Max(1,watch.ElapsedMilliseconds):null;
       } catch(HttpRequestException) {return (int?)null;}
       catch(OperationCanceledException) {return (int?)null;}
      }
     });
     request.ContinueWith(t=> {var ignored=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);
     pending[endpoint]=new Pending {Work=request,Token=requestToken};
     return request;
    }
   }
  }
  internal static async Task<int?> Run(HttpClient client,bool startup,CancellationToken token,int budget=int.MaxValue) {
   if(token.IsCancellationRequested || budget<=0) return null;
   var requests=clients.GetValue(client,key=>new Requests());
   using(var attempt=CancellationTokenSource.CreateLinkedTokenSource(token)) {
    attempt.CancelAfter(Math.Min(budget,startup?3000:6000));
    // This task is independent of HTTP completion, including synchronous DNS work.
    var deadline=Task.Delay(Timeout.Infinite,attempt.Token);
    try {
     var primary=requests.Start(client,0,attempt.Token);
     await Task.WhenAny(primary,Task.Delay(startup?250:750,attempt.Token)).ConfigureAwait(false);
     if(attempt.IsCancellationRequested) return null;
     if(primary.IsCompleted && (await primary.ConfigureAwait(false)).HasValue) return await primary.ConfigureAwait(false);
     var backup=requests.Start(client,1,attempt.Token);
     var first=await Task.WhenAny(primary,backup,deadline).ConfigureAwait(false);
     if(first==deadline || attempt.IsCancellationRequested) return null;
     var completed=(Task<int?>)first;
     var latency=await completed.ConfigureAwait(false);
     if(latency.HasValue) return latency;
     var remaining=completed==primary?backup:primary;
     if(await Task.WhenAny(remaining,deadline).ConfigureAwait(false)==deadline || attempt.IsCancellationRequested) return null;
     return await remaining.ConfigureAwait(false);
    } finally {attempt.Cancel();}
   }
  }
 }
}
