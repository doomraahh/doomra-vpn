using System;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Luna {
 internal static class ProfilePickerTests {
  const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
  static object Call(MainForm f,string method,params object[] args) { return typeof(MainForm).GetMethod(method,Hidden).Invoke(f,args); }
  static int Focus(MainForm f) {return (int)typeof(MainForm).GetField("focus",Hidden).GetValue(f);}
  static void Key(MainForm f,Keys k) {Call(f,"ProcessCmdKey",new Message(),k);}
  static Settings Sample(int count) {
   var s=new Settings { ProfilesInitialized=true };
   for(int i=0;i<count;i++) {
    var p=new SubscriptionProfile { Name=i==0?new string('Ш',48):"Профиль "+i,SendDeviceId=false,
     Subscription="https://secret.invalid/profile-"+i };
    p.Servers.Add(new Server {Name="Demo",Host="secret.invalid",Protocol="trojan",Password="private-value",Port=443});
    s.Profiles.Add(p);
   }
   ProfileStore.Initialize(s);
   return s;
  }
  static void WithForm(int count,Action<MainForm,Settings,DashboardDetails> body) {
   var context=SynchronizationContext.Current;var previous=Palette.Theme;
   try {
    foreach(ThemeMode mode in Enum.GetValues(typeof(ThemeMode))) {
     var s=Sample(count);s.Theme=mode;
     using(var f=new MainForm(s)) {
      var handle=f.Handle;
      var d=(DashboardDetails)typeof(MainForm).GetField("details",Hidden).GetValue(f);
      body(f,s,d);
     }
    }
   } finally { Palette.Theme=previous;SynchronizationContext.SetSynchronizationContext(context); }
  }
  internal static void Run(Action<string,Action> test,Action<bool> assert) {
   test("Compact picker and all profile pages fit without hit overlap at both window sizes",delegate {
    foreach(var size in new[]{new Size(900,640),new Size(1040,720)}) {
     var l=new DashboardLayout(size);
     assert(l.ServersCard.Contains(l.Add) && l.Add.Bottom<l.Search.Top && l.Add.Right<l.Settings.Left);
     foreach(int count in new[]{1,2,4,6,7,24}) {
      var d=new DashboardDetails { NetworkSessionActive=true };
      d.Profiles.Update(Sample(count));
      foreach(bool all in new[]{false,true}) {
       d.Profiles.All=all;
       for(int start=0;start<=(all?d.Profiles.MaxFirst:0);start++) {
        d.Profiles.First=start;
        var m=new ProfileMenuLayout(l,d);
        assert(l.ServersCard.Contains(m.Panel) && !m.Panel.IntersectsWith(l.Settings));
        assert(m.Parts.Count(p=>p.Id.StartsWith("profile:"))==Math.Min(all?6:3,all?count:count-1));
        assert(m.Parts.Single(p=>p.Id=="new").Enabled==(count<24));
        assert(m.Warning.IsEmpty==(count==1));
        foreach(var part in m.Parts) {
         var r=part.Bounds;
         assert(m.Panel.Contains(r) && r.Height>=40 && r.Width>=40);
         assert(m.Hit(new PointF(r.X+r.Width/2,r.Y+r.Height/2))==part.Id);
         assert(!m.Parts.Any(other=>part!=other && other.Bounds.IntersectsWith(r)));
         assert(!part.Name.Contains("secret.invalid") && !part.Name.Contains("private-value"));
        }
       }
      }
     }
    }
   });
   test("Recent choices follow IDs within this session, ignore deletion and never reorder the source",delegate {
    var s=Sample(7);
    var ids=s.Profiles.Select(p=>p.Id).ToArray();
    var picker=new ProfilePicker();
    picker.Update(s);
    assert(!picker.RecentOnly && picker.Quick.SequenceEqual(new[]{1,2,3}));
    foreach(int i in new[]{6,3,5,6}) { ProfileStore.Switch(s,ids[i]);picker.Update(s); }
    assert(picker.RecentOnly && picker.Quick.SequenceEqual(new[]{5,3,0}));
    assert(s.Profiles.Select(p=>p.Id).SequenceEqual(ids));
    ProfileStore.Remove(s,ids[5]);picker.Update(s);
    assert(!picker.RecentOnly && picker.Quick.SequenceEqual(new[]{3,0,1}));
    var fresh=new ProfilePicker();fresh.Update(Storage.Snapshot(s));
    assert(fresh.Quick.SequenceEqual(new[]{0,1,2}) && !fresh.RecentOnly);
    assert(ProfilePicker.ServerCount(1)=="1 сервер" && ProfilePicker.ServerCount(22)=="22 сервера");
    assert(ProfilePicker.ServerCount(14)=="14 серверов" && ProfilePicker.ServerCount(10000)=="10000 серверов");
   });
   test("Picker keyboard opens, pages, edits and returns without changing the subscription",delegate {
    WithForm(24,(f,s,d)=> {
     var original=s.ActiveProfile;
     Call(f,"FocusAction","add",true);Key(f,Keys.Enter);
     assert(d.Menu=="profiles" && !d.Profiles.All);
     Key(f,Keys.Down);assert(Focus(f)==MainForm.FocusId("profile:1"));
     Key(f,Keys.Right);assert(d.Profiles.All);
     Key(f,Keys.End);assert(d.Profiles.First==18 && Focus(f)==MainForm.FocusId("profile:23"));
     Key(f,Keys.PageUp);assert(Focus(f)==MainForm.FocusId("profile:17"));
     Key(f,Keys.Home);assert(d.Profiles.First==0 && Focus(f)==MainForm.FocusId("profile:0"));
     Key(f,Keys.Escape);assert(d.Dropdown && !d.Profiles.All && Focus(f)==MainForm.FocusId("profiles-all"));
     Key(f,Keys.Escape);assert(!d.Dropdown && Focus(f)==1 && d.CanRefresh);
     Key(f,Keys.Down);Key(f,Keys.Right);Key(f,Keys.End);Key(f,Keys.Tab);Key(f,Keys.Enter);
     assert(d.Menu=="editor" && !d.NewProfile && s.ActiveProfile==original);
     assert(f.Controls.OfType<TextBox>().Any(t=>t.Text=="Профиль 23"));
     Key(f,Keys.Escape);assert(!d.Dropdown && s.ActiveProfile==original);
    });
   });
   test("Profile edit, add and current selection remain separate from switching profiles",delegate {
    WithForm(4,(f,s,d)=> {
     var first=s.ActiveProfile;
     Call(f,"ShowProfiles");Call(f,"RunAction","profiles-all");
     var l=(DashboardLayout)typeof(MainForm).GetProperty("LayoutNow",Hidden).GetValue(f,null);
     foreach(var part in new ProfileMenuLayout(l,d).Parts) {
      var r=part.Bounds;
      assert((string)Call(f,"HitAction",new PointF(r.X+8,r.Y+8))==part.Id);
     }
     var root=f.AccessibilityObject;
     var active=Enumerable.Range(0,root.GetChildCount()).Select(i=>root.GetChild(i))
      .Single(item=>item.Name!=null && item.Name.StartsWith(s.Profiles[0].Name+"."));
     assert((active.State&AccessibleStates.Checked)!=0 && !active.Name.Contains("secret.invalid"));
     Call(f,"RunAction","new");assert(d.NewProfile && d.Menu=="editor" && s.ActiveProfile==first);
     Key(f,Keys.Escape);Call(f,"ShowProfiles");Call(f,"RunAction","profile:2");
     assert(!d.Dropdown && s.ActiveProfile==s.Profiles[2].Id && d.Profiles.Quick[0]==0);
     Call(f,"ShowProfiles");Call(f,"RunAction","profile:0");assert(s.ActiveProfile==first);
    });
   });
   test("An empty list opens the editor directly and one profile has a direct edit button",delegate {
    WithForm(0,(f,s,d)=> {
     Call(f,"RunAction","add");assert(d.Menu=="editor" && d.NewProfile);
     Key(f,Keys.Escape);assert(s.Profiles.Count==0 && !d.Dropdown);
    });
    WithForm(1,(f,s,d)=> {
     Call(f,"RunAction","add");
     assert((bool)Call(f,"EnabledAction","edit:0") && !(bool)Call(f,"EnabledAction","profiles-all"));
     Call(f,"RunAction","edit:0");assert(d.Menu=="editor" && !d.NewProfile);
    });
   });
   test("Declining a profile switch retains the live session, profile and selection",delegate {
    WithForm(3,(f,s,d)=> {
     using(var session=new Connection(false)) {
      var field=typeof(MainForm).GetField("connection",Hidden);
      field.SetValue(f,session);
      var original=s.ActiveProfile;var servers=s.Servers;int calls=0;
      Call(f,"ShowProfiles");
      Func<string,bool> cancel=name=>{calls++;assert(name==s.Profiles[2].Name);return false;};
      ((Task)Call(f,"SelectProfile",s.Profiles[2],cancel)).GetAwaiter().GetResult();
      assert(calls==1 && !session.Cancelled && field.GetValue(f)==session);
      assert(d.Dropdown && s.ActiveProfile==original && s.Servers==servers && s.Selected==0);
      field.SetValue(f,null);
     }
    });
   });
   test("Mouse wheel only scrolls the full picker and an outside click cannot select a server",delegate {
    WithForm(24,(f,s,d)=> {
     var source=s.ActiveProfile;
     var list=(DashboardList)typeof(MainForm).GetField("servers",Hidden).GetValue(f);
     var scale=(float)typeof(MainForm).GetField("scale",Hidden).GetValue(f);
     var l=(DashboardLayout)typeof(MainForm).GetProperty("LayoutNow",Hidden).GetValue(f,null);
     var wheel=new MouseEventArgs(MouseButtons.None,0,410,228,-120);
     Call(f,"ShowProfiles");Call(f,"OnMouseWheel",wheel);assert(d.Profiles.First==0);
     Call(f,"RunAction","profiles-all");Call(f,"OnMouseWheel",wheel);
     assert(d.Profiles.First==1 && list.Scroll==0);
     Call(f,"RunAction","profiles-next");assert(d.Profiles.First==7);
     var outside=new MouseEventArgs(MouseButtons.Left,1,(int)((l.List.Right-30)*scale),(int)((l.List.Top+20)*scale),0);
     Call(f,"OnMouseDown",outside);Call(f,"OnMouseUp",outside);
     assert(!d.Dropdown && s.ActiveProfile==source && s.Selected==0 && d.CanRefresh);
    });
   });
  }
 }
}
