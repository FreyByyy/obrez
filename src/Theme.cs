using System.Windows;
using System.Windows.Media;

namespace Obrez;

/// Цвета для элементов, которые рисуют себя сами. Остальные в App.xaml.
static class Theme
{
    public static readonly Brush Handle = B("#FFFFFF"), Muted = B("#CCFFFFFF"), Track = B("#40000000"), Blank = B("#30FFFFFF"),
        Range = B("#59FFFFFF"), Shade = B("#B3101216"), Dim = B("#A6101112");
    public static readonly Pen Line = P(Handle, 1.5), Thin = P(B("#66FFFFFF"), 1), RangePen = P(Handle, 2), HeadShade = P(B("#80000000"), 5);
    public static readonly Typeface Face = new("Segoe UI");
    public static readonly Color Room = Color.FromRgb(38, 42, 50);  // фон, пока видео не открыто

    static Brush B(string c) { var b = (Brush)new BrushConverter().ConvertFromString(c)!; b.Freeze(); return b; }
    static Pen P(Brush b, double w) { var p = new Pen(b, w); p.Freeze(); return p; }

    public static FormattedText Text(string s, Visual v, Brush b, double size = 12) =>
        new(s, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, size, b,
            VisualTreeHelper.GetDpi(v).PixelsPerDip);

    public static string Time(double t)
    {
        long total = (long)Math.Floor(Math.Max(0, t) * 10 + 0.0001), s = total / 10;
        string r = s >= 3600 ? $"{s / 3600}:{s / 60 % 60:00}:{s % 60:00}" : $"{s / 60}:{s % 60:00}";
        return $"{r}.{total % 10}";
    }

    /// Приглушённый цвет кадра: белый текст на нём всегда читается.
    public static Color Ambient(Color c)
    {
        byte M(byte v, int dark) => (byte)(v * 0.3 + dark * 0.7);
        return Color.FromRgb(M(c.R, 25), M(c.G, 28), M(c.B, 38));
    }
}
