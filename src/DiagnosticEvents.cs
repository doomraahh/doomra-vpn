using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
namespace Luna {
 internal static class DiagnosticEvents {
  static readonly Dictionary<string,string> messages=new Dictionary<string,string> {
   {"CONFIG_CHECK","Проверка конфигурации подключения."}, {"CONFIG_READY","Конфигурация принята ядром."},
   {"XRAY_START","Запуск локального моста Xray."}, {"XRAY_READY","Локальный мост Xray готов."},
   {"BOOTSTRAP_START","Подготовка DNS и HTTPS через Xray до запуска TUN."},
   {"BOOTSTRAP_OK","HTTPS через Xray подтверждён до переключения маршрутов; далее проверяется TUN."},
   {"BOOTSTRAP_FAILED","Подготовка Xray за 3 с не подтверждена; далее выполняется штатная проверка TUN."},
   {"XRAY_FAILED","Не удалось запустить мост Xray."}, {"TUN_START","Запуск ядра TUN."},
   {"TUN_READY","Интерфейс TUN найден; проверяется HTTPS через VPN."},
   {"PROBE_FAILED","HTTPS через TUN не прошёл проверку; ожидание следующей попытки."},
   {"CONFIG_FAILED","Конфигурация подключения отклонена."}, {"CORE_STOP","Остановка сетевых ядер."},
   {"FINAL_CONFIG_CHECK","Проверка итоговой TUN-конфигурации с рабочим мостом."}, {"FINAL_CONFIG_READY","Итоговая TUN-конфигурация принята."},
   {"XRAY_STOPPED","Мост Xray завершился во время подключения."},
   {"PROBE_START","Проверка HTTPS через TUN."}, {"PROBE_OK","HTTPS через TUN подтверждён."},
   {"QUIC_START","Проверка связи через Hysteria2 (QUIC) после готовности TUN."},
   {"QUIC_CONFIRMED","Связь через Hysteria2 (QUIC) подтверждена успешной проверкой HTTPS через TUN."},
   {"QUIC_UNCONFIRMED","Связь через Hysteria2 (QUIC) не подтверждена до истечения быстрого срока ожидания."},
   {"QUIC_HANDSHAKE_FAILED","Hysteria2: ошибка или тайм-аут рукопожатия QUIC."},
   {"QUIC_IDLE_TIMEOUT","Hysteria2: истекло время ожидания сетевой активности QUIC."},
   {"QUIC_AUTH_REJECTED","Hysteria2: сервер отклонил аутентификацию."},
   {"ATTEMPT_CANCELLED","Попытка отменена командой остановки или смены сервера."},
   {"RETRY_NETWORK","Повтор: серия неудачных проверок туннеля."}, {"RETRY_DNS","Повтор: временная ошибка DNS."},
   {"RETRY_CORE","Повтор: сетевое ядро завершилось."}, {"RETRY_DENIED","Повторы остановлены: постоянная ошибка или лимит попыток."},
   {"DNS","Ядро: ошибка разрешения DNS."}, {"TIMEOUT","Ядро: истекло время ожидания сети."},
   {"REFUSED","Ядро: соединение отклонено удалённой стороной."}, {"RESET","Ядро: соединение сброшено или закрыто."},
   {"TLS","Ядро: ошибка TLS/сертификата или рукопожатия."}, {"REALITY","Xray: сервер не прошёл проверку REALITY."},
   {"AUTH","Ядро: отказ аутентификации."},
   {"PERMISSION","Ядро: Windows отказала в доступе."}, {"TUN_ERROR","Ядро: ошибка TUN/WFP."}
  };
  internal static string Message(string frame) {
   if(frame!=null && frame.StartsWith("DIAG2 ",StringComparison.Ordinal)) {
    string[] parts=frame.Split(' '); int attempt,duration; string message;
    if(parts.Length!=5 || parts[1].Length>9 || parts[3].Length>10 ||
       !int.TryParse(parts[1],NumberStyles.None,CultureInfo.InvariantCulture,out attempt) || attempt<1 ||
       !int.TryParse(parts[3],NumberStyles.None,CultureInfo.InvariantCulture,out duration) || duration<0 ||
       (parts[2]!="shell" && parts[2]!="sing-box" && parts[2]!="Xray") || !messages.TryGetValue(parts[4],out message)) return "";
    return "Попытка #"+attempt+" | "+parts[2]+" | "+parts[4]+" | "+duration+" мс: "+message;
   }
   string value; return frame!=null && frame.StartsWith("DIAG ",StringComparison.Ordinal) && messages.TryGetValue(frame.Substring(5),out value)?value:"";
  }
  internal static string FromCore(string line) {
   if(string.IsNullOrEmpty(line)) return "";
   string text=(line.Length>4096?line.Substring(0,4096):line).ToLowerInvariant();
   if(text.Contains("reality") && (text.Contains("received real certificate") || text.Contains("authentication failed") || text.Contains("invalid connection"))) return "REALITY";
   if(text.Contains("authentication failed") || text.Contains("invalid password") || text.Contains("invalid user") || text.Contains("unauthorized")) return "AUTH";
   if(text.Contains("permission denied") || text.Contains("access is denied")) return "PERMISSION";
   if(text.Contains("lookup") || text.Contains("no such host") || text.Contains("dns") && (text.Contains("failed") || text.Contains("error"))) return "DNS";
   if(text.Contains("timeout") || text.Contains("timed out")) return "TIMEOUT";
   if(text.Contains("refused")) return "REFUSED";
   if(text.Contains("connection reset") || text.Contains("unexpected eof")) return "RESET";
   if(text.Contains("handshake") && (text.Contains("failed") || text.Contains("error")) || text.Contains("certificate") && (text.Contains("invalid") || text.Contains("failed") || text.Contains("expired"))) return "TLS";
   if((text.Contains("fatal") || text.Contains("error")) && (text.Contains("tun") || text.Contains("wfp"))) return "TUN_ERROR";
   return "";
  }
  internal static string FromHysteriaCore(string line) {
   if(string.IsNullOrEmpty(line)) return "";
   string text=(line.Length>4096?line.Substring(0,4096):line).ToLowerInvariant();
   if(text.Contains("authentication failed, status code:")) return "QUIC_AUTH_REJECTED";
   if(text.Contains("handshake did not complete") || text.Contains("crypto_error") ||
      text.Contains("quic") && text.Contains("handshake") && (text.Contains("failed") || text.Contains("timeout")))
    return "QUIC_HANDSHAKE_FAILED";
   if(text.Contains("no recent network activity")) return "QUIC_IDLE_TIMEOUT";
   return "";
  }
 }
 internal sealed class AttemptDiagnostics {
  readonly int attempt;
  readonly Action<string> send;
  readonly Stopwatch clock=Stopwatch.StartNew();
  readonly Dictionary<string,long> starts=new Dictionary<string,long>();
  readonly HashSet<string> observed=new HashSet<string>();
  internal AttemptDiagnostics(int number,Action<string> output) { attempt=number; send=output; }
  internal void Emit(string code,string source="shell") {
   lock(starts) {
    bool probe=code.StartsWith("PROBE_",StringComparison.Ordinal);
    if(!probe && !observed.Add(source+" "+code)) return;
    string phase=code.StartsWith("QUIC_",StringComparison.Ordinal)?"QUIC":code.StartsWith("BOOTSTRAP_",StringComparison.Ordinal)?"BOOTSTRAP":code.StartsWith("FINAL_CONFIG_",StringComparison.Ordinal)?"FINAL_CONFIG":code.StartsWith("CONFIG_",StringComparison.Ordinal)?"CONFIG":code.StartsWith("XRAY_",StringComparison.Ordinal)?"XRAY":code.StartsWith("TUN_",StringComparison.Ordinal)?"TUN":probe?"PROBE":"";
    long now=clock.ElapsedMilliseconds,start;
    if(code=="CONFIG_CHECK" || code=="FINAL_CONFIG_CHECK" || code=="XRAY_START" || code=="BOOTSTRAP_START" || code=="TUN_START" || code=="PROBE_START" || code=="QUIC_START") starts[phase]=now;
    long duration=phase!="" && starts.TryGetValue(phase,out start)?now-start:now;
    string frame="DIAG2 "+attempt.ToString(CultureInfo.InvariantCulture)+" "+source+" "+Math.Min(int.MaxValue,duration).ToString(CultureInfo.InvariantCulture)+" "+code;
    if(DiagnosticEvents.Message(frame)!="") { try { send(frame); } catch {} }
   }
  }
 }
}
