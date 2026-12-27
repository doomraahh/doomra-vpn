using System.Drawing;
using System.Drawing.Drawing2D;

namespace Luna {
 internal static partial class Dashboard {
  // Keep the original label, hit area and focus cue. Only paint the button face.
  static class Metal {
   internal static readonly Bitmap Texture=CreateTexture();
   static Bitmap CreateTexture() {
    using(var source=LoadArtwork("SilverDial")) {
     var texture=new Bitmap(696,132);
     using(var g=Graphics.FromImage(texture)) {
      g.InterpolationMode=InterpolationMode.HighQualityBicubic;
      g.PixelOffsetMode=PixelOffsetMode.HighQuality;
      // The middle band keeps the brushed reflections visible on a wide button.
      var sourceBand=new Rectangle(0,source.Height/4,source.Width,source.Height/2);
      g.DrawImage(source,new Rectangle(0,0,texture.Width,texture.Height),sourceBand,GraphicsUnit.Pixel);
     }
     return texture;
    }
   }
  }
  static void DrawMetalButton(Graphics g,RectangleF r,bool hover,bool pressed) {
   using(var shape=Round(r,10))
   using(var metal=new TextureBrush(Metal.Texture,WrapMode.TileFlipXY))
   using(var tint=new SolidBrush(Color.FromArgb(pressed?76:hover?130:100,255,255,255)))
   using(var bevel=new LinearGradientBrush(r,Color.FromArgb(210,255,255,255),Color.FromArgb(115,40,40,40),pressed?270:90))
   using(var edge=new Pen(bevel)) {
    metal.TranslateTransform(r.X,r.Y);
    metal.ScaleTransform(r.Width/Metal.Texture.Width,r.Height/Metal.Texture.Height);
    g.FillPath(metal,shape);
    g.FillPath(tint,shape);
    g.DrawPath(edge,shape);
   }
  }
 }
}
