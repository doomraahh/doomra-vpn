using System.Drawing;
namespace Luna {
 internal enum ThemeMode { Dark, Light }

 internal static class LightPalette {
  // Reserve colour for connection and server status.
  internal static readonly Color Background=Palette.Gray(230);
  internal static readonly Color Surface=Color.White;
  internal static readonly Color Control=Palette.Gray(247);
  internal static readonly Color Input=Palette.Gray(243);
  internal static readonly Color Text=Palette.Gray(32);
  internal static readonly Color Muted=Palette.Gray(92);
  internal static readonly Color Accent=Palette.Gray(51);
  internal static readonly Color AccentHover=Palette.Gray(37);
  internal static readonly Color AccentDown=Palette.Gray(22);
  internal static readonly Color Border=Palette.Gray(221);
  internal static readonly Color Hover=Palette.Gray(237);
  internal static readonly Color Selection=Palette.Gray(227);
  internal static readonly Color SelectedBorder=Palette.Gray(188);
  internal static readonly Color Available=Color.FromArgb(15,107,79);
  internal static readonly Color Unavailable=Color.FromArgb(163,49,66);
 }

 internal static class Palette {
  internal static ThemeMode Theme;
  internal static bool Light { get { return Theme==ThemeMode.Light; } }
  static Color Tone(int dark,Color light) { return Light?light:Gray(dark); }
  internal static Color Background { get { return Tone(15,LightPalette.Background); } }
  internal static Color Surface { get { return Tone(26,LightPalette.Surface); } }
  internal static Color SurfaceBottom { get { return Tone(22,LightPalette.Control); } }
  internal static Color Input { get { return Tone(15,LightPalette.Input); } }
  internal static Color Text { get { return Tone(238,LightPalette.Text); } }
  internal static Color Muted { get { return Tone(155,LightPalette.Muted); } }
  internal static Color Checking { get { return CheckingColor(Light); } }
  internal static Color CheckingColor(bool light) { return light?Color.FromArgb(143,83,10):Color.FromArgb(239,185,98); }
  internal static Color Accent { get { return Tone(218,LightPalette.Accent); } }
  internal static Color OnAccent { get { return Tone(22,Color.White); } }
  internal static Color Border { get { return Light?LightPalette.Border:Color.FromArgb(35,Color.White); } }
  internal static Color Hover { get { return Tone(37,LightPalette.Hover); } }
  internal static Color Selection { get { return Tone(43,LightPalette.Selection); } }
  internal static Color SelectedBorder { get { return Light?LightPalette.SelectedBorder:Border; } }
  internal static Color Gray(int v) { return Color.FromArgb(v,v,v); }
 }
}
