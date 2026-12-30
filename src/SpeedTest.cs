using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
namespace Luna {
 internal sealed class SpeedResult {
  internal int Limit;
  internal DateTime Time;
  internal double Down,Up;
  internal long? Loaded;
  internal string Label,Identity;
  internal string Comparison(SpeedResult prior) {
   if(prior==null) return "Первое измерение с этим лимитом";
   return string.Format("К предыдущему тесту    ↓ {0:+0.00;-0.00;0}    ↑ {1:+0.00;-0.00;0} Мбит/с",Down-prior.Down,Up-prior.Up);
  }
 }
 internal static class SpeedTest {
  const string Service="https://speed.cloudflare.com/";
  internal const int Reserve=65536;
  internal static int Payload(int limit) {
   if(limit!=2 && limit!=8 && limit!=16 && limit!=32) throw new ArgumentOutOfRangeException("limit");
   return (limit*1024*1024-Reserve)/2;
  }
  internal static async Task<SpeedResult> Run(Server server,int limit,CancellationToken cancel) {
   Payload(limit);
   using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancel)) {
    deadline.CancelAfter(90000);
    using(var proxy=new ServerCheckBatch.Session(new[]{server},deadline.Token))
    using(var handler=new HttpClientHandler {Proxy=new WebProxy("http://127.0.0.1:"+proxy.Ports[0]) {Credentials=proxy.Credentials},
     UseProxy=true,AllowAutoRedirect=false,UseCookies=false,AutomaticDecompression=DecompressionMethods.None})
    using(var client=new HttpClient(handler)) {
     var result=await Measure(client,limit,deadline.Token).ConfigureAwait(false);
     if(!proxy.Alive(server)) throw new IOException();
     return result;
    }
   }
  }
  static async Task<long> Ping(HttpClient client,CancellationToken token) {
   var watch=Stopwatch.StartNew();
   using(var response=await client.GetAsync(Service+"__down?bytes=0&test="+Guid.NewGuid().ToString("N"),HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false)) {
    response.EnsureSuccessStatusCode();
    return Math.Max(1,watch.ElapsedMilliseconds);
   }
  }
  internal static async Task<SpeedResult> Measure(HttpClient client,int limit,CancellationToken token) {
   int bytes=Payload(limit);
   token.ThrowIfCancellationRequested();
   await Ping(client,token).ConfigureAwait(false);
   var result=new SpeedResult { Limit=limit };
   var buffer=new byte[32768];
   var watch=Stopwatch.StartNew();
   Task<long> ping=null;
   using(var response=await client.GetAsync(Service+"__down?bytes="+bytes+"&test="+Guid.NewGuid().ToString("N"),HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false)) {
    response.EnsureSuccessStatusCode();
    if(response.Content.Headers.ContentLength.HasValue && response.Content.Headers.ContentLength!=bytes) throw new InvalidDataException();
    using(var stream=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
    using(token.Register(stream.Dispose)) {
     int remaining=bytes;
     while(remaining>0) {
      int n=await stream.ReadAsync(buffer,0,Math.Min(remaining,buffer.Length),token).ConfigureAwait(false);
      if(n==0) throw new EndOfStreamException();
      remaining-=n;
      if(ping==null && remaining>0) {
       ping=Ping(client,token);
       ObserveFault(ping);
      }
     }
     watch.Stop();
     if(ping!=null && ping.Status==TaskStatus.RanToCompletion) result.Loaded=ping.Result;
    }
   }
   result.Down=Rate(bytes,watch.Elapsed);
   if(ping!=null) try {await ping.ConfigureAwait(false);} catch(HttpRequestException) {}
   var data=new byte[bytes]; new Random().NextBytes(data);
   using(var content=new ByteArrayContent(data))
   using(var post=new HttpRequestMessage(HttpMethod.Post,Service+"__up") {Content=content}) {
    watch.Restart();
    var upload=client.SendAsync(post,HttpCompletionOption.ResponseHeadersRead,token);
    if(!result.Loaded.HasValue && !upload.IsCompleted) {ping=Ping(client,token);ObserveFault(ping);}
    else ping=null;
    using(var response=await upload.ConfigureAwait(false)) {
     response.EnsureSuccessStatusCode();
     watch.Stop(); result.Up=Rate(bytes,watch.Elapsed);
     if(ping!=null && ping.Status==TaskStatus.RanToCompletion) result.Loaded=ping.Result;
    }
   }
   token.ThrowIfCancellationRequested(); result.Time=DateTime.Now;
   return result;
  }
  static void ObserveFault(Task task) { task.ContinueWith(t=>{var ignored=t.Exception;},TaskContinuationOptions.OnlyOnFaulted); }
  internal static double Rate(int bytes,TimeSpan elapsed) {return bytes*8.0/1000000/Math.Max(.000001,elapsed.TotalSeconds);}
 }
}
