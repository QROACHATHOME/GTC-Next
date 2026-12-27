using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ThemeStudio.UI;

static class T
{
    public static SolidColorBrush B(string c) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c)); b.Freeze(); return b; }
    public static readonly Brush Bg = B("#15171C"), Panel = B("#1C1F26"), Panel2 = B("#232731"), Line = B("#2E3340"), Text = B("#E8EAF0"), Dim = B("#9AA1B2"),
        Accent = B("#FF7A3D"), Media = B("#3FA7D6"), Particle = B("#B07BE8"), Sound = B("#4CBF8A"), Warn = B("#F2B84B"), Bad = B("#EF6461"), Hold = B("#343A48"), Sel = B("#2B3040");
    public static readonly Typeface Face = new("Segoe UI");
    public static FormattedText Fmt(string s, double size, Brush b, double max = 0) { var f = new FormattedText(s, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Face, size, b, 1.25) { Trimming = TextTrimming.CharacterEllipsis, MaxLineCount = 1 }; if (max > 0) f.MaxTextWidth = max; return f; }
    public static Button Btn(string text, Action click, string? tip = null, bool primary = false)
    {
        var b = new Button { Content = text, Margin = new(0, 0, 6, 0), Padding = new(10, 4, 10, 5), ToolTip = tip }; if (primary) { b.Background = Accent; b.Foreground = B("#1A1008"); b.FontWeight = FontWeights.SemiBold; }
        b.Click += (_, _) => click(); return b;
    }
    public static Brush KindBrush(Engine.LayerKind k) => k switch { Engine.LayerKind.Video => Media, Engine.LayerKind.Particles => Particle, _ => Accent };
}
