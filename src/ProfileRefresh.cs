using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Luna {
 public sealed partial class MainForm {
  Task<bool> profileWrite;
  bool downloading;

  bool ConfirmMissingServer() {
   string message="Выбранного сервера больше нет в подписке или изменились его параметры. ";
   if(connection!=null) message+="Если применить список, VPN отключится. ";
   message+="Применить обновление и выбрать другой сервер вручную?";
   return MessageBox.Show(this,message,"Обновление подписки",MessageBoxButtons.YesNo,
    MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
  }

  async Task DownloadProfile(string targetId,string name,string address) {
   try { await RefreshSubscription(targetId,name,address,Subscriptions.DownloadDetails,ConfirmMissingServer); }
   catch(SafeException e) { if(!closing) Error(e.Message); }
   catch { if(!closing) Error("Не удалось обновить подписку. Прежние профили сохранены."); }
  }

  internal async Task RefreshSubscription(string targetId,string name,string address,
    Func<string,string,string,Task<SubscriptionDownload>> fetch,Func<bool> confirmMissing) {
   if(busy || closing) return;
   HideSubscription(); busy=downloading=true; add.Text="Загрузка…"; UpdateControls();
   try {
    Storage.EnsureDeviceId(settings);
    if(!await SaveDurablyAsync()) throw new SafeException("Подписка не запрошена. Не удалось сохранить ID установки.");
    if(closing) return;
    var download=await fetch(address,"Happ",settings.DeviceId);
    if(closing) return;
    var result=await Task.Run(()=>Subscriptions.Parse(download.Body));
    if(closing) return;
    if(result.Servers.Count==0) throw new SafeException("Поддерживаемые серверы не найдены.\r\n"+string.Join("\r\n",result.Errors.Take(4)));
    await CommitProfile(targetId,name,address,download.Info,result.Servers,"",confirmMissing);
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
    string directUrl,Func<bool> confirmMissing) {
   if(!storageReady) throw new SafeException("Профиль не изменён. Сначала восстановите защищённые настройки.");
   bool refresh=confirmMissing!=null && id==settings.ActiveProfile && url==settings.Subscription;
   bool hadSelection=Selected()!=null;
   var candidate=Storage.Snapshot(settings);
   var restored=new Dictionary<Server,ServerCheckResult>();
   var favorites=new List<Server>();
   // Keep the live list, its selection, and the meter untouched until the protected file is durable.
   Func<bool> prepare=()=>ProfileStore.Upsert(candidate,id,name,url,info,imported,directUrl,
    url.Length==0 && directUrl.Length==0,restored,favorites);
   bool matched=transient?prepare():await Task.Run(prepare);
   if(closing) return;
   if(refresh && hadSelection && !matched && !confirmMissing()) return;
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
   if(!keepSession) {
    await Disconnect();
    if(closing) return;
    ResetSession();
   }
   checks.Clear();
   foreach(var item in restored) checks.Add(item.Key,item.Value);
   HideSubscription(); scrollTimer.Stop();
   BindBrowser(!refresh,favorites);
   log.Add(keepSession && connection!=null?"Подписка обновлена без смены сервера.":"Профиль сохранён.");
   UpdateControls(); NotifyAccess();
  }
 }
}
