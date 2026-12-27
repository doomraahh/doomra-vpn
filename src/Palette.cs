using System.Drawing;
namespace Luna {
 internal enum ThemeMode { Dark, Light, Black }

 internal static class Palette {
  internal static ThemeMode Theme;
  internal static bool Light { get { return Theme==ThemeMode.Light; } }
  internal static bool Black { get { return Theme==ThemeMode.Black; } }
  static Color Tone(int dark,int light,int black) { return Gray(Black?black:Light?light:dark); }
  internal static Color Background { get { return Tone(15,224,0); } }
  internal static Color Surface { get { return Tone(26,240,18); } }
  internal static Color SurfaceBottom { get { return Tone(22,234,31); } }
  internal static Color Input { get { return Tone(15,224,31); } }
  internal static Color Text { get { return Tone(238,28,255); } }
  internal static Color Muted { get { return Tone(155,82,179); } }
  internal static Color Accent { get { return Tone(218,38,255); } }
  internal static Color OnAccent { get { return Tone(22,234,0); } }
  internal static Color Border { get { return Black?Gray(51):Color.FromArgb(Light?44:35,Light?Color.Black:Color.White); } }
  internal static Color Hover { get { return Tone(37,218,42); } }
  internal static Color Selection { get { return Tone(43,207,51); } }
  internal static Color Gray(int v) { return Color.FromArgb(v,v,v); }
 }
}
