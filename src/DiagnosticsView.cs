using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
namespace Luna {
 internal enum DiagnosticJournal { Sessions,Checks,History }
 internal sealed class DiagnosticsLayout {
  internal readonly RectangleF Network,Diagnostics,Sessions,Checks,History,Copy,Clear,Report,Hint,Subtitle,Journal,Columns,Version,Count,Scroll;
  internal readonly RectangleF[] Tabs;
  internal DiagnosticsLayout(DashboardLayout d) {
   var layout=new NetworkSettingsLayout(d);var p=layout.Body;
   Network=layout.Nav[0];Diagnostics=layout.Nav[7];
   Clear=new RectangleF(p.Right-104,p.Bottom-36,104,36);
   Copy=new RectangleF(Clear.Left-162,Clear.Y,154,36);
   Sessions=new RectangleF(p.X,p.Y,146,36);
   Checks=new RectangleF(Sessions.Right+8,p.Y,120,36);
   History=new RectangleF(Checks.Right+8,p.Y,198,36);
   Tabs=new[]{Sessions,Checks,History};
   Subtitle=new RectangleF(p.X,p.Y+40,p.Width,25);
   Journal=RectangleF.FromLTRB(p.X,p.Y+114,p.Right,p.Bottom-84);
   Columns=new RectangleF(Journal.X+20,Journal.Y+12,Journal.Width-40,20);
   Count=new RectangleF(Journal.Right-140,Columns.Y,120,20);
   Report=RectangleF.FromLTRB(Journal.X+20,Journal.Y+40,Journal.Right-36,Journal.Bottom-8);
   Scroll=new RectangleF(Report.Right+8,Report.Y,16,Report.Height);
   Hint=new RectangleF(Journal.X,Journal.Bottom+8,Journal.Width-250,20);
   Version=new RectangleF(Journal.Right-241,Hint.Y,241,20);
  }
 }
 internal static class DiagnosticsView {
  internal static readonly string[] Actions={"diagnostics-sessions","diagnostics-checks","diagnostics-history"};
  internal static readonly string[] Titles={"Подключения","Проверки","История соединений"};
  internal static string SelectedJournal(DashboardDetails details) { return Actions[(int)details.Journal]; }
  internal static string NextJournal(int focus,Keys key) {
   int step=key==Keys.Left || key==Keys.Up?-1:1;
   return Actions[(focus-55+step+Actions.Length)%Actions.Length];
  }
  internal static void Draw(Graphics g,DiagnosticsLayout l,DashboardDetails details,string hot,string pressed,int focus) {
   bool checks=details.DiagnosticChecks,history=details.DiagnosticHistory;
   for(int i=0;i<l.Tabs.Length;i++) {
    Dashboard.Button(g,l.Tabs[i],new UiAction(Titles[i]) {Enabled=true},Actions[i],hot,pressed,-1,i==(int)details.Journal);
    if(focus==55+i) Dashboard.Line(g,RectangleF.Inflate(l.Tabs[i],2,2),Palette.Text,10);
   }
   string subtitle=history?"Сеансы VPN, причины обрывов, восстановление и срабатывания Kill Switch":
    checks?"Доступность серверов через локальный прокси без запуска TUN":"Этапы подключения, время до подтверждения HTTPS и причины сбоев";
   Dashboard.Label(g,subtitle,l.Subtitle,13,Palette.Muted);
   Dashboard.Button(g,l.Copy,new UiAction("Копировать всё") {Enabled=true},"diagnostics-copy",hot,pressed,-1,true);
   Dashboard.Button(g,l.Clear,new UiAction("Очистить") {Enabled=true},"diagnostics-clear",hot,pressed,-1,false);
   if(focus==52 || focus==53) Dashboard.Line(g,RectangleF.Inflate(focus==52?l.Copy:l.Clear,2,2),Palette.Muted,10);
   Dashboard.Fill(g,l.Journal,Palette.Input,12); Dashboard.Line(g,l.Journal,Palette.Border,12);
   Dashboard.Label(g,"Время",new RectangleF(l.Columns.X,l.Columns.Y,80,20),12,Palette.Muted);
   if(!history) Dashboard.Label(g,"Источник",new RectangleF(l.Columns.X+80,l.Columns.Y,108,20),12,Palette.Muted);
   int offset=history?80:188;
   Dashboard.Label(g,"Событие",new RectangleF(l.Columns.X+offset,l.Columns.Y,l.Columns.Width-offset-140,20),12,Palette.Muted);
   Dashboard.Label(g,details.DiagnosticCount+" / "+Diagnostics.MaximumEntries,l.Count,12,Palette.Muted);
   using(var pen=new Pen(Palette.Border)) g.DrawLine(pen,l.Journal.X+20,l.Journal.Y+40,l.Journal.Right-20,l.Journal.Y+40);
   if(details.DiagnosticCount==0) {
    float y=l.Report.Y+Math.Max(16,(l.Report.Height-100)/2);
    Dashboard.Label(g,details.JournalFiltered?"Совпадений нет":"Журнал пока пуст",new RectangleF(l.Report.X+24,y,l.Report.Width-48,32),20,Palette.Text);
    string help=details.JournalFiltered?"Измените запрос или отключите фильтр ошибок.":history?"Здесь появятся подключения, обрывы и результаты восстановления.":checks?"Выберите проверку в меню спидометра над списком серверов.":"Подключитесь к VPN, чтобы увидеть этапы соединения.";
    Dashboard.Label(g,help,new RectangleF(l.Report.X+24,y+44,l.Report.Width-48,48),14,Palette.Muted,false,false,true);
   }
   Dashboard.Label(g,details.DiagnosticsPaused?"Пауза обновления · выделен текст":"Адреса и ключи скрыты",l.Hint,12,Palette.Muted);
   Dashboard.Label(g,"Обрывов за запуск · "+details.DropCount,l.Version,12,Palette.Muted);
  }
 }
 public sealed partial class MainForm {
  void JournalPage(Sheet v,DashboardLayout d) {
   var l=new DiagnosticsLayout(d);
   if(v.G!=null) {
    DiagnosticsView.Draw(v.G,l,details,v.Hot,v.Pressed,v.Focus);
    if(!details.PolicyChanged && lastProbe.HasValue) v.Label("HTTPS через TUN · "+lastProbe.Value.ToString("HH:mm:ss"),v.R(v.W-225,-54,225,38));
   }
   for(int i=0;i<3;i++) v.Define(DiagnosticsView.Actions[i],DiagnosticsView.Titles[i],l.Tabs[i],true,AccessibleRole.RadioButton,i==(int)details.Journal);
   v.Button("pref-find",journalQuery==""?"Поиск в журнале…":journalQuery,v.R(0,69,v.W-212,36));
   v.Toggle("pref-errors","Только ошибки",v.R(v.W-205,69,205,36),errorsOnly);
   v.Define("diagnostics-report",details.DiagnosticHistory?"История соединений":"Журнал диагностики",l.Report,details.DiagnosticCount>0,AccessibleRole.Text);
   v.Nodes.Last().Native=diagnosticsText;
   v.Button("pref-copy-event","Копировать событие",v.R(0,v.H-36,221,36),details.DiagnosticCount>0);
   v.Define("diagnostics-copy","Копировать весь отчёт",l.Copy);
   v.Define("diagnostics-clear","Очистить журнал",l.Clear);
  }
  internal Func<bool> ConfirmClear {get;set;}
  void RefreshJournalFilter() {
   if(diagnosticsText!=null) diagnosticsText.Select(0,0);
   displayedReport="";UpdateDiagnosticsView();Invalidate();
  }
  internal static string EventAt(string text,int position) {
   var starts=System.Text.RegularExpressions.Regex.Matches(text,@"(?m)^\d{2}:\d{2}:\d{2}\t");
   for(int i=starts.Count-1;i>=0;i--)
    if(starts[i].Index<=position) return text.Substring(starts[i].Index,(i+1<starts.Count?starts[i+1].Index:text.Length)-starts[i].Index).Trim();
   return "";
  }
  void CopyEvent() {
   if(diagnosticsText==null) return;
   string text=EventAt(diagnosticsText.Text,diagnosticsText.SelectionStart);
   if(text!="") Clipboard.SetText(text);
  }
  DiagnosticTextBox diagnosticsText;
  DiagnosticsScrollBar diagnosticsScroll;
  string displayedReport="";
  ThemeMode diagnosticsTheme;
  void UpdateDiagnosticsView() {
   if(Panel.Compact || Panel.Overlay || !details.SettingsPage || !details.DiagnosticsPage) {
    if(diagnosticsText!=null) diagnosticsText.Visible=false;
    if(diagnosticsScroll!=null) diagnosticsScroll.Visible=false;
    return;
   }
   if(diagnosticsText==null) {
    diagnosticsText=new DiagnosticTextBox {Font=UiFonts.Get(14*scale)};
    var ownedFont=diagnosticsText.Font; diagnosticsText.Disposed+=delegate {ownedFont.Dispose();};
    diagnosticsScroll=new DiagnosticsScrollBar(diagnosticsText);
    Controls.Add(diagnosticsText); Controls.Add(diagnosticsScroll);
   }
   var layout=new DiagnosticsLayout(LayoutNow); var r=layout.Report;
   diagnosticsText.Bounds=Rectangle.Round(new RectangleF(r.X*scale,r.Y*scale,r.Width*scale,r.Height*scale));
   var scroll=layout.Scroll; diagnosticsScroll.Bounds=Rectangle.Round(new RectangleF(scroll.X*scale,scroll.Y*scale,scroll.Width*scale,scroll.Height*scale));
   diagnosticsText.BackColor=Palette.Input; diagnosticsText.ForeColor=Palette.Text;
   string snapshot=CurrentDiagnosticReport();
   bool paused=diagnosticsText.SelectionLength>0;
   if(snapshot!=displayedReport || diagnosticsTheme!=Palette.Theme) {
    int start=diagnosticsText.SelectionStart,length=diagnosticsText.SelectionLength;
    int first=diagnosticsText.FirstLine; bool follow=diagnosticsText.Following;
    var rows=DiagnosticsPresentation.Read(snapshot).Where(row=>MatchesDiagnostic(row,errorsOnly,journalQuery)).ToList();
    details.JournalFiltered=errorsOnly || journalQuery.Length>0;details.DropCount=log.History.Drops;
    using(var graphics=diagnosticsText.CreateGraphics()) diagnosticsText.Rtf=DiagnosticsPresentation.Format(rows,scale,graphics.DpiX,graphics.DpiY,details.DiagnosticHistory);
    diagnosticsText.AccessibleName=details.DiagnosticHistory?"История соединений":"Журнал диагностики";
    diagnosticsText.Select(Math.Min(start,diagnosticsText.TextLength),Math.Min(length,Math.Max(0,diagnosticsText.TextLength-start)));
    diagnosticsText.MeasureViewport(); diagnosticsText.ScrollToLine(follow?diagnosticsText.MaximumLine:first); diagnosticsText.Following=follow;
    displayedReport=snapshot; diagnosticsTheme=Palette.Theme;
    details.DiagnosticCount=rows.Count;
    int header=snapshot.IndexOf(" | Windows",StringComparison.Ordinal);
    details.DiagnosticVersion=header<0?"":snapshot.Substring(0,header).Replace(" | "," · ");
    Invalidate();
   }
   if(details.DiagnosticsPaused!=paused) { details.DiagnosticsPaused=paused; Invalidate(); }
   diagnosticsText.Visible=details.DiagnosticCount>0;
   diagnosticsScroll.Visible=details.DiagnosticCount>0;
  }
  internal static bool MatchesDiagnostic(DiagnosticDisplayEvent row,bool errors,string query) {
   return (!errors || row.Failure) && (row.Time+" "+row.Source+" "+row.Message+" "+row.Meta).IndexOf(query,StringComparison.CurrentCultureIgnoreCase)>=0;
  }
  void DiagnosticsAction(string id) {
   int journal=Array.IndexOf(DiagnosticsView.Actions,id);
   if(id=="settings-network") { SelectSection(SettingsSection.General);return; }
   else if(id=="settings-diagnostics") { SelectSection(SettingsSection.Diagnostics);return; }
   else if(journal>=0) {
    if((int)details.Journal!=journal) {
     details.Journal=(DiagnosticJournal)journal;
     displayedReport="";
     if(diagnosticsText!=null) { diagnosticsText.Select(0,0); diagnosticsText.Following=true; }
    }
   } else if(id=="diagnostics-clear") {
    if(!(ConfirmClear!=null?ConfirmClear():NoticeDialog.Confirm(this,"Очистить журнал","Удалить все события журнала «"+DiagnosticsView.Titles[(int)details.Journal]+"», включая скрытые фильтром?","Очистить",true))) return;
    if(diagnosticsText!=null) { diagnosticsText.Select(0,0); diagnosticsText.Following=true; }
    if(details.DiagnosticHistory) log.History.Clear(); else log.Clear(details.DiagnosticChecks);
   } else if(id=="diagnostics-copy") {
    try { Clipboard.SetText(CurrentDiagnosticReport()); }
    catch {
     const string message="Не удалось скопировать отчёт. Повторите попытку.";
     if(details.DiagnosticHistory) NoticeDialog.Info(this,"Диагностика",message,true);
     else if(details.DiagnosticChecks) log.AddCheck(message); else log.Add(message);
    }
   }
   UpdateDiagnosticsView(); NotifyAccess(); Invalidate();
  }
  string CurrentDiagnosticReport() {
   // Hold the displayed snapshot while text is selected, including queue rollover.
   // Otherwise copying an event can silently copy a different event at that offset.
   if(diagnosticsText!=null && diagnosticsText.SelectionLength>0 && displayedReport!="") return displayedReport;
   return details.DiagnosticHistory?log.History.Report():log.Report(details.DiagnosticChecks);
  }
  internal void OpenDiagnosticsPreview() { ShowSettings(); DiagnosticsAction("settings-diagnostics"); }
 }
}
