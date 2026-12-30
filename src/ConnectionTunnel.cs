using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace Luna {
 // Keep the travel phase continuous when a retry interrupts verification.
 internal struct TunnelFrame {
  internal const double Entry=.84,FadeEnd=1.09;
  internal readonly double Seconds,ReturnSeconds,SuccessSeconds;
  internal readonly bool Active,Returning;
  readonly double lastUpdate;
  internal bool Confirmed { get { return Active && SuccessSeconds>=0; } }
  internal double ExitTime { get { return Confirmed?Math.Min(Seconds-Entry,SuccessSeconds):-1; } }

  TunnelFrame(double now,double seconds,double returnSeconds,bool returning,double successSeconds) {
   lastUpdate=now; Seconds=seconds; ReturnSeconds=returnSeconds; Returning=returning;
   SuccessSeconds=successSeconds; Active=true;
  }
  internal TunnelFrame Advance(string state,bool online,double now) {
   bool pending=state=="CONNECTING" || state=="VERIFYING" || state=="SWITCHING" || state=="RETRYING";
   bool success=online && state=="CONNECTED";
   if(!pending && !success) return default(TunnelFrame);
   if(!Active || (pending && Confirmed))
    return pending?new TunnelFrame(now,0,0,state=="VERIFYING",-1):default(TunnelFrame);

   double dt=Math.Max(0,now-lastUpdate);
   double elapsed=Seconds+dt;
   double returned=ReturnSeconds+(Returning?dt:0);
   double sinceSuccess=success?(Confirmed?SuccessSeconds+dt:0):-1;
   var next=new TunnelFrame(now,elapsed,returned,success || state=="VERIFYING",sinceSuccess);
   return next.ExitTime>=FadeEnd?default(TunnelFrame):next;
  }
 }

 internal static partial class Dashboard {
  static readonly Color ConnectedGreen=Color.FromArgb(121,201,156);
  static class Tunnel {
   const double Turn=2*Math.PI;
   // Fit the outermost pulse, including stroke and antialiasing, inside the logo slot.
   const double Rim=52,PulseTravel=5,FrameRadius=Rim+PulseTravel+1;
   const int Rails=16;
   static double Ease(double value) {
    double t=Math.Max(0,Math.Min(1,value));
    return t*t*(3-2*t);
   }
   static double Fraction(double x) { return x-Math.Floor(x); }
   static Color Tint(Color c,double opacity) { return Color.FromArgb((int)(255*opacity+.5),c); }
   static Color Blend(Color a,Color b,double mix) {
    return Color.FromArgb((int)(a.R+(b.R-a.R)*mix),(int)(a.G+(b.G-a.G)*mix),(int)(a.B+(b.B-a.B)*mix));
   }
   static RectangleF Disc(PointF center,double radius) {
    float r=(float)radius;
    return new RectangleF(center.X-r,center.Y-r,2*r,2*r);
   }

   // Project a circular cross-section of the bend. The mouth stays fixed at the logo edge.
   static PointF Axis(double depth,double time) {
    double bend=1-Math.Exp(-2.87*depth);
    return new PointF((float)(bend*(21*Math.Sin(1.7*time-2.35*depth)+6*Math.Sin(.9*time))),
     (float)(14*bend*Math.Cos(1.4*time-1.94*depth)));
   }
   static PointF Rail(double depth,double angle,double time) {
    var p=Axis(depth,time);
    double r=Rim*Math.Exp(-2.87*depth);
    angle+=depth*.44*Math.Sin(1.5*time)-.15*time;
    return new PointF(p.X+(float)(r*Math.Cos(angle)),p.Y+(float)(r*Math.Sin(angle)));
   }
   static void Mesh(Graphics g,Pen pen,TunnelFrame frame,Color ink,double opacity) {
    double t=frame.Seconds;
    var points=new PointF[6];
    for(int n=0;n<Rails;n++) {
     double angle=Turn*n/Rails;
     points[0]=Rail(0,angle,t);
     for(int band=0;band<5;band++) {
      double z=(band+.5)/5;
      for(int j=1;j<=5;j++) points[j]=Rail((band*5+j)/25.0,angle,t);
      double light=.55+.35*Math.Sin(t*2+angle*2+z);
      pen.Color=Tint(ink,opacity*light*(1-z)*.64);
      pen.Width=(float)(.83-z*.48);
      g.DrawLines(pen,points);
      points[0]=points[5];
     }
    }

    double flow=.41*t+.43*frame.ReturnSeconds;
    for(int i=0;i<10;i++) {
     double z=Fraction(i*.1-flow);
     double fade=(1-z)*Ease(z/.028)*opacity;
     double r=Rim*Math.Exp(-2.87*z);
     var center=Axis(z,t);
     pen.Color=Tint(ink,fade*.9);
     pen.Width=(float)(.65+1.05*(1-z));
     g.DrawEllipse(pen,Disc(center,r));
     if(i%3==0) {
      pen.Color=Tint(Color.White,fade*.50); pen.Width=.48f;
      g.DrawEllipse(pen,Disc(center,r*1.044));
     }
    }
   }
   static void Glow(Graphics g,SolidBrush brush,PointF p,double r,double opacity) {
    for(int i=4;i>0;i--) {
     brush.Color=Tint(Color.White,opacity*(5-i)*.062);
     g.FillEllipse(brush,Disc(p,r*i/4));
    }
   }
   static void Packets(Graphics g,Pen pen,SolidBrush brush,TunnelFrame frame,Color ink,double opacity) {
    double t=frame.Seconds;
    double travel=.46*t-2*frame.ReturnSeconds;
    double tail=frame.Returning?.022:-.022;
    for(int j=0;j<20;j++) {
     double angle=Turn*(j%Rails)/Rails;
     double pos=Fraction(j*.61803398875+travel);
     double fade=Ease(pos/.06)*Ease((.95-pos)/.2)*opacity;
     if(fade<.005) continue;
     var head=Rail(pos,angle,t);
     var previous=head;
     pen.Width=(float)(1.25-pos*.8);
     for(int k=1;k<=4;k++) {
      double z=pos+tail*k;
      if(z<0 || z>1) break;
      var point=Rail(z,angle,t);
      pen.Color=Tint(ink,fade*(5-k)/4);
      g.DrawLine(pen,previous,point);
      previous=point;
     }
     Glow(g,brush,head,4*(1-pos)+1,.52*fade);
    }
    var center=Axis(.93,t);
    Glow(g,brush,center,14,.75*opacity);
    brush.Color=Tint(Color.White,.95*opacity);
    g.FillEllipse(brush,Disc(center,1.9));
   }
   static void Globe(Graphics g,TunnelFrame frame,double pulse) {
    double entry=Ease(frame.Seconds/TunnelFrame.Entry);
    double exit=Ease(frame.ExitTime/.56);
    double alpha=1-Ease((frame.Seconds-.60)/.24)+exit;
    if(alpha<=0) return;
    double depth=entry*(1-exit);
    // Match the resting globe on entry and grow with the pulse on return.
    double radius=frame.ExitTime<0?FrameRadius:Rim+(FrameRadius-Rim)*pulse;
    var bounds=Disc(Axis(.85*depth,frame.Seconds),radius*(1-depth)+3*depth);
    if(alpha>=1) { Symbol(g,bounds); return; }
    using(var attr=new ImageAttributes()) {
     attr.SetColorMatrix(new ColorMatrix { Matrix33=(float)alpha });
     var corners=new[]{bounds.Location,new PointF(bounds.Right,bounds.Top),new PointF(bounds.Left,bounds.Bottom)};
     g.DrawImage(Logo,corners,new RectangleF(0,0,Logo.Width,Logo.Height),GraphicsUnit.Pixel,attr);
    }
   }
   internal static void Draw(Graphics g,RectangleF rect,TunnelFrame frame,Color connected) {
    if(!frame.Active || frame.Seconds<=0) { Symbol(g,rect); return; }
    var state=g.Save();
    try {
     g.TranslateTransform(rect.X+rect.Width/2,rect.Y+rect.Height/2);
     float scale=(float)(Math.Min(rect.Width,rect.Height)/(2*FrameRadius));
     g.ScaleTransform(scale,scale);
     double opacity=Ease(frame.Seconds/.37)*(1-Ease((frame.ExitTime-.26)/.42));
     double success=Ease(frame.SuccessSeconds/.17);
     // The mesh sits on a dark disc even when the surrounding card is white.
     Color ink=Blend(Palette.Gray(251),ConnectedGreen,success);
     using(var pen=new Pen(ink) { LineJoin=LineJoin.Round,StartCap=LineCap.Round,EndCap=LineCap.Round })
     using(var brush=new SolidBrush(Tint(Color.Black,.76*opacity))) {
      if(opacity>0) {
       g.FillEllipse(brush,Disc(PointF.Empty,Rim-1));
       Mesh(g,pen,frame,ink,opacity);
       Packets(g,pen,brush,frame,ink,opacity);
       pen.Width=1.7f; pen.Color=Tint(ink,.63*opacity);
       g.DrawEllipse(pen,Disc(PointF.Empty,Rim));
      }
      double pulse=Ease(frame.ExitTime/TunnelFrame.FadeEnd);
      Globe(g,frame,pulse);
      if(frame.ExitTime>=0) {
       pen.Width=(float)(1.7-pulse); pen.Color=Tint(connected,success*(1-pulse));
       g.DrawEllipse(pen,Disc(PointF.Empty,Rim+PulseTravel*pulse));
      }
     }
    } finally { g.Restore(state); }
   }
  }
 }
}
