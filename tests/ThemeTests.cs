using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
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
  internal static void Run(Action<string,Action> test,Action<bool> assert) {
   test("Legacy dark and light settings and all three theme choices survive a protected snapshot",delegate {
    assert(Json.Read<Settings>("{}").Theme==ThemeMode.Dark);
    assert(Json.Read<Settings>("{\"LightTheme\":true}").Theme==ThemeMode.Light);
    var dir=Path.Combine(Environment.CurrentDirectory,"test-output","theme-"+Guid.NewGuid().ToString("N"));
    var path=Path.Combine(dir,"settings.dat");
    try {
     foreach(ThemeMode theme in Enum.GetValues(typeof(ThemeMode))) {
      var settings=new Settings {Theme=theme}; ProfileStore.Initialize(settings);
      var copy=Storage.Snapshot(settings); settings.Theme=ThemeMode.Dark;
      Storage.Save(path,copy);
      var saved=Storage.Load(path);
      assert(saved.Theme==theme && saved.LightTheme==(theme==ThemeMode.Light) && saved.BlackTheme==(theme==ThemeMode.Black));
     }
    } finally { if(File.Exists(path)) File.Delete(path); if(Directory.Exists(dir)) Directory.Delete(dir); }
   });
   test("Three theme options have separate hit areas, keyboard navigation and a single checked item",delegate {
    WithForm((form,settings)=> {
     var root=form.AccessibilityObject;
     var choices=Enumerable.Range(0,root.GetChildCount()).Select(i=>root.GetChild(i)).Where(n=>n.Role==AccessibleRole.RadioButton).ToArray();
     assert(choices.Length==3 && choices[2].Name=="Чёрная тема");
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
     assert(form.BackColor.ToArgb()==Color.Black.ToArgb() && Palette.Surface.R==18);
     Call(form,"FocusAction","theme-black",true);
     Call(form,"ProcessCmdKey",new Message(),Keys.Right); assert(settings.Theme==ThemeMode.Dark);
     Call(form,"ProcessCmdKey",new Message(),Keys.Left); assert(settings.Theme==ThemeMode.Black);
     Call(form,"ProcessCmdKey",new Message(),Keys.Tab);
     assert((int)typeof(MainForm).GetField("focus",Hidden).GetValue(form)!=NetworkSettingsLayout.ThemeFocus+2);
     typeof(MainForm).GetField("busy",Hidden).SetValue(form,true);
     Call(form,"RunAction","theme-light"); assert(settings.Theme==ThemeMode.Black);
    });
   });
   test("Black theme preserves the original 232 by 44 connect target and leaves the globe inactive",delegate {
    WithForm((form,settings)=> {
     Call(form,"RunAction","theme-black"); Call(form,"BackToMain");
     var l=(DashboardLayout)typeof(MainForm).GetProperty("LayoutNow",Hidden).GetValue(form,null);
     assert(l.Connect==new RectangleF(48,292,232,44));
     assert(l.Hit(new PointF(164,165))=="" && l.Hit(new PointF(60,313))=="connect" && l.Hit(new PointF(272,313))=="connect");
     assert(l.Hit(new PointF(164,337))=="" && l.Hit(new PointF(164,291))=="");
    });
   });
   test("Brushed silver is limited to enabled black theme buttons and responds to hover and press",delegate {
    using(var normal=Button(ThemeMode.Black,false,false,true))
    using(var hover=Button(ThemeMode.Black,true,false,true))
    using(var pressed=Button(ThemeMode.Black,true,true,true))
    using(var disabled=Button(ThemeMode.Black,false,false,false))
    using(var dark=Button(ThemeMode.Dark,false,false,true))
    using(var light=Button(ThemeMode.Light,false,false,true)) {
     int min=255,max=0;
     for(int y=12;y<40;y+=2) for(int x=20;x<220;x+=2) {
      var color=normal.GetPixel(x,y); min=Math.Min(min,color.R); max=Math.Max(max,color.R);
      assert(Math.Abs(color.R-color.G)<12 && Math.Abs(color.G-color.B)<12);
      assert(dark.GetPixel(x,y).R==218 && light.GetPixel(x,y).R==38 && disabled.GetPixel(x,y).R==72);
     }
     assert(min>=117 && max-min>40);
     assert(hover.GetPixel(26,26).R>normal.GetPixel(26,26).R && pressed.GetPixel(26,26).R<normal.GetPixel(26,26).R);
    }
   });
   test("Black theme keeps the same green status locations as dark theme",delegate {
    var layout=new DashboardLayout(new Size(900,640));
    var list=new DashboardList();
    var server=new Server { Name="Berlin",Host="de.example.invalid",Protocol="vless",Transport="tcp" };
    list.Items.Add(server); list.Checks[server]=new ServerCheckResult("Доступен",DateTimeOffset.Now,25);
    var action=new UiAction("Отключить") { Enabled=true };
    var previous=Palette.Theme;
    try {
     using(var dark=new Bitmap(900,640)) using(var black=new Bitmap(900,640)) {
      foreach(var image in new[]{dark,black}) using(var g=Graphics.FromImage(image))
       Dashboard.Draw(g,layout,list,action,action,action,"CONNECTED",true,"","",-1,false,
        new DashboardDetails {Theme=image==dark?ThemeMode.Dark:ThemeMode.Black});
      assert(black.GetPixel(10,100).R==0 && black.GetPixel(92,23).G==200);
      int green=0;
      for(int y=0;y<640;y+=2) for(int x=0;x<900;x+=2) {
       var a=dark.GetPixel(x,y); var b=black.GetPixel(x,y);
       if(b.G>b.R+45 && b.G>b.B+24) {
        assert(a.G>a.R+35 && a.G>a.B+15); green++;
       }
      }
      assert(green>50);
     }
    } finally { Palette.Theme=previous; }
   });
  }
 }
}
