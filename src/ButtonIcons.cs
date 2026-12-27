using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
namespace Luna {
 // Windows 10/11 system icon set. Use outlines as paths so the same logical
 // size, center and transform apply at every DPI, without text-renderer padding.
 internal static class ButtonIcons {
  static readonly Dictionary<string,GraphicsPath> paths=CreatePaths();
  static Dictionary<string,GraphicsPath> CreatePaths() {
   var result=new Dictionary<string,GraphicsPath>();
   string[] names={"settings","refresh","pulse","stop","edit","trash","eye","eye-off","copy-subscription","tick","down","close","min","max","restore","search","star","starred","sort"};
   string[] glyphs={"\uE713","\uE72C","\uE9D9","\uE71A","\uE70F","\uE74D","\uE890","\uE890","\uE8C8","\uE73E","\uE70D","\uE8BB","\uE921","\uE922","\uE923","\uE721","\uE734","\uE735","\uE8CB"};
   using(var family=new FontFamily("Segoe MDL2 Assets"))
   using(var format=(StringFormat)StringFormat.GenericTypographic.Clone()) {
    for(int i=0;i<names.Length;i++) {
     var path=new GraphicsPath();
     path.AddString(glyphs[i],family,(int)FontStyle.Regular,18,PointF.Empty,format);
     var ink=path.GetBounds();
     using(var align=new Matrix()) {align.Translate(-ink.X-ink.Width/2,-ink.Y-ink.Height/2);path.Transform(align);}
     result.Add(names[i],path);
    }
   }
   return result;
  }
  internal static void Draw(Graphics g,RectangleF bounds,string name,Color color) {
   if(name=="refresh" || name=="pulse") {
    var state=g.Save();
    try {
     g.SmoothingMode=SmoothingMode.AntiAlias;
     g.TranslateTransform(bounds.X+bounds.Width/2,bounds.Y+bounds.Height/2);
     using(var pen=new Pen(color,1.8f) {StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round}) {
      if(name=="refresh") {
       g.DrawArc(pen,-8,-8,16,16,199,139);
       g.DrawLines(pen,new[]{new Point(8,-8),new Point(8,-3),new Point(3,-3)});
       g.DrawArc(pen,-8,-8,16,16,19,139);
       g.DrawLines(pen,new[]{new Point(-8,8),new Point(-8,3),new Point(-3,3)});
      } else {
       g.DrawArc(pen,-9,-8,18,18,145,250);
       g.DrawLine(pen,-7.3f,6.2f,7.3f,6.2f);
       g.DrawLine(pen,-6,1,-5,1); g.DrawLine(pen,-4,-3,-3.3f,-2.3f);
       g.DrawLine(pen,0,-5,0,-4); g.DrawLine(pen,5,1,6,1);
       g.DrawLine(pen,0,2,4.6f,-3.4f);
       using(var center=new SolidBrush(color)) g.FillEllipse(center,-1.7f,.3f,3.4f,3.4f);
      }
     }
    } finally { g.Restore(state); }
    return;
   }
   GraphicsPath path;
   if(!paths.TryGetValue(name,out path)) return;
   var saved=g.Save();
   try {
    g.TranslateTransform(bounds.X+bounds.Width/2,bounds.Y+bounds.Height/2);
    bool caption=name=="close" || name=="min" || name=="max" || name=="restore";
    float factor=Math.Min(caption?10:18,Math.Min(bounds.Width,bounds.Height))/18;
    g.ScaleTransform(factor,factor);
    using(var brush=new SolidBrush(color)) g.FillPath(brush,path);
    // Reuse the documented legacy View glyph for both visibility states;
    // Fluent's Hide glyph is not guaranteed in older Windows 10 fonts.
    if(name=="eye-off") using(var slash=new Pen(color,1)) g.DrawLine(slash,-8,-7,8,7);
   } finally {g.Restore(saved);}
  }
 }
}
