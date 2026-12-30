using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Luna {
 public sealed partial class MainForm {
  Rectangle fullBounds;
  Size fullMinimum;
  bool fullMaximized,addressAttempted;
  CancellationTokenSource addressLookup;
  WindowPanel Panel { get { return details.Panel; } }

  void UpdatePanel() {
   Panel.Policy=activeNetwork??settings.Network;
   Panel.Update(state,headerOnline,Selected(),tunnelLatency,tickClock.Elapsed.TotalSeconds,details.RecoveryAttempt);
   if(!headerOnline && state!="CHECKING") ClearPanelAddress();
   else if(Panel.Open && !addressAttempted) RequestPanelAddress();
  }
  void ClearPanelAddress() {
   addressAttempted=false;
   var previous=addressLookup;
   addressLookup=null;
   if(previous!=null) previous.Cancel();
   Panel.Address="—";
  }
  async void RequestPanelAddress() {
   if(transient || !headerOnline || !Panel.Open || addressLookup!=null || Panel.Address!="—" || closing) return;
   var sessionOwner=connection;
   using(var lookup=new CancellationTokenSource()) {
    addressLookup=lookup;
    addressAttempted=true;
    Panel.Address="…";
    lookup.CancelAfter(TimeSpan.FromSeconds(6));
    string result=null;
    try { result=await Task.Run(()=>PanelAddress.Read(lookup.Token)); }
    catch(Exception) { /* An optional IP lookup must not interrupt the VPN session. */ }
    if(addressLookup!=lookup) return;
    addressLookup=null;
    if(IsDisposed || Disposing || closing || (!headerOnline && state!="CHECKING") || connection!=sessionOwner) return;
    Panel.Address=result??"—";
    if(Panel.Open) Invalidate();
   }
  }
  void SetPanelOpen(bool open,bool keyboard) {
   if(open && dropdown) return;
   if(open && Panel.Compact) SetCompact(false);
   EndPageInput();EndSearch();scrollTimer.Stop();
   Panel.Expand(open,tickClock.Elapsed.TotalSeconds);
   if(open) RequestPanelAddress();
   else if(addressLookup!=null) ClearPanelAddress();
   UpdateDiagnosticsView();
   UpdateTunnel();
   FocusAction("panel",keyboard);
  }
  void SetCompact(bool compact) {
   if(Panel.Compact==compact || dropdown || closing) return;
   EndPageInput();EndSearch();scrollTimer.Stop();Panel.Reset();
   if(addressLookup!=null) ClearPanelAddress();
   hot=pressed="";servers.Hover=-1;dragging=false;Capture=false;
   tipText="";nameTip.SetToolTip(this,null);
   SuspendLayout();
   try {
    if(compact) {
     fullMaximized=WindowState==FormWindowState.Maximized;
     fullMinimum=MinimumSize;
     var screen=Screen.FromControl(this).WorkingArea;
     var origin=Bounds;
     Panel.Compact=true;
     if(WindowState!=FormWindowState.Normal) WindowState=FormWindowState.Normal;
     fullBounds=Bounds;
     var size=new Size((int)Math.Ceiling(WindowPanel.MiniWidth*scale),(int)Math.Ceiling(WindowPanel.MiniHeight*scale));
     MinimumSize=Size.Empty;
     MaximumSize=size;
     MinimumSize=size;
     Bounds=new Rectangle(Math.Max(screen.Left,Math.Min(screen.Right-size.Width,origin.Left+(origin.Width-size.Width)/2)),
      Math.Max(screen.Top,Math.Min(screen.Bottom-size.Height,origin.Top+(origin.Height-size.Height)/2)),size.Width,size.Height);
    } else {
     MaximumSize=Size.Empty;
     MinimumSize=fullMinimum;
     Panel.Compact=false;
     Bounds=fullBounds;
    }
    UpdateWindowRegion();UpdateDiagnosticsView();UpdateTunnel();
   } finally { ResumeLayout(); }
   if(!compact && fullMaximized) WindowState=FormWindowState.Maximized;
   FocusAction("compact",details.KeyboardFocus);
  }
  bool PanelAction(string action) {
   if(action=="pin") { TopMost=!TopMost;Panel.Pinned=TopMost;NotifyAccess();Invalidate();return true; }
   if(action=="compact") { SetCompact(!Panel.Compact);return true; }
   if(action=="panel") { SetPanelOpen(!Panel.Open,details.KeyboardFocus);return true; }
   return false;
  }
  string PanelTip(string action) {
   if(action=="panel") return Panel.Open?"Скрыть сведения":"Сведения о подключении"+(Panel.Delay==""?"":" · HTTPS через VPN: "+Panel.Delay);
   if(action=="pin") return Panel.Pinned?"Открепить окно":"Поверх других окон";
   if(action=="compact") return Panel.Compact?"Вернуть главное окно":"Мини-окно";
   if(action=="panel-connect") return connect.Text;
   return "";
  }
  void PanelNodes(int width,Action<string,string,RectangleF,AccessibleRole,bool,Control> append) {
   string label=state=="RETRYING"?Dashboard.ConnectionText(state,false,details.RecoveryAttempt):Panel.Caption+(Panel.Delay!=""?", HTTPS через VPN "+Panel.Delay:"");
   if(Panel.Compact && headerOnline) label+=", приём "+Panel.Down;
   append("panel",(Panel.Open?"Скрыть сведения. ":"Сведения о подключении. ")+label,Panel.Summary(width),AccessibleRole.PushButton,false,null);
   append("pin",PanelTip("pin"),Panel.Pin(width),AccessibleRole.CheckButton,false,null);
   append("compact",PanelTip("compact"),Panel.Mode(width),AccessibleRole.PushButton,false,null);
   if(Panel.Open || Panel.Compact) append("panel-connect",connect.Text,Panel.Power(width),AccessibleRole.PushButton,false,null);
   if(Panel.Open) append("panel-details",details.ProtectionText+". Внешний IP "+Panel.Address+
    ". Время сеанса "+details.Elapsed+". "+details.Speed,Panel.Island(width),AccessibleRole.StaticText,false,null);
  }
  protected override void OnDeactivate(EventArgs e) {
   base.OnDeactivate(e);
   if(Panel.Open) {
    Panel.Reset();
    if(addressLookup!=null) ClearPanelAddress();
    UpdateDiagnosticsView();UpdateTunnel();Invalidate();
   }
  }
 }
}
