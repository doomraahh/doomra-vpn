using System;
using System.Collections.Generic;
using System.Globalization;

namespace Luna {
 // UI-thread state. Only normalized connection events enter this journal.
 // Local time identifies events, monotonic receipt times measure interruptions.
 internal sealed class ConnectionHistory {
  readonly List<string> entries=new List<string>(Diagnostics.MaximumEntries);
  internal int Drops {get; private set;}
  bool countedDrop;
  DateTime? connectedAt;
  DateTime detectedAt;
  long detectedTick;
  string reason,hint;
  int attempts,successes;
  bool blocked,waitingBlocked,problemVisible;

  static string Time(DateTime value) { return value.ToString("HH:mm:ss",CultureInfo.InvariantCulture); }
  static string Stamp(DateTime value) { return value.ToString("dd.MM.yyyy HH:mm:ss",CultureInfo.InvariantCulture); }
  void Add(DateTime time,string text,bool replace=false) {
   if(replace && entries.Count>0) entries.RemoveAt(entries.Count-1);
   if(entries.Count==Diagnostics.MaximumEntries) entries.RemoveAt(0);
   entries.Add(Time(time)+"  "+text);
  }
  internal string Report() { return Diagnostics.FormatReport("История соединений",entries); }
  internal void Clear() {
   entries.Clear(); successes=0;Drops=0;
   // Clearing the view must not disconnect the active session.
   ResetProblem();
  }
  void ResetProblem() { reason=hint=null; blocked=problemVisible=false; attempts=0; }
  internal void Begin() { countedDrop=false;connectedAt=null; successes=0; waitingBlocked=false; ResetProblem(); }
  internal void End(bool switching,DateTime now,long tick) {
   string action=switching?"Смена сервера":connectedAt.HasValue || waitingBlocked?"Ручное отключение":"Подключение отменено";
   if(reason!=null) Finish(now,tick,"Восстановление отменено. "+action);
   else Add(now,action+(connectedAt.HasValue?" · подключение "+Stamp(connectedAt.Value):""));
   Begin();
  }
  internal void AppClosed(DateTime now) { Add(now,"Авто-VPN отключён после закрытия приложений"); Begin(); }
  internal void ChangePolicy(DateTime now,long tick) {
   if(reason!=null) Finish(now,tick,"Переподключение для применения правил");
   else Add(now,"Переподключение для применения правил");
   Begin();
  }
  static string Cause(string code) {
   switch(code) {
    case "WAITING_NETWORK": return "нет доступной сети Windows";
    case "PROBE_TIMEOUT": return "тайм-аут HTTPS через TUN";
    case "PROBE_DNS": case "DNS": case "RETRY_DNS": case "ERROR_DNS": return "ошибка DNS";
    case "PROBE_FAILED": case "RETRY_NETWORK": case "ERROR_NETWORK": return "HTTPS через TUN не подтверждён";
    case "TUN_LOST": case "TUN_ERROR": case "ERROR_TUN": return "адаптер TUN недоступен";
    case "QUIC_HANDSHAKE_FAILED": case "QUIC_IDLE_TIMEOUT": case "QUIC_UNCONFIRMED": return "сбой QUIC";
    case "TLS": case "PROBE_TLS": case "ERROR_TLS": return "ошибка TLS";
    case "REALITY": case "ERROR_REALITY": return "ошибка проверки REALITY";
    case "AUTH": case "ERROR_AUTH": case "QUIC_AUTH_REJECTED": return "отказ аутентификации";
    case "SERVICE_FAILED": case "ERROR_SERVICE": return "служба Windows недоступна";
    case "WFP_FAILED": case "ERROR_WFP": return "ошибка фильтрации Windows";
    case "XRAY_STOPPED": case "RETRY_CORE": case "ERROR_CORE": return "остановка сетевого ядра";
    case "ERROR_WORKER": return "сбой рабочего процесса или канала связи";
    case "ERROR_SING_START": case "SING_START_FAILED": return "сбой запуска sing-box";
    case "ERROR_XRAY_START": case "XRAY_START_FAILED": return "сбой запуска Xray";
    case "ERROR_SING_VERIFY": case "SING_VERIFY_FAILED": return "ошибка проверки файла sing-box";
    case "ERROR_XRAY_VERIFY": case "XRAY_VERIFY_FAILED": return "ошибка проверки файла Xray";
    case "ERROR_XRAY_CONFIG": case "XRAY_CONFIG_FAILED": return "ошибка конфигурации Xray";
    case "ERROR_BIND": return "локальный порт занят";
    case "ERROR_CONFIG": case "CONFIG_FAILED": case "FINAL_CONFIG_FAILED": return "ошибка конфигурации";
    case "ERROR_PERMISSION": case "PERMISSION": return "Windows отказала в доступе";
    case "ERROR_STOP": return "остановка ядра не подтверждена";
    default: return null;
   }
  }
  void Detect(DateTime now,long tick,string cause) {
   if(reason!=null) return;
   detectedAt=now; detectedTick=tick; successes=0;
   reason=cause??hint??"связь не подтверждена";
  }
  void ShowProblem(string result) {
   string text=(connectedAt.HasValue?(attempts>0?"Непредвиденный обрыв · ":"")+"Подключение "+Stamp(connectedAt.Value):"Проблема при запуске VPN")+
    "\r\nСбой в "+Time(detectedAt)+" · вероятная причина — "+reason+
    "\r\nПопыток восстановления — "+attempts+" · Kill Switch "+(blocked?"сработал":"не срабатывал")+
    "\r\n"+result;
   Add(detectedAt,text,problemVisible);
   problemVisible=true;
  }
  void Finish(DateTime now,long tick,string outcome) {
   long ms=Math.Max(0,tick-detectedTick);
   string duration=ms<1000?ms+" мс":(ms/1000.0).ToString("0.###",CultureInfo.GetCultureInfo("ru-RU"))+" с";
   ShowProblem(outcome+" в "+Time(now)+" · длительность "+duration);
   ResetProblem();
  }
  internal void Observe(ConnectionEvent item,DateTime now,long tick) {
   string code=item.IsDiagnostic?item.Code:item.Category;
   string cause=Cause(code);
   if(code=="CONNECTED") countedDrop=false;
   if(connectedAt.HasValue && !countedDrop && (code=="RETRYING" || code=="BLOCKED" || code.StartsWith("ERROR_",StringComparison.Ordinal))) {
    countedDrop=true;Drops++;
   }
   if(item.IsDiagnostic) {
    if(code=="PROBE_OK") {
     hint=null;
     if(connectedAt.HasValue && reason==null) {
      successes++;
      Add(now,"Успешных проверок HTTPS подряд — "+successes+
       (item.TunnelLatency.HasValue?" · последняя задержка "+item.TunnelLatency+" мс":""),successes>1);
     }
     return;
    }
    // Keep specific evidence from the core when the subsequent probe simply
    // times out. A successful probe clears this context for the next incident.
    bool generic=code=="PROBE_TIMEOUT" || code=="PROBE_FAILED" || code=="RETRY_NETWORK";
    if(cause!=null && (!generic || hint==null)) hint=cause;
    if(code=="KILL_SWITCH_BLOCK") {
     Detect(now,tick,hint??Cause("TUN_LOST")); blocked=true;
    } else if(connectedAt.HasValue && (code=="PROBE_TIMEOUT" || code=="PROBE_DNS" || code=="PROBE_TLS" || code=="PROBE_FAILED" || code=="TUN_LOST")) {
     Detect(now,tick,hint);
    } else return;
   } else if(code=="CONNECTED") {
    bool restarted=attempts>0;
    if(reason!=null) Finish(now,tick,!connectedAt.HasValue?"VPN подключён после повтора":restarted?"Соединение восстановлено":"Связь восстановилась без перезапуска");
    if(!connectedAt.HasValue) Add(now,"VPN подключён · "+Stamp(now));
    if(!connectedAt.HasValue || restarted) connectedAt=now;
    hint=null; successes=0;
    return;
   } else if(code=="CHECKING" || code=="WAITING_NETWORK" || code=="RETRYING") {
    Detect(now,tick,cause??hint);
    if(code=="RETRYING") attempts=Math.Max(attempts,Math.Max(1,item.RetryNumber));
   } else if(code=="BLOCKED" || item.Terminal) {
    Detect(now,tick,code=="ERROR_NETWORK" && hint!=null?hint:cause);
    if(code=="BLOCKED") {
     blocked=true;
     if(hint!=null) reason=hint;
    }
    if(cause!=null && code!="ERROR_NETWORK") reason=cause;
    Finish(now,tick,connectedAt.HasValue?(attempts>0?"Связь не восстановлена":"Непредвиденный обрыв. Связь не восстановлена"):"Не удалось подключиться");
    Begin(); waitingBlocked=code=="BLOCKED";
    return;
   } else return;
   ShowProblem(code=="WAITING_NETWORK"?"Ожидание сети":attempts==0?"Проверяем связь":"Восстановление соединения · попытка "+attempts);
  }
 }
}
