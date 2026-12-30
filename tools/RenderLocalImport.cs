using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
namespace Luna {
 static class RenderLocalImport {
  [STAThread] static int Main(string[] args) {
   if(args.Length<1) return 1;
   Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
   Palette.Theme=Array.IndexOf(args,"--light")>=0?ThemeMode.Light:ThemeMode.Dark;
   using(var dialog=Make(args)) {
    if(Array.IndexOf(args,"--small")>=0 && !dialog.MinimumSize.IsEmpty) dialog.Size=dialog.MinimumSize;
    Create(dialog);
    using(var image=new Bitmap(dialog.Width,dialog.Height)) {dialog.DrawToBitmap(image,new Rectangle(Point.Empty,dialog.Size));image.Save(args[0],ImageFormat.Png);}
   }
   return 0;
  }
  static Form Make(string[] args) {
   if(Array.IndexOf(args,"--compare")>=0) {
    var view=new ToolWindow("Правила VPN");
    var policy=new NetworkPolicy {Mode="include",KillSwitch=true};
    policy.Applications.Add(@"C:\Program Files\Example\Browser.exe");
    policy.Applications.Add(@"C:\Demo\Chat.exe");
    var next=new NetworkPolicy {Mode="exclude",ByDomain=true};
    next.Domains.Add("example.invalid");next.Domains.Add("test.invalid");
    view.Compare(policy,next);return view;
   }
   if(Array.IndexOf(args,"--license")>=0) {
    var view=new ToolWindow("Лицензия","doomraVPN");view.License(System.IO.File.ReadAllText("LICENSE"));return view;
   }
   if(Array.IndexOf(args,"--confirm")>=0) return new NoticeDialog("Восстановить интернет","Снять правила блокировки doomraVPN? Интернет сможет работать вне VPN. Правила других программ сохранятся.","Снять блокировку",true);
   if(Array.IndexOf(args,"--hwid")>=0) return new NoticeDialog("ID установки (HWID)",SubscriptionStatus.Disclosure);
   if(Array.IndexOf(args,"--timer")>=0) return new DelayDialog(60);
   if(Array.IndexOf(args,"--domains")>=0) return new RoutingPicker(new string[0],true);
   var dialog=new LocalImportDialog("Личный профиль",Array.IndexOf(args,"--active")>=0);
   dialog.SetContent("trojan://synthetic@example.invalid:443#Первый\r\ntrojan://synthetic@example.invalid:443#Повтор\r\nvless://11111111-1111-4111-8111-111111111111@node.invalid:443#Второй\r\ninvalid-example");
   dialog.ValidateContent();return dialog;
  }
  static void Create(Control control) {var handle=control.Handle;control.PerformLayout();foreach(Control child in control.Controls) Create(child);}
 }
}
