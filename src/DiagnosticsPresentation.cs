using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
namespace Luna {
 internal sealed class DiagnosticDisplayEvent {
  internal string Time="",Source="Клиент",Message="",Meta="";
  internal bool Failure;
 }
 // Presentation only. The original bounded report remains the copy/export source.
 internal static class DiagnosticsPresentation {
  static readonly Regex timestamp=new Regex(@"^(\d{2}:\d{2}:\d{2})  (.*)$",RegexOptions.CultureInvariant);
  static readonly Regex attempt=new Regex(@"^Попытка #(\d+) \| (shell|sing-box|Xray) \| ([A-Z_]+) \| (\d+) мс: (.*)$",RegexOptions.CultureInvariant);
  static readonly HashSet<string> failures=new HashSet<string> {
   "CONFIG_FAILED","FINAL_CONFIG_FAILED","XRAY_CONFIG_FAILED","XRAY_FAILED","PROBE_FAILED","XRAY_STOPPED","RETRY_DENIED","STOP_FAILED",
   "WFP_FAILED","SERVICE_FAILED","SING_VERIFY_FAILED","XRAY_VERIFY_FAILED","SING_START_FAILED","XRAY_START_FAILED","WORKER_FAILED",
   "DNS","TIMEOUT","REFUSED","RESET","TLS","REALITY","AUTH","PERMISSION","TUN_ERROR","PROBE_TIMEOUT","PROBE_DNS","PROBE_PENDING",
   "QUIC_UNCONFIRMED","QUIC_HANDSHAKE_FAILED","QUIC_IDLE_TIMEOUT","QUIC_AUTH_REJECTED","TUN_LOST","KILL_SWITCH_BLOCK","PROBE_TLS"
  };
  internal static List<DiagnosticDisplayEvent> Read(string report) {
   var rows=new List<DiagnosticDisplayEvent>();
   int body=report.IndexOf("\r\n\r\n",StringComparison.Ordinal); if(body<0) return rows;
   foreach(string line in report.Substring(body+4).Replace("\r","").Split('\n')) {
    if(line.Length==0) continue;
    var row=new DiagnosticDisplayEvent(); var time=timestamp.Match(line);
    if(!time.Success && rows.Count>0) {
     var previous=rows[rows.Count-1];
     previous.Message+="\n"+line;
     if(line.Contains("Связь не восстановлена") || line.StartsWith("Не удалось подключиться",StringComparison.Ordinal)) previous.Failure=true;
     continue;
    }
    row.Time=time.Success?time.Groups[1].Value:""; row.Message=time.Success?time.Groups[2].Value:line;
    var details=attempt.Match(row.Message);
    if(details.Success) {
     string source=details.Groups[2].Value;
     row.Source=source=="shell"?"Клиент":source;
     row.Meta="Попытка "+details.Groups[1].Value+"  /  "+details.Groups[4].Value+" мс";
     row.Message=details.Groups[5].Value; row.Failure=failures.Contains(details.Groups[3].Value);
    } else row.Failure=row.Message.StartsWith("Состояние: ERROR_",StringComparison.Ordinal) || row.Message.StartsWith("Не удалось",StringComparison.Ordinal)
     || row.Message.StartsWith("Непредвиденный обрыв",StringComparison.Ordinal) || row.Message.StartsWith("Проблема при запуске",StringComparison.Ordinal)
     || row.Message.Contains(" · Нет ответа · ") || row.Message.Contains(" · Ошибка проверки · ");
    rows.Add(row);
   }
   return rows;
  }
  internal static Color FailureColor { get { return Palette.Light?LightPalette.Unavailable:Color.FromArgb(230,139,147); } }
  static string ColorTable(Color c) { return "\\red"+c.R+"\\green"+c.G+"\\blue"+c.B+";"; }
  static void Literal(StringBuilder text,string value) {
   foreach(char c in value) {
    if(c=='\\' || c=='{' || c=='}') text.Append('\\').Append(c);
    else if(c=='\n') text.Append("\\line ");
    else if(c=='\t') text.Append("\\tab ");
    else if(c>=32 && c<127) text.Append(c);
    else text.Append("\\u").Append(((short)c).ToString(CultureInfo.InvariantCulture)).Append('?');
   }
  }
  internal static string Format(IList<DiagnosticDisplayEvent> rows,float scale,float dpiX,float dpiY,bool history=false) {
   int time=(int)Math.Round(80*scale*1440/dpiX),content=history?time:(int)Math.Round(188*scale*1440/dpiX);
   int font=(int)Math.Round(14*scale*144/dpiY),small=(int)Math.Round(12*scale*144/dpiY);
   int gap=(int)Math.Round(10*scale*1440/dpiY);
   var text=new StringBuilder("{\\rtf1\\ansi\\deff0{\\fonttbl{\\f0 JetBrains Mono;}}{\\colortbl ;");
   text.Append(ColorTable(Palette.Text)).Append(ColorTable(Palette.Muted)).Append(ColorTable(FailureColor)).Append("}\\viewkind4\\uc1\\f0 ");
   foreach(var row in rows) {
    text.Append("\\pard\\sa").Append(gap).Append("\\li").Append(content).Append("\\fi-").Append(content).Append("\\tx").Append(time);
    if(!history) text.Append("\\tx").Append(content);
    text.Append("\\fs").Append(small).Append("\\cf2 "); Literal(text,row.Time);
    if(!history) { text.Append("\\tab "); Literal(text,row.Source); }
    text.Append("\\tab \\fs").Append(font).Append(row.Failure?"\\cf3 ":"\\cf1 "); Literal(text,row.Message);
    if(row.Meta!="") { text.Append("\\line \\fs").Append(small).Append("\\cf2 "); Literal(text,row.Meta); }
    text.Append("\\par ");
   }
   return text.Append('}').ToString();
  }
 }
}
