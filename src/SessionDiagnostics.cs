using System;
using System.Globalization;

namespace Luna {
 // Transport only an approved category. Native errors may contain paths or credentials.
 internal sealed class SessionFault : SafeException {
  internal readonly string Category;
  internal SessionFault(string category) : base(MainMessage(category)) { Category=CoreFailure.Category(category); }
  // Both the dialog and the diagnostic report use only fixed, local text.
  internal static string Advice(string code) {
   switch(code) {
    case "ERROR_DNS": case "DNS": case "PROBE_DNS": case "RETRY_DNS":
     return " Проверьте, открываются ли сайты в этой сети. Попробуйте другой сервер VPN или другую сеть.";
    case "ERROR_TLS": case "TLS":
     return " Проверьте дату и время Windows. Обновите профиль и сверьте имя сервера с данными провайдера.";
    case "PROBE_TLS":
     return " Проверьте дату и время Windows. Попробуйте другую сеть и проверьте настройки фильтрации HTTPS.";
    case "QUIC_HANDSHAKE_FAILED": case "QUIC_IDLE_TIMEOUT": case "QUIC_UNCONFIRMED":
     return " Сеть может ограничивать UDP. Попробуйте другую сеть или сервер с транспортом TCP.";
    case "ERROR_AUTH": case "AUTH": case "QUIC_AUTH_REJECTED":
     return " Проверьте срок действия подписки и обновите профиль. При ручном импорте запросите у провайдера новую ссылку.";
    case "ERROR_TUN": case "TUN_ERROR": case "TUN_LOST":
     return " Закройте другие VPN и повторите подключение. Если адаптер по-прежнему недоступен, перезагрузите Windows.";
    case "ERROR_SERVICE": case "SERVICE_FAILED":
     return " В приложении Windows «Службы» проверьте, запущена ли служба «VPN» (DoomraVpn). Если её нет, переустановите doomraVPN.";
    default: return "";
   }
  }
  internal static string MainMessage(string category) {
   switch(category) {
    case "ERROR_SERVICE": return "Служба VPN не смогла запустить подключение."+Advice(category);
    case "ERROR_TUN": return "Не удалось настроить сетевой адаптер TUN."+Advice(category);
    case "ERROR_PERMISSION": return "Windows отказала в доступе. Для подключения нужны права администратора.";
    case "ERROR_DNS": return "Не удалось запустить DNS или определить адрес сервера."+Advice(category);
    case "ERROR_AUTH": return "Сервер отклонил аутентификацию."+Advice(category);
    case "ERROR_TLS": return "Не удалось установить защищённое соединение TLS."+Advice(category);
    case "ERROR_REALITY": return "REALITY не подтвердил сервер. Обновите профиль и проверьте ключ, short ID, SNI и время Windows.";
    case "ERROR_NETWORK": return "Соединение через сервер не прошло проверку. Откройте «Настройки → Диагностика → Подключения», чтобы узнать подробности.";
    case "ERROR_BIND": return "Нужный сетевой адрес уже занят.";
    case "ERROR_CORE": return "Сетевое ядро завершило работу.";
    case "ERROR_WFP": return "Ошибка сетевой фильтрации Windows (WFP). После остановки VPN проверьте доступ в интернет и при необходимости используйте «Восстановить интернет».";
    case "ERROR_SING_VERIFY": return "Не удалось проверить файл sing-box.exe. Восстановите клиент из полного дистрибутива.";
    case "ERROR_XRAY_VERIFY": return "Не удалось проверить файл xray.exe. Восстановите клиент из полного дистрибутива.";
    case "ERROR_SING_START": return "Не удалось запустить sing-box или передать ему конфигурацию.";
    case "ERROR_XRAY_START": return "Не удалось запустить локальный мост Xray или дождаться его готовности.";
    case "ERROR_STOP": return "Не удалось подтвердить остановку сетевого ядра. Проверьте состояние подключения и правила Kill Switch.";
    case "ERROR_CONFIG": return "Ядро отклонило параметры сервера.";
    case "ERROR_XRAY_CONFIG": return "Не удалось подготовить или проверить конфигурацию Xray. Проверьте параметры сервера.";
    default: return "Сбой рабочего процесса VPN. Подробности доступны в диагностике.";
   }
  }
  internal static string Code(Exception error,string fallback) {
   var fault=error as SessionFault;
   if(fault!=null) return fault.Category;
   return error is CoreStopException?"ERROR_STOP":fallback;
  }
  internal static string Diagnostic(string category) {
   switch(category) {
    case "ERROR_TUN": return "TUN_ERROR";
    case "ERROR_DNS": return "DNS";
    case "ERROR_AUTH": return "AUTH";
    case "ERROR_TLS": return "TLS";
    case "ERROR_REALITY": return "REALITY";
    case "ERROR_PERMISSION": return "PERMISSION";
    case "ERROR_SERVICE": return "SERVICE_FAILED";
    case "ERROR_WFP": return "WFP_FAILED";
    case "ERROR_SING_VERIFY": return "SING_VERIFY_FAILED";
    case "ERROR_XRAY_VERIFY": return "XRAY_VERIFY_FAILED";
    case "ERROR_SING_START": return "SING_START_FAILED";
    case "ERROR_XRAY_START": return "XRAY_START_FAILED";
    case "ERROR_CONFIG": return "CONFIG_FAILED";
    case "ERROR_XRAY_CONFIG": return "XRAY_CONFIG_FAILED";
    case "ERROR_STOP": return "STOP_FAILED";
    default: return "WORKER_FAILED";
   }
  }
  internal static T During<T>(string category,Func<T> operation) {
   try { return operation(); }
   catch(OperationCanceledException) { throw; }
   catch(SessionFault) { throw; }
   catch(CoreStopException) { throw; }
   catch(Exception) { throw new SessionFault(category); }
  }
  internal static void During(string category,Action operation) {
   During<bool>(category,delegate { operation(); return true; });
  }
 }

 // The UI's monotonic clock spans UAC/IPC, core checks and every retry.
 // Measure the receipt of CONNECTED, never the later dispatch of a UI callback.
 internal sealed class ConnectionTiming {
  long started;
  bool pending,switching;
  internal void Begin(long now,bool serverSwitch) { started=now; pending=true; switching=serverSwitch; }
  internal string Observe(string category,long received) {
   if(!pending || received<started) return "";
   if(category=="STOPPED" || category=="BLOCKED" || category.StartsWith("ERROR_",StringComparison.Ordinal)) {
    pending=false; return "";
   }
   if(category!="CONNECTED") return "";
   pending=false;
   return (switching?"Смена сервера":"Подключение")+" до подтверждения HTTPS за "+
    (received-started).ToString(CultureInfo.InvariantCulture)+" мс.";
  }
 }
}
