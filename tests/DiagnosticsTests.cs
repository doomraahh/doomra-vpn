using System;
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
     assert(box!=null && box.ReadOnly && box.Multiline && ((Diagnostics)form.GetType().GetField("log",f).GetValue(form)).Report().Contains("VPN 0.75"));
     var log=(Diagnostics)form.GetType().GetField("log",f).GetValue(form); log.Add("synthetic-event");
     form.GetType().GetMethod("UpdateDiagnosticsView",f).Invoke(form,null); assert(box.Text.Contains("synthetic-event"));
     box.Select(box.Text.IndexOf("synthetic-event",StringComparison.Ordinal),"synthetic-event".Length);
     for(int i=0;i<205;i++) log.Add("rollover-"+i);
     form.GetType().GetMethod("UpdateDiagnosticsView",f).Invoke(form,null);
     assert(box.SelectedText=="synthetic-event" && !box.Text.Contains("rollover-204"));
     box.Select(0,0); form.GetType().GetMethod("UpdateDiagnosticsView",f).Invoke(form,null);
     assert(box.Text.Contains("rollover-204") && !box.Text.Contains("synthetic-event"));
     action("diagnostics-clear"); assert(!box.Text.Contains("synthetic-event"));
     action("settings-network");
     var details=(DashboardDetails)form.GetType().GetField("details",f).GetValue(form); assert(!details.DiagnosticsPage);
     action("back"); assert(!details.SettingsPage);
    }} finally {System.Threading.SynchronizationContext.SetSynchronizationContext(context);}
   });
   test("Diagnostics layout fits minimum and scaled window without overlapping tabs",delegate {
    foreach(var size in new[]{new System.Drawing.Size(900,640),new System.Drawing.Size(1040,720)}) {
     var d=new DashboardLayout(size); var l=new DiagnosticsLayout(d);
     assert(d.SettingsPage.Contains(l.Report) && l.Report.Height>200);
     assert(!l.Network.IntersectsWith(l.Diagnostics) && !l.Copy.IntersectsWith(l.Clear) && !l.Hint.IntersectsWith(l.Report));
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
    log.Clear(); assert(!log.Report().Contains("event-") && log.Report().Contains("VPN 0.75"));
   });
  }
 }
}
