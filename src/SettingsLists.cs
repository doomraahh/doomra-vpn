using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Luna {
 public sealed partial class MainForm {
  readonly Dictionary<string,Icon> routeIcons=new Dictionary<string,Icon>(StringComparer.OrdinalIgnoreCase);
  async void LoadRouteIcon(string path) {
   if(transient || routeIcons.ContainsKey(path) || routeIcons.Count>=128 || path.StartsWith(@"\") || path.Length<3) return;
   routeIcons[path]=null;
   var icon=await Task.Run(delegate {
    try {
     if(new DriveInfo(path.Substring(0,3)).DriveType==DriveType.Fixed && File.Exists(path)) return Icon.ExtractAssociatedIcon(path);
    } catch(Exception) { /* A missing shell icon cannot prevent rule editing. */ }
    return null;
   });
   if(icon==null) return;
   if(IsDisposed || closing || !routeIcons.ContainsKey(path)) {icon.Dispose();return;}
   routeIcons[path]=icon;Invalidate();
  }
  void ReleaseRouteIcons() {
   foreach(var icon in routeIcons.Values) if(icon!=null) icon.Dispose();
   routeIcons.Clear();
  }
  void ScrollPage(int delta) {
   listTop=Math.Max(0,Math.Min(listMax,listTop+delta));Invalidate();NotifyAccess();
  }
  int Rows(Sheet v,int count,float top,float bottom,int pitch) {
   int size=Math.Max(1,(int)((bottom-top)/pitch));
   listMax=Math.Max(0,count-size);listTop=Math.Min(listTop,listMax);
   if(v.G!=null && listMax>0) {
    float h=bottom-top,bar=Math.Max(18,h*size/count);
    Dashboard.Fill(v.G,v.R(v.W-4,top,4,h),Palette.Input,2);
    Dashboard.Fill(v.G,v.R(v.W-4,top+(h-bar)*listTop/listMax,4,bar),Palette.Muted,2);
   }
   return Math.Min(count-listTop,size);
  }
  void Pager(Sheet v,float y) {
   if(listMax==0) return;
   v.Button("pref-prev","↑",v.R(v.W-86,y,38,36),listTop>0,false,"Предыдущие строки");
   v.Button("pref-next","↓",v.R(v.W-42,y,38,36),listTop<listMax,false,"Следующие строки");
  }
  void RoutingPage(Sheet v,bool enabled) {
   var p=settings.Network;
   float half=(v.W-8)/2;
   for(int i=0;i<5;i++) {
    var r=i==0?v.R(0,0,v.W,32):v.R((i-1)%2*(half+8),37+(i-1)/2*37,half,32);
    string id=RouteActions[i];bool on=RouteId==id;
    v.Define(id,RouteTitles[i],r,enabled,AccessibleRole.RadioButton,on);
    if(v.G!=null) NetworkSettingsView.RouteOption(v.G,r,RouteTitles[i],on,enabled,v.Hot==id,v.Focus==FocusId(id));
   }
   string hint=p.NeedsSelection?p.SelectionHint+" для подключения.":p.Mode=="all"?"Через VPN идёт весь трафик. Оба списка сохранены.":
    p.ByDomain?(p.Mode=="include"?"Через VPN идут сайты из списка и их поддомены.":"Сайты из списка и их поддомены идут напрямую."):
     (p.Mode=="include"?"Остальные приложения идут напрямую. Используется общий DNS Windows.":"Приложения из списка выходят в интернет напрямую.");
   v.Notice(hint,107,38,p.NeedsSelection);
   v.Button("split-apps","Приложения",v.R(0,147,127,33),true,!browseSites,"Показать список приложений");
   v.Button("split-sites","Сайты",v.R(134,147,81,33),true,browseSites,"Показать список сайтов");
   v.Button("pref-find",routeQuery==""?"Поиск…":routeQuery,v.R(223,147,v.W-334,33),true,false,"Поиск по названию или пути");
   v.Button("pref-sort",sortRoutes?"А → Я":"Порядок",v.R(v.W-103,147,103,33),true,sortRoutes,"Сортировать по названию");
   var entries=BrowseEntries;
   IEnumerable<int> visible=Enumerable.Range(0,entries.Count).Where(i=>entries[i].IndexOf(routeQuery,StringComparison.OrdinalIgnoreCase)>=0);
   if(sortRoutes) visible=visible.OrderBy(i=>Path.GetFileName(entries[i]),StringComparer.CurrentCultureIgnoreCase);
   var indices=visible.ToArray();
   float bottom=v.H-(details.PolicyChanged?85:0)-37;
   int count=Rows(v,indices.Length,188,bottom-4,38);
   if(count==0) v.Empty(2,routeQuery!=""?"Совпадений нет":browseSites?"Список сайтов пуст":"Список приложений пуст",
    routeQuery!=""?"Измените запрос или очистите поле поиска.":browseSites?"Нажмите «Добавить сайты» и введите домены.":"Нажмите «Добавить приложение» и выберите программу.",190,bottom-10);
   for(int i=0;i<count;i++) {
    int index=indices[listTop+i];string entry=entries[index],id="pref-mark:"+index;
    float y=188+38*i;var r=v.R(0,y,v.W-52,34);bool marked=selectedRoutes.Contains(entry);
    v.Row(id,r,entry,marked,enabled,entry);
    if(v.G!=null) {
     Dashboard.Line(v.G,v.R(10,y+9,16,16),Palette.Muted,4);
     if(marked) Dashboard.Icon(v.G,v.R(11,y+9,14,16),"tick",Palette.Text);
     if(browseSites) v.Label(entry,v.R(38,y,r.Width-48,34),14,true);
     else {
      LoadRouteIcon(entry);
      Icon icon;
      if(routeIcons.TryGetValue(entry,out icon) && icon!=null) v.G.DrawIcon(icon,Rectangle.Round(v.R(34,y+8,18,18)));
      else {Dashboard.Line(v.G,v.R(35,y+10,16,14),Palette.Muted,3);Dashboard.Fill(v.G,v.R(35,y+13,16,1),Palette.Muted,0.5f);}
      v.Label(Path.GetFileName(entry),v.R(62,y,172,34),13,true);
      v.Label(Path.GetDirectoryName(entry),v.R(238,y,r.Width-246,34),12);
     }
    }
    var remove=v.R(v.W-48,y,36,34);string action="app-remove:"+index;
    v.Define(action,"Удалить "+Path.GetFileName(entry),remove,enabled);
    if(v.G!=null) Dashboard.Icon(v.G,remove,"trash",v.Hot==action?Palette.Text:Palette.Muted);
    v.Ring(action,remove);
   }
   v.Button("app-add",browseSites?"+ Добавить сайты":"+ Добавить приложение",v.R(0,bottom,215,36),enabled && entries.Count<64);
   v.Button("pref-remove","Удалить ("+selectedRoutes.Count+")",v.R(223,bottom,155,36),enabled && selectedRoutes.Count>0);
   v.Label(entries.Count+" / 64",v.R(392,bottom,90,36));
   Pager(v,bottom);
   PolicyFooter(v);
  }
  void SubscriptionPage(Sheet v,bool enabled) {
   var profiles=settings.Profiles.Where(p=>!string.IsNullOrEmpty(p.Subscription)).ToList();
   v.Toggle("pref-alerts","Напоминать за 7, 3 и 1 день",v.R(0,0,v.W-220,37),settings.ExpiryAlerts,enabled);
   v.Button("pref-update-all","Обновить все",v.R(v.W-210,0,210,37),enabled && profiles.Count>0);
   int count=Rows(v,profiles.Count,51,v.H-77,151);
   if(count==0) v.Empty(4,"Нет HTTPS-подписок","Добавьте ссылку через кнопку профиля над поиском серверов. Локальные профили обновляются через импорт.",52,v.H-88);
   for(int i=0;i<count;i++) {
    var p=profiles[i+listTop]; int index=settings.Profiles.IndexOf(p);
    float y=51+i*151;
    var info=p.Info;int? days=SubscriptionStatus.Days(info,DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    var card=v.R(0,y,v.W-12,142);
    if(v.G!=null) {
     Dashboard.Fill(v.G,card,Palette.SurfaceBottom,12);Dashboard.Line(v.G,card,Palette.Border,12);
    }
    bool current=p.Id==settings.ActiveProfile;
    if(v.G!=null && current) Dashboard.Fill(v.G,v.R(14,y+14,8,8),Palette.Text,4);
    v.Label(p.Name,v.R(current?30:14,y+5,v.W-(current?318:302),27),15,true);
    v.Label(SubscriptionStatus.Duration(days)+" · "+MetricText.Expiry(info),v.R(v.W-277,y+5,257,27),13,true,days<=7?Palette.Checking:Palette.Text);
    v.Label("Трафик  "+MetricText.Usage(info),v.R(14,y+33,v.W-320,24));
    v.Label(MetricText.Updated(info),v.R(v.W-277,y+33,258,24),12);
    if(v.G!=null && info!=null && info.Total>0 && info.Used.HasValue) {
     var bar=v.R(14,y+62,v.W-42,4);Dashboard.Fill(v.G,bar,Palette.Border,2);
     bar.Width*=(float)Math.Min(1,info.Used.Value/(double)info.Total.Value);
     if(bar.Width>=4) Dashboard.Fill(v.G,bar,Palette.Text,2);
    }
    string error;refreshIssues.TryGetValue(p.Id,out error);
    if(startupProfile==p.Id) error="Проверяем подписку при запуске…";
    string stateText=error??("Доступно · "+SubscriptionStatus.Remaining(info));
    var statusLine=v.R(14,y+69,v.W-48,25);
    v.Label(stateText,statusLine,12,false,error==null?Palette.Muted:Palette.Checking);
    v.Define("subscription-status-"+index,(current?"Выбранный профиль. ":"")+p.Name+". "+stateText,statusLine,true,AccessibleRole.StaticText);
    v.Toggle("pref-hwid:"+index,"Передавать HWID",v.R(12,y+97,v.W-304,34),p.SendDeviceId==true,enabled);
    v.Button("pref-update:"+index,"Обновить",v.R(v.W-282,y+97,125,34),enabled);
    v.Button("pref-edit:"+index,"Изменить",v.R(v.W-150,y+97,124,34),enabled);
   }
   string hint=settings.TrayNotifications?"Только выбранный профиль. Запрос возможен до подключения VPN.":"Уведомления отключены в разделе «Общие».";
   if(!settings.CheckOnLaunch && settings.TrayNotifications) hint="Автопроверка отключена. Подписки можно обновить вручную.";
   if(count>0) hint=(listTop+1)+"–"+(listTop+count)+" из "+profiles.Count+"   ·   "+hint;
   v.Notice(pageMessage==""?hint:pageMessage,v.H-77,36);
   v.Toggle("pref-startup-check","Проверять при запуске",v.R(0,v.H-36,v.W-288,36),settings.CheckOnLaunch,enabled);
   v.Button("pref-disclosure","Зачем нужен HWID?",v.R(v.W-280,v.H-36,184,36));
   Pager(v,v.H-36);
  }
  readonly Dictionary<string,string> refreshIssues=new Dictionary<string,string>();
  async Task UpdateSubscriptions(string only) {
   if(busy || !storageReady || toolsOpen || closing) return;
   var ids=settings.Profiles.Where(p=>p.Subscription!="" && (only==null || only==p.Id)).Select(p=>p.Id).ToArray();
   toolsOpen=true;int done=0,failed=0;
   try {
    foreach(var id in ids) {
     if(closing || IsDisposed) return;
     var p=settings.Profiles.FirstOrDefault(x=>x.Id==id); if(p==null) continue;
     pageMessage="Обновление "+(++done)+" из "+ids.Length+"…";Invalidate();
     try {
      await RefreshSubscription(id,p.Name,p.Subscription,Subscriptions.DownloadDetails,ConfirmMissingServer,null,true);
      if(refreshDeclined) refreshIssues[id]="Обновление отменено. Прежний список сохранён.";
      else refreshIssues.Remove(id);
     } catch(Exception error) {
      failed++;refreshIssues[id]=error is SafeException?error.Message.Split('\r','\n')[0]:"Не удалось обновить подписку.";
     }
    }
    pageMessage="Обработано "+done+". Ошибок "+failed+".";nextAlert=0;
   } finally {toolsOpen=false;if(!closing && !IsDisposed) UpdateControls();}
  }
 }
}
