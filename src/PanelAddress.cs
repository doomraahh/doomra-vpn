using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace Luna {
 // Only queried on demand. A lost tunnel must never fall back to another interface.
 internal static class PanelAddress {
  static readonly object lookupLock=new object();
  internal static string Parse(string text) {
   IPAddress address;
   if(string.IsNullOrWhiteSpace(text) || !IPAddress.TryParse(text.Trim(),out address) ||
      address.AddressFamily!=AddressFamily.InterNetwork || address.ToString()!=text.Trim()) return null;
   return address.ToString();
  }
  static IPEndPoint Bind(ServicePoint service,IPEndPoint remote,int retry) {
   if(retry!=0 || remote.AddressFamily!=AddressFamily.InterNetwork || !Worker.OwnTunPresent())
    throw new InvalidOperationException("VPN interface unavailable.");
   return new IPEndPoint(IPAddress.Parse("172.30.87.1"),0);
  }
  internal static string Read(CancellationToken token) {
   try {
    // A ServicePoint is shared per host. Do not retain the binding after a lookup
    // or reuse a socket opened before this VPN session.
    lock(lookupLock) {
     if(token.IsCancellationRequested || !Worker.OwnTunPresent()) return null;
     var request=WebRequest.CreateHttp("https://api4.ipify.org/");
     request.Proxy=null;request.AllowAutoRedirect=false;request.KeepAlive=false;
     request.CachePolicy=new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
     request.ConnectionGroupName="PanelAddress";
     request.Timeout=5000;request.ReadWriteTimeout=4000;
     var point=request.ServicePoint;
     var previous=point.BindIPEndPointDelegate;
     point.BindIPEndPointDelegate=Bind;
     try { return ReadResponse(request,token); }
     finally { point.BindIPEndPointDelegate=previous; }
    }
   } catch(WebException e) { if(e.Response!=null) e.Response.Close(); return null; }
   catch(IOException) { return null; }
   catch(InvalidOperationException) { return null; }
   catch(System.Security.SecurityException) { return null; }
  }
  static string ReadResponse(HttpWebRequest request,CancellationToken token) {
   using(token.Register(request.Abort))
   using(var response=(HttpWebResponse)request.GetResponse()) {
    if(response.StatusCode!=HttpStatusCode.OK || response.ContentLength>64) return null;
    using(var stream=response.GetResponseStream()) {
     var bytes=new byte[65];int used=0,n;
     while(used<bytes.Length && (n=stream.Read(bytes,used,bytes.Length-used))>0) used+=n;
     return used>64 || token.IsCancellationRequested?null:Parse(Encoding.ASCII.GetString(bytes,0,used));
    }
   }
  }
 }
}
