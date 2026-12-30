using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Luna {
 internal static class ThemeTests {
  const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
  static object Call(MainForm form,string method,params object[] args) {
   return typeof(MainForm).GetMethod(method,Hidden).Invoke(form,args);
  }
  static void WithForm(Action<MainForm,Settings> body) {
   var context=SynchronizationContext.Current; var theme=Palette.Theme;
   try {
    var settings=new Settings();
    using(var form=new MainForm(settings)) {
     var handle=form.Handle;
     Call(form,"ShowSettings"); body(form,settings);
    }
   } finally { Palette.Theme=theme; SynchronizationContext.SetSynchronizationContext(context); }
  }
  static Bitmap Button(ThemeMode theme,bool hover,bool pressed,bool enabled) {
   var previous=Palette.Theme;
   try {
    Palette.Theme=theme;
    var bitmap=new Bitmap(240,52);
    using(var g=Graphics.FromImage(bitmap)) {
     g.Clear(Palette.Surface);
     Dashboard.Button(g,new RectangleF(4,4,232,44),new UiAction("") { Enabled=enabled },
      "connect",hover?"connect":"",pressed?"connect":"",-1,true);
    }
    return bitmap;
   } finally { Palette.Theme=previous; }
  }
  static bool NearNeutral(Color color) {
   return Math.Max(color.R,Math.Max(color.G,color.B))-Math.Min(color.R,Math.Min(color.G,color.B))<=5;
  }
  static double Linear(byte channel) {
   double value=channel/255.0;
   return value<=.04045?value/12.92:Math.Pow((value+.055)/1.055,2.4);
  }
  static double Luminance(Color c) {
   return .2126*Linear(c.R)+.7152*Linear(c.G)+.0722*Linear(c.B);
  }
  internal static void Run(Action<string,Action> test,Action<bool> assert) {
   test("Legacy settings and both themes survive a protected snapshot",delegate {
    assert(Json.Read<Settings>("{}").Theme==ThemeMode.Dark);
    assert(Json.Read<Settings>("{\"LightTheme\":true}").Theme==ThemeMode.Light);
    assert(Json.Read<Settings>("{\"BlackTheme\":true}").Theme==ThemeMode.Dark);
    assert(Json.Read<Settings>("{\"GlassTheme\":true}").Theme==ThemeMode.Dark);
    var dir=Path.Combine(Environment.CurrentDirectory,"test-output","theme-"+Guid.NewGuid().ToString("N"));
    var path=Path.Combine(dir,"settings.dat");
    try {
     foreach(ThemeMode theme in Enum.GetValues(typeof(ThemeMode))) {
      var settings=new Settings {Theme=theme}; ProfileStore.Initialize(settings);
      var copy=Storage.Snapshot(settings); settings.Theme=ThemeMode.Dark;
      Storage.Save(path,copy);
      var saved=Storage.Load(path);
      assert(saved.Theme==theme && saved.LightTheme==(theme==ThemeMode.Light));
      assert(!saved.GlassTheme && !saved.LiveGlassTheme);
     }
    } finally { File.Delete(Storage.Backup(path)); if(File.Exists(path)) File.Delete(path); if(Directory.Exists(dir)) Directory.Delete(dir); }
   });
   test("Retired black settings load as dark and preserve later choices on disk",delegate {
    var dir=Path.Combine(Environment.CurrentDirectory,"test-output","theme-black-"+Guid.NewGuid().ToString("N"));
    var path=Path.Combine(dir,"settings.dat");
    try {
     Storage.PrivateDirectory(dir);
     var plain=Encoding.UTF8.GetBytes("{\"BlackTheme\":true,\"LightTheme\":false,\"LiveGlassTheme\":false,\"AutoReconnect\":false}");
     File.WriteAllBytes(path,ProtectedData.Protect(plain,null,DataProtectionScope.CurrentUser));
     var settings=Storage.Load(path);
     assert(settings.Theme==ThemeMode.Dark && !settings.AutoReconnect);
     foreach(var theme in new[]{ThemeMode.Dark,ThemeMode.Light}) {
      settings.Theme=theme;
      Storage.Save(path,Storage.Snapshot(settings));
      var saved=Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser));
      settings=Storage.Load(path);
      assert(settings.Theme==theme && !settings.AutoReconnect && !saved.Contains("BlackTheme"));
     }
    } finally { File.Delete(Storage.Backup(path)); if(File.Exists(path)) File.Delete(path); if(Directory.Exists(dir)) Directory.Delete(dir); }
   });
   test("Retired glass flags load as dark in either field order and disappear from both protected files",delegate {
    var dir=Path.Combine(Environment.CurrentDirectory,"test-output","theme-upgrade-"+Guid.NewGuid().ToString("N"));
    var path=Path.Combine(dir,"settings.dat");
    try {
     Storage.PrivateDirectory(dir);
     foreach(var fields in new[]{"\"LiveGlassTheme\":true","\"GlassTheme\":true,\"LiveGlassTheme\":false","\"LiveGlassTheme\":false,\"GlassTheme\":true",
      "\"LightTheme\":true,\"LiveGlassTheme\":true","\"GlassTheme\":true,\"LightTheme\":true"}) {
      var plain=Encoding.UTF8.GetBytes("{"+fields+",\"Glass\":{\"Transparency\":4,\"Motion\":true},\"GlassFrost\":100,\"AutoReconnect\":false}");
      File.WriteAllBytes(path,ProtectedData.Protect(plain,null,DataProtectionScope.CurrentUser));
      var settings=Storage.Load(path);
      assert(settings.Theme==ThemeMode.Dark && !settings.LightTheme && !settings.LiveGlassTheme && !settings.GlassTheme);
      assert(!settings.AutoReconnect);
      Storage.Save(path,Storage.Snapshot(settings));
      foreach(var file in new[]{path,Storage.Backup(path)}) {
       string saved=Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(file),null,DataProtectionScope.CurrentUser));
       assert(!saved.Contains("Glass") && Storage.Load(file).Theme==ThemeMode.Dark);
      }
      settings.Theme=ThemeMode.Light;
      Storage.Save(path,settings);
      var next=Storage.Load(path);
      assert(next.Theme==ThemeMode.Light && !next.AutoReconnect);
     }
    } finally { File.Delete(Storage.Backup(path)); if(File.Exists(path)) File.Delete(path); if(Directory.Exists(dir)) Directory.Delete(dir); }
   });
   test("Both theme choices have separate hit areas, keyboard navigation and a single checked item",delegate {
    WithForm((form,settings)=> {
     var root=form.AccessibilityObject;
     var choices=Enumerable.Range(0,root.GetChildCount()).Select(i=>root.GetChild(i)).Where(n=>n.Role==AccessibleRole.RadioButton).ToArray();
     assert(choices.Select(n=>n.Name).SequenceEqual(new[]{"Тёмная тема","Светлая тема"}));
     assert(!(bool)Call(form,"EnabledAction","theme-glass") && !(bool)Call(form,"EnabledAction","theme-black"));
     var layout=(DashboardLayout)typeof(MainForm).GetProperty("LayoutNow",Hidden).GetValue(form,null);
     var rects=new NetworkSettingsLayout(layout).Themes;
     for(int i=0;i<rects.Length;i++) {
      var point=new PointF(rects[i].X+10,rects[i].Y+12);
      string id=(string)Call(form,"HitAction",point);
      assert(id==NetworkSettingsLayout.ThemeActions[i]);
      Call(form,"RunAction",id);
      assert((int)settings.Theme==i && Palette.Theme==settings.Theme);
      assert(choices.Single(n=>(n.State&AccessibleStates.Checked)!=0)==choices[i]);
     }
     assert(form.BackColor==LightPalette.Background && form.ForeColor==LightPalette.Text);
     Call(form,"FocusAction","theme-light",true);
     Call(form,"ProcessCmdKey",new Message(),Keys.Right); assert(settings.Theme==ThemeMode.Dark);
     Call(form,"ProcessCmdKey",new Message(),Keys.Down); assert(settings.Theme==ThemeMode.Light);
     Call(form,"ProcessCmdKey",new Message(),Keys.Up); assert(settings.Theme==ThemeMode.Dark);
     Call(form,"ProcessCmdKey",new Message(),Keys.Left); assert(settings.Theme==ThemeMode.Light);
     Call(form,"ProcessCmdKey",new Message(),Keys.Tab);
     bool installed=(bool)typeof(MainForm).GetField("installed",Hidden).GetValue(form);
     assert((int)typeof(MainForm).GetField("focus",Hidden).GetValue(form)==(installed?27:(int)typeof(MainForm).GetMethod("FocusId",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{"pref-hidden"})));
     Call(form,"ProcessCmdKey",new Message(),Keys.Shift|Keys.Tab);
     assert((int)typeof(MainForm).GetField("focus",Hidden).GetValue(form)==NetworkSettingsLayout.ThemeFocus+(int)ThemeMode.Light);
     typeof(MainForm).GetField("busy",Hidden).SetValue(form,true);
     Call(form,"RunAction","theme-dark"); assert(settings.Theme==ThemeMode.Light);
    });
   });
   test("Theme labels fit between the swatch and check at minimum width and scaled DPI",delegate {
    var layout=new NetworkSettingsLayout(new DashboardLayout(new Size(900,640)));
    using(var bitmap=new Bitmap(1,1)) using(var g=Graphics.FromImage(bitmap))
    foreach(float scale in new[]{1f,1.25f,1.5f,2f}) foreach(bool bold in new[]{false,true})
    using(var font=UiFonts.Get(13*scale,bold)) {
     for(int i=0;i<layout.Themes.Length;i++) {
      var r=layout.Themes[i];
      var measured=TextRenderer.MeasureText(g,NetworkSettingsLayout.ThemeTitles[i],font,Size.Empty,TextFormatFlags.NoPadding|TextFormatFlags.SingleLine);
      var label=layout.ThemeLabel(i);
      assert(measured.Width<=label.Width*scale && measured.Height<=label.Height*scale);
      assert(layout.ThemePicker.Contains(r) && r.Contains(label) && r.Height==layout.Themes[0].Height);
      assert(layout.General.Contains(r) && !layout.LaunchAtLogin.IntersectsWith(r));
      for(int j=0;j<i;j++) assert(!RectangleF.Inflate(r,2,2).IntersectsWith(layout.Themes[j]));
     }
    }
   });
   test("Removed theme actions cannot be selected or exposed by accessibility",delegate {
    assert(Enum.GetValues(typeof(ThemeMode)).Length==2);
    WithForm((form,settings)=> {
     foreach(string id in new[]{"theme-dark","theme-light"}) {
      Call(form,"RunAction",id);
      var selected=settings.Theme;
      var root=form.AccessibilityObject;
      assert(!Enumerable.Range(0,root.GetChildCount()).Any(i=>(root.GetChild(i).Name??"").ToLowerInvariant().Contains("стекл")));
      foreach(string old in new[]{"theme-apple","theme-live-glass","pref-glass-open","pref-glass-reset","pref-glass-style:1"}) {
       assert(!(bool)Call(form,"EnabledAction",old));
       Call(form,"RunAction",old);assert(settings.Theme==selected);
      }
     }
    });
   });
   test("Both themes share the same scaled window corners",delegate {
    WithForm((form,settings)=> {
     var details=(DashboardDetails)typeof(MainForm).GetField("details",Hidden).GetValue(form);
     var scaleField=typeof(MainForm).GetField("scale",Hidden);
     using(var scratch=new Bitmap(1,1)) using(var g=Graphics.FromImage(scratch)) {
      foreach(float scale in new[]{1f,1.25f,1.5f,2f}) {
       scaleField.SetValue(form,scale);
       form.ClientSize=new Size((int)(960*scale),(int)(680*scale));
       using(var path=Dashboard.Round(new RectangleF(0,0,form.Width,form.Height),14*scale))
       using(var expected=new Region(path)) {
        foreach(var theme in new[]{ThemeMode.Dark,ThemeMode.Light}) {
         settings.Theme=details.Theme=theme;
         Call(form,"UpdateWindowRegion");
         assert(form.Region!=null && form.Region.Equals(expected,g));
        }
       }
      }
     }
    });
   });
   test("Rounded window regions return after resizing and maximization",delegate {
    WithForm((form,settings)=> {
     Call(form,"OnResizeBegin",EventArgs.Empty);
     form.ClientSize=new Size(form.ClientSize.Width+60,form.ClientSize.Height+20);
     assert(form.Region==null);
     Call(form,"OnResizeEnd",EventArgs.Empty);
     assert(form.Region!=null && !form.Region.IsVisible(0,0) && !form.Region.IsVisible(form.Width-1,form.Height-1));
     form.WindowState=FormWindowState.Maximized;
     Call(form,"UpdateWindowRegion"); assert(form.Region==null);
     form.WindowState=FormWindowState.Normal;
     Call(form,"UpdateWindowRegion");
     assert(form.Region!=null && !form.Region.IsVisible(form.Width-1,0) && !form.Region.IsVisible(0,form.Height-1));
    });
   });
   test("The dashboard starts, confirms and cancels the tunnel with the actual connection state",delegate {
    WithForm((form,settings)=> {
     var details=(DashboardDetails)typeof(MainForm).GetField("details",Hidden).GetValue(form);
     var state=typeof(MainForm).GetField("state",Hidden);
     var session=typeof(MainForm).GetField("connection",Hidden);
     var action=(UiAction)typeof(MainForm).GetField("connect",Hidden).GetValue(form);
     details.SettingsPage=false;
     using(var connection=new Connection(false)) {
      session.SetValue(form,connection);
      state.SetValue(form,"CONNECTING"); Call(form,"UpdateControls");
      assert(details.Tunnel.Active && !details.Tunnel.Returning && action.Text=="Отменить");
      state.SetValue(form,"VERIFYING"); Call(form,"UpdateControls");
      assert(details.Tunnel.Returning && !details.Tunnel.Confirmed);
      state.SetValue(form,"CONNECTED"); Call(form,"UpdateControls");
      assert(details.Tunnel.Confirmed && action.Text=="Отключить");
      state.SetValue(form,"SWITCHING"); Call(form,"UpdateControls");
      assert(details.Tunnel.Active && !details.Tunnel.Confirmed && action.Text=="Отменить");
      connection.Stop(); Call(form,"UpdateControls");
      assert(!details.Tunnel.Active);
      session.SetValue(form,null);
     }
    });
   });
   test("Tunnel entry, verification, retries and success pulse stay clear of Kill Switch and connection text",delegate {
    var previous=Palette.Theme;
    try {
     var button=new UiAction("Отменить");
     var start=default(TunnelFrame).Advance("CONNECTING",false,0);
     var verifying=start.Advance("VERIFYING",false,1);
     var success=verifying.Advance("CONNECTED",true,2);
     foreach(var size in new[]{new Size(900,640),new Size(1040,720)}) {
      var layout=new DashboardLayout(size);
      var logo=layout.ConnectionLogo;
      assert(logo.Top>=layout.ProtectionLabel.Bottom+2 && logo.Bottom<=layout.ConnectionStatus.Top-2);
      foreach(ThemeMode theme in Enum.GetValues(typeof(ThemeMode))) foreach(float scale in new[]{1f,1.25f,1.5f,2f}) {
       var details=new DashboardDetails { Theme=theme,ProtectionStatus="Kill Switch включён" };
       int w=(int)Math.Ceiling(layout.ConnectCard.Right*scale),h=(int)Math.Ceiling(layout.ConnectionStatus.Bottom*scale);
       using(var still=new Bitmap(w,h)) using(var moving=new Bitmap(w,h)) {
        Action<Bitmap,string,TunnelFrame> draw=(image,state,frame)=>{
         details.Tunnel=frame;
         using(var g=Graphics.FromImage(image)) {
          g.ScaleTransform(scale,scale);
          Dashboard.DrawConnection(g,layout,button,state,state=="CONNECTED","","",-1,details);
         }
        };
        Action<string,TunnelFrame> check=(state,frame)=>{
         draw(still,state,default(TunnelFrame));draw(moving,state,frame);
         // Compare both text bands and the gap, including antialiased edge pixels.
         for(int y=(int)(layout.ProtectionLabel.Top*scale);y<h;y++) {
          if(y>=Math.Floor(logo.Top*scale) && y<Math.Ceiling(logo.Bottom*scale)) continue;
          for(int x=(int)(logo.Left*scale);x<logo.Right*scale;x++)
           if(still.GetPixel(x,y)!=moving.GetPixel(x,y)) throw new Exception(state+" at "+scale+"x touched text area at "+x+","+y);
         }
        };
        check("CONNECTING",start.Advance("CONNECTING",false,.08));
        check("CONNECTING",start.Advance("CONNECTING",false,.44));
        check("VERIFYING",verifying.Advance("VERIFYING",false,1.8));
        int cx=(int)((logo.Left+logo.Width/2)*scale),cy=(int)((logo.Top+logo.Height/2)*scale);
        assert(still.GetPixel(cx,cy)!=moving.GetPixel(cx,cy));
        check("RETRYING",verifying.Advance("RETRYING",false,4));
        check("SWITCHING",start.Advance("SWITCHING",false,.7));
        foreach(double t in new[]{.1,.35,.6,.85,1.05}) check("CONNECTED",success.Advance("CONNECTED",true,2+t));
       }
      }
     }
    } finally {Palette.Theme=previous;}
   });
   test("Connection animation matches a full frame during partial repaints in both themes",delegate {
    var previous=Palette.Theme;
    try {
     var list=new DashboardList();
     var button=new UiAction("Отменить") { Enabled=true };
     var layout=new DashboardLayout(new Size(900,640));
     foreach(ThemeMode theme in Enum.GetValues(typeof(ThemeMode))) foreach(float scale in new[]{1f,1.25f,1.5f,2f}) {
      var details=new DashboardDetails { Theme=theme };
      int width=(int)(900*scale),height=(int)(640*scale);
      using(var expected=new Bitmap(width,height,System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
      using(var actual=new Bitmap(width,height,System.Drawing.Imaging.PixelFormat.Format32bppPArgb)) {
       details.Tunnel=default(TunnelFrame).Advance("CONNECTING",false,0).Advance("CONNECTING",false,.33);
       using(var g=Graphics.FromImage(actual)) {
        g.ScaleTransform(scale,scale);
        Dashboard.Draw(g,layout,list,button,button,button,"CONNECTING",false,"","",-1,false,details);
       }
       details.Tunnel=details.Tunnel.Advance("VERIFYING",false,.85).Advance("VERIFYING",false,1.44);
       using(var g=Graphics.FromImage(actual)) {
        g.ScaleTransform(scale,scale); g.SetClip(RectangleF.Inflate(layout.ConnectCard,2,2));
        Dashboard.DrawConnection(g,layout,button,"CONNECTING",false,"","",-1,details);
       }
       using(var g=Graphics.FromImage(expected)) {
        g.ScaleTransform(scale,scale);
        Dashboard.Draw(g,layout,list,button,button,button,"CONNECTING",false,"","",-1,false,details);
       }
       for(int y=(int)(74*scale);y<(int)(358*scale);y+=3)
        for(int x=(int)(22*scale);x<(int)(306*scale);x+=3) assert(actual.GetPixel(x,y)==expected.GetPixel(x,y));
      }
     }
    } finally { Palette.Theme=previous; }
   });
   test("Switching from glass preserves the profile, HWID consent, reconnect and motion preferences",delegate {
    var dir=Path.Combine(Environment.CurrentDirectory,"test-output","theme-migration-"+Guid.NewGuid().ToString("N"));
    var path=Path.Combine(dir,"settings.dat");
    try {
     Storage.PrivateDirectory(dir);
     var profile=new SubscriptionProfile { Name="Test",SendDeviceId=false,Servers=Subscriptions.Parse("trojan://synthetic@example.invalid:443#Demo").Servers };
     foreach(bool live in new[]{true,false}) {
      var json=Json.Write(new { LightTheme=!live,LiveGlassTheme=live,Glass=new { Blur=true,Transparency=4 },
       AutoReconnect=false,ReduceMotion=true,DeviceId="synthetic-id",ActiveProfile=profile.Id,ProfilesInitialized=true,Profiles=new[]{profile} });
      File.WriteAllBytes(path,ProtectedData.Protect(Encoding.UTF8.GetBytes(json),null,DataProtectionScope.CurrentUser));
      var settings=Storage.Load(path);
      Storage.Save(path,Storage.Snapshot(settings));
      foreach(var file in new[]{path,Storage.Backup(path)}) {
       var saved=Storage.Load(file);
       assert(saved.Theme==(live?ThemeMode.Dark:ThemeMode.Light) && !saved.AutoReconnect && saved.ReduceMotion);
       assert(saved.DeviceId=="synthetic-id" && saved.ActiveProfile==profile.Id && saved.Profiles.Count==1);
       assert(saved.Profiles[0].SendDeviceId==false && saved.Servers.Count==1 && saved.Servers[0].Host=="example.invalid");
      }
     }
    } finally { File.Delete(Storage.Backup(path)); if(File.Exists(path)) File.Delete(path); if(Directory.Exists(dir)) Directory.Delete(dir); }
   });
   test("Apple 1.05 migrates to light without leaving retired fields in either encrypted file",delegate {
    var dir=Path.Combine(Environment.CurrentDirectory,"test-output","theme-105-"+Guid.NewGuid().ToString("N"));
    var path=Path.Combine(dir,"settings.dat");
    try {
     Storage.PrivateDirectory(dir);
     var profile=new SubscriptionProfile { Name="Test",SendDeviceId=false,Subscription="https://example.invalid/synthetic" };
     foreach(bool glass in new[]{false,true}) {
      var json=Json.Write(new { LightTheme=false,AppleTheme=true,LiveGlassTheme=glass,AutoReconnect=false,
       DeviceId="synthetic-id",CheckOnLaunch=false,ActiveProfile=profile.Id,ProfilesInitialized=true,Profiles=new[]{profile} });
      File.WriteAllBytes(path,ProtectedData.Protect(Encoding.UTF8.GetBytes(json),null,DataProtectionScope.CurrentUser));
      var migrated=Storage.Load(path);
      assert(!migrated.AppleTheme && migrated.Theme==(glass?ThemeMode.Dark:ThemeMode.Light));
      Storage.Save(path,Storage.Snapshot(migrated));
      foreach(string file in new[]{path,Storage.Backup(path)}) {
       var saved=Storage.Load(file);
       string data=Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(file),null,DataProtectionScope.CurrentUser));
       assert(!data.Contains("AppleTheme") && !data.Contains("GlassTheme") && saved.Theme==migrated.Theme);
       assert(saved.ActiveProfile==profile.Id && saved.DeviceId=="synthetic-id" && !saved.CheckOnLaunch && !saved.AutoReconnect);
       assert(ProfileStore.Current(saved).SendDeviceId==false && saved.Subscription==profile.Subscription);
      }
     }
    } finally { File.Delete(Storage.Backup(path));File.Delete(path);if(Directory.Exists(dir)) Directory.Delete(dir); }
   });
   test("Pointer movement across empty settings space does not invalidate the form",delegate {
    WithForm((form,settings)=> {
     var layout=(DashboardLayout)typeof(MainForm).GetProperty("LayoutNow",Hidden).GetValue(form,null);
     float scale=(float)typeof(MainForm).GetField("scale",Hidden).GetValue(form);
     int repaints=0;
     form.Invalidated+=(sender,e)=>repaints++;
     for(int x=5;x<95;x+=5) {
      Call(form,"OnMouseMove",new MouseEventArgs(MouseButtons.None,0,(int)((layout.SettingsPage.X+x)*scale),(int)((layout.SettingsPage.Y+60)*scale),0));
      if(x==5) repaints=0;
     }
     assert(repaints==0);
    });
   });
   test("Dark panels and tray menu use flat fills",delegate {
    var previous=Palette.Theme;
    try {
     var layout=new DashboardLayout(new Size(900,640));
     var action=new UiAction("");
     using(var image=new Bitmap(900,640))
     using(var g=Graphics.FromImage(image)) {
      Dashboard.Draw(g,layout,new DashboardList(),action,action,action,"STOPPED",false,"","",-1,false,new DashboardDetails { Theme=ThemeMode.Dark });
      foreach(var r in new[]{layout.ConnectCard,layout.SelectedCard,layout.ServersCard})
       for(int y=(int)r.Top+18;y<r.Bottom-18;y++) assert(image.GetPixel((int)r.X+8,y).ToArgb()==Palette.Surface.ToArgb());
      using(var menu=new ContextMenuStrip { AutoSize=false,Size=new Size(220,154) }) {
       var renderer=new VpnTrayRenderer { Theme=ThemeMode.Dark };
       renderer.DrawToolStripBackground(new ToolStripRenderEventArgs(g,menu));
       var fill=image.GetPixel(15,10);
       for(int y=0;y<menu.Height;y+=3) for(int x=0;x<menu.Width;x+=3) assert(image.GetPixel(x,y)==fill);
      }
     }
    } finally { Palette.Theme=previous; }
   });
   test("The theme picker uses a single row without gaps before startup controls",delegate {
    foreach(var size in new[]{new Size(900,640),new Size(1040,720),new Size(1920,1080)}) {
     var normal=new NetworkSettingsLayout(new DashboardLayout(size));
     var r=normal.Themes;
     assert(r.Length==2 && r[0].Size==r[1].Size && r[0].Y==r[1].Y && r[0].Right<r[1].Left);
     assert(r[0].Top-normal.ThemePicker.Top==normal.ThemePicker.Bottom-r[0].Bottom);
     assert(normal.ThemePicker.Bottom<normal.LaunchAtLogin.Top && normal.LaunchAtLogin.Top-normal.ThemePicker.Bottom<=6);
     assert(normal.General.Contains(normal.ConnectAtLogin) && normal.LaunchAtLogin.Bottom<normal.ConnectAtLogin.Top);
    }
   });
   test("Main, settings and mini windows cover the background in both themes",delegate {
    var previous=Palette.Theme;
    try {
     foreach(ThemeMode theme in Enum.GetValues(typeof(ThemeMode))) foreach(string view in new[]{"main","settings","mini"}) {
      var d=new DashboardDetails { Theme=theme,SettingsPage=view=="settings" };
      var action=new UiAction("Подключить"){Enabled=true};
      bool mini=view=="mini";
      var size=mini?new Size(WindowPanel.MiniWidth,WindowPanel.MiniHeight):new Size(900,640);
      var layout=new DashboardLayout(size);
      using(var a=new Bitmap(size.Width,size.Height)) using(var b=new Bitmap(size.Width,size.Height)) {
       foreach(var image in new[]{a,b}) using(var g=Graphics.FromImage(image)) {
        g.Clear(image==a?Color.Red:Color.Blue);
        if(mini) Dashboard.DrawCompact(g,action,"STOPPED",false,"","",-1,d);
        else Dashboard.Draw(g,layout,new DashboardList(),action,action,action,"STOPPED",false,"","",-1,false,d);
       }
       for(int y=8;y<size.Height-8;y+=11) for(int x=17;x<size.Width-17;x+=13)
        assert(a.GetPixel(x,y)==b.GetPixel(x,y));
       assert(a.GetPixel(20,mini?32:56).A==255);
      }
     }
    } finally {Palette.Theme=previous;}
   });
   test("Dark theme preserves the original 232 by 44 connect target and leaves the globe inactive",delegate {
    WithForm((form,settings)=> {
     Call(form,"RunAction","theme-dark"); Call(form,"BackToMain");
     var l=(DashboardLayout)typeof(MainForm).GetProperty("LayoutNow",Hidden).GetValue(form,null);
     assert(l.Connect==new RectangleF(48,292,232,44));
     assert(l.Hit(new PointF(164,165))=="" && l.Hit(new PointF(60,313))=="connect" && l.Hit(new PointF(272,313))=="connect");
     assert(l.Hit(new PointF(164,337))=="" && l.Hit(new PointF(164,291))=="");
    });
   });
   test("The globe keeps its silver artwork when entering the tunnel in all themes",delegate {
    var previous=Palette.Theme;
    try {
     var layout=new DashboardLayout(new Size(900,640));
     var action=new UiAction("...");
     foreach(double time in new[]{0,.08,.19,.32}) {
      int[] reference=null;
      foreach(ThemeMode theme in Enum.GetValues(typeof(ThemeMode))) {
       using(var image=new Bitmap(900,640,System.Drawing.Imaging.PixelFormat.Format32bppPArgb)) {
        using(var g=Graphics.FromImage(image))
         Dashboard.DrawConnection(g,layout,action,"CONNECTING",false,"","",-1,
          new DashboardDetails { Theme=theme,Tunnel=default(TunnelFrame).Advance("CONNECTING",false,0).Advance("CONNECTING",false,time) },false);
        var pixels=new int[104*104];
        int bright=0,shadow=0;
        for(int y=0;y<104;y++) for(int x=0;x<104;x++) {
         var c=image.GetPixel(x+112,y+113);
         pixels[104*y+x]=c.ToArgb();
         if(c.A>220 && c.R>210) bright++;
         if(c.A>220 && c.R<160) shadow++;
        }
        assert(bright>30 && shadow>30);
        if(reference==null) reference=pixels; else assert(reference.SequenceEqual(pixels));
       }
      }
     }
    } finally { Palette.Theme=previous; }
   });
   test("Light theme uses neutral surfaces, foregrounds and accents in every control state",delegate {
    var previous=Palette.Theme;
    try {
     Palette.Theme=ThemeMode.Light;
     foreach(var color in new[]{Palette.Background,Palette.Surface,Palette.SurfaceBottom,Palette.Input,
      Palette.Text,Palette.Muted,Palette.Border,Palette.SelectedBorder,Palette.Hover,
      Palette.Selection,Palette.Accent,Palette.OnAccent,LightPalette.AccentHover,LightPalette.AccentDown})
      assert(color.R==color.G && color.G==color.B);
     assert(Palette.Accent.R>LightPalette.AccentHover.R && LightPalette.AccentHover.R>LightPalette.AccentDown.R);
     assert(Palette.Surface.R>Palette.Hover.R && Palette.Hover.R>Palette.Selection.R);
     assert(LightPalette.Available.G>LightPalette.Available.R && LightPalette.Unavailable.R>LightPalette.Unavailable.G);
    } finally { Palette.Theme=previous; }
   });
   test("Light text and status colours keep contrast on normal, hovered and selected surfaces",delegate {
    var previous=Palette.Theme;
    try {
     Palette.Theme=ThemeMode.Light;
     foreach(var background in new[]{Palette.Background,Palette.Surface,Palette.SurfaceBottom,Palette.Input,Palette.Hover,Palette.Selection}) {
      foreach(var ink in new[]{Palette.Text,Palette.Muted,Palette.Accent,LightPalette.Available,LightPalette.Unavailable})
       assert((Luminance(background)+.05)/(Luminance(ink)+.05)>=4.5);
     }
     foreach(var accent in new[]{Palette.Accent,LightPalette.AccentHover,LightPalette.AccentDown})
      assert((Luminance(Palette.OnAccent)+.05)/(Luminance(accent)+.05)>=4.5);
     assert(Luminance(Palette.Surface)>Luminance(Palette.Background));
    } finally { Palette.Theme=previous; }
   });
   test("Light primary button has distinct interaction states and the dark button stays neutral",delegate {
    using(var dark=Button(ThemeMode.Dark,false,false,true))
    using(var normal=Button(ThemeMode.Light,false,false,true))
    using(var hover=Button(ThemeMode.Light,true,false,true))
    using(var down=Button(ThemeMode.Light,true,true,true))
    using(var disabled=Button(ThemeMode.Light,false,false,false)) {
     for(int y=12;y<40;y+=2) for(int x=20;x<220;x+=2) {
      assert(dark.GetPixel(x,y).ToArgb()==Palette.Gray(218).ToArgb());
      assert(normal.GetPixel(x,y)==LightPalette.Accent && hover.GetPixel(x,y)==LightPalette.AccentHover);
      assert(down.GetPixel(x,y)==LightPalette.AccentDown && disabled.GetPixel(x,y)==LightPalette.Background);
     }
    }
   });
  }
 }
}
