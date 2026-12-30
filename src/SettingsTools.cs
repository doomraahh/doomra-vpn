using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Luna {
 public sealed partial class MainForm {
  int ruleIndex=-1,historyFirst=-1,historySecond=-1,trafficLimit=8;
  Server speedServer;
  CancellationTokenSource speedCancel;
  Task<SpeedResult> speedTask;
  string serviceState="—",backupState="—",savedState="—",speedMessage="";
  readonly List<SpeedResult> measurements=new List<SpeedResult>();
  void AutomationPage(Sheet v,bool enabled) {
   var rules=settings.AppRules;
   bool selected=ruleIndex>=0 && ruleIndex<rules.Count;
   v.Toggle("pref-auto","Запускать VPN по приложениям",v.R(0,0,v.W-219,38),settings.AutomationEnabled && rules.Count!=0,enabled && rules.Count>0);
   v.Button("pref-delay","Таймер · "+settings.AppStopSeconds+" с",v.R(v.W-210,0,210,38),enabled);
   long left=appControl.Remaining(tickClock.ElapsedMilliseconds,settings.AppStopSeconds);
   string owner=connection==null?"После закрытия всех приложений начнётся отсчёт до отключения.":
    !appControl.Owns(connection)?"Сеанс запущен вручную. Авто-VPN его не отключит.":
    "Сеанс Авто-VPN · "+autoSource+(left<0?"":"    Отключение через "+left+" с");
   v.Notice(owner,44,40);
   v.Label("ПРИОРИТЕТ    ПРИЛОЖЕНИЕ",v.R(8,92,276,24),12,true,Palette.Muted);
   v.Label("ПРОФИЛЬ",v.R(v.W*.5f,92,160,24),12,true,Palette.Muted);
   int count=Rows(v,rules.Count,123,v.H-149,43);
   if(count==0) v.Empty(5,"Правил пока нет",settings.Profiles.Count==0?"Сначала добавьте профиль на экране серверов.":"Нажмите «Добавить» и выберите приложение и профиль. Первое правило включит Авто-VPN.",120,v.H-154);
   for(int i=0;i<count;i++) {
    int index=listTop+i; var rule=rules[index];
    var profile=settings.Profiles.FirstOrDefault(p=>p.Id==rule.Profile);
    float y=123+43*i;string file=Path.GetFileName(rule.Executable);
    v.Row("pref-rule:"+index,v.R(0,y,v.W-98,38),file+" · "+(profile==null?"Профиль удалён":profile.Name),index==ruleIndex,enabled,rule.Executable);
    v.Label((index+1).ToString("00"),v.R(12,y,36,38));
    v.Label(file,v.R(58,y,v.W*.5f-72,38),14,true);
    v.Label(profile==null?"Профиль удалён":profile.Name,v.R(v.W*.5f,y,v.W*.5f-109,38),13,false,Palette.Text);
    v.Toggle("pref-rule-on:"+index,"",v.R(v.W-92,y,78,38),!rule.Disabled,enabled);
    v.Nodes.Last().Name="Автозапуск для "+file;
   }
   float b=v.H-144;
   v.Button("pref-rule-add","+ Добавить",v.R(0,b,130,36),enabled && settings.Profiles.Count>0 && rules.Count<64);
   v.Button("pref-rule-profile","Профиль",v.R(137,b,114,36),enabled && selected);
   v.Button("pref-rule-up","Выше",v.R(258,b,71,36),enabled && selected && ruleIndex>0,false,"Повысить приоритет");
   v.Button("pref-rule-down","Ниже",v.R(336,b,71,36),enabled && selected && ruleIndex<rules.Count-1,false,"Понизить приоритет");
   v.Button("pref-rule-delete","Удалить",v.R(414,b,99,36),enabled && selected);Pager(v,b);
   v.Notice("При совпадении действует первое включённое правило. Используется последний выбранный сервер профиля. Ручная остановка действует до закрытия приложений.",b+44,73);
   v.Label("Изменения сохраняются сразу",v.R(0,v.H-25,v.W,24),12);
  }
  void ModifyRules(Action<List<ApplicationRule>> change) {
   var copy=ApplicationRule.Copy(settings.AppRules);change(copy);
   settings.AppRules=copy;
   if(!settings.AutomationEnabled || copy.All(r=>r.Disabled)) appControl.Manual();
   Save();UpdateControls();
  }
  void ChooseRule(bool add) {
   string path;
   if(add) {
    using(var picker=new OpenFileDialog{Filter="Приложение Windows|*.exe",CheckFileExists=true,RestoreDirectory=true}) {
     if(picker.ShowDialog(this)!=DialogResult.OK) return;
     path=NetworkPolicy.NormalizePath(picker.FileName);
    }
   } else path=settings.AppRules[ruleIndex].Executable;
   var prior=settings.AppRules;var profiles=settings.Profiles.ToArray();
   ShowChoices(add?"pref-rule-add":"pref-rule-profile",profiles.Select(p=>p.Name).ToArray(),i=> {
    if(settings.AppRules!=prior || !settings.Profiles.Contains(profiles[i])) return;
    ModifyRules(copy=>{
     int index=copy.FindIndex(r=>string.Equals(r.Executable,path,StringComparison.OrdinalIgnoreCase));
     if(index>=0) copy[index].Profile=profiles[i].Id;
     else {
      if(copy.Count==0) settings.AutomationEnabled=true;
      copy.Add(new ApplicationRule{Executable=path,Profile=profiles[i].Id});index=copy.Count-1;
     }
     ruleIndex=index;listTop=index;
    });
   });
  }
  void SpeedPage(Sheet v,bool enabled) {
   bool running=speedCancel!=null;
   bool ready=enabled && !running && !initializing && !details.NetworkSessionActive && !details.Leftover && !sleeping && !toolsOpen;
   var tested=speedServer!=null && settings.Servers.Contains(speedServer)?speedServer:Selected();
   v.Label("Cloudflare Speed Test  ·  speed.cloudflare.com",v.R(0,0,v.W,24),13,true);
   v.Button("pref-server",tested==null?"Выбрать сервер":Dashboard.ServerTitle(tested)+"  ▾",v.R(0,32,v.W-304,38),ready && settings.Servers.Count>0);
   v.Button("pref-limit",trafficLimit+" МиБ ▾",v.R(v.W-296,32,115,38),ready);
   v.Button("pref-run",running?"Отменить":"Начать тест",v.R(v.W-173,32,173,38),running || ready && tested!=null,true);
   string identity=tested==null || measurements.Count==0?null:settings.ActiveProfile+"/"+tested.CheckKey();
   var sample=historyFirst>=0 && historyFirst<measurements.Count?measurements[historyFirst]:
    measurements.FirstOrDefault(m=>identity!=null && m.Identity==identity && m.Limit==trafficLimit);
   string[] titles={"Загрузка","Отдача","Под нагрузкой"};
   string[] values=sample==null?new[]{"—","—","—"}:new[]{sample.Down.ToString("0.00")+" Мбит/с",sample.Up.ToString("0.00")+" Мбит/с",sample.Loaded.HasValue?sample.Loaded+" мс":"—"};
   float w=(v.W-20)/3;
   for(int i=0;i<3;i++) {
    var r=v.R(i*(w+10),84,w,85);
    if(v.G!=null) NetworkSettingsView.Section(v.G,r,titles[i]);
    v.Label(values[i],v.R(i*(w+10)+14,123,w-20,31),17,true);
    v.Define("metric-"+i,titles[i]+" "+values[i],r,true,AccessibleRole.StaticText);
   }
   string status=details.NetworkSessionActive?"Отключите VPN вручную перед тестом.":details.Leftover?"Сначала проверьте состояние Kill Switch.":tested==null?"Выберите профиль с серверами.":speedMessage;
   if(status=="" && historySecond>=0 && historySecond<measurements.Count && sample!=null)
    status=sample.Limit!=measurements[historySecond].Limit?"Для сравнения выберите одинаковый лимит.":sample.Comparison(measurements[historySecond]).Replace("К предыдущему тесту","Первый минус второй");
   if(status=="" && historyFirst>=0 && sample!=null) status="Выбранный замер · "+sample.Label+" · "+sample.Limit+" МиБ";
   v.Notice(status==""?"Прокси выбранного сервера. Лимит относится к полезным данным. Заголовки и шифрование увеличивают расход трафика.":status,176,53);
   v.Label(measurements.Count<2?"История за запуск":"История за запуск  ·  Выберите две строки",v.R(0,233,v.W-96,35),14,true);
   Pager(v,233);
   int count=Rows(v,measurements.Count,279,v.H-34,40);
   if(count==0) v.Empty(6,running?"Выполняется замер":"Измерений пока нет",running?"Здесь появится результат измерения.":"Выберите сервер и лимит трафика. Для сравнения нужны два измерения.",276,v.H-37);
   for(int i=0;i<count;i++) {
    int index=listTop+i;var m=measurements[index];float y=279+i*40;
    v.Row("pref-measure:"+index,v.R(0,y,v.W-11,36),m.Label,index==historyFirst || index==historySecond,!running);
    v.Label((index==historyFirst?"1":index==historySecond?"2":" " )+"  "+m.Time.ToString("HH:mm:ss"),v.R(8,y,110,36),12,true);
    v.Label(m.Label,v.R(120,y,v.W-426,36),12,false,Palette.Text);
    v.Label(m.Limit+" МиБ    ↓ "+m.Down.ToString("0.0")+"    ↑ "+m.Up.ToString("0.0")+"    "+(m.Loaded.HasValue?m.Loaded+" мс":"—"),v.R(v.W-296,y,286,36),12);
   }
   v.Label("Скорость в Мбит/с. Прочерк означает отсутствие замера.",v.R(0,v.H-29,v.W,24),12);
  }
  async Task RunMeasurement() {
   if(speedCancel!=null) {speedCancel.Cancel();return;}
   if(connection!=null || busy || toolsOpen || initializing || details.Leftover || sleeping || !storageReady) return;
   var server=speedServer!=null && settings.Servers.Contains(speedServer)?speedServer:Selected();
   if(server==null) return;
   int limit=trafficLimit;var token=speedCancel=new CancellationTokenSource();
   string label=ProfileStore.Current(settings).Name+" / "+Dashboard.ServerTitle(server);
   busy=toolsOpen=true;speedMessage="Измеряем скорость через выбранный сервер…";UpdateControls();
   try {
    speedTask=Task.Run(()=>SpeedTest.Run(server,limit,token.Token));
    var result=await speedTask;
    token.Token.ThrowIfCancellationRequested();
    result.Identity=settings.ActiveProfile+"/"+server.CheckKey();result.Label=label;measurements.Insert(0,result);if(measurements.Count>50) measurements.RemoveAt(50);
    listTop=0;historyFirst=0;historySecond=-1;speedMessage="Измерение завершено · "+label;
   } catch {speedMessage=token.IsCancellationRequested?"Измерение отменено.":"Не удалось измерить скорость. Проверьте сервер и доступ к Cloudflare.";}
   finally {token.Dispose();speedCancel=null;speedTask=null;busy=toolsOpen=false;if(!closing && !IsDisposed) UpdateControls();}
  }
  bool verifyingBackup;
  internal static string VerifyCopy(string path) {
   try {
    var date=File.GetLastWriteTimeUtc(path);
    Storage.ReadVerified(path);
    if(date!=File.GetLastWriteTimeUtc(path)) return "Файл изменился. Повторите проверку";
    return "Проверена · "+date.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss");
   } catch(SafeException) { return "Не удалось прочитать копию"; }
  }
  async Task CheckBackup() {
   if(transient || verifyingBackup) return;
   verifyingBackup=true;backupState="Проверяем…";Invalidate();
   try {backupState=await Task.Run(()=>VerifyCopy(Storage.Backup(settingsPath)));}
   catch {backupState="Не удалось проверить";}
   finally {verifyingBackup=false;if(!closing && !IsDisposed) Invalidate();}
  }
  static string FileDate(string file) {return File.Exists(file)?File.GetLastWriteTime(file).ToString("dd.MM.yyyy HH:mm:ss"):"Нет файла";}
  async void ReadInstallationStatus() {
   if(transient) return;
   try {
    savedState=FileDate(settingsPath);backupState=FileDate(Storage.Backup(settingsPath));
    if(installed) serviceState=await Task.Run(delegate {
     using(var service=new ServiceController(VpnService.Name)) {
      var status=service.Status;
      return status==ServiceControllerStatus.Running?"Работает":status==ServiceControllerStatus.Stopped?"Остановлена":"Меняет состояние";
     }
    });
   } catch { serviceState="Не удалось проверить"; }
   if(!IsDisposed && !closing) Invalidate();
  }
  void AboutPage(Sheet v) {
   v.Section("doomraVPN  1.06",0,200);
   v.Line("Выпуск",installed?"Установленная версия":"Portable",40);
   v.Line("Служба Windows",installed?serviceState:"Не требуется для portable",75);
   v.Line("sing-box",Configuration.CoreVersion,110);v.Line("Xray",XrayBridge.Version,145);
   v.Section("Защищённые настройки",214,155);
   v.Line("Основной файл",savedState,255);
   v.Line("Резервная копия",backupState,289);
   v.Label("Windows DPAPI · текущий пользователь",v.R(18,328,v.W-36,27),12);
   v.Button("pref-license","Лицензии",v.R(0,390,147,39));
   v.Button("pref-status","Обновить сведения",v.R(157,390,210,39),!verifyingBackup);
   v.Button("pref-verify","Проверить копию",v.R(377,390,213,39),!verifyingBackup);
  }
 }
}
