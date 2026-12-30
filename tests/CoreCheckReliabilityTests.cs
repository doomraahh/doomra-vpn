using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
namespace Luna {
 internal static class CoreCheckReliabilityTests {
  const int HelperReadyMs=5000;
  // Check's real clock includes Process.Start. Leave time for the fixture to
  // publish both PIDs, then require an actual stall before the deadline.
  const int CheckTimeoutMs=HelperReadyMs+1000;
  const int StopAllowanceMs=3500;
  static string Root { get {return AppDomain.CurrentDomain.BaseDirectory;} }
  static string Hash(string path) {using(var input=File.OpenRead(path)) using(var sha=SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(input)).Replace("-","").ToLowerInvariant();}
  static IDisposable Acquire(string path,string hash,CancellationToken token) {
   var type=typeof(Configuration).Assembly.GetType("Luna.VerifiedCore");
   if(type==null) {Configuration.VerifyCore(path);return null;}
   try {return (IDisposable)type.GetMethod("Acquire",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new object[]{path,hash,"missing","mismatch",token});}
   catch(TargetInvocationException e) {throw e.InnerException;}
  }
  static void Check(string path,CancellationToken token) {
   var method=typeof(Configuration).GetMethod("Check",new[]{typeof(string),typeof(string),typeof(CancellationToken)});
   try {if(method==null) Configuration.Check(path,"{}"); else method.Invoke(null,new object[]{path,"{}",token});}
   catch(TargetInvocationException e) {throw e.InnerException;}
  }
  static bool Blocked(Action body) {try {body();return false;} catch(IOException) {return true;} catch(UnauthorizedAccessException) {return true;}}
  static string Helper() {
   string path=Path.Combine(Root,"CheckHelper.exe");
   string source=@"using System;using System.IO;using System.Diagnostics;using System.Threading;class CheckHelper {
    static void Main(string[] args) {
     if(args.Length==1) {Thread.Sleep(60000);return;}
     if(args[1]==""input"") File.WriteAllText(args[0]+"".ready"","""");
     Console.ReadLine();
     var child=Process.Start(new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location,""sleep"") {UseShellExecute=false,CreateNoWindow=true});
     File.WriteAllText(args[0]+"".tmp"",Process.GetCurrentProcess().Id+"",""+child.Id);
     File.Move(args[0]+"".tmp"",args[0]);
     if(args[1]==""exit-parent"") return;
     Thread.Sleep(60000);
    }
   }";
   using(var compiler=new Microsoft.CSharp.CSharpCodeProvider()) {
    var options=new System.CodeDom.Compiler.CompilerParameters(new[]{"System.dll"},path) {GenerateExecutable=true,CompilerOptions="/target:exe /platform:x64"};
    var result=compiler.CompileAssemblyFromSource(options,source);if(result.Errors.HasErrors) throw new Exception("Cannot compile check helper: "+result.Errors[0]);
   }
   return path;
  }
  static bool Exited(int pid) {try {using(var process=Process.GetProcessById(pid)) return process.WaitForExit(3000);} catch(ArgumentException) {return true;}}
  static void WaitForSignal(string signal,Task<string> operation=null) {
   var watch=Stopwatch.StartNew();
   while(!File.Exists(signal)) {
    if(operation!=null && operation.IsCompleted)
     throw new Exception("Check ended before helper readiness: "+operation.GetAwaiter().GetResult());
    if(watch.ElapsedMilliseconds>=HelperReadyMs) throw new TimeoutException("Helper readiness exceeded "+HelperReadyMs+" ms.");
    Thread.Sleep(10);
   }
  }
  static void RemoveSignals(string signal) {
   File.Delete(signal);File.Delete(signal+".tmp");File.Delete(signal+".ready");
  }
  static void BoundedStartupInput(string helper,bool cancel,Action<bool> assert) {
   string signal=Path.Combine(Root,"input-"+Guid.NewGuid().ToString("N")+".txt");
   using(var cancellation=new CancellationTokenSource())
   using(var process=Process.Start(new ProcessStartInfo(helper,"\""+signal+"\" input") {UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true})) {
    var job=Native.GuardChild(process);
    Task<string> writing=null;
    try {
     WaitForSignal(signal+".ready");
     writing=Task.Run(delegate {
      try {
       var method=typeof(CoreProcess).GetMethod("WriteInput",BindingFlags.NonPublic|BindingFlags.Static,null,new[]{typeof(Process),typeof(string),typeof(CancellationToken),typeof(int),typeof(string)},null);
       string config="go\n"+new string('x',4*1024*1024);
       if(method==null) {using(var input=process.StandardInput) input.Write(config);}
       else ((Task)method.Invoke(null,new object[]{process,config,cancellation.Token,cancel?5000:500,"input timeout"})).GetAwaiter().GetResult();
       return "success";
      } catch(OperationCanceledException) {return "canceled";} catch(SafeException e) {return e.Message;}
     });
     WaitForSignal(signal);
     if(cancel)cancellation.Cancel();
     assert(writing.Wait(1500));assert(writing.Result==(cancel?"canceled":"input timeout"));
    } finally {CoreProcess.Stop(process,job);try {if(writing!=null) writing.Wait(3000);} catch {} RemoveSignals(signal);}
   }
  }
  static void BoundedCheck(string helper,bool cancel,bool parentExits,Action<bool> assert) {
   string signal=Path.Combine(Root,"child-"+Guid.NewGuid().ToString("N")+".txt");
   using(var core=VerifiedCore.Acquire(helper,Hash(helper),"missing","mismatch",CancellationToken.None))
   using(var cancellation=new CancellationTokenSource()) {
    var info=new ProcessStartInfo(helper,"\""+signal+"\" "+(parentExits?"exit-parent":"hang")) {UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true};
    string config="go\n"+(parentExits?"":new string('x',4*1024*1024));
    int deadline=cancel?CheckTimeoutMs+StopAllowanceMs:CheckTimeoutMs;
    var watch=new Stopwatch();
    // Keep the blocking Check off the pool used to drain the redirected pipes.
    var checking=Task.Factory.StartNew(delegate {
     watch.Start();
     try {CoreProcess.Check(core,info,config,cancellation.Token,deadline,"bounded timeout","safe rejection");return "success";}
     catch(OperationCanceledException) {return "canceled";} catch(SafeException e) {return e.Message;}
     finally {watch.Stop();}
    },CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
    try {
     WaitForSignal(signal,checking);
     string[] pids=File.ReadAllText(signal).Split(',');
     int parent=int.Parse(pids[0]),child=int.Parse(pids[1]);
     if(parentExits) assert(Exited(parent));
     assert(!checking.IsCompleted);
     assert(Blocked(delegate {using(var file=new FileStream(helper,FileMode.Open,FileAccess.Write,FileShare.ReadWrite)) file.WriteByte(0);}));
     assert(Blocked(delegate {File.Delete(helper);}));
     if(cancel) cancellation.Cancel();
     assert(checking.Wait((cancel?0:deadline)+StopAllowanceMs));
     assert(checking.Result==(cancel?"canceled":"bounded timeout"));
     if(!cancel) assert(watch.ElapsedMilliseconds>=deadline && watch.ElapsedMilliseconds<deadline+StopAllowanceMs);
     assert(Exited(parent));assert(Exited(child));
    } finally {cancellation.Cancel();try {checking.Wait(6000);} finally {RemoveSignals(signal);}}
   }
  }
  internal static void Run(Action<string,Action> test,Action<bool> assert) {
   test("Verified operation denies writes and deletion until disposed and revalidates next operation",delegate {
    string path=Path.Combine(Root,"lease-"+Guid.NewGuid().ToString("N")+".exe"); File.Copy(Path.Combine(Root,"sing-box.exe"),path);
    try {
     using(Acquire(path,Configuration.CoreHash,CancellationToken.None)) {
      assert(Blocked(delegate {using(var file=new FileStream(path,FileMode.Open,FileAccess.Write,FileShare.ReadWrite)) file.WriteByte(0);}));
      assert(Blocked(delegate {File.Delete(path);}));
     }
     var stamp=File.GetLastWriteTimeUtc(path); using(var file=new FileStream(path,FileMode.Open,FileAccess.Write)) file.WriteByte(0); File.SetLastWriteTimeUtc(path,stamp);
     bool rejected=false; try {using(Acquire(path,Configuration.CoreHash,CancellationToken.None)) {}} catch(SafeException) {rejected=true;} assert(rejected);
    } finally {File.Delete(path);}
   });
   test("Canceled public configuration check returns before launching a valid core",delegate {
    using(var cancellation=new CancellationTokenSource()) {cancellation.Cancel();bool canceled=false; try {Check(Path.Combine(Root,"sing-box.exe"),cancellation.Token);} catch(OperationCanceledException) {canceled=true;} assert(canceled);}
   });
   test("Stopping an unstarted child confirms there is no running process",delegate {
    using(var process=new Process()) {
     object confirmed=typeof(CoreProcess).GetMethod("Stop",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new object[]{process,null});assert(confirmed is bool && (bool)confirmed);
    }
   });
   string helper=Helper();
   test("Run configuration stdin has a bounded deadline even when the core stops reading",delegate {BoundedStartupInput(helper,false,assert);});
   test("Run configuration stdin stops waiting when cancellation is requested",delegate {BoundedStartupInput(helper,true,assert);});
   test("Deferred verified lock outlives disposed owners until child exit is confirmed",delegate {
    string path=Path.Combine(Root,"retained-"+Guid.NewGuid().ToString("N")+".bin");File.WriteAllText(path,"verified payload");
    IDisposable job=null;
    try {
     using(var core=VerifiedCore.Acquire(path,Hash(path),"missing","mismatch",CancellationToken.None))
     using(var process=Process.Start(new ProcessStartInfo(helper,"sleep") {UseShellExecute=false,CreateNoWindow=true})) {
      job=Native.GuardChild(process);core.KeepLockedUntilExit(process);core.Dispose();
      assert(Blocked(delegate {using(var file=new FileStream(path,FileMode.Open,FileAccess.Write)) {}}));
      assert(CoreProcess.Stop(process,job));job=null;
     }
     var watch=Stopwatch.StartNew();
     while(Blocked(delegate {using(var file=new FileStream(path,FileMode.Open,FileAccess.Write)) {}}) && watch.ElapsedMilliseconds<3000) Thread.Sleep(10);
     assert(!Blocked(delegate {using(var file=new FileStream(path,FileMode.Open,FileAccess.Write)) {}}));
    } finally {if(job!=null)job.Dispose();File.Delete(path);}
   });
   test("Configuration-check timeout covers blocked stdin and reaps child tree",delegate {BoundedCheck(helper,false,false,assert);});
   test("Configuration-check cancellation interrupts blocked stdin and reaps child tree",delegate {BoundedCheck(helper,true,false,assert);});
   test("Configuration-check timeout covers descendants holding output pipes after parent exits",delegate {BoundedCheck(helper,false,true,assert);});
   test("One verified lease remains locked through real loopback config check and run",delegate {
    string corePath=Path.Combine(Root,"sing-box.exe");
    string config="{\"inbounds\":[{\"type\":\"mixed\",\"listen\":\"127.0.0.1\",\"listen_port\":0}],\"outbounds\":[{\"type\":\"direct\"}]}";
    using(var core=Configuration.OpenCore(corePath,CancellationToken.None)) {
     Configuration.Check(core,config,CancellationToken.None);
     using(var process=new Process {StartInfo=Configuration.StartInfo(core.Path,"run")}) {
      IDisposable job=null;try {
       process.Start();job=Native.GuardChild(process);process.BeginOutputReadLine();process.BeginErrorReadLine();using(var input=process.StandardInput) input.Write(config);
       assert(!process.WaitForExit(100));
       assert(Blocked(delegate {using(var file=new FileStream(corePath,FileMode.Open,FileAccess.Write,FileShare.ReadWrite)) file.WriteByte(0);}));
       assert(Blocked(delegate {File.Delete(corePath);}));
      } finally {CoreProcess.Stop(process,job);}
     }
    }
   });
  }
  static int failures;
  internal static int Main(string[] args) {
   Run(delegate(string name,Action body) {try {body(); Console.WriteLine("PASS "+name);} catch(Exception e) {failures++;Console.WriteLine("FAIL "+name+": "+e.GetType().Name+" "+e.Message);}},delegate(bool value) {if(!value) throw new Exception("assertion failed");});
   return failures==0?0:1;
  }
 }
}
