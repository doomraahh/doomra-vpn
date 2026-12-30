using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
namespace Luna {
 internal static class SubscriptionStatus {
  internal static int? Days(SubscriptionInfo info,long now) {
   if(info==null || !info.Expire.HasValue || info.Expire<=0 || info.Expire>253402300799L) return null;
   long seconds=info.Expire.Value-now;
   return seconds<=0?0:(int)((seconds+86399)/86400);
  }
  internal static string Duration(int? days) {
   if(!days.HasValue) return "Срок";
   return days==0?"Срок истёк":"Осталось "+days+" дн.";
  }
  internal static string Remaining(SubscriptionInfo info) {
   if(info==null || !info.Total.HasValue || info.Total<0) return "Нет данных";
   if(info.Total==0) return "Безлимит";
   if(!info.Used.HasValue) return "Нет данных";
   return MetricText.Bytes(Math.Max(0,info.Total.Value-info.Used.Value));
  }
  internal static int Due(SubscriptionProfile profile,long now,bool enabled) {
   if(!enabled || string.IsNullOrEmpty(profile.Subscription)) return 0;
   int? days=Days(profile.Info,now);
   if(!days.HasValue || days<=0 || days>7) return 0;
   int threshold=days<=1?1:days<=3?3:7;
   if(profile.WarnedExpiry==profile.Info.Expire && profile.WarnedDays>0 && profile.WarnedDays<=threshold) return 0;
   return threshold;
  }
  internal const string Disclosure="При загрузке подписки по HTTPS провайдер видит адрес выхода, ссылку запроса и тип клиента Happ. "+
   "При запуске проверка может пройти до подключения VPN. В этом случае провайдер увидит ваш обычный IP-адрес.\r\n\r\n"+
   "Если вы разрешите передачу HWID, он также получит постоянный ID установки, название ОС Windows и модель «doomra VPN». "+
   "Некоторые подписки используют ID для ограничения числа устройств. ID общий для профилей и не меняется при выключении передачи.";
 }
 public sealed partial class MainForm {
  long nextAlert;
  void CheckSubscriptions() {
   if(transient || closing || !storageReady || busy || toolsOpen || initializing || startupCancel!=null || tray==null || tickClock.ElapsedMilliseconds<nextAlert) return;
   nextAlert=tickClock.ElapsedMilliseconds+60000;
   long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
   if(Visible && !details.SettingsPage && !Panel.Compact) Invalidate(Rectangle.Round(new RectangleF(
    LayoutNow.SelectedCard.X*scale,LayoutNow.SelectedCard.Y*scale,LayoutNow.SelectedCard.Width*scale,LayoutNow.SelectedCard.Height*scale)));
   if(!settings.ExpiryAlerts || !settings.TrayNotifications) return;
   var due=settings.Profiles.Where(p=>SubscriptionStatus.Due(p,now,true)>0).ToArray();
   if(due.Length==0) return;
   int days=due.Min(p=>SubscriptionStatus.Days(p.Info,now).Value);
   // No provider names or subscription URLs on the Windows lock screen.
   string message=due.Length==1?"До окончания подписки осталось "+days+" дн.":
    "Скоро истекают подписки ("+due.Length+"). Ближайшая дата через "+days+" дн.";
   try {tray.ShowBalloonTip(6000,"doomraVPN · Подписки",message+" Подробнее в настройках подписок.",ToolTipIcon.Info);}
   catch(InvalidOperationException) {return;}
   foreach(var p in due) {p.WarnedDays=SubscriptionStatus.Due(p,now,true);p.WarnedExpiry=p.Info.Expire.Value;}
   settingsDirty=true;
  }
 }
}
