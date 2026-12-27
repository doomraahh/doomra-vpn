using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
namespace Luna {
 // This lease belongs to one operation, not to file metadata. Denying write/delete
 // sharing keeps the bytes that were hashed in place until the last child exits.
 internal sealed class VerifiedCore : IDisposable {
  FileStream stream;
  static readonly List<FileStream> unconfirmed=new List<FileStream>();
  internal readonly string Path;
  VerifiedCore(string path,FileStream input) {Path=path;stream=input;}
  internal static VerifiedCore Acquire(string path,string expectedHash,string missing,string mismatch,CancellationToken token) {
   token.ThrowIfCancellationRequested();
   FileStream input;
   try {input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);}
   catch(FileNotFoundException) {throw new SafeException(missing);}
   catch(DirectoryNotFoundException) {throw new SafeException(missing);}
   try {
    using(var sha=SHA256.Create()) {
     byte[] buffer=new byte[128*1024]; int count;
     while((count=input.Read(buffer,0,buffer.Length))>0) {token.ThrowIfCancellationRequested();sha.TransformBlock(buffer,0,count,buffer,0);}
     sha.TransformFinalBlock(buffer,0,0);token.ThrowIfCancellationRequested();
     if(BitConverter.ToString(sha.Hash).Replace("-","").ToLowerInvariant()!=expectedHash) throw new SafeException(mismatch);
    }
    return new VerifiedCore(System.IO.Path.GetFullPath(path),input);
   } catch {input.Dispose();throw;}
  }
  internal void EnsureActive() {if(stream==null) throw new ObjectDisposedException("VerifiedCore");}
  internal void KeepLockedUntilExit(Process process) {
   if(stream==null) return;FileStream retained=stream;stream=null;Process observer=null;
   try {
    observer=Process.GetProcessById(process.Id);var handle=observer.Handle;
    var waiting=observer;observer=null;
    Task.Run(delegate {
     try {waiting.WaitForExit();retained.Dispose();}
     catch {lock(unconfirmed) unconfirmed.Add(retained);}
     finally {waiting.Dispose();}
    });
   } catch(ArgumentException) {retained.Dispose();}
   catch {lock(unconfirmed) unconfirmed.Add(retained);}
   finally {if(observer!=null) observer.Dispose();}
  }
  public void Dispose() {if(stream!=null) {stream.Dispose();stream=null;}}
 }
}
