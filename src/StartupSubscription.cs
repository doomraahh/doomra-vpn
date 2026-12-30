using System;
using System.Threading;
using System.Threading.Tasks;

namespace Luna {
 public sealed partial class MainForm {
  bool startupChecked;
  CancellationTokenSource startupCancel;
  Task startupWork;
  string startupProfile="";
  void CancelStartupCheck() {
   if(startupCancel!=null) startupCancel.Cancel();
  }
  internal Task CheckStartupSubscription(Func<string,string,string,CancellationToken,Task<SubscriptionDownload>> fetch) {
   if(startupChecked) return startupWork??Task.FromResult(0);
   startupChecked=true;
   var p=ProfileStore.Current(settings);
   Uri link;
   if(p==null || !settings.CheckOnLaunch || !storageReady || closing || IsDisposed || sleeping || details.Leftover ||
      busy || p.LocalImport || !string.IsNullOrEmpty(p.DirectUrl) ||
      !Uri.TryCreate(p.Subscription,UriKind.Absolute,out link) || link.Scheme!="https" || link.UserInfo!="" || link.Fragment!="")
    return Task.FromResult(0);
   startupProfile=p.Id;
   startupCancel=new CancellationTokenSource();
   UpdateControls();
   return startupWork=CheckOnLaunchAsync(p,fetch,startupCancel);
  }

  async Task CheckOnLaunchAsync(SubscriptionProfile profile,Func<string,string,string,CancellationToken,Task<SubscriptionDownload>> fetch,CancellationTokenSource stop) {
   string id=profile.Id,url=profile.Subscription;
   bool consent=profile.SendDeviceId==true;
   Func<bool> current=()=>!stop.IsCancellationRequested && !closing && !IsDisposed && !Disposing && storageReady &&
    !details.Leftover && !sleeping && settings.CheckOnLaunch && ProfileStore.Current(settings)==profile &&
    profile.Subscription==url && (profile.SendDeviceId==true)==consent;
   try {
    // Let the login handler start the saved tunnel without waiting for the provider.
    await Task.Yield();
    if(!current()) return;
    if(consent) {
     // Only an explicit refresh may provision an installation ID.
     if(!Storage.ValidDeviceId(settings.DeviceId)) {
      refreshIssues[id]=string.IsNullOrEmpty(settings.DeviceId)?"Нет ID установки. Обновите подписку вручную.":
       "ID установки повреждён. Проверьте настройку HWID.";
      return;
     }
     if(!await SaveDurablyAsync()) {
      if(current()) refreshIssues[id]="Проверка пропущена. Не удалось сохранить ID установки.";
      return;
     }
    }
    if(!current()) return;
    var download=await fetch(url,"Happ",consent?settings.DeviceId:"",stop.Token);
    if(!current()) return;
    var result=await Task.Run(()=>Subscriptions.Parse(download.Body),stop.Token);
    if(!current()) return;
    if(result.Servers.Count==0) {refreshIssues[id]="Ответ без доступных настроек. Сохранён прежний список.";return;}
    // An open editor, a manual test or another selection takes precedence.
    // Never close a user dialog or replace its data with a stale snapshot.
    if(dropdown || busy || toolsOpen || choosingServer || profileWrite!=null || applying!=null) {
     refreshIssues[id]="Список не изменён. Повторите обновление вручную.";return;
    }
    if(Selected()==null && settings.Servers.Count>0) {
     refreshIssues[id]="Сервер не выбран. Обновите список вручную.";return;
    }
    busy=downloading=true;
    try {
     UpdateControls();
     refreshDeclined=false;
     await CommitProfile(id,profile.Name,url,download.Info,result.Servers,"",()=>false,consent,true);
     if(refreshDeclined) refreshIssues[id]="Выбранный сервер изменился. Обновите список вручную.";
     else refreshIssues.Remove(id);
    } finally {busy=downloading=false;}
   } catch(Exception error) {
    if(current()) {
     var message=error is SafeException?error.Message:"";
     refreshIssues[id]=message.IndexOf("DNS",StringComparison.OrdinalIgnoreCase)>=0?"Ошибка DNS. Сохранена прежняя подписка.":
      message.IndexOf("TLS",StringComparison.OrdinalIgnoreCase)>=0?"Ошибка TLS. Сохранена прежняя подписка.":
      "Не удалось проверить подписку. Прежние данные сохранены.";
    }
   } finally {
    startupProfile="";startupCancel=null;stop.Dispose();nextAlert=0;
    if(!closing && !IsDisposed && !Disposing) {UpdateControls();Invalidate();}
   }
  }
 }
}
