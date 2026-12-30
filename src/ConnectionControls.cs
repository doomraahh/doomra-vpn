using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
namespace Luna {
 public sealed partial class MainForm {
  void PowerEvent(bool suspend) {
   sleeping=suspend;
   if(closing || connection==null || connection.Cancelled) return;
   // Account for both automatic and interactive resume broadcasts. Old frames
   // already waiting on the UI queue cannot make a resumed session green.
   if(connection.Power(suspend)) powerPending++;
   if(state=="BLOCKED" || awaitingSwitch || state.StartsWith("ERROR")) return;
   state=suspend?"WAITING_NETWORK":"CHECKING";
   tunnelLatency=null; ClearPanelAddress(); UpdateControls();
  }
  static string ProtectionMarker { get {return Path.Combine(Storage.Folder,"protection.pending");} }
  void MarkProtection(bool pending) {
   if(transient) return;
   try {
    if(pending) {
     Directory.CreateDirectory(Storage.Folder);
     File.WriteAllBytes(ProtectionMarker,new byte[0]);
    } else File.Delete(ProtectionMarker);
   } catch(IOException) {} catch(UnauthorizedAccessException) {}
  }
  async void InspectAfterStop() {
   initializing=true;
   try {await CheckProtection();} finally {initializing=false; if(!closing && !IsDisposed) UpdateControls();}
  }
  async Task CheckProtection() {
   if(transient || connection!=null) return;
   bool? active=null;
   try { active=await Task.Run(()=>VpnService.HasProtection(installed)); }
   catch { /* A non-elevated portable client may not have WFP read access. */ }
   if(IsDisposed || closing || connection!=null) return;
   inspectedProtection=active;
   details.Leftover=active??File.Exists(ProtectionMarker);
   if(active.HasValue) MarkProtection(active.Value);
   if(details.Leftover) {
    OpenRecovery();
    Error((active==true?"Обнаружены правила Kill Switch предыдущего сеанса.":"Не удалось проверить, остались ли правила Kill Switch.")+
     " Если VPN уже не работает, нажмите «Восстановить интернет». Правила других программ сохранятся.");
   }
   UpdateControls();
  }
  void OpenRecovery() {
   if(!Visible && tray!=null) ShowFromTray();
   details.DiagnosticsPage=false; ShowSettings(); SelectSection(SettingsSection.Protection);FocusAction("network-recover",true);
  }
  void ApplyPolicy() {
   if(!details.CanApply || connection==null || applying!=null) return;
   var snapshot=settings.Network.Snapshot(); snapshot.RequireSelection();
   if(activeNetwork.KillSwitch && !snapshot.KillSwitch &&
    !NoticeDialog.Confirm(this,"Применить правила","После остановки текущего туннеля Kill Switch будет отключён. Продолжить?","Применить",true)) return;
   if(!details.CanApply || connection==null || connection.Cancelled) return;
   connection.ApplyNetwork(snapshot);
   if(snapshot.KillSwitch) MarkProtection(true);
   appControl.Manual();
   applying=snapshot; awaitingSwitch=true;
   connectionTiming.Begin(tickClock.ElapsedMilliseconds,true);
   log.History.ChangePolicy(DateTime.Now,tickClock.ElapsedMilliseconds);
   state="SWITCHING"; ResetSession(); UpdateControls();
  }
 }
}
