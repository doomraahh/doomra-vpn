using System;
using System.Collections.Generic;
using System.Threading.Tasks;
namespace Luna {
 // There is only one write lane. A pending snapshot can be replaced by a newer
 // one; all durability callers then wait for that newer snapshot's atomic save.
 internal sealed class SettingsWriter {
  readonly object gate=new object();
  readonly Action<Settings> write;
  Settings pending;
  List<TaskCompletionSource<bool>> waiters=new List<TaskCompletionSource<bool>>();
  Task<bool> latest=Task.FromResult(true);
  bool running;
  internal volatile bool TooLarge;
  internal SettingsWriter(string path) : this(settings=>Storage.Save(path,settings)) { }
  internal SettingsWriter(Action<Settings> write) { if(write==null) throw new ArgumentNullException("write"); this.write=write; }
  // Ownership of the independent snapshot transfers to this writer.
  internal Task<bool> Queue(Settings snapshot) {
   if(snapshot==null) throw new ArgumentNullException("snapshot");
   lock(gate) {
    var completion=new TaskCompletionSource<bool>();
    pending=snapshot; waiters.Add(completion); latest=completion.Task;
    if(!running) { running=true; Task.Run((Action)Drain); }
    return completion.Task;
   }
  }
  internal Task<bool> FlushAsync() { lock(gate) return latest; }
  void Drain() {
   while(true) {
    Settings snapshot; List<TaskCompletionSource<bool>> batch;
    lock(gate) {
     if(pending==null) { running=false; return; }
     snapshot=pending; pending=null; batch=waiters; waiters=new List<TaskCompletionSource<bool>>();
    }
    bool saved;
    try { write(snapshot); saved=true; TooLarge=false; }
    catch(ProfileSizeException) { saved=false; TooLarge=true; }
    catch { saved=false; TooLarge=false; }
    foreach(var completion in batch) completion.TrySetResult(saved);
   }
  }
 }
}
