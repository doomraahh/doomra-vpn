using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Luna {
 // Native buttons preserve default/cancel handling, Tab order and MSAA.
 internal sealed class DialogButton : Button {
  readonly bool primary,captionClose;
  bool hover,down;
  internal DialogButton(string text,int width,bool primary=false,bool captionClose=false) {
   this.primary=primary;this.captionClose=captionClose;
   Text=text;UseMnemonic=false;FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;
   Size=new Size(width,36);Margin=new Padding(5,0,0,0);Cursor=Cursors.Hand;
   SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint,true);
   MouseEnter+=delegate {hover=true;Invalidate();};
   MouseLeave+=delegate {hover=false;Invalidate();};
   MouseDown+=delegate(object sender,MouseEventArgs e){down=e.Button==MouseButtons.Left;Invalidate();};
   MouseUp+=delegate {down=false;Invalidate();};
   MouseCaptureChanged+=delegate {down=false;Invalidate();};
   GotFocus+=delegate {Invalidate();};LostFocus+=delegate {down=false;Invalidate();};
  }
  protected override void OnPaint(PaintEventArgs e) {
   var g=e.Graphics;g.Clear(Parent==null?Palette.Background:Parent.BackColor);g.SmoothingMode=SmoothingMode.AntiAlias;
   float s=g.DpiX/96f;
   var r=new RectangleF(s,s,Width-2*s,Height-2*s);
   if(captionClose) {
    Dashboard.DrawCloseButton(g,r,hover || Focused);
   } else {
    bool accent=primary && Enabled;
    Color face=accent?(down?Palette.Light?LightPalette.AccentDown:Palette.Gray(185):hover?Palette.Light?LightPalette.AccentHover:Palette.Gray(233):Palette.Accent)
     :Enabled && hover?(down?Palette.Selection:Palette.Hover):Palette.SurfaceBottom;
    Dashboard.Fill(g,r,face,9*s);
    if(!accent) Dashboard.Line(g,r,Palette.Border,9*s);
    TextRenderer.DrawText(g,Text,Font,ClientRectangle,!Enabled?Palette.Muted:accent?Palette.OnAccent:Palette.Text,
     TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis);
   }
   if(Focused && Enabled) {
    using(var pen=new Pen(primary?Palette.OnAccent:Palette.Text,1.4f*s))
    using(var path=Dashboard.Round(RectangleF.Inflate(r,-3*s,-3*s),6*s)) g.DrawPath(pen,path);
   }
  }
 }

 internal sealed class DialogField : Panel {
  [DllImport("uxtheme.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
  static extern int SetWindowTheme(IntPtr window,string app,string classes);
  internal static void StyleScrollbars(Control control) {
   // Keep the native keyboard, scrolling and accessibility behaviour.
   control.HandleCreated+=delegate {
    if(!Palette.Light && Application.RenderWithVisualStyles && !SystemInformation.HighContrast)
     SetWindowTheme(control.Handle,"DarkMode_Explorer",null);
   };
  }
  internal DialogField(Control child,int pad,int vertical) {
   DoubleBuffered=true;ResizeRedraw=true;BackColor=Palette.Background;
   Padding=new Padding(pad,vertical,pad,vertical);
   child.BackColor=Palette.Surface;child.ForeColor=Palette.Text;
   if(child is ListBox || (child is TextBox && ((TextBox)child).Multiline)) StyleScrollbars(child);
   child.Dock=DockStyle.Fill;
   Controls.Add(child);
   child.GotFocus+=delegate {Invalidate();};
   child.LostFocus+=delegate {Invalidate();};
   MouseDown+=delegate {child.Focus();};
  }
  protected override void OnPaint(PaintEventArgs e) {
   var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
   float s=g.DpiX/96f;
   var r=new RectangleF(s,s,Width-2*s,Height-2*s);
   Dashboard.Fill(g,r,Controls.Count>0?Controls[0].BackColor:Palette.Surface,10*s);
   Dashboard.Line(g,r,ContainsFocus?Palette.Muted:Palette.Border,10*s);
   base.OnPaint(e);
  }
 }

 internal class ClientDialog : Form {
  protected const AnchorStyles Across=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
  protected const AnchorStyles BottomRight=AnchorStyles.Bottom|AnchorStyles.Right;
  protected const AnchorStyles Stretch=Across|AnchorStyles.Bottom;
  readonly string caption,subtitle;
  readonly bool adjustable,warning;
  readonly Font face;
  protected readonly float ScaleFactor;
  protected int Px(float n) {return (int)Math.Round(n*ScaleFactor);}
  protected int LogicalHeight {get{return (int)Math.Round(ClientSize.Height/ScaleFactor);}}
  protected ClientDialog(string title,string note,int width,int height,int minWidth=0,int minHeight=0,bool warn=false) {
   using(var g=Graphics.FromHwnd(IntPtr.Zero)) ScaleFactor=Math.Max(1f,g.DpiX/96f);
   Text=caption=title;subtitle=note;AccessibleDescription=note;warning=warn;
   StartPosition=FormStartPosition.CenterParent;FormBorderStyle=FormBorderStyle.None;
   AutoScaleMode=AutoScaleMode.None;ShowInTaskbar=MaximizeBox=MinimizeBox=false;
   BackColor=Palette.Background;ForeColor=Palette.Text;Font=face=UiFonts.Get(14*ScaleFactor);
   DoubleBuffered=true;ResizeRedraw=true;
   adjustable=minWidth>0;
   if(adjustable) MinimumSize=new Size(Px(minWidth),Px(minHeight));
   ClientSize=new Size(Px(width),Px(height));
   Put(new DialogButton("",36,false,true){AccessibleName="Закрыть",DialogResult=DialogResult.Cancel,TabStop=false},
    width-55,18,36,36,AnchorStyles.Right|AnchorStyles.Top);
  }
  protected T Put<T>(T c,int x,int y,int w,int h,AnchorStyles anchor=AnchorStyles.Left|AnchorStyles.Top) where T:Control {
   c.Bounds=new Rectangle(Px(x),Px(y),Px(w),Px(h));c.Anchor=anchor;c.TabIndex=Controls.Count;
   Controls.Add(c);return c;
  }
  protected DialogButton ActionButton(string text,int x,int y,int width,bool primary=false,AnchorStyles anchor=BottomRight) {
   return Put(new DialogButton(text,width,primary),x,y,width,40,anchor);
  }
  protected Label Note(string text,int x,int y,int w,int h,AnchorStyles anchor=Across) {
   return Put(new Label{Text=text,UseMnemonic=false,ForeColor=Palette.Muted,TextAlign=ContentAlignment.MiddleLeft},x,y,w,h,anchor);
  }
  protected DialogField Field(Control c,int x,int y,int w,int h,AnchorStyles anchor=Across) {
   var box=c as TextBox;
   if(box!=null) box.BorderStyle=BorderStyle.None;
   int inset=box!=null && !box.Multiline?Math.Max(Px(5),(Px(h)-TextRenderer.MeasureText("Hg",Font).Height)/2):Px(10);
   return Put(new DialogField(c,Px(13),inset),x,y,w,h,anchor);
  }
  protected override void OnSizeChanged(EventArgs e) {
   base.OnSizeChanged(e);
   if(ScaleFactor<=0 || Width<40 || Height<40) return;
   var old=Region;
   using(var path=Dashboard.Round(ClientRectangle,14*ScaleFactor)) Region=new Region(path);
   if(old!=null) old.Dispose();
  }
  protected override void OnPaint(PaintEventArgs e) {
   base.OnPaint(e);
   var g=e.Graphics;var state=g.Save();
   try {
    g.ScaleTransform(ScaleFactor,ScaleFactor);g.SmoothingMode=SmoothingMode.AntiAlias;
    g.InterpolationMode=InterpolationMode.HighQualityBicubic;
    float w=ClientSize.Width/ScaleFactor,h=ClientSize.Height/ScaleFactor;
    Dashboard.Line(g,new RectangleF(.5f,.5f,w-1,h-1),Palette.Border,14);
    if(warning) {
     using(var p=new Pen(Palette.Checking,2)) {
      p.LineJoin=LineJoin.Round;p.StartCap=p.EndCap=LineCap.Round;
      g.DrawPolygon(p,new[]{new PointF(42,22),new PointF(59,52),new PointF(25,52)});
      g.DrawLine(p,42,33,42,40);g.DrawLine(p,42,45,42,46);
     }
    } else Dashboard.Symbol(g,new RectangleF(22,18,40,40));
    Dashboard.Label(g,caption,new RectangleF(75,12,w-138,29),19,Palette.Text,true);
    Dashboard.Label(g,subtitle,new RectangleF(75,41,w-138,21),13,warning?Palette.Checking:Palette.Muted);
    using(var pen=new Pen(Palette.Border)) g.DrawLine(pen,22,73,w-22,73);
    if(adjustable) using(var pen=new Pen(Palette.Muted))
     for(int i=0;i<2;i++) g.DrawLine(pen,w-14-4*i,h-8,w-8,h-14-4*i);
   } finally {g.Restore(state);}
  }
  protected override void WndProc(ref Message m) {
   base.WndProc(ref m);
   if(m.Msg!=0x84 || m.Result!=(IntPtr)1 || ScaleFactor<=0) return;
   long raw=m.LParam.ToInt64();
   var pt=PointToClient(new Point((short)raw,(short)(raw>>16)));
   int edge=Px(7);
   bool left=pt.X<edge,right=pt.X>=Width-edge;
   if(adjustable && pt.Y<edge) m.Result=(IntPtr)(left?13:right?14:12);
   else if(adjustable && pt.Y>=Height-edge) m.Result=(IntPtr)(left?16:right?17:15);
   else if(adjustable && (left || right)) m.Result=(IntPtr)(left?10:11);
   else if(pt.Y<Px(72)) m.Result=(IntPtr)2;
  }
  protected override void Dispose(bool disposing) {
   base.Dispose(disposing);
   if(disposing && face!=null) face.Dispose();
  }
 }

 // Confirmation always starts on Cancel. Closing through the title or Escape
 // cannot confirm a profile switch, data deletion or a network policy change.
 internal sealed class NoticeDialog : ClientDialog {
  internal readonly DialogButton Dismiss,Proceed;
  internal readonly TextBox Body;
  internal NoticeDialog(string title,string message,string action=null,bool warning=false)
   :base(title,warning?"Проверьте действие":action==null?"doomraVPN":"Подтверждение",540,260,0,0,warning) {
   Body=new TextBox { ReadOnly=true,Multiline=true,WordWrap=true,Text=message,AccessibleName=title,Font=Font,ShortcutsEnabled=true };
   var measured=TextRenderer.MeasureText(message,Font,new Size(Px(448),int.MaxValue),
    TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix|TextFormatFlags.TextBoxControl);
   int room=Math.Max(78,Math.Min(340,(int)(Screen.FromPoint(Cursor.Position).WorkingArea.Height/ScaleFactor)-212));
   int requested=(int)Math.Ceiling(measured.Height/ScaleFactor)+34;
   int height=Math.Min(room,Math.Max(76,requested));
   if(requested>room) Body.ScrollBars=ScrollBars.Vertical;
   ClientSize=new Size(Px(540),Px(90+height+78));
   Field(Body,22,90,496,height);
   Dismiss=ActionButton(action==null?"Закрыть":"Отмена",action==null?376:194,LogicalHeight-59,142,action==null);
   Dismiss.DialogResult=DialogResult.Cancel;
   if(action!=null) {
    Proceed=ActionButton(action,344,LogicalHeight-59,174,true);
    Proceed.DialogResult=DialogResult.Yes;
   }
   CancelButton=Dismiss;AcceptButton=Dismiss;ActiveControl=Dismiss;
   Shown+=delegate {Dismiss.Focus();};
  }
  internal static void Info(Form owner,string title,string text,bool warning=false) {
   using(var dialog=new NoticeDialog(title,text,null,warning)) dialog.ShowDialog(owner);
  }
  internal static bool Confirm(Form owner,string title,string text,string action,bool warning=false) {
   using(var dialog=new NoticeDialog(title,text,action,warning)) return dialog.ShowDialog(owner)==DialogResult.Yes;
  }
 }
}
