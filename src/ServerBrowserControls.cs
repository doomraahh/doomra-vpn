using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Luna {
 public sealed partial class MainForm {
  TextBox searchInput;
  CancellationTokenSource indexing;
  ContextMenuStrip sortMenu;
  Server pressedStar;
  DateTimeOffset lastAgeRefresh=DateTimeOffset.UtcNow;

  void RefreshCheckAges() {
   if(busy || dragging || pressedStar!=null || checks.Count==0) return;
   var now=DateTimeOffset.UtcNow;
   var previous=lastAgeRefresh;
   if(now>=previous && (now-previous).TotalSeconds<10) return;
   lastAgeRefresh=now;
   if(!checks.Values.Any(r=>r.IsStale(previous)!=r.IsStale(now))) return;
   if(servers.Order==ServerOrder.Availability || servers.Order==ServerOrder.Latency) RefreshRows(true);
   else Invalidate(ServerPaintBounds);
  }

  void BindBrowser(bool reset,List<Server> favorites) {
   speedServer=null;speedMessage="";historyFirst=historySecond=-1;
   EndSearch();
   if(indexing!=null) { indexing.Cancel(); indexing=null; }
   servers.Viewport=(int)LayoutNow.List.Height;
   servers.Assign(settings.Servers,checks,settings.Selected,favorites,reset);
   if(servers.Query.Trim().Length>0) PrepareIndex();
  }
  async void PrepareIndex() {
   await PrepareIndexAsync((input,token)=>input.Length<100?
    Task.FromResult(DashboardList.BuildIndex(input,token)):
    Task.Run(()=>DashboardList.BuildIndex(input,token)));
  }
  internal async Task PrepareIndexAsync(Func<Server[],CancellationToken,Task<Dictionary<Server,string>>> build) {
   if(servers.SearchIndex!=null || indexing!=null || closing) return;
   var input=settings.Servers.ToArray();
   var pending=new CancellationTokenSource(); indexing=pending; servers.Indexing=true;
   try {
    var index=await build(input,pending.Token);
    if(indexing!=pending || closing || IsDisposed) return;
    servers.SearchIndex=index;
    RefreshRows(false);
   } catch(OperationCanceledException) { }
   catch {
    if(indexing==pending && !closing && !IsDisposed) {
     servers.Query="";
     if(searchInput!=null) searchInput.Clear();
     RefreshRows(false);
     Error("Не удалось подготовить поиск. Откройте профиль заново.");
    }
   } finally {
    if(indexing==pending) { indexing=null; servers.Indexing=false; if(!IsDisposed && !closing) Invalidate(); }
    pending.Dispose();
   }
  }
  void RefreshRows(bool keepCursor) {
   scrollTimer.Stop(); servers.Rebuild(keepCursor);
   if(keepCursor && servers.KeyboardCursor) servers.MoveCursor(servers.CursorRow);
   if(IsHandleCreated) AccessibilityNotifyClients(AccessibleEvents.Reorder,-1);
   Invalidate();
  }
  void PositionSearch() {
   if(searchInput==null) return;
   var r=LayoutNow.Search;
   searchInput.SetBounds((int)((r.X+34)*scale),(int)(r.Y*scale+(r.Height*scale-searchInput.PreferredHeight)/2),
    (int)((r.Width-68)*scale),searchInput.PreferredHeight);
  }
  void BeginSearch() {
   if(dropdown || details.SettingsPage || closing) return;
   servers.KeyboardCursor=false;
   if(searchInput==null) {
    servers.Editing=true;
    searchInput=MakeInput(servers.Query,false,128,"Поиск по названию, стране или протоколу",60);
    searchInput.TextChanged+=SearchChanged; PositionSearch();
   }
   focus=60; searchInput.Focus(); searchInput.SelectAll(); PrepareIndex(); Invalidate();
  }
  void SearchChanged(object sender,EventArgs e) {
   servers.Query=searchInput.Text;
   RefreshRows(false);
  }
  void EndSearch() {
   if(searchInput==null) return;
   var input=searchInput; searchInput=null; servers.Editing=false;
   input.TextChanged-=SearchChanged; Controls.Remove(input); input.Dispose(); Invalidate();
  }
  void ClearSearch() {
   if(searchInput!=null) { searchInput.Clear(); searchInput.Focus(); }
   else { servers.Query=""; RefreshRows(false); }
  }
  void ToggleStar(Server server) {
   var profile=ProfileStore.Current(settings);
   if(server==null || profile==null || busy || closing || !storageReady || !settings.Servers.Contains(server)) return;
   scrollTimer.Stop(); servers.ToggleFavorite(profile,server);
   if(servers.KeyboardCursor) servers.MoveCursor(servers.CursorRow);
   Save(); NotifyAccess(); Invalidate();
  }
  void OpenSortMenu() {
   if(sortMenu!=null) sortMenu.Dispose();
   sortMenu=NewMenu(true);
   for(int i=0;i<DashboardList.OrderLabels.Length;i++) {
    var order=(ServerOrder)i;
    var item=new ToolStripMenuItem(DashboardList.OrderLabels[i]) { Checked=servers.Order==order };
    item.Click+=delegate { servers.Order=order; RefreshRows(false); };
    sortMenu.Items.Add(item);
   }
   sortMenu.Items.Add(new ToolStripSeparator());
   var available=new ToolStripMenuItem("Только доступные") {Checked=servers.AvailableOnly};
   available.Click+=delegate { servers.AvailableOnly=!servers.AvailableOnly; RefreshRows(false); };
   sortMenu.Items.Add(available);
   var r=LayoutNow.Sort;
   sortMenu.Show(this,new Point((int)(r.Right*scale),(int)((r.Bottom+4)*scale)),ToolStripDropDownDirection.BelowLeft);
  }
  bool BrowserKey(Keys data) {
   if(dropdown || details.SettingsPage || closing) return false;
   if(data==(Keys.Control|Keys.F)) { BeginSearch(); return true; }
   if((data==Keys.Apps || data==(Keys.Shift|Keys.F10)) && (focus==3 || focus==2)) {
    if(check.Enabled) OpenCheckMenu(focus==3 && servers.CursorRow>=0 && servers.CursorRow<servers.Items.Count?servers.Items[servers.CursorRow]:Selected(),null);
    return true;
   }
   if((data&(Keys.Control|Keys.Alt))!=0) return false;
   var key=data&Keys.KeyCode;
   if(searchInput!=null) {
    if(key==Keys.Escape) { ClearSearch(); FocusAction("list",true); return true; }
    if(key==Keys.Enter || key==Keys.Down) {
     FocusAction("list",true); servers.MoveCursor(0); NotifyAccess(); return true;
    }
    return false;
   }
   if(key==Keys.Escape && (servers.Query!="" || servers.FavoritesOnly || servers.AvailableOnly)) {
    servers.Query=""; servers.FavoritesOnly=servers.AvailableOnly=false; RefreshRows(false); servers.RevealSelection(); return true;
   }
   if(focus!=3 || !servers.Enabled || servers.Items.Count==0) return false;
   int next=servers.CursorRow;
   if(key==Keys.Enter) { servers.Choose(next); Invalidate(); return true; }
   if(key==Keys.Space && next>=0) { ToggleStar(servers.Items[next]); return true; }
   if(key==Keys.Up) next--;
   else if(key==Keys.Down) next++;
   else if(key==Keys.Home) next=0;
   else if(key==Keys.End) next=servers.Items.Count-1;
   else if(key==Keys.PageDown || key==Keys.PageUp) next+=(key==Keys.PageDown?1:-1)*Math.Max(1,servers.Viewport/DashboardList.RowPitch);
   else return false;
   scrollTimer.Stop(); details.KeyboardFocus=true; servers.KeyboardCursor=true;
   servers.MoveCursor(next); NotifyAccess(); Invalidate(); return true;
  }
 }
}
