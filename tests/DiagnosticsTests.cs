using System;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
namespace Luna {
 internal static class DiagnosticsTests {
  internal static void Run(Action<string,Action> test,Action<bool> assert) {
   test("Journal presentation separates metadata without interpreting literal RTF or losing Unicode",delegate {
    var context=System.Threading.SynchronizationContext.Current;
    try {
    var journal=new Diagnostics(); journal.Add(DiagnosticEvents.Message("DIAG2 2 Xray 250 XRAY_READY"));
    journal.Add(DiagnosticEvents.Message("DIAG2 2 sing-box 6000 TIMEOUT")); journal.Add("literal \\rtf1 {текст}\nпродолжение");
    var rows=DiagnosticsPresentation.Read(journal.Report());
    assert(rows.Count==3 && rows[0].Source=="Xray" && rows[0].Meta.Contains("250") && !rows[0].Failure);
    assert(rows[1].Source=="sing-box" && rows[1].Failure && rows[1].Message.Contains("время"));
    using(var box=new DiagnosticTextBox()) {
     var handle=box.Handle; box.Rtf=DiagnosticsPresentation.Format(rows,1,96,96);
     assert(box.Text.Contains("literal \\rtf1 {текст}") && box.Text.Contains("Локальный мост") && !box.Text.Contains("Без URI"));
     assert(box.ReadOnly && box.WordWrap && box.ScrollBars==System.Windows.Forms.RichTextBoxScrollBars.None);
    }
    } finally {System.Threading.SynchronizationContext.SetSynchronizationContext(context);}
   });
   test("Themed journal scroll preserves selection and reading position across append",delegate {
    var context=System.Threading.SynchronizationContext.Current;
    try { using(var form=new MainForm(new Settings())) {
     var handle=form.Handle; var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
     var journal=(Diagnostics)form.GetType().GetField("log",flags).GetValue(form);
     for(int i=0;i<100;i++) journal.Add("event-"+i);
     form.OpenDiagnosticsPreview();
     var box=(DiagnosticTextBox)form.GetType().GetField("diagnosticsText",flags).GetValue(form);
     assert(box.MaximumLine>0); box.Select(box.Text.IndexOf("event-20",StringComparison.Ordinal),8);
     box.ScrollToLine(0); assert(box.SelectedText=="event-20" && box.FirstLine==0);
     box.Select(0,0); box.Following=false; journal.Add("new-event");
     form.GetType().GetMethod("UpdateDiagnosticsView",flags).Invoke(form,null);
     assert(box.FirstLine==0 && box.Text.Contains("new-event"));
     box.Following=true; journal.Add("newest-event"); form.GetType().GetMethod("UpdateDiagnosticsView",flags).Invoke(form,null);
     assert(box.FirstLine==box.MaximumLine && box.Text.Contains("newest-event"));
    }} finally {System.Threading.SynchronizationContext.SetSynchronizationContext(context);}
   });
   test("Attempt diagnostics carry only validated stage source and monotonic duration",delegate {
    string frame="DIAG2 12 Xray 250 XRAY_READY";
    string message=DiagnosticEvents.Message(frame);
    assert(message.Contains("12") && message.Contains("Xray") && message.Contains("250") && message.Contains("Локальный мост"));
    assert(DiagnosticEvents.Message("DIAG2 1 sing-box 15 TIMEOUT")!="");
    foreach(string invalid in new[]{"DIAG2 0 shell 2 CONFIG_READY","DIAG2 1 secret.invalid 2 CONFIG_READY","DIAG2 1 Xray -1 XRAY_READY","DIAG2 1 Xray 99999999999 XRAY_READY","DIAG2 1 Xray 1 XRAY_READY\nsecret","DIAG2 1 Xray 1 secret.invalid","DIAG2 1 Xray 1 XRAY_READY password=hidden"}) assert(DiagnosticEvents.Message(invalid)=="");
   });
   test("Diagnostics tab remains usable while busy and returns to network settings",delegate {
    var context=System.Threading.SynchronizationContext.Current;
    try { using(var form=new MainForm(new Settings())) {
     var handle=form.Handle; var f=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
     Action<string> action=id=>form.GetType().GetMethod("RunAction",f).Invoke(form,new object[]{id});
     form.GetType().GetField("busy",f).SetValue(form,true);
     action("settings"); action("settings-diagnostics");
     var box=(System.Windows.Forms.RichTextBox)form.GetType().GetField("diagnosticsText",f).GetValue(form);
     assert(box!=null && box.ReadOnly && box.Multiline && ((Diagnostics)form.GetType().GetField("log",f).GetValue(form)).Report().Contains("VPN 1.06"));
     var log=(Diagnostics)form.GetType().GetField("log",f).GetValue(form); log.Add("synthetic-event");
     form.GetType().GetMethod("UpdateDiagnosticsView",f).Invoke(form,null); assert(box.Text.Contains("synthetic-event"));
     box.Select(box.Text.IndexOf("synthetic-event",StringComparison.Ordinal),"synthetic-event".Length);
     for(int i=0;i<205;i++) log.Add("rollover-"+i);
     form.GetType().GetMethod("UpdateDiagnosticsView",f).Invoke(form,null);
     assert(box.SelectedText=="synthetic-event" && !box.Text.Contains("rollover-204"));
     box.Select(0,0); form.GetType().GetMethod("UpdateDiagnosticsView",f).Invoke(form,null);
     assert(box.Text.Contains("rollover-204") && !box.Text.Contains("synthetic-event"));
     form.ConfirmClear=()=>true;action("diagnostics-clear"); assert(!box.Text.Contains("synthetic-event"));
     action("settings-network");
     var details=(DashboardDetails)form.GetType().GetField("details",f).GetValue(form); assert(!details.DiagnosticsPage);
     action("back"); assert(!details.SettingsPage);
    }} finally {System.Threading.SynchronizationContext.SetSynchronizationContext(context);}
   });
   test("UI records a terminal failure before disposing the cancelled session and ignores stale frames",delegate {
    var before=System.Threading.SynchronizationContext.Current;
    try { using(var form=new MainForm(new Settings())) using(var current=new Connection(false)) {
     var handle=form.Handle;var flags=BindingFlags.Instance|BindingFlags.NonPublic;
     var field=typeof(MainForm).GetField("connection",flags);
     var log=(Diagnostics)typeof(MainForm).GetField("log",flags).GetValue(form);
     field.SetValue(form,current);
     form.ReceiveConnectionStatus(current,"DIAG2 1 shell 2 SERVICE_FAILED");
     current.Stop();
     form.ReceiveConnectionStatus(current,"CONNECTED");
     form.ReceiveConnectionStatus(current,"ERROR_STOP");
     field.SetValue(form,null);
     form.ReceiveConnectionStatus(current,"DIAG2 1 shell 3 PROBE_OK");
     string report=log.Report();
     assert(report.Contains("SERVICE_FAILED") && report.Contains("ERROR_STOP") && report.Contains(SessionFault.MainMessage("ERROR_STOP")));
     assert(!report.Contains("CONNECTED") && !report.Contains("PROBE_OK"));
    }} finally {System.Threading.SynchronizationContext.SetSynchronizationContext(before);}
   });
   test("Failed local checks are highlighted separately from successful measurements",delegate {
    var log=new Diagnostics();
    foreach(string status in new[]{"Доступен","Нет ответа","Ошибка проверки"}) log.AddCheck("Сервер #1 · "+status+" · LOCAL_PROXY");
    var rows=DiagnosticsPresentation.Read(log.Report(true));
    assert(rows.Count==3 && !rows[0].Failure && rows[1].Failure && rows[2].Failure);
   });
   test("Switching diagnostics releases the old text selection and clears only the visible journal",delegate {
    var context=System.Threading.SynchronizationContext.Current;
    try { using(var form=new MainForm(new Settings())) {
     var handle=form.Handle; var flags=BindingFlags.Instance|BindingFlags.NonPublic;
     var log=(Diagnostics)typeof(MainForm).GetField("log",flags).GetValue(form);
     var details=(DashboardDetails)typeof(MainForm).GetField("details",flags).GetValue(form);
     Action<string> action=id=>typeof(MainForm).GetMethod("RunAction",flags).Invoke(form,new object[]{id});
     Func<string> report=()=>(string)typeof(MainForm).GetMethod("CurrentDiagnosticReport",flags).Invoke(form,null);
     log.Add("session-first"); log.AddCheck("check-first"); log.AddCheck("check-second");
     form.OpenDiagnosticsPreview();
     var box=(DiagnosticTextBox)typeof(MainForm).GetField("diagnosticsText",flags).GetValue(form);
     assert(!details.DiagnosticChecks && details.DiagnosticCount==1 && box.Text.Contains("session-first"));
     string snapshot=report();
     assert(snapshot==log.Report() && snapshot.Contains("\r\nЖурнал подключений\r\n") && !box.Text.Contains("Журнал подключений"));
     box.Select(box.Text.IndexOf("session-first",StringComparison.Ordinal),"session-first".Length);
     log.Add("session-second");
     typeof(MainForm).GetMethod("UpdateDiagnosticsView",flags).Invoke(form,null);
     assert(details.DiagnosticsPaused && !box.Text.Contains("session-second") && report()==snapshot);
     action("diagnostics-checks");
     assert(details.DiagnosticChecks && !details.DiagnosticsPaused && box.SelectionLength==0);
     assert(details.DiagnosticCount==2 && box.Text.Contains("check-second") && !box.Text.Contains("session-first"));
     assert(report()==log.Report(true) && report().Contains("\r\nЖурнал проверок\r\n") && !box.Text.Contains("Журнал проверок"));
     box.Select(box.Text.IndexOf("check-first",StringComparison.Ordinal),"check-first".Length);
     form.ConfirmClear=()=>true;action("diagnostics-clear");
     assert(details.DiagnosticCount==0 && !details.DiagnosticsPaused && !box.Text.Contains("check-first"));
     assert(DiagnosticsPresentation.Read(log.Report(true)).Count==0);
     action("diagnostics-sessions");
     assert(!details.DiagnosticChecks && details.DiagnosticCount==2 && box.Text.Contains("session-second"));
     assert(report()==log.Report() && report().Contains("session-second"));
     log.AddCheck("check-after-clear"); form.ConfirmClear=()=>true;action("diagnostics-clear");
     assert(details.DiagnosticCount==0 && log.Report(true).Contains("check-after-clear"));
    }} finally {System.Threading.SynchronizationContext.SetSynchronizationContext(context);}
   });
   test("History selects, freezes, exports and clears its own report in every theme",delegate {
    var context=System.Threading.SynchronizationContext.Current;
    try { foreach(ThemeMode theme in Enum.GetValues(typeof(ThemeMode))) using(var form=new MainForm(new Settings {Theme=theme})) {
     var handle=form.Handle; var flags=BindingFlags.Instance|BindingFlags.NonPublic;
     var log=(Diagnostics)typeof(MainForm).GetField("log",flags).GetValue(form);
     var details=(DashboardDetails)typeof(MainForm).GetField("details",flags).GetValue(form);
     Action<string> action=id=>typeof(MainForm).GetMethod("RunAction",flags).Invoke(form,new object[]{id});
     Func<string> report=()=>(string)typeof(MainForm).GetMethod("CurrentDiagnosticReport",flags).Invoke(form,null);
     log.Add("session-only"); log.AddCheck("check-only");
     log.History.Observe(ConnectionEvent.Parse("CONNECTED"),DateTime.Now,100);
     form.OpenDiagnosticsPreview();
     var layout=new DiagnosticsLayout((DashboardLayout)typeof(MainForm).GetProperty("LayoutNow",flags).GetValue(form,null));
     var point=new System.Drawing.PointF(layout.History.Left+10,layout.History.Top+10);
     string hit=(string)typeof(MainForm).GetMethod("NetworkSettingsHit",flags).Invoke(form,new object[]{point});
     assert(hit=="diagnostics-history"); action(hit);
     var box=(DiagnosticTextBox)typeof(MainForm).GetField("diagnosticsText",flags).GetValue(form);
     string snapshot=report();
     assert(details.DiagnosticHistory && !details.DiagnosticChecks && details.DiagnosticCount==1);
     assert(snapshot==log.History.Report() && snapshot.Contains("История соединений"));
     assert(box.AccessibleName=="История соединений" && box.Text.Length>8 && !box.Text.Contains("Клиент"));
     assert(!snapshot.Contains("session-only") && !snapshot.Contains("check-only"));
     box.Select(0,8); log.History.Observe(ConnectionEvent.Parse("ERROR_NETWORK"),DateTime.Now.AddSeconds(1),1100);
     typeof(MainForm).GetMethod("UpdateDiagnosticsView",flags).Invoke(form,null);
     assert(details.DiagnosticsPaused && report()==snapshot && log.History.Report()!=snapshot);
     action("diagnostics-checks");
     assert(details.DiagnosticChecks && !details.DiagnosticHistory && box.SelectionLength==0 && box.Text.Contains("check-only"));
     action(hit); form.ConfirmClear=()=>true;action("diagnostics-clear");
     assert(details.DiagnosticCount==0 && !details.DiagnosticsPaused && DiagnosticsPresentation.Read(report()).Count==0);
     assert(log.Report().Contains("session-only") && log.Report(true).Contains("check-only"));
     action("diagnostics-sessions"); assert(box.Text.Contains("session-only"));
    }} finally {System.Threading.SynchronizationContext.SetSynchronizationContext(context);}
   });
   test("History keeps multiline recovery details inside one RTF event without a redundant source column",delegate {
    var context=System.Threading.SynchronizationContext.Current;
    try { using(var box=new DiagnosticTextBox()) {
     var handle=box.Handle;
     var rows=DiagnosticsPresentation.Read("VPN 1.06\r\n\r\n14:22:23  Восстановление\r\nПопыток 2\r\nKill Switch сработал");
     assert(rows.Count==1);
     box.Rtf=DiagnosticsPresentation.Format(rows,1.5f,144,144,true);
     // RichEdit exposes RTF soft line breaks as vertical tabs on Windows.
     assert(box.Text.Replace('\v','\n').Contains("14:22:23\tВосстановление\nПопыток 2\nKill Switch сработал"));
    }} finally {System.Threading.SynchronizationContext.SetSynchronizationContext(context);}
   });
   test("Diagnostic journals form an accessible radio group with a single tab stop while busy",delegate {
    var context=System.Threading.SynchronizationContext.Current;
    try { using(var form=new MainForm(new Settings())) {
     var handle=form.Handle; var flags=BindingFlags.Instance|BindingFlags.NonPublic;
     typeof(MainForm).GetField("busy",flags).SetValue(form,true);
     form.OpenDiagnosticsPreview();
     var root=form.AccessibilityObject;
     var choices=Enumerable.Range(0,root.GetChildCount()).Select(i=>root.GetChild(i)).Where(n=>n.Role==AccessibleRole.RadioButton).ToArray();
     assert(choices.Length==3 && choices.All(n=>(n.State&AccessibleStates.Focusable)!=0));
     var sessions=choices.Single(n=>n.Name=="Подключения"); var checks=choices.Single(n=>n.Name=="Проверки");
     var history=choices.Single(n=>n.Name=="История соединений");
     Func<AccessibleObject> selected=()=>choices.Single(n=>(n.State&AccessibleStates.Checked)!=0);
     assert(selected()==sessions && !sessions.Bounds.IntersectsWith(checks.Bounds));
     Action<Keys> key=k=>typeof(MainForm).GetMethod("ProcessCmdKey",flags).Invoke(form,new object[]{new Message(),k});
     Func<int> focus=()=>(int)typeof(MainForm).GetField("focus",flags).GetValue(form);
     Func<string,int> id=name=>(int)typeof(MainForm).GetMethod("FocusId",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{name});
     int sessionId=id("diagnostics-sessions"),checkId=id("diagnostics-checks"),historyId=id("diagnostics-history");
     assert(sessionId>=0 && checkId>=0 && historyId>=0 && sessionId!=checkId && sessionId!=historyId && checkId!=historyId);
     for(int i=0;i<root.GetChildCount() && focus()!=sessionId;i++) key(Keys.Tab);
     assert(focus()==sessionId);
     key(Keys.Tab); assert(focus()!=checkId && focus()!=sessionId && focus()!=historyId);
     key(Keys.Shift|Keys.Tab); assert(focus()==sessionId);
     key(Keys.Right); assert(focus()==checkId && selected()==checks);
     key(Keys.Down); assert(focus()==historyId && selected()==history);
     key(Keys.Tab); key(Keys.Shift|Keys.Tab); assert(focus()==historyId);
     key(Keys.Right); assert(focus()==sessionId && selected()==sessions);
     key(Keys.Left); assert(focus()==historyId && selected()==history);
     key(Keys.Up); assert(focus()==checkId && selected()==checks);
     history.DoDefaultAction(); Application.DoEvents(); assert(selected()==history);
     checks.DoDefaultAction(); Application.DoEvents(); assert(selected()==checks);
     sessions.DoDefaultAction(); Application.DoEvents(); assert(selected()==sessions);
    }} finally {System.Threading.SynchronizationContext.SetSynchronizationContext(context);}
   });
   test("Diagnostics layout fits minimum and scaled window without overlapping tabs",delegate {
    foreach(var size in new[]{new System.Drawing.Size(900,640),new System.Drawing.Size(1040,720)}) {
     var d=new DashboardLayout(size); var l=new DiagnosticsLayout(d);
     assert(d.SettingsPage.Contains(l.Report) && l.Report.Height>200);
     assert(!l.Network.IntersectsWith(l.Diagnostics) && !l.Copy.IntersectsWith(l.Clear) && !l.Hint.IntersectsWith(l.Report));
     assert(d.SettingsPage.Contains(l.Sessions) && d.SettingsPage.Contains(l.Checks) && d.SettingsPage.Contains(l.History));
     assert(l.Sessions.Right<l.Checks.Left && l.Checks.Right<l.History.Left && l.History.Bottom<l.Copy.Top);
     assert(l.Diagnostics.Right<l.Sessions.Left && l.Checks.Bottom<l.Subtitle.Top && l.Subtitle.Bottom<l.Journal.Top);
    }
    var layout=new DiagnosticsLayout(new DashboardLayout(new System.Drawing.Size(900,640)));
    using(var bitmap=new System.Drawing.Bitmap(1,1)) using(var g=System.Drawing.Graphics.FromImage(bitmap))
    foreach(float scale in new[]{1f,1.25f,1.5f,2f}) using(var font=UiFonts.Get(14*scale,true)) {
     for(int i=0;i<layout.Tabs.Length;i++) {
      var measured=TextRenderer.MeasureText(g,DiagnosticsView.Titles[i],font,System.Drawing.Size.Empty,TextFormatFlags.NoPadding|TextFormatFlags.SingleLine);
      assert(measured.Width<=(layout.Tabs[i].Width-16)*scale && measured.Height<=layout.Tabs[i].Height*scale);
     }
    }
   });
   test("Diagnostic IPC accepts only known codes and never raw core lines",delegate {
    assert(DiagnosticEvents.Message("DIAG CONFIG_READY")!="");
    foreach(string input in new[]{"DIAG secret.invalid password=hidden","DIAG CONFIG_READY\nsecret","DIAG CONFIG_READY:secret","CONNECTED","DIAG "}) assert(DiagnosticEvents.Message(input)=="");
    assert(DiagnosticEvents.FromCore("dial tcp secret.invalid:443: i/o timeout") == "TIMEOUT");
    assert(DiagnosticEvents.FromCore("REALITY: received real certificate secret.invalid") == "REALITY");
    assert(DiagnosticEvents.FromCore("lookup secret.invalid: no such host") == "DNS");
    assert(DiagnosticEvents.FromCore("handshake failed for secret.invalid") == "TLS");
    assert(DiagnosticEvents.FromCore("arbitrary secret") == "");
   });
   test("Hysteria2 diagnostics recognize QUIC failures without copying addresses or secrets",delegate {
    var journal=new Diagnostics();
    var events=new AttemptDiagnostics(1,frame=>journal.Add(DiagnosticEvents.Message(frame)));
    events.Emit("QUIC_START");
    events.Emit(DiagnosticEvents.FromHysteriaCore("secret.invalid: timeout: handshake did not complete"),"sing-box");
    events.Emit(DiagnosticEvents.FromHysteriaCore("CRYPTO_ERROR 0x12a: x509 validation failed for secret.invalid"),"sing-box");
    events.Emit(DiagnosticEvents.FromHysteriaCore("timeout: no recent network activity"),"sing-box");
    events.Emit(DiagnosticEvents.FromHysteriaCore("authentication failed, status code: 404"),"sing-box");
    events.Emit("QUIC_UNCONFIRMED");
    assert(DiagnosticEvents.FromHysteriaCore("TLS handshake failed for HTTPS origin secret.invalid")=="");
    string report=journal.Report(); var rows=DiagnosticsPresentation.Read(report);
    assert(!report.Contains("secret.invalid") && !report.Contains("0x12a") && !report.Contains("404"));
    assert(rows.Count==5 && !rows[0].Failure && rows[1].Failure && rows[2].Failure && rows[3].Failure && rows[4].Failure);
   });
   test("Diagnostics retain a bounded journal and clear without losing header",delegate {
    var log=new Diagnostics(); for(int i=0;i<205;i++) log.Add("event-"+i+";");
    string report=log.Report(); assert(!report.Contains("event-0;") && report.Contains("event-204;"));
    log.Clear(); assert(!log.Report().Contains("event-") && log.Report().Contains("VPN 1.06"));
   });
   test("Ten thousand server checks cannot displace connection events or leak into their export",delegate {
    var log=new Diagnostics(); log.Add("session-start"); var before=log.Report();
    for(int i=0;i<10000;i++) log.AddCheck("check-"+i);
    assert(log.Report()==before && log.Report(false)==before);
    string checks=log.Report(true);
    var rows=DiagnosticsPresentation.Read(checks);
    assert(checks.StartsWith("VPN 1.06 | sing-box ") && !checks.Contains("session-start"));
    assert(rows.Count==200 && rows[0].Message=="check-9800" && rows[199].Message=="check-9999");
    for(int i=0;i<300;i++) log.Add("session-"+i);
    assert(log.Report(true)==checks && DiagnosticsPresentation.Read(log.Report()).Count==200);
    log.Clear(); assert(DiagnosticsPresentation.Read(log.Report(false)).Count==0 && log.Report(true)==checks);
    log.Add("keep-session"); log.Clear(true);
    assert(log.Report().Contains("keep-session") && DiagnosticsPresentation.Read(log.Report(true)).Count==0);
    assert(log.Report(true).StartsWith("VPN 1.06 | sing-box "));
   });
   test("The journal highlights startup errors, tunnel loss and blocked traffic",delegate {
    var codes=new[]{"WFP_FAILED","SERVICE_FAILED","SING_VERIFY_FAILED","XRAY_VERIFY_FAILED","SING_START_FAILED","XRAY_START_FAILED","WORKER_FAILED","FINAL_CONFIG_FAILED","TUN_LOST","KILL_SWITCH_BLOCK"};
    var log=new Diagnostics();
    foreach(string code in codes) log.Add(DiagnosticEvents.Message("DIAG2 1 shell 12 "+code));
    var rows=DiagnosticsPresentation.Read(log.Report());
    assert(rows.Count==codes.Length && rows.All(row=>row.Failure && row.Message.Length>0));
   });
  }
 }
}
