using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
namespace Luna {
 internal sealed class CoreStopException : SafeException {internal CoreStopException(string message):base(message) {}}
 internal static class CoreProcess {
  // Covers feeding stdin, waiting for exit and draining both pipes. A core that
  // never reads stdin, or a descendant holding a pipe, cannot escape the deadline.
  internal static void Check(VerifiedCore core,ProcessStartInfo info,string config,CancellationToken token,int milliseconds,string timeoutMessage,string rejectedMessage) {
   core.EnsureActive();token.ThrowIfCancellationRequested();
   var watch=Stopwatch.StartNew();
   using(var process=new Process {StartInfo=info}) {
    IDisposable job=null;Task input=null,output=null,errors=null;
    try {
     process.Start();job=Native.GuardChild(process);
     output=process.StandardOutput.BaseStream.CopyToAsync(Stream.Null);
     errors=process.StandardError.BaseStream.CopyToAsync(Stream.Null);
     input=WriteInput(process,config);
     while(true) {
      token.ThrowIfCancellationRequested();
      if(watch.ElapsedMilliseconds>=milliseconds) throw new SafeException(timeoutMessage);
      if(input.IsFaulted || input.IsCanceled) throw new SafeException(rejectedMessage);
      if(process.WaitForExit(20)) {
       if(input.IsCompleted && output.IsCompleted && errors.IsCompleted) break;
       token.WaitHandle.WaitOne(10);
      }
     }
     token.ThrowIfCancellationRequested();
     if(process.ExitCode!=0 || output.IsFaulted || errors.IsFaulted) throw new SafeException(rejectedMessage);
    } finally {
     bool stopped=Stop(process,job);Observe(input);Observe(output);Observe(errors);
     if(!stopped) {core.KeepLockedUntilExit(process);throw new CoreStopException("Не удалось подтвердить остановку процесса проверки.");}
    }
   }
  }
  static async Task WriteInput(Process process,string config) {
   using(var input=new StreamWriter(process.StandardInput.BaseStream,new UTF8Encoding(false))) {await input.WriteAsync(config).ConfigureAwait(false);}
  }
  internal static async Task WriteInput(Process process,string config,CancellationToken token,int milliseconds,string timeoutMessage) {
   token.ThrowIfCancellationRequested();Task writing=WriteInput(process,config);Observe(writing);
   using(var delay=CancellationTokenSource.CreateLinkedTokenSource(token)) {
    try {
     if(await Task.WhenAny(writing,Task.Delay(milliseconds,delay.Token)).ConfigureAwait(false)!=writing) {
      token.ThrowIfCancellationRequested();throw new SafeException(timeoutMessage);
     }
     try {await writing.ConfigureAwait(false);}
     catch(IOException) {token.ThrowIfCancellationRequested();throw new SafeException("Ядро завершилось при передаче конфигурации.");}
     token.ThrowIfCancellationRequested();
    } finally {delay.Cancel();}
   }
  }
  static void Observe(Task task) {if(task!=null) task.ContinueWith(t=> {var ignored=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);}
  internal static bool Stop(Process process,IDisposable job) {
   // Closing the job also terminates descendants, including ones holding pipes.
   bool guarded=true;if(job!=null) try {job.Dispose();} catch {guarded=false;}
   if(process==null) return guarded;
   try {var id=process.Id;} catch(InvalidOperationException) {return guarded;}
   try {if(!process.HasExited) process.Kill();return process.WaitForExit(3000) && guarded;}
   catch(InvalidOperationException) {return false;} catch(System.ComponentModel.Win32Exception) {return false;}
  }
 }
}
