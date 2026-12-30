using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
namespace Luna {
 internal static class DiagnosticEvents {
  static readonly Dictionary<string,string> messages=new Dictionary<string,string> {
   {"IPC_READY","Канал с рабочим процессом готов."},
   {"SERVICE_FAILED","Не удалось подключиться к службе VPN или запустить рабочий процесс."},
   {"WORKER_FAILED","Сбой рабочего процесса VPN или канала связи."},
   {"SING_VERIFY_START","Проверка файла sing-box."}, {"SING_VERIFY_OK","Файл sing-box проверен."},
   {"XRAY_VERIFY_START","Проверка файла Xray."}, {"XRAY_VERIFY_OK","Файл Xray проверен."},
   {"SING_VERIFY_FAILED","Не удалось открыть или проверить файл sing-box."},
   {"XRAY_VERIFY_FAILED","Не удалось открыть или проверить файл Xray."},
   {"SING_START_FAILED","Ошибка запуска sing-box или передачи конфигурации."},
   {"XRAY_START_FAILED","Мост Xray не запустился или не подтвердил готовность."},
   {"XRAY_CONFIG_CHECK","Проверка конфигурации Xray."}, {"XRAY_CONFIG_READY","Конфигурация Xray принята."},
   {"XRAY_CONFIG_FAILED","Не удалось подготовить или проверить конфигурацию Xray."},
   {"FINAL_CONFIG_FAILED","Итоговая конфигурация sing-box с мостом Xray отклонена."},
   {"WFP_FAILED","Ошибка сетевой фильтрации Windows (WFP)."},
   {"STOP_FAILED","Остановка сетевого ядра не подтверждена."},
   {"CONFIG_CHECK","Проверка конфигурации подключения."}, {"CONFIG_READY","Конфигурация принята ядром."},
   {"XRAY_START","Запуск локального моста Xray."}, {"XRAY_READY","Локальный мост Xray готов."},
   {"BOOTSTRAP_START","Подготовка DNS и HTTPS через Xray до запуска TUN."},
   {"BOOTSTRAP_OK","HTTPS через Xray подтверждён до переключения маршрутов; далее проверяется TUN."},
   {"BOOTSTRAP_FAILED","Подготовка Xray за 3 с не подтверждена; далее выполняется штатная проверка TUN."},
   {"XRAY_FAILED","Не удалось запустить мост Xray."}, {"TUN_START","Запуск ядра TUN."},
   {"TUN_READY","Интерфейс TUN найден; проверяется HTTPS через VPN."},
   {"TUN_LOST","Адаптер TUN перестал отвечать."},
   {"KILL_SWITCH_BLOCK","Kill Switch перекрыл трафик вне туннеля на время обрыва."},
   {"PROBE_FAILED","Не удалось подтвердить HTTPS через TUN."},
   {"PROBE_TIMEOUT","За отведённое время ни один из двух адресов не подтвердил HTTPS через TUN."},
   {"PROBE_DNS","Windows не удалось определить IP-адреса обоих узлов проверки HTTPS."},
   {"PROBE_TLS","Оба узла проверки HTTPS вернули ошибку TLS."},
   {"PROBE_PENDING","Оба предыдущих запроса ещё завершаются в Windows. Новые запросы не отправлены."},
   {"DNS_BOOTSTRAP_ALT","Для поиска адреса сервера Hysteria2 используется резервный адрес DNS через HTTPS."},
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
   string code; int? latency;
   return Decode(frame,out code,out latency);
  }
  internal static string Decode(string frame,out string code,out int? latency) {
   code=null; latency=null;
   if(frame!=null && frame.StartsWith("DIAG2 ",StringComparison.Ordinal)) {
    string[] parts=frame.Split(' '); int attempt,duration; string message;
    if((parts.Length!=5 && parts.Length!=6) || parts[1].Length>9 || parts[3].Length>10 ||
       !int.TryParse(parts[1],NumberStyles.None,CultureInfo.InvariantCulture,out attempt) || attempt<1 ||
       !int.TryParse(parts[3],NumberStyles.None,CultureInfo.InvariantCulture,out duration) || duration<0 ||
       (parts[2]!="shell" && parts[2]!="sing-box" && parts[2]!="Xray") || !messages.TryGetValue(parts[4],out message)) return "";
    // The total phase includes the head start given to the primary endpoint.
    // Only the successful HTTPS request's own time is a latency measurement.
    if(parts.Length==6) {
     int ms;
     if(parts[4]!="PROBE_OK" || parts[2]!="shell" ||
        !int.TryParse(parts[5],NumberStyles.None,CultureInfo.InvariantCulture,out ms) ||
        ms<1 || ms>60000 || parts[5]!=ms.ToString(CultureInfo.InvariantCulture)) return "";
     latency=ms;
     message+=" Задержка "+ms+" мс.";
    }
    code=parts[4];
    return "Попытка #"+attempt+" | "+parts[2]+" | "+code+" | "+duration+" мс: "+message+SessionFault.Advice(code);
   }
   string value;
   if(frame==null || !frame.StartsWith("DIAG ",StringComparison.Ordinal) || !messages.TryGetValue(frame.Substring(5),out value)) return "";
   code=frame.Substring(5);
   return value+SessionFault.Advice(code);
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
   if(text.Contains("fatal") || text.Contains("error")) {
    if(text.Contains("wfp")) return "WFP_FAILED";
    if(text.Contains("tun")) return "TUN_ERROR";
   }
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
  internal void Emit(string code,string source="shell",int? latency=null) {
   lock(starts) {
    bool probe=code.StartsWith("PROBE_",StringComparison.Ordinal);
    if(!probe && code!="KILL_SWITCH_BLOCK" && code!="TUN_LOST" && !observed.Add(source+" "+code)) return;
    string phase=Phase(code);
    long now=clock.ElapsedMilliseconds,start;
    if(code=="CONFIG_CHECK" || code.EndsWith("_CONFIG_CHECK",StringComparison.Ordinal) || code.EndsWith("_START",StringComparison.Ordinal)) starts[phase]=now;
    long duration=phase!="" && starts.TryGetValue(phase,out start)?now-start:now;
    string frame="DIAG2 "+attempt.ToString(CultureInfo.InvariantCulture)+" "+source+" "+Math.Min(int.MaxValue,duration).ToString(CultureInfo.InvariantCulture)+" "+code;
    if(latency.HasValue) frame+=" "+latency.Value.ToString(CultureInfo.InvariantCulture);
    if(DiagnosticEvents.Message(frame)!="") { try { send(frame); } catch {} }
   }
  }
  static string Phase(string code) {
   if(code.StartsWith("FINAL_CONFIG_",StringComparison.Ordinal)) return "FINAL_CONFIG";
   if(code.StartsWith("XRAY_CONFIG_",StringComparison.Ordinal)) return "XRAY_CONFIG";
   if(code.StartsWith("XRAY_VERIFY_",StringComparison.Ordinal)) return "XRAY_VERIFY";
   if(code.StartsWith("SING_VERIFY_",StringComparison.Ordinal)) return "SING_VERIFY";
   if(code=="SING_START_FAILED") return "TUN";
   int sep=code.IndexOf('_');
   return sep<0?"":code.Substring(0,sep);
  }
 }
}
