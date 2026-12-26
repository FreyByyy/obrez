using System.Collections.Immutable;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Obrez;

/// Штрих: точки и толщина в пикселях видео, время показа в секундах исходника.
public sealed record Stroke(ImmutableArray<Point> Points, Color Color, double Width, double From, double To)
{
    public Geometry Shape { get; } = Build(Points);
    public Pen Pen { get; } = MakePen(new SolidColorBrush(Color), Width);
    public bool VisibleAt(double t) => t >= From && t < To;

    public static Pen MakePen(Brush brush, double width)
    {
        var p = new Pen(brush, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        p.Freeze();
        return p;
    }

    /// Сглаженная линия: кривые через середины отрезков.
    public static Geometry Build(IReadOnlyList<Point> p)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(p[0], false, false);
            for (int i = 1; i < p.Count - 1; i++)
                c.QuadraticBezierTo(p[i], new((p[i].X + p[i + 1].X) / 2, (p[i].Y + p[i + 1].Y) / 2), true, true);
            var last = p[^1];
            // Точка: отрезок почти нулевой длины, иначе круглый конец не рисуется
            c.LineTo(p.Count == 1 ? new(last.X + 0.01, last.Y) : last, true, true);
        }
        g.Freeze();
        return g;
    }

    /// Прозрачные картинки для ffmpeg. Соседние штрихи с одним временем попадают в одну.
    public static List<(string File, double From, double To)> Render(IEnumerable<Stroke> strokes, int w, int h, string dir)
    {
        var groups = new List<List<Stroke>>();
        foreach (var s in strokes)
            if (groups.Count > 0 && groups[^1][0].From == s.From && groups[^1][0].To == s.To) groups[^1].Add(s);
            else groups.Add([s]);

        var result = new List<(string, double, double)>();
        foreach (var g in groups)
        {
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
                foreach (var s in g) dc.DrawGeometry(null, s.Pen, s.Shape);
            var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            string file = Path.Combine(dir, $"{result.Count}.png");
            using (var f = File.Create(file)) png.Save(f);
            result.Add((file, g[0].From, g[0].To));
        }
        return result;
    }
}

/// Слой рисунков поверх видео. Провёл мышью: новый штрих. Щёлкнул по штриху: выбрал его.
public sealed class DrawOverlay : FrameworkElement
{
    Size _video;
    ImmutableList<Stroke> _strokes = [];
    double _time;
    bool _active;
    List<Point>? _points;
    Point _downAt;
    bool _series;       // штрихи, нарисованные подряд, выбираются вместе

    public HashSet<int> Selected { get; } = [];
    public Color Color { get; set; } = Colors.Red;
    public double Thickness { get; set; } = 0.012;  // доля меньшей стороны кадра

    public event Action? Started;
    public event Action<Stroke>? Drawn;
    public event Action? SelectionChanged;

    public DrawOverlay() { ClipToBounds = true; }

    public void Show(Size video, ImmutableList<Stroke> strokes, bool active)
    {
        _video = video; _strokes = strokes; _active = active;
        Cursor = active ? Cursors.Pen : Cursors.Arrow;
        if (!active || strokes.Count == 0) { Selected.Clear(); _series = false; }
        Selected.RemoveWhere(i => i >= strokes.Count);
        InvalidateVisual();
    }

    public void SetTime(double t)
    {
        bool same = _strokes.All(s => s.VisibleAt(t) == s.VisibleAt(_time));
        if (t != _time) _series = false;
        _time = t;
        if (!same) InvalidateVisual();
    }

    public void ClearSelection() { Selected.Clear(); _series = false; InvalidateVisual(); SelectionChanged?.Invoke(); }

    /// Вызывается, когда новый штрих уже добавлен в правки последним.
    public void SelectNew(int index)
    {
        if (!_series) Selected.Clear();
        _series = true;
        Selected.Add(index);
        InvalidateVisual();
        SelectionChanged?.Invoke();
    }

    double Scale => Math.Min(ActualWidth / _video.Width, ActualHeight / _video.Height);
    Point Origin => new((ActualWidth - _video.Width * Scale) / 2, (ActualHeight - _video.Height * Scale) / 2);
    Point ToVideo(Point p) => new((p.X - Origin.X) / Scale, (p.Y - Origin.Y) / Scale);
    double PenWidth => Math.Max(1, Thickness * Math.Min(_video.Width, _video.Height));

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (_video.Width <= 0 || ActualWidth <= 0 || ActualHeight <= 0) return;
        dc.PushTransform(new MatrixTransform(Scale, 0, 0, Scale, Origin.X, Origin.Y));
        dc.PushClip(new RectangleGeometry(new Rect(_video)));
        for (int i = 0; i < _strokes.Count; i++)
        {
            var s = _strokes[i];
            bool selected = _active && Selected.Contains(i), visible = s.VisibleAt(_time);
            if (!visible && !selected) continue;
            if (!visible) dc.PushOpacity(0.35);     // выбранный, но сейчас скрытый
            if (selected) dc.DrawGeometry(null, Stroke.MakePen(Theme.Handle, s.Width + 4 / Scale), s.Shape);
            dc.DrawGeometry(null, s.Pen, s.Shape);
            if (!visible) dc.Pop();
        }
        if (_points != null)
            dc.DrawGeometry(null, Stroke.MakePen(new SolidColorBrush(Color), PenWidth), Stroke.Build(_points));
        dc.Pop();
        dc.Pop();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs a) { if (Down(a.GetPosition(this))) CaptureMouse(); }
    protected override void OnMouseMove(MouseEventArgs a) => Move(a.GetPosition(this));
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs a)
    {
        if (_points == null) return;
        Up(a.GetPosition(this), Keyboard.Modifiers == ModifierKeys.Control);
        ReleaseMouseCapture();
    }

    public bool Down(Point at)
    {
        if (!_active || _video.Width <= 0) return false;
        _downAt = at;
        var p = ToVideo(_downAt);
        if (!new Rect(_video).Contains(p)) return false;
        Started?.Invoke();
        _points = [p];
        InvalidateVisual();
        return true;
    }

    public void Move(Point at)
    {
        if (_points == null) return;
        var p = ToVideo(at);
        if ((p - _points[^1]).Length * Scale < 2) return;
        _points.Add(p);
        InvalidateVisual();
    }

    public void Up(Point at, bool add)
    {
        if (_points is not { } points) return;
        _points = null;
        if ((at - _downAt).Length < 4 && points.Count < 4 && StrokeAt(points[0]) is int hit and >= 0)
        {
            _series = false;
            if (!add) Selected.Clear();
            if (!Selected.Add(hit)) Selected.Remove(hit);
            InvalidateVisual();
            SelectionChanged?.Invoke();
            return;
        }
        Drawn?.Invoke(new Stroke([.. points], Color, PenWidth, 0, double.PositiveInfinity));
        InvalidateVisual();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e) { _points = null; InvalidateVisual(); }

    int StrokeAt(Point p)
    {
        for (int i = _strokes.Count - 1; i >= 0; i--)
            if (_strokes[i].VisibleAt(_time) || Selected.Contains(i))
                if (_strokes[i].Shape.StrokeContains(Stroke.MakePen(Brushes.Black, _strokes[i].Width + 10 / Scale), p)) return i;
        return -1;
    }
}
