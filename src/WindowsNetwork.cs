using System;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

namespace Luna {
 // Serialize elevated portable and service helpers across Windows sessions.
 internal sealed class NetworkLease : IDisposable {
  readonly Mutex mutex=new Mutex(false,@"Global\doomraVPN.NetworkLease.v1");
  internal static NetworkLease Acquire() {
   var lease=new NetworkLease();
   try { if(lease.mutex.WaitOne(0)) return lease; }
   catch(AbandonedMutexException) { return lease; }
   lease.mutex.Dispose(); throw new SafeException("Другая сессия VPN ещё активна.");
  }
  public void Dispose() { mutex.ReleaseMutex(); mutex.Dispose(); }
 }
 // Callbacks only invalidate the current observation. The worker loop owns all
 // core starts, WFP transactions, probe scheduling and retry accounting.
 internal sealed class NetworkSignals {
  readonly object gate=new object();
  int generation;
  long quietUntil;
  bool asleep;
  CancellationTokenSource probe;
  internal int Version { get { lock(gate) return generation; } }
  internal bool Suspended { get { lock(gate) return asleep; } }
  internal bool Ready(long now) { lock(gate) return !asleep && now>=quietUntil; }
  internal void Change(long now,bool? suspend=null) {
   lock(gate) {
    if(suspend.HasValue) asleep=suspend.Value;
    generation++;
    quietUntil=now+650;
    if(probe!=null) probe.Cancel();
   }
  }
  internal bool Begin(int version,CancellationTokenSource source) {
   lock(gate) {
    if(asleep || version!=generation || probe!=null) return false;
    probe=source; return true;
   }
  }
  internal void End() { lock(gate) probe=null; }
  internal void Publish(int version,Action send) {
   lock(gate) if(version==generation && !asleep) send();
  }
 }
 internal sealed class WindowsNetwork : IDisposable {
  readonly Stopwatch clock=Stopwatch.StartNew();
  internal readonly NetworkSignals Signals=new NetworkSignals();
  long nextPoll;
  string previous;
  IntPtr wlan;
  readonly WlanCallback callback;
  internal bool Available {get;private set;}
  internal bool Ready { get {return Signals.Ready(clock.ElapsedMilliseconds);} }
  internal WindowsNetwork() {
   NetworkChange.NetworkAddressChanged+=Address;
   NetworkChange.NetworkAvailabilityChanged+=Availability;
   callback=Radio;
   try {
    uint negotiated,old;
    // ACM connection complete / disconnect, including changes with the same IP.
    if(WlanOpenHandle(2,IntPtr.Zero,out negotiated,out wlan)==0)
     WlanRegisterNotification(wlan,8,true,callback,IntPtr.Zero,IntPtr.Zero,out old);
   } catch(DllNotFoundException) {}
   Poll(true);
  }
  void Radio(IntPtr data,IntPtr context) {
   if(data==IntPtr.Zero) return;
   int code=Marshal.ReadInt32(data,4);
   if(code==10 || code==21) Changed();
  }
  void Changed() { Signals.Change(clock.ElapsedMilliseconds); }
  void Address(object sender,EventArgs args) { Changed(); }
  void Availability(object sender,NetworkAvailabilityEventArgs args) { Changed(); }
  internal void Power(bool suspend) { Signals.Change(clock.ElapsedMilliseconds,suspend); }
  internal void Poll(bool force=false) {
   if(!force && clock.ElapsedMilliseconds<nextPoll) return;
   nextPoll=clock.ElapsedMilliseconds+2000;
   string key="";
   try {
    key=string.Join("|",NetworkInterface.GetAllNetworkInterfaces()
     .Where(a=>a.OperationalStatus==OperationalStatus.Up && a.Name!=Configuration.InterfaceName &&
      a.NetworkInterfaceType!=NetworkInterfaceType.Loopback && a.NetworkInterfaceType!=NetworkInterfaceType.Tunnel)
     .Select(Adapter).Where(a=>a!="").OrderBy(a=>a));
   } catch(NetworkInformationException) {}
   Available=key!="";
   if(previous!=null && previous!=key) Changed();
   previous=key;
  }
  static string Adapter(NetworkInterface adapter) {
   try {
    var ip=adapter.GetIPProperties();
    if(ip.UnicastAddresses.Count==0 || (ip.GatewayAddresses.Count==0 && adapter.NetworkInterfaceType!=NetworkInterfaceType.Ppp)) return "";
    return adapter.Id+";"+string.Join(",",ip.GatewayAddresses.Select(g=>g.Address.ToString()).OrderBy(s=>s))+";"+
     string.Join(",",ip.UnicastAddresses.Select(a=>a.Address.ToString()).OrderBy(s=>s));
   } catch(NetworkInformationException) {return "";}
  }
  // NLM is a hint only after failed HTTPS. Never require NCSI for a positive
  // result: the protection policy or an administrator can disable active tests.
  internal static bool ReportsOffline() {
   object manager=null;
   try {
    var type=Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B"));
    manager=Activator.CreateInstance(type);
    return !(bool)type.InvokeMember("IsConnectedToInternet",BindingFlags.GetProperty,null,manager,null);
   } catch {return false;}
   finally {if(manager!=null) Marshal.ReleaseComObject(manager);}
  }
  internal bool WaitForAdapter(CancellationToken token,KillSwitchSession protection,Action<string> send) {
   bool announced=false;
   long audit=0;
   while(!token.IsCancellationRequested) {
    Poll(true);
    if(Available && Ready) return true;
    if(!announced && (!Available || Signals.Suspended)) { send("WAITING_NETWORK"); announced=true; }
    if(protection!=null && clock.ElapsedMilliseconds>=audit) {
     SessionFault.During("ERROR_WFP",protection.VerifyIntegrity);
     audit=clock.ElapsedMilliseconds+5000;
    }
    token.WaitHandle.WaitOne(500);
   }
   return false;
  }
  public void Dispose() {
   NetworkChange.NetworkAddressChanged-=Address;
   NetworkChange.NetworkAvailabilityChanged-=Availability;
   if(wlan!=IntPtr.Zero) WlanCloseHandle(wlan,IntPtr.Zero);
   GC.KeepAlive(callback);
  }
  delegate void WlanCallback(IntPtr data,IntPtr context);
  [DllImport("wlanapi.dll")] static extern uint WlanOpenHandle(uint version,IntPtr reserved,out uint negotiated,out IntPtr client);
  [DllImport("wlanapi.dll")] static extern uint WlanRegisterNotification(IntPtr client,uint source,bool ignoreDuplicates,WlanCallback callback,IntPtr context,IntPtr reserved,out uint old);
  [DllImport("wlanapi.dll")] static extern uint WlanCloseHandle(IntPtr client,IntPtr reserved);
 }
}
