using System;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace Luna {
 internal static class WindowPanelTests {
  const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
  static object Get(MainForm f,string field) { return typeof(MainForm).GetField(field,Hidden).GetValue(f); }
  static void Set(MainForm f,string field,object value) { typeof(MainForm).GetField(field,Hidden).SetValue(f,value); }
  static object Call(MainForm f,string method,params object[] args) { return typeof(MainForm).GetMethod(method,Hidden).Invoke(f,args); }
  static void WithWindow(ThemeMode mode,Action<MainForm,DashboardDetails> body) {
   var context=SynchronizationContext.Current; var saved=Palette.Theme;
   try {
    var settings=new Settings { Theme=mode,Servers=Subscriptions.Parse("trojan://synthetic@example.invalid:443#NL%20Amsterdam").Servers,Selected=0 };
    using(var form=new MainForm(settings)) {
     var handle=form.Handle;
     body(form,(DashboardDetails)Get(form,"details"));
    }
   } finally { SynchronizationContext.SetSynchronizationContext(context);Palette.Theme=saved; }
  }
  static int Hit(MainForm f,float x,float y) {
   float scale=(float)Get(f,"scale");
   Point p=f.PointToScreen(new Point((int)(x*scale),(int)(y*scale)));
   object[] args={Message.Create(f.Handle,0x84,IntPtr.Zero,(IntPtr)((p.Y<<16)|(p.X&65535)))};
   Call(f,"WndProc",args);
   return (int)((Message)args[0]).Result;
  }
  static void Click(MainForm f,RectangleF r) {
   float scale=(float)Get(f,"scale");
   var e=new MouseEventArgs(MouseButtons.Left,1,(int)((r.Left+r.Width/2)*scale),(int)((r.Top+r.Height/2)*scale),0);
   Call(f,"OnMouseDown",e);Call(f,"OnMouseUp",e);
  }
  internal static void Run(Action<string,Action> test,Action<bool> assert) {
   test("Panel country, last measured latency and pending states use session data",delegate {
    var p=new WindowPanel();
    var server=new Server { Name="NL Amsterdam",Host="example.invalid" };
    p.Update("CONNECTED",true,server,61,0);
    p.Tick(1);
    assert(p.Caption=="Нидерланды" && p.Delay=="61 мс" && p.Summary(944).Width==226);
    p.Update("CONNECTED",true,server,null,2);assert(p.Delay=="");
    p.Update("VERIFYING",false,server,null,3);assert(p.Caption=="Проверяем связь" && p.Delay=="");
    p.Update("BLOCKED",false,server,null,4);assert(p.Caption==Dashboard.ConnectionText("BLOCKED",false));
    p.Expand(true,4);p.Tick(4.12);assert(p.Expansion>0 && p.Expansion<1 && p.Overlay);
    p.Expand(false,4.12);p.Tick(5);assert(!p.Animating && !p.Overlay);
   });
   test("Panel keeps Windows title dragging separate from the new hit targets",delegate {
    WithWindow(ThemeMode.Dark,(f,d)=> {
     int w=((DashboardLayout)typeof(MainForm).GetProperty("LayoutNow",Hidden).GetValue(f,null)).Size.Width;
     assert(Hit(f,170,24)==2 && Hit(f,w/2,24)==1 && Hit(f,w-215,23)==1 && Hit(f,w-180,23)==1);
     Click(f,d.Panel.Summary(w));d.Panel.Tick(10);
     assert(d.Panel.Open && d.Panel.Expansion==1 && Get(f,"addressLookup")==null);
     assert((string)Call(f,"HitAction",new PointF(w/2,244))=="panel-connect");
     Click(f,new RectangleF(40,120,12,12));assert(!d.Panel.Open && Get(f,"connection")==null);
    });
   });
   test("Mini window preserves bounds, pin, settings and connection in all themes",delegate {
    foreach(ThemeMode theme in Enum.GetValues(typeof(ThemeMode))) WithWindow(theme,(f,d)=> {
     var original=f.Bounds; var minimum=f.MinimumSize;var max=f.MaximumSize;
     float scale=(float)Get(f,"scale");int w=(int)(f.ClientSize.Width/scale);
     var expected=new Size((int)Math.Ceiling(510*scale),(int)Math.Ceiling(64*scale));
     using(var connection=new Connection(false)) {
      Set(f,"connection",connection);Set(f,"state","CONNECTED");Call(f,"UpdateControls");
      Click(f,d.Panel.Pin(w));assert(d.Panel.Pinned && f.TopMost);
      Click(f,d.Panel.Mode(w));assert(d.Panel.Compact && f.ClientSize==expected && f.MinimumSize==expected && f.MaximumSize==expected);
      assert(Hit(f,25,30)==2 && Hit(f,114,30)==1 && Hit(f,434,30)==1);
      assert(f.AccessibilityObject.GetChildCount()==4 && f.Region!=null && !f.Region.IsVisible(0,0));
      assert(!connection.Cancelled && Object.ReferenceEquals(connection,Get(f,"connection")));
      Click(f,d.Panel.Summary(510));assert(d.Panel.Open && !d.Panel.Compact && f.Bounds==original && f.TopMost);
      assert(f.MinimumSize==minimum && f.MaximumSize==max && !connection.Cancelled);
      Call(f,"SetPanelOpen",false,false);Click(f,d.Panel.Pin(w));assert(!f.TopMost);
      Call(f,"ShowSettings");Click(f,d.Panel.Mode(w));assert(d.Panel.Compact);
      object[] key={new Message(),Keys.Escape};Call(f,"ProcessCmdKey",key);
      assert(!d.Panel.Compact && d.SettingsPage && f.Bounds==original);
      Call(f,"BackToMain");Click(f,d.Panel.Mode(w));
      Click(f,d.Panel.Power(510));assert(connection.Cancelled && !d.Tunnel.Active);
      Set(f,"connection",null);
     }
    });
   });
   test("Panel address accepts only canonical IPv4 and never starts a cancelled request",delegate {
    assert(PanelAddress.Parse("203.0.113.42\n")=="203.0.113.42");
    foreach(string text in new[]{null,"","127.1","1.2.3.400","<html>","::1","1.2.3.4 more","1.2.3.4\n5.6.7.8"})
     assert(PanelAddress.Parse(text)==null);
    assert(PanelAddress.Read(new CancellationToken(true))==null);
   });
   test("Panel reset cancels expansion, restores maximization and keeps keyboard actions in the mini window",delegate {
    WithWindow(ThemeMode.Light,(f,d)=> {
     var original=f.Bounds;
     f.WindowState=FormWindowState.Maximized;
     Call(f,"SetPanelOpen",true,true);
     d.Panel.Tick(10);
     assert(d.Panel.Open && d.Panel.Expansion==1);
     Call(f,"OnDeactivate",EventArgs.Empty);
     d.Panel.Tick(10);
     assert(!d.Panel.Overlay && !d.Panel.Animating);
     Call(f,"SetCompact",true);
     assert(f.WindowState==FormWindowState.Normal && d.Panel.Compact);
     Call(f,"FocusAction","panel",true);
     object[] tab={new Message(),Keys.Tab};Call(f,"ProcessCmdKey",tab);
     object[] enter={new Message(),Keys.Enter};Call(f,"ProcessCmdKey",enter);
     assert(f.TopMost && d.Panel.Pinned);
     Call(f,"ProcessCmdKey",tab);Call(f,"ProcessCmdKey",enter);
     assert(f.WindowState==FormWindowState.Maximized && !d.Panel.Compact && f.TopMost);
     f.WindowState=FormWindowState.Normal;
     assert(f.Bounds==original);
    });
   });
   test("Compact panel hides the server browser and restores the active filter on Escape",delegate {
    foreach(ThemeMode theme in Enum.GetValues(typeof(ThemeMode))) WithWindow(theme,(f,d)=> {
     Call(f,"BeginSearch");
     var field=(TextBox)Get(f,"searchInput");field.Text="Amsterdam";
     Call(f,"SetCompact",true);
     assert(Get(f,"searchInput")==null && d.Panel.Compact);
     object[] find={new Message(),Keys.Control|Keys.F};Call(f,"ProcessCmdKey",find);
     assert(Get(f,"searchInput")==null);
     object[] key={new Message(),Keys.Escape};Call(f,"ProcessCmdKey",key);
     assert(!d.Panel.Compact && ((DashboardList)Get(f,"servers")).Query=="Amsterdam");
    });
   });
  }
 }
}
