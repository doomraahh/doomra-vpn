using System;
using System.Drawing;
using System.Windows.Forms;
namespace Luna {
 internal sealed class DiagnosticsLayout {
  internal readonly RectangleF Network,Diagnostics,Copy,Clear,Report,Hint,Title,Subtitle,Journal,Columns,Version,Count,Scroll;
  internal DiagnosticsLayout(DashboardLayout d) {
   var p=d.SettingsPage;
   Network=new RectangleF(p.X+160,p.Y+24,150,40);
   Diagnostics=new RectangleF(Network.Right+12,Network.Y,170,40);
   Clear=new RectangleF(p.Right-24-108,p.Y+100,108,36);
   Copy=new RectangleF(Clear.X-12-192,Clear.Y,192,36);
   Title=new RectangleF(p.X+24,p.Y+92,Copy.X-p.X-40,36);
   Subtitle=new RectangleF(Title.X,Title.Bottom+8,p.Width-48,20);
   Journal=RectangleF.FromLTRB(p.X+24,p.Y+176,p.Right-24,p.Bottom-64);
   Columns=new RectangleF(Journal.X+20,Journal.Y+12,Journal.Width-40,20);
   Count=new RectangleF(Journal.Right-140,Columns.Y,120,20);
   Report=RectangleF.FromLTRB(Journal.X+20,Journal.Y+48,Journal.Right-36,Journal.Bottom-16);
   Scroll=new RectangleF(Report.Right+8,Report.Y,16,Report.Height);
   Hint=new RectangleF(Journal.X,Journal.Bottom+16,Journal.Width-416,20);
   Version=new RectangleF(Journal.Right-400,Hint.Y,400,20);
  }
 }
 internal static class DiagnosticsView {
  internal static void Draw(Graphics g,DiagnosticsLayout l,DashboardDetails details,string hot,string pressed,int focus) {
   Dashboard.Label(g,"Журнал соединения",l.Title,24,Palette.Text,true);
   Dashboard.Label(g,"Этапы подключения и результаты проверок",l.Subtitle,13,Palette.Muted);
   Dashboard.Button(g,l.Copy,new UiAction("Копировать отчёт") {Enabled=true},"diagnostics-copy",hot,pressed,-1,true);
   Dashboard.Button(g,l.Clear,new UiAction("Очистить") {Enabled=true},"diagnostics-clear",hot,pressed,-1,false);
   if(focus==52 || focus==53) Dashboard.Line(g,RectangleF.Inflate(focus==52?l.Copy:l.Clear,2,2),Palette.Muted,10);
   Dashboard.Fill(g,l.Journal,Palette.Input,12); Dashboard.Line(g,l.Journal,Palette.Border,12);
   Dashboard.Label(g,"Время",new RectangleF(l.Columns.X,l.Columns.Y,80,20),12,Palette.Muted);
   Dashboard.Label(g,"Источник",new RectangleF(l.Columns.X+80,l.Columns.Y,108,20),12,Palette.Muted);
   Dashboard.Label(g,"Событие",new RectangleF(l.Columns.X+188,l.Columns.Y,l.Columns.Width-328,20),12,Palette.Muted);
   Dashboard.Label(g,details.DiagnosticCount+" / 200",l.Count,12,Palette.Muted);
   using(var pen=new Pen(Palette.Border)) g.DrawLine(pen,l.Journal.X+20,l.Journal.Y+40,l.Journal.Right-20,l.Journal.Y+40);
   if(details.DiagnosticCount==0) {
    float y=l.Report.Y+Math.Max(16,(l.Report.Height-100)/2);
    Dashboard.Label(g,"Журнал пока пуст",new RectangleF(l.Report.X+24,y,l.Report.Width-48,32),20,Palette.Text);
    Dashboard.Label(g,"Подключитесь к VPN или запустите проверку серверов.\nЗдесь появятся события текущего запуска.",new RectangleF(l.Report.X+24,y+44,l.Report.Width-48,48),14,Palette.Muted,false,false,true);
   }
   Dashboard.Label(g,details.DiagnosticsPaused?"Пауза обновления · выделен текст":"Адреса и ключи скрыты",l.Hint,12,Palette.Muted);
   Dashboard.Label(g,details.DiagnosticVersion??"",l.Version,11,Palette.Muted);
  }
 }
 public sealed partial class MainForm {
  DiagnosticTextBox diagnosticsText;
  DiagnosticsScrollBar diagnosticsScroll;
  string displayedReport="";
  ThemeMode diagnosticsTheme;
  void UpdateDiagnosticsView() {
   if(!details.SettingsPage || !details.DiagnosticsPage) {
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
   string report=log.Report();
   // Hold the displayed snapshot while text is selected, including queue rollover.
   // Otherwise copying an event can silently copy a different event at that offset.
   bool paused=diagnosticsText.SelectionLength>0;
   if(report!=displayedReport && !paused || diagnosticsTheme!=Palette.Theme) {
    string snapshot=paused?displayedReport:report;
    int start=diagnosticsText.SelectionStart,length=diagnosticsText.SelectionLength;
    int first=diagnosticsText.FirstLine; bool follow=diagnosticsText.Following;
    var rows=DiagnosticsPresentation.Read(snapshot);
    using(var graphics=diagnosticsText.CreateGraphics()) diagnosticsText.Rtf=DiagnosticsPresentation.Format(rows,scale,graphics.DpiX,graphics.DpiY);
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
  void DiagnosticsAction(string id) {
   if(id=="settings-network") details.DiagnosticsPage=false;
   else if(id=="settings-diagnostics") details.DiagnosticsPage=true;
   else if(id=="diagnostics-clear") { if(diagnosticsText!=null) diagnosticsText.Select(0,0); log.Clear(); }
   else if(id=="diagnostics-copy") { try { Clipboard.SetText(log.Report()); } catch { log.Add("Не удалось скопировать отчёт. Повторите попытку."); } }
   UpdateDiagnosticsView(); NotifyAccess(); Invalidate();
  }
  internal void OpenDiagnosticsPreview() { ShowSettings(); DiagnosticsAction("settings-diagnostics"); }
 }
}
