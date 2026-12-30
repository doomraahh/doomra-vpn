using System;
using System.Globalization;

namespace Luna {
 // Decode once at each IPC boundary. Only approved messages and normalized
 // status metadata may be shown or copied into a diagnostic report.
 internal sealed class ConnectionEvent {
  internal string Category { get; private set; }
  internal string Diagnostic { get; private set; }
  internal string Code { get; private set; }
  internal int? TunnelLatency { get; private set; }
  internal int RetryNumber { get; private set; }
  internal string ExitSuffix { get; private set; }
  internal bool IsDiagnostic { get { return Diagnostic.Length!=0; } }
  internal bool Terminal { get { return Category=="STOPPED" || Category.StartsWith("ERROR_",StringComparison.Ordinal); } }
  // BLOCKED ends a readiness wait but keeps the IPC session open for STOP/SWITCH.
  internal bool? ProbeReady {
   get {
    if(Category=="CONNECTED") return true;
    if(Terminal || Category=="BLOCKED") return false;
    return null;
   }
  }
  ConnectionEvent(string category,string diagnostic,string exitSuffix) {
   Category=category; Diagnostic=diagnostic; ExitSuffix=exitSuffix;
  }
  internal static ConnectionEvent Parse(string frame) {
   if(string.IsNullOrEmpty(frame) || frame.Length>256 || frame.IndexOf('\0')>=0)
    return new ConnectionEvent("ERROR_WORKER","","");
   string codeName; int? latency;
   string diagnostic=DiagnosticEvents.Decode(frame,out codeName,out latency);
   if(diagnostic.Length!=0) return new ConnectionEvent("",diagnostic,"") { Code=codeName,TunnelLatency=latency };
   if(frame.Length==10 && frame.StartsWith("RETRYING ",StringComparison.Ordinal) && frame[9]>='1' && frame[9]<='3')
    return new ConnectionEvent("RETRYING","","") { RetryNumber=frame[9]-'0' };

   string category=CoreFailure.Category(frame);
   if(frame==category) return new ConnectionEvent(category,"","");
   // Only error frames carry the worker's signed, invariant exit code.
   int code;
   if(category.StartsWith("ERROR_",StringComparison.Ordinal) &&
      frame.StartsWith(category+":",StringComparison.Ordinal) &&
      int.TryParse(frame.Substring(category.Length+1),NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out code) &&
      frame==category+":"+code.ToString(CultureInfo.InvariantCulture))
    return new ConnectionEvent(category,"",CoreFailure.ExitSuffix(frame));
   return new ConnectionEvent("ERROR_WORKER","","");
  }
 }
}
