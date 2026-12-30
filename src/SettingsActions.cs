using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Luna {
 public sealed partial class MainForm {
  TextBox pageInput;
  bool PageKey(Keys key) {
   if(key==(Keys.Control|Keys.F) && (section==SettingsSection.Routing || section==SettingsSection.Diagnostics)) {
    BeginPageInput();return true;
   }
   if((key==Keys.PageDown || key==Keys.PageUp) && section!=SettingsSection.Diagnostics && listMax>0) {
    ScrollPage(key==Keys.PageDown?3:-3);return true;
   }
   if(key!=Keys.Down && key!=Keys.Up && key!=Keys.Left && key!=Keys.Right) return false;
   int step=key==Keys.Down || key==Keys.Right?1:-1;
   if(focus>=200 && focus<209) {
    SelectSection((SettingsSection)((focus-200+9+step)%9),true);return true;
   }
   if(section==SettingsSection.Routing) {
    int index=Array.FindIndex(RouteActions,id=>FocusId(id)==focus);
    if(index>=0) {
     var target=RouteActions[(index+step+5)%5];
     if(EnabledAction(target)) {FocusAction(target,true);RunAction(target);}
     return true;
    }
   }
   return false;
  }
  void PositionPageInput() {
   if(pageInput==null) return;
   var item=NetworkSettingsNodes().FirstOrDefault(n=>n.Id=="pref-find");
   if(item==null) {EndPageInput();return;}
   var r=item.Bounds;
   pageInput.Bounds=Rectangle.Round(new RectangleF((r.X+7)*scale,(r.Y+6)*scale,(r.Width-14)*scale,(r.Height-10)*scale));
  }
  void EndPageInput() {
   if(pageInput==null) return;
   var input=pageInput;pageInput=null;Controls.Remove(input);input.Dispose();Invalidate();
  }
  void BeginPageInput() {
   EndPageInput();bool journal=details.DiagnosticsPage;
   pageInput=new TextBox { AccessibleName=journal?"Поиск в журнале":"Поиск по названию или пути",MaxLength=150,
    Text=journal?journalQuery:routeQuery,BorderStyle=BorderStyle.None,ForeColor=Palette.Text,BackColor=Palette.Input,Font=UiFonts.Native(11) };
   var box=pageInput;box.Disposed+=delegate {box.Font.Dispose();};
   box.TextChanged+=delegate {
    if(journal) {journalQuery=box.Text;RefreshJournalFilter();}
    else {routeQuery=box.Text;listTop=0;selectedRoutes.Clear();}
    Invalidate();
   };
   box.LostFocus+=delegate { if(IsHandleCreated && !closing) BeginInvoke((Action)(()=>{if(pageInput==box && !box.Focused) EndPageInput();})); };
   Controls.Add(box);PositionPageInput();box.BringToFront();box.Focus();box.SelectAll();
  }
  ContextMenuStrip ChoicesMenu() {
   if(sortMenu!=null) sortMenu.Dispose();
   return sortMenu=NewMenu();
  }
  void PresentChoices(string id,ContextMenuStrip menu) {
   var item=NetworkSettingsNodes().FirstOrDefault(n=>n.Id==id);
   if(item!=null) menu.Show(this,new Point((int)(item.Bounds.Left*scale),(int)(item.Bounds.Bottom*scale)));
  }
  void ShowChoices(string id,string[] labels,Action<int> choose) {
   var menu=ChoicesMenu();
   for(int i=0;i<labels.Length;i++) {
    int n=i;var item=new ToolStripMenuItem(labels[i].Replace("&","&&"));
    item.Click+=delegate { if(!closing && !busy) {choose(n);Invalidate();} };menu.Items.Add(item);
   }
   PresentChoices(id,menu);
  }
  [System.Runtime.InteropServices.DllImport("user32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,EntryPoint="SendMessageW")]
  static extern IntPtr SetSearchCue(IntPtr window,int message,IntPtr parameter,string text);
  void ChooseSpeedServer() {
   var source=settings.Servers;var menu=ChoicesMenu();
   var search=new TextBox { BorderStyle=BorderStyle.None,AccessibleName="Поиск сервера по имени или номеру",MaxLength=150,Font=menu.Font };
   var field=new DialogField(search,(int)(12*scale),(int)(9*scale)) {BackColor=Palette.Surface};
   search.BackColor=Palette.Input;
   var host=new ToolStripControlHost(field) { AutoSize=false,Size=new Size((int)(346*scale),(int)(40*scale)),Margin=new Padding(5) };
   search.HandleCreated+=delegate { SetSearchCue(search.Handle,0x1501,(IntPtr)1,"Имя или номер сервера"); };
   menu.Items.Add(host);
   int top=0;
   Action rebuild=null;
   rebuild=delegate {
    if(menu.IsDisposed) return;
    var matches=Enumerable.Range(0,source.Count).Where(i=>search.Text.Length==0 || (i+1).ToString()==search.Text ||
      Dashboard.ServerTitle(source[i]).IndexOf(search.Text,StringComparison.CurrentCultureIgnoreCase)>=0).Skip(top).Take(13).ToArray();
    menu.SuspendLayout();
    while(menu.Items.Count>1) {var old=menu.Items[1];menu.Items.RemoveAt(1);old.Dispose();}
    foreach(int index in matches.Take(12)) {
     var item=new ToolStripMenuItem("#"+(index+1)+"  "+Dashboard.ServerTitle(source[index]).Replace("&","&&"));
     item.Click+=delegate {if(settings.Servers==source) {speedServer=source[index];speedMessage="";historyFirst=historySecond=-1;Invalidate();}};menu.Items.Add(item);
    }
    if(matches.Length==0) menu.Items.Add(new ToolStripMenuItem("Совпадений нет"){Enabled=false});
    if(top>0) menu.Items.Add("↑ Назад",null,delegate {top-=12;BeginInvoke(rebuild);});
    if(matches.Length>12) menu.Items.Add("↓ Ещё",null,delegate {top+=12;BeginInvoke(rebuild);});
    menu.ResumeLayout();
   };
   search.TextChanged+=delegate {top=0;rebuild();};
   menu.ItemClicked+=delegate(object sender,ToolStripItemClickedEventArgs e) {
    menu.AutoClose=!(e.ClickedItem.Text.StartsWith("↑ ") || e.ClickedItem.Text.StartsWith("↓ "));
    if(!menu.AutoClose) BeginInvoke((Action)(()=>{if(!menu.IsDisposed) menu.AutoClose=true;}));
   };
   rebuild();PresentChoices("pref-server",menu);search.Focus();
  }
  void ChooseDelay() {
   using(var dialog=new DelayDialog(settings.AppStopSeconds)) {
    if(dialog.ShowDialog(this)!=DialogResult.OK || closing || busy) return;
    settings.AppStopSeconds=dialog.Seconds;Save();Invalidate();
   }
  }
  async Task PageAction(string id) {
   int split=id.IndexOf(':'),i=split<0?-1:int.Parse(id.Substring(split+1));
   string verb=split<0?id:id.Substring(0,split);
   switch(verb) {
    case "pref-prev":ScrollPage(-1);return;
    case "pref-next":ScrollPage(1);return;
    case "pref-find":BeginPageInput();return;
    case "pref-hidden":settings.StartHidden=!settings.StartHidden;break;
    case "pref-exit":settings.ExitOnClose=!settings.ExitOnClose;break;
    case "pref-motion":settings.ReduceMotion=!settings.ReduceMotion;UpdateTunnel();break;
    case "pref-reconnect":settings.AutoReconnect=!settings.AutoReconnect;break;
    case "pref-notify":settings.TrayNotifications=!settings.TrayNotifications;nextAlert=0;break;
    case "pref-startup-check":settings.CheckOnLaunch=!settings.CheckOnLaunch;if(!settings.CheckOnLaunch) CancelStartupCheck();break;
    case "pref-alerts":settings.ExpiryAlerts=!settings.ExpiryAlerts;nextAlert=0;break;
    case "pref-revert":
     if(activeNetwork==null || applying!=null) return;
     settings.Network=activeNetwork.Snapshot();BrowseSites(settings.Network.ByDomain);break;
    case "pref-sort":sortRoutes=!sortRoutes;listTop=0;Invalidate();return;
    case "pref-mark":
     string value=BrowseEntries[i];if(!selectedRoutes.Add(value)) selectedRoutes.Remove(value);
     Invalidate();NotifyAccess();return;
    case "pref-remove":
     if(!NoticeDialog.Confirm(this,"Раздельный VPN","Удалить выбранные записи ("+selectedRoutes.Count+")?","Удалить",true)) return;
     BrowseEntries.RemoveAll(selectedRoutes.Contains);selectedRoutes.Clear();break;
    case "pref-hwid":
     var profile=settings.Profiles[i];if(profile.Id==startupProfile) CancelStartupCheck();profile.SendDeviceId=profile.SendDeviceId!=true;break;
    case "pref-edit":var target=settings.Profiles[i].Id;BackToMain();ShowEditor(target);return;
    case "pref-update":await UpdateSubscriptions(settings.Profiles[i].Id);return;
    case "pref-update-all":await UpdateSubscriptions(null);return;
    case "pref-disclosure":NoticeDialog.Info(this,"ID установки (HWID)",SubscriptionStatus.Disclosure);return;
    case "pref-auto":
     settings.AutomationEnabled=!settings.AutomationEnabled;
     if(!settings.AutomationEnabled) appControl.Manual();break;
    case "pref-rule":ruleIndex=i;Invalidate();return;
    case "pref-rule-on":ModifyRules(copy=>copy[i].Disabled=!copy[i].Disabled);return;
    case "pref-rule-add":ChooseRule(true);return;
    case "pref-rule-profile":ChooseRule(false);return;
    case "pref-rule-delete":ModifyRules(copy=>copy.RemoveAt(ruleIndex));ruleIndex=-1;return;
    case "pref-rule-up":case "pref-rule-down":
     int next=ruleIndex+(verb=="pref-rule-up"?-1:1);
     ModifyRules(copy=>{var rule=copy[ruleIndex];copy.RemoveAt(ruleIndex);copy.Insert(next,rule);ruleIndex=next;});return;
    case "pref-delay":ChooseDelay();return;
    case "pref-server":ChooseSpeedServer();return;
    case "pref-limit":
     ShowChoices(id,new[]{"2 МиБ","8 МиБ","16 МиБ","32 МиБ"},n=>{trafficLimit=new[]{2,8,16,32}[n];historyFirst=historySecond=-1;speedMessage="";});return;
    case "pref-run":await RunMeasurement();return;
    case "pref-measure":
     if(historyFirst==i) {historyFirst=historySecond;historySecond=-1;}
     else if(historySecond==i) historySecond=-1;
     else if(historyFirst<0 || historySecond>=0) {historyFirst=i;historySecond=-1;}
     else historySecond=i;
     speedMessage="";Invalidate();return;
    case "pref-errors":errorsOnly=!errorsOnly;RefreshJournalFilter();return;
    case "pref-copy-event":CopyEvent();return;
    case "pref-verify":await CheckBackup();return;
    case "pref-status":ReadInstallationStatus();return;
    case "pref-license":
     ShowChoices(id,new[]{"doomraVPN","sing-box","Xray"},n=>{
      string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,new[]{"LICENSE","sing-box-LICENSE.txt","xray-LICENSE.txt"}[n]);
      if(!File.Exists(path)) {Error("Файл лицензии недоступен.");return;}
      using(var view=new ToolWindow("Лицензия",new[]{"doomraVPN","sing-box","Xray"}[n])) {
       view.License(File.ReadAllText(path));view.ShowDialog(this);
      }
     });return;
    default:return;
   }
   Save();UpdateControls();NotifyAccess();
  }
 }
}
