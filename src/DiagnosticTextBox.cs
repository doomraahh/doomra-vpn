using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
namespace Luna {
 internal sealed class DiagnosticTextBox : RichTextBox {
  [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window,int message,IntPtr wParam,IntPtr lParam);
  bool measuring;
  internal bool Following=true;
  internal int MaximumLine { get; private set; }
  internal int FirstLine { get { return IsHandleCreated?SendMessage(Handle,0xCE,IntPtr.Zero,IntPtr.Zero).ToInt32():0; } }
  internal event Action ViewportChanged;
  internal DiagnosticTextBox() {
   ReadOnly=true; Multiline=true; WordWrap=true; BorderStyle=BorderStyle.None;
   ScrollBars=RichTextBoxScrollBars.None; DetectUrls=false; HideSelection=false;
   ShortcutsEnabled=true; AccessibleName="Журнал диагностики";
  }
  internal void MeasureViewport() {
   if(!IsHandleCreated || measuring) return;
   measuring=true; int first=FirstLine;
   try { SendMessage(Handle,0xB5,new IntPtr(7),IntPtr.Zero); MaximumLine=FirstLine; ScrollToLine(first); }
   finally { measuring=false; }
   Changed();
  }
  internal void ScrollToLine(int line) {
   if(!IsHandleCreated) return;
   int target=Math.Max(0,Math.Min(MaximumLine,line));
   SendMessage(Handle,0xB6,IntPtr.Zero,new IntPtr(target-FirstLine));
   if(!measuring) { Following=FirstLine>=MaximumLine; Changed(); }
  }
  void Changed() { var notify=ViewportChanged; if(notify!=null && !measuring) notify(); }
  protected override void OnMouseWheel(MouseEventArgs e) {
   int step=SystemInformation.MouseWheelScrollLines;
   ScrollToLine(FirstLine-e.Delta/120*(step<0?Math.Max(1,Height/Math.Max(1,Font.Height)-1):Math.Max(1,step)));
  }
  protected override void OnKeyUp(KeyEventArgs e) { base.OnKeyUp(e); Following=FirstLine>=MaximumLine; Changed(); }
  protected override void OnVScroll(EventArgs e) { base.OnVScroll(e); Changed(); }
  protected override void OnResize(EventArgs e) { base.OnResize(e); MeasureViewport(); }
 }
 internal sealed class DiagnosticsScrollBar : Control {
  readonly DiagnosticTextBox text;
  bool dragging,hover;
  int grab;
  internal DiagnosticsScrollBar(DiagnosticTextBox box) {
   text=box; TabStop=false; AccessibleName="Прокрутка журнала"; AccessibleRole=AccessibleRole.ScrollBar;
   SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
   text.ViewportChanged+=RefreshTrack;
  }
  void RefreshTrack() { Invalidate(); }
  Rectangle Thumb {
   get {
    if(text.MaximumLine<=0 || Height<=0) return Rectangle.Empty;
    int visible=Math.Max(1,text.Height/Math.Max(1,text.Font.Height));
    int height=Math.Max(32,(int)(Height*visible/(float)(text.MaximumLine+visible)));
    height=Math.Min(Height,height);
    int y=(int)((Height-height)*text.FirstLine/(float)text.MaximumLine);
    return new Rectangle(Math.Max(2,Width/2-2),y,4,height);
   }
  }
  protected override void OnPaint(PaintEventArgs e) {
   e.Graphics.Clear(Palette.Input); var thumb=Thumb; if(thumb.IsEmpty) return;
   using(var b=new SolidBrush(hover||dragging?Palette.Text:Palette.Muted)) e.Graphics.FillRectangle(b,thumb);
  }
  protected override void OnMouseEnter(EventArgs e) { hover=true; Invalidate(); base.OnMouseEnter(e); }
  protected override void OnMouseLeave(EventArgs e) { hover=false; Invalidate(); base.OnMouseLeave(e); }
  protected override void OnMouseDown(MouseEventArgs e) {
   base.OnMouseDown(e); if(e.Button!=MouseButtons.Left || Thumb.IsEmpty) return;
   grab=Thumb.Contains(e.Location)?e.Y-Thumb.Y:Thumb.Height/2; dragging=true; Capture=true; MoveThumb(e.Y);
  }
  void MoveThumb(int y) {
   int travel=Height-Thumb.Height; if(travel<=0) return;
   text.ScrollToLine((int)Math.Round(Math.Max(0,Math.Min(travel,y-grab))*text.MaximumLine/(double)travel));
  }
  protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if(dragging) MoveThumb(e.Y); }
  protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if(e.Button==MouseButtons.Left) {dragging=false;Capture=false;Invalidate();} }
  protected override void OnMouseCaptureChanged(EventArgs e) { if(!Capture) dragging=false; base.OnMouseCaptureChanged(e); }
  protected override void OnMouseWheel(MouseEventArgs e) { text.ScrollToLine(text.FirstLine-e.Delta/120*3); }
  protected override void Dispose(bool disposing) { if(disposing) text.ViewportChanged-=RefreshTrack; base.Dispose(disposing); }
 }
}
