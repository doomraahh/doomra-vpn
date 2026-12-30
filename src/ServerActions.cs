using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
namespace Luna {
 public sealed partial class MainForm {
  readonly SessionEvidence sessionEvidence=new SessionEvidence();
  Dictionary<Server,SavedServerCheck> quality=new Dictionary<Server,SavedServerCheck>();
  bool choosingServer;
  bool CanCheck { get {return connection==null && !busy && !closing && !initializing && !toolsOpen &&
   !details.Leftover && !sleeping && storageReady && settings.Servers.Count>0;} }
  SavedServerCheck EvidenceFor(SubscriptionProfile profile,Server server) {
   SavedServerCheck saved;
   if(quality.TryGetValue(server,out saved)) return saved;
   var key=server.CheckKey();
   if(!profile.Checks.TryGetValue(key,out saved) || saved==null) profile.Checks[key]=saved=new SavedServerCheck();
   quality[server]=saved;return saved;
  }
  void ObserveServer(string category,DateTime time) {
   var outcome=sessionEvidence.Observe(category);
   var profile=ProfileStore.Current(settings);var server=Selected();
   if(outcome==SessionOutcome.None || profile==null || server==null) return;
   EvidenceFor(profile,server).Record(outcome,new DateTimeOffset(time).ToUnixTimeSeconds());
   settingsDirty=true;
  }
  internal static void RestoreUnfinished(IEnumerable<Server> batch,Dictionary<Server,ServerCheckResult> previous,
       Dictionary<Server,ServerCheckResult> current) {
   foreach(var server in batch) {
    ServerCheckResult result;
    if(!current.TryGetValue(server,out result) || result.CheckedAt.HasValue) continue;
    if(previous.TryGetValue(server,out result)) current[server]=result;
    else current.Remove(server);
   }
  }
  bool RowMenu(Point point) {
   if(dropdown || Panel.Overlay || Panel.Compact || details.SettingsPage || !check.Enabled) return false;
   var logical=Logical(point);var list=LayoutNow.List;
   if(!list.Contains(logical)) return false;
   int offset=(int)(logical.Y-list.Top+servers.Scroll),index=offset/DashboardList.RowPitch;
   if(index<0 || index>=servers.Items.Count || offset%DashboardList.RowPitch>=DashboardList.RowHeight) return false;
   FocusAction("list",false);servers.MoveCursor(index);
   OpenCheckMenu(servers.Items[index],point);return true;
  }
  void OpenCheckMenu(Server target,Point? point) {
   if(checkCancel!=null) {checkCancel.Cancel();return;}
   if(!check.Enabled || choosingServer) return;
   if(sortMenu!=null) sortMenu.Dispose();
   var menu=sortMenu=NewMenu();
   var source=settings.Servers;
   var recommend=new ToolStripMenuItem("Рекомендуемый сервер…");
   recommend.Click+=delegate { if(source==settings.Servers) RecommendServer(); };
   menu.Items.Add(recommend);
   SavedServerCheck record;
   if(target!=null && quality.TryGetValue(target,out record)) {
    var history=new ToolStripMenuItem("История проверок…");
    history.Click+=delegate {
     var lines=record.Results().Select(row=>row.TimeLabel+"   "+row.Text+(row.LatencyMilliseconds.HasValue?" · "+row.LatencyLabel:"")).ToList();
     if(lines.Count==0) lines.Add("Проверок через прокси пока нет.");
     NoticeDialog.Info(this,"Проверки через прокси",Dashboard.ServerTitle(target)+"\r\n\r\n"+string.Join("\r\n",lines));
    };
    menu.Items.Add(history);
   }
   menu.Items.Add(new ToolStripSeparator());
   if(connection!=null) menu.Items.Add(new ToolStripMenuItem("Для проверки отключите VPN") {Enabled=false});
   if(details.Leftover) menu.Items.Add(new ToolStripMenuItem("Сначала проверьте Kill Switch") {Enabled=false});
   string[] labels={point.HasValue?"Проверить этот сервер":"Проверить выбранный сервер","Только избранные","После фильтрации","Весь профиль","Повторить недоступные"};
   foreach(CheckScope mode in Enum.GetValues(typeof(CheckScope))) {
    var scope=mode;
    int count=servers.Targets(scope,target).Count;
    var item=new ToolStripMenuItem(labels[(int)scope]+"  ·  "+count) { Enabled=CanCheck && count>0 };
    item.Click+=async delegate {
     if(source==settings.Servers && CanCheck) await CheckGroup(scope,target);
    };
    menu.Items.Add(item);
   }
   var r=LayoutNow.Check;
   menu.Show(this,point??new Point((int)(r.Right*scale),(int)((r.Bottom+4)*scale)),ToolStripDropDownDirection.BelowLeft);
  }
  async void RecommendServer() {
   if(choosingServer || busy || closing) return;
   choosingServer=true;
   var source=settings.Servers;var owner=connection;
   try {
    var input=source.ToArray();
    var records=new Dictionary<Server,SavedServerCheck>(quality.Count);
    foreach(var item in quality) records.Add(item.Key,item.Value.Copy());
    var now=DateTimeOffset.UtcNow;
    var result=await Task.Run(()=>Recommendation.Pick(input,records,now));
    if(closing || IsDisposed || source!=settings.Servers || owner!=connection || busy) return;
    const string title="Рекомендуемый сервер";
    if(result==null) {
     if(!input.Any(s=>!ServerNames.IsAutoSelection(s))) {
      NoticeDialog.Info(this,title,"В профиле нет отдельных серверов для сравнения. Вариант «Автовыбор» задаёт провайдер.");return;
     }
     if(!CanCheck) { NoticeDialog.Info(this,title,"Недостаточно свежих замеров. Проверьте профиль после отключения VPN.");return; }
     if(NoticeDialog.Confirm(this,title,"Недостаточно свежих результатов за 15 минут. Проверить весь профиль?","Проверить") &&
      source==settings.Servers && CanCheck) await CheckAll();
     return;
    }
    string message=Dashboard.ServerTitle(result.Server)+"\r\n\r\n"+result.Evidence+
     "\r\n\r\nСначала сравниваем обрывы и успешность, затем задержку. Автовыбор провайдера исключён.";
    if(result.Server==Selected() || !servers.CanChoose) {
     NoticeDialog.Info(this,title,message+(result.Server==Selected()?"\r\nЭтот сервер уже выбран.":""));return;
    }
    message+=connection==null?"\r\n\r\nВыбрать сервер без подключения?":"\r\n\r\nПереключить работающий VPN на этот сервер?";
    if(!NoticeDialog.Confirm(this,title,message,connection==null?"Выбрать":"Переключить")) return;
    if(closing || busy || source!=settings.Servers || connection!=owner || !servers.CanChoose ||
       DateTimeOffset.UtcNow-result.CheckedAt>=TimeSpan.FromMinutes(15)) return;
    if(!servers.Items.Contains(result.Server)) {
     EndSearch(); servers.Query=""; servers.FavoritesOnly=servers.AvailableOnly=false; RefreshRows(false);
    }
    servers.Choose(servers.Items.IndexOf(result.Server)); servers.RevealSelection(); Invalidate();
   } catch { if(!closing && !IsDisposed) Error("Не удалось сравнить результаты серверов."); }
   finally {choosingServer=false;}
  }
 }
}
