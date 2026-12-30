using System;
using System.Drawing;
using System.Windows.Forms;
namespace Luna {
 internal sealed class ToolWindow : ClientDialog {
  internal ToolWindow(string title,string subtitle="Сравнение перед переподключением")
   :base(title,subtitle,710,548,590,466) {
   var close=ActionButton("Закрыть",544,488,144,true);
   close.DialogResult=DialogResult.Cancel;CancelButton=close;
  }
  internal void License(string text) {
   Field(new TextBox {AccessibleName="Текст лицензии",ReadOnly=true,Multiline=true,MaxLength=0,
    ScrollBars=ScrollBars.Vertical,Text=text.Replace("\r","").Replace("\n","\r\n")},22,90,666,380,Stretch);
  }
  internal void Compare(NetworkPolicy active,NetworkPolicy next) {
   var upper=PolicyList("Действуют сейчас",active,false);
   var lower=PolicyList("После переподключения",next,true);
   Action layout=delegate {
    int available=ClientSize.Height-Px(90+79+14);
    upper.SetBounds(Px(22),Px(90),ClientSize.Width-Px(44),available/2);
    lower.SetBounds(Px(22),upper.Bottom+Px(14),upper.Width,available-available/2);
   };
   SizeChanged+=delegate {layout();};layout();
  }
  Panel PolicyList(string label,NetworkPolicy policy,bool pending) {
   var list=new ListBox {AccessibleName=label+". "+policy.Summary,HorizontalScrollbar=true,IntegralHeight=false,
    BorderStyle=BorderStyle.None,Font=Font,DrawMode=DrawMode.OwnerDrawFixed,ItemHeight=Px(26)};
   var area=new DialogField(list,Px(14),Px(10)){Padding=new Padding(Px(14),Px(69),Px(14),Px(10))};
   string scope=policy.Scope,protection="Kill Switch "+(policy.KillSwitch?"включён":"выключен");
   area.Paint+=delegate(object sender,PaintEventArgs e) {
    var g=e.Graphics;var state=g.Save();
    try {
     g.ScaleTransform(ScaleFactor,ScaleFactor);float w=area.Width/ScaleFactor;
     Dashboard.Label(g,label,new RectangleF(15,9,w-231,24),15,Palette.Text,true);
     Dashboard.Label(g,protection,new RectangleF(w-200,9,188,24),13,pending?Palette.Checking:Palette.Text,false,true);
     Dashboard.Label(g,scope,new RectangleF(15,34,w-28,22),13,Palette.Muted);
     using(var pen=new Pen(Palette.Border)) g.DrawLine(pen,15,62,w-15,62);
    } finally {g.Restore(state);}
   };
   bool empty=policy.Mode=="all" || policy.RoutingEntries.Count==0;
   if(empty) list.Items.Add("Нет отдельных правил");
   else foreach(string entry in policy.RoutingEntries) {
    list.Items.Add(entry);
    list.HorizontalExtent=Math.Max(list.HorizontalExtent,TextRenderer.MeasureText(entry,Font).Width+Px(18));
   }
   list.DrawItem+=delegate(object sender,DrawItemEventArgs e) {
    if(e.Index<0 || e.Index>=list.Items.Count) return;
    bool selected=(e.State&DrawItemState.Selected)!=0;
    using(var brush=new SolidBrush(selected?Palette.Selection:Palette.Surface)) e.Graphics.FillRectangle(brush,e.Bounds);
    TextRenderer.DrawText(e.Graphics,(string)list.Items[e.Index],Font,Rectangle.Inflate(e.Bounds,-Px(5),0),
     empty?Palette.Muted:Palette.Text,TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix);
    if((e.State&DrawItemState.Focus)!=0) e.DrawFocusRectangle();
   };
   Controls.Add(area);return area;
  }
 }

 internal sealed class DelayDialog : ClientDialog {
  readonly TextBox seconds;
  readonly Label prompt;
  readonly DialogButton save,minus,plus;
  internal int Seconds {get;private set;}
  internal DelayDialog(int value):base("Таймер отключения","Авто-VPN",456,273) {
   Note("После закрытия всех выбранных приложений",22,84,412,29);
   minus=ActionButton("−",22,121,55);minus.AccessibleName="Уменьшить на секунду";
   seconds=new TextBox {AccessibleName="Задержка в секундах",TextAlign=HorizontalAlignment.Center,MaxLength=4};
   Field(seconds,85,121,126,40);
   plus=ActionButton("+",219,121,55);plus.AccessibleName="Увеличить на секунду";
   Note("секунд",286,121,148,40);
   prompt=Note("",22,165,412,32);
   var cancel=ActionButton("Отмена",150,214,119);cancel.DialogResult=DialogResult.Cancel;
   save=ActionButton("Сохранить",277,214,157,true);save.DialogResult=DialogResult.OK;
   AcceptButton=save;CancelButton=cancel;
   seconds.TextChanged+=delegate {ValidateSeconds();};
   seconds.KeyDown+=delegate(object sender,KeyEventArgs e) {
    if(e.KeyCode==Keys.Up || e.KeyCode==Keys.Down) {Step(e.KeyCode==Keys.Up?1:-1);e.SuppressKeyPress=true;}
   };
   minus.Click+=delegate {Step(-1);};plus.Click+=delegate {Step(1);};
   seconds.Text=value.ToString();
   Shown+=delegate {seconds.Focus();seconds.SelectAll();};
  }
  void Step(int delta) {
   if(save.Enabled) seconds.Text=Math.Max(5,Math.Min(3600,Seconds+delta)).ToString();
  }
  void ValidateSeconds() {
   int n;bool valid=int.TryParse(seconds.Text,out n) && n>=5 && n<=3600;
   if(valid) Seconds=n;
   save.Enabled=valid;minus.Enabled=valid && n>5;plus.Enabled=valid && n<3600;
   prompt.ForeColor=valid?Palette.Muted:Palette.Checking;
   prompt.Text=valid?"От 5 до 3600 секунд":"Введите целое число от 5 до 3600.";
  }
 }
}
