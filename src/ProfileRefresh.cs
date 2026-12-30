using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Luna {
 public sealed partial class MainForm {
  Task<bool> profileWrite;
  bool downloading,refreshDeclined;

  bool ConfirmMissingServer() {
   string message="Выбранного сервера больше нет в подписке или изменились его параметры. ";
   if(connection!=null) message+="Если применить список, VPN отключится. ";
   message+="Применить обновление и выбрать другой сервер вручную?";
   return NoticeDialog.Confirm(this,"Обновление подписки",message,"Обновить",true);
  }

  async Task DownloadProfile(string targetId,string name,string address,bool? choice=null) {
   try { await RefreshSubscription(targetId,name,address,Subscriptions.DownloadDetails,ConfirmMissingServer,choice); }
   catch(SafeException e) { if(!closing) Error(e.Message); }
   catch { if(!closing) Error("Не удалось обновить подписку. Прежние профили сохранены."); }
  }

  internal async Task RefreshSubscription(string targetId,string name,string address,
    Func<string,string,string,Task<SubscriptionDownload>> fetch,Func<bool> confirmMissing,bool? choice=null,bool keepActive=false) {
   if(busy || closing) return;
   if(!storageReady) throw new SafeException("Сначала восстановите защищённые настройки.");
   var target=settings.Profiles.FirstOrDefault(p=>p.Id==targetId);
   if(targetId!=null && target==null) throw new SafeException("Профиль не найден.");
   bool send=choice??(target!=null && target.Subscription==address && target.SendDeviceId==true);
   refreshDeclined=false;HideSubscription(); busy=downloading=true; add.Text="Загрузка…"; UpdateControls();
   try {
    if(startupCancel!=null) {CancelStartupCheck();await startupWork;if(closing || IsDisposed) return;}
    if(send) {
     Storage.EnsureDeviceId(settings);
     if(!await SaveDurablyAsync()) throw new SafeException("Подписка не запрошена. Не удалось сохранить ID установки.");
    }
    if(closing) return;
    var download=await fetch(address,"Happ",send?settings.DeviceId:"");
    if(closing) return;
    var result=await Task.Run(()=>Subscriptions.Parse(download.Body));
    if(closing) return;
    if(result.Servers.Count==0) throw new SafeException("Поддерживаемые серверы не найдены.\r\n"+string.Join("\r\n",result.Errors.Take(4)));
    if(keepActive && targetId!=null && targetId!=settings.ActiveProfile) {
     // Refresh only this inactive profile. Do not replace the live server object graph.
     var candidate=Storage.Snapshot(settings);var current=candidate.ActiveProfile;
     await Task.Run(()=>ProfileStore.Upsert(candidate,targetId,name,address,download.Info,result.Servers));
     ProfileStore.Current(candidate).SendDeviceId=send;
     ProfileStore.Switch(candidate,current);
     if(closing) return;
     profileWrite=transient?Task.FromResult(true):settingsWriter.Queue(candidate);
     try {
      if(!await profileWrite) throw new SafeException("Обновление не записано. Проверьте доступ к файлу настроек.");
      settings.Profiles[settings.Profiles.IndexOf(target)]=candidate.Profiles.Single(p=>p.Id==targetId);
     } finally { profileWrite=null; }
    } else await CommitProfile(targetId,name,address,download.Info,result.Servers,"",confirmMissing,send);
    if(targetId!=null && !refreshDeclined) refreshIssues.Remove(targetId);
   } finally {
    busy=downloading=false; add.Text="Профили";
    if(!closing) UpdateControls();
   }
  }

  async Task CommitImport(string targetId,string name,List<Server> imported,string directUrl) {
   busy=true; UpdateControls();
   try { await CommitProfile(targetId,name,"",null,imported,directUrl,null); }
   finally { busy=false; if(!closing) UpdateControls(); }
  }

  async Task CommitProfile(string id,string name,string url,SubscriptionInfo info,List<Server> imported,
    string directUrl,Func<bool> confirmMissing,bool send=false,bool startup=false) {
   if(!storageReady) throw new SafeException("Профиль не изменён. Сначала восстановите защищённые настройки.");
   bool refresh=confirmMissing!=null && id==settings.ActiveProfile && url==settings.Subscription;
   bool hadSelection=Selected()!=null;
   var candidate=Storage.Snapshot(settings);
   var restored=new Dictionary<Server,ServerCheckResult>();
   var favorites=new List<Server>();
   var evidence=new Dictionary<Server,SavedServerCheck>();
   // Keep the live list, its selection, and the meter untouched until the protected file is durable.
   Func<bool> prepare=()=>ProfileStore.Upsert(candidate,id,name,url,info,imported,directUrl,
    url.Length==0 && directUrl.Length==0,restored,favorites,evidence);
   bool matched=transient?prepare():await Task.Run(prepare);
   if(closing) return;
   ProfileStore.Current(candidate).SendDeviceId=send;
   if(startup && (!refresh || (hadSelection && !matched) || connection!=null && !matched || dropdown ||
      startupCancel==null || startupCancel.IsCancellationRequested)) {refreshDeclined=true;return;}
   if(refresh && hadSelection && !matched && !confirmMissing()) {refreshDeclined=true;return;}
   if(closing) return;
   bool keepSession=refresh && matched;
   profileWrite=transient?Task.FromResult(true):settingsWriter.Queue(candidate);
   try {
    if(!await profileWrite) {
     if(settingsWriter!=null && settingsWriter.TooLarge) throw new ProfileSizeException();
     throw new SafeException("Профиль не изменён. Не удалось записать защищённые настройки. Проверьте доступ к диску.");
    }
    ProfileStore.AdoptProfiles(settings,candidate); settingsDirty=storageSaveFailed=false;
   } finally { profileWrite=null; }
   if(closing) return;
   if(!keepSession && !startup) {
    await Disconnect();
    if(closing) return;
    ResetSession();
   }
   quality=evidence;
   checks.Clear();
   foreach(var item in restored) checks.Add(item.Key,item.Value);
   HideSubscription(); scrollTimer.Stop();
   BindBrowser(!refresh,favorites);
   log.Add(keepSession && connection!=null?"Подписка обновлена без смены сервера.":"Профиль сохранён.");
   UpdateControls(); NotifyAccess();
  }
 }
}
