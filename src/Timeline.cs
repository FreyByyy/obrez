using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Obrez;

public sealed record Thumb(double Time, ImageSource Image, Color Average);

/// Лента с кадрами. Вырезанного на ней действительно нет.
/// Провёл мышью: выбрал кусок. Щёлкнул по пустому месту: вернул вырезанное.
public sealed class Timeline : FrameworkElement
{
    public const double Pad = 16, Top = 10, Strip = 46;
    const double Grab = 7, Round = 7;
    enum Drag { None, Head, Range, Gap, Start, End, CutA, CutB }

    readonly DrawingVisual _head = new();       // отдельно от ленты, чтобы при просмотре её не перерисовывать
    readonly List<Thumb> _thumbs = [];
    double _aspect = 16 / 9.0, _from;
    Point _down;
    Drag _drag;
    int _index = -1, _hover = -1;
    bool _changed;

    public double Duration { get; private set; }
    public Edit? Edit { get; private set; }
    public double Position { get; private set; }
    public double? PendingCut { get; private set; }
    public Span? Mark { get; private set; }     // когда виден выбранный рисунок
    public Span? Range { get; private set; }    // выбранный кусок
    public bool CanSelect { get; private set; }
    public IReadOnlyList<Thumb> Thumbs => _thumbs;

    public event Action<double>? Seek;
    public event Action? BeforeChange;          // перед первым изменением: запомнить для отмены
    public event Action<Edit>? Changed;
    public event Action? RangeChanged;
    public event Action<int>? Restore;

    public Timeline()
    {
        Height = Strip + 2 * Top;
        AddVisualChild(_head);
        using var dc = _head.RenderOpen();
        dc.DrawLine(Theme.HeadShade, new(0, 3), new(0, Height - 3));
        dc.DrawRoundedRectangle(Theme.Handle, null, new Rect(-1.5, 2, 3, Height - 4), 1.5, 1.5);
    }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => _head;

    public void Show(double duration, Edit? edit, double? pending, Span? mark, bool canSelect)
    {
        Duration = duration; Edit = edit; PendingCut = pending; Mark = mark; CanSelect = canSelect;
        if (!canSelect || edit == null) SetRange(null);
        PlaceHead();
        InvalidateVisual();
    }

    public void MoveHead(double t)
    {
        if (t == Position) return;
        Position = t;
        PlaceHead();
        if (PendingCut != null) InvalidateVisual();
    }

    void PlaceHead()
    {
        _head.Opacity = Edit == null ? 0 : 1;
        if (Duration > 0) _head.Offset = new Vector(X(Position), 0);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info) { PlaceHead(); RangeChanged?.Invoke(); }

    public void SetRange(Span? r) { if (r != Range) { Range = r; InvalidateVisual(); RangeChanged?.Invoke(); } }

    public void ClearThumbs(double aspect) { _thumbs.Clear(); _aspect = aspect; InvalidateVisual(); }
    public void AddThumb(Thumb t)
    {
        int i = _thumbs.FindIndex(x => x.Time > t.Time);
        _thumbs.Insert(i < 0 ? _thumbs.Count : i, t);
        InvalidateVisual();
    }
    public Thumb? Nearest(double t) => _thumbs.MinBy(x => Math.Abs(x.Time - t));

    double W => Math.Max(1, ActualWidth - 2 * Pad);
    public double X(double t) => Pad + t / Duration * W;
    double T(double x) => Math.Clamp((x - Pad) / W * Duration, 0, Duration);

    void DrawPiece(DrawingContext dc, double a, double b)
    {
        double xa = X(a), xb = X(b);
        if (xb - xa < 1) return;
        dc.PushClip(new RectangleGeometry(new Rect(xa, Top, xb - xa, Strip), Round, Round));
        dc.DrawRectangle(Theme.Blank, null, new Rect(xa, Top, xb - xa, Strip));
        double w = Math.Max(12, Strip * _aspect);
        if (_thumbs.Count > 0)
            for (int i = (int)((xa - Pad) / w); Pad + i * w < xb; i++)
                dc.DrawImage(Nearest(T(Pad + (i + 0.5) * w))!.Image, new Rect(Pad + i * w, Top, w + 0.5, Strip));
        dc.Pop();
    }

    /// Картинка куска ленты: она падает вниз, когда кусок вырезан.
    public ImageSource Snapshot(Span r)
    {
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
        {
            dc.PushTransform(new TranslateTransform(-X(r.A), -Top));
            DrawPiece(dc, r.A, r.B);
        }
        double k = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var b = new RenderTargetBitmap((int)Math.Ceiling(Math.Max(1, X(r.B) - X(r.A)) * k), (int)Math.Ceiling(Strip * k), 96 * k, 96 * k, PixelFormats.Pbgra32);
        b.Render(v);
        b.Freeze();
        return b;
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (Edit is not { } e || Duration <= 0) return;
        dc.DrawRoundedRectangle(Theme.Track, null, new Rect(Pad, Top, W, Strip), Round, Round);
        foreach (var k in e.Kept()) DrawPiece(dc, k.A, k.B);

        if (_hover >= 0 && _hover < e.Cuts.Count && _drag == Drag.None)
        {
            var c = e.Cuts[_hover];
            var text = Theme.Text(S.CutRestore, this, Theme.Handle);
            double room = X(c.B) - X(c.A);
            dc.DrawRoundedRectangle(Theme.Blank, null, new Rect(X(c.A), Top, room, Strip), Round, Round);
            if (text.Width + 12 < room) dc.DrawText(text, new(X(c.A) + (room - text.Width) / 2, Top + (Strip - text.Height) / 2));
        }

        var range = Range ?? (PendingCut is { } p ? new Span(Math.Min(p, Position), Math.Max(p, Position)) : null);
        if (range is { } r)
            dc.DrawRoundedRectangle(Theme.Range, Theme.RangePen, new Rect(X(r.A), Top, Math.Max(2, X(r.B) - X(r.A)), Strip), 4, 4);
        if (Mark is { } m)
            dc.DrawRoundedRectangle(Theme.Handle, null, new Rect(X(m.A), Top + Strip + 2, Math.Max(4, X(Math.Min(m.B, Duration)) - X(m.A)), 4), 2, 2);
        dc.DrawRoundedRectangle(Theme.Handle, null, new Rect(X(e.Start) - 6, Top, 6, Strip), 3, 3);
        dc.DrawRoundedRectangle(Theme.Handle, null, new Rect(X(e.End), Top, 6, Strip), 3, 3);
    }

    (Drag, int) Hit(Point p)
    {
        if (Edit is not { } e) return (Drag.None, -1);
        for (int i = 0; i < e.Cuts.Count; i++)
        {
            double a = X(e.Cuts[i].A), b = X(e.Cuts[i].B);
            // Узкий кусок целиком остаётся кнопкой «Вернуть»: края ловим только снаружи
            double inside = Math.Min(Grab, (b - a) / 4);
            if (p.X > b - inside && p.X < b + Grab) return (Drag.CutB, i);
            if (p.X > a - Grab && p.X < a + inside) return (Drag.CutA, i);
            if (p.X >= a && p.X <= b) return (Drag.Gap, i);
        }
        if (Math.Abs(p.X - X(e.Start) + 3) < Grab + 2) return (Drag.Start, -1);
        if (Math.Abs(p.X - X(e.End) - 3) < Grab + 2) return (Drag.End, -1);
        return (Drag.Head, -1);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs a) { Down(a.GetPosition(this)); CaptureMouse(); a.Handled = true; }
    protected override void OnMouseMove(MouseEventArgs a) => Move(a.GetPosition(this));
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs a) { Up(); ReleaseMouseCapture(); }
    protected override void OnLostMouseCapture(MouseEventArgs e) => _drag = Drag.None;
    protected override void OnMouseLeave(MouseEventArgs e) => Hover(-1);
    void Hover(int i) { if (i != _hover) { _hover = i; InvalidateVisual(); } }

    public void Down(Point p)
    {
        if (Edit == null) return;
        (_drag, _index) = Hit(p);
        _changed = false;
        _down = p;
        _from = T(p.X);
        SetRange(null);
        if (_drag == Drag.Head) Seek?.Invoke(_from);
    }

    public void Up()
    {
        var (drag, index) = (_drag, _index);
        _drag = Drag.None;
        if (drag == Drag.Gap) { _hover = -1; Restore?.Invoke(index); }
        if (drag == Drag.Range) RangeChanged?.Invoke();
    }

    public bool Dragging => _drag != Drag.None;

    public void Move(Point p)
    {
        if (Edit is not { } e) return;
        if (_drag == Drag.None)
        {
            var (kind, i) = Hit(p);
            Hover(kind == Drag.Gap ? i : -1);
            Cursor = kind is Drag.Head ? (CanSelect ? Cursors.IBeam : Cursors.Hand) : kind is Drag.Gap ? Cursors.Hand : Cursors.SizeWE;
            ToolTip = null;
            return;
        }
        double t = T(p.X), min = Edit.MinLength;
        if (_drag is Drag.Head or Drag.Gap)
        {
            bool moved = Math.Abs(p.X - _down.X) > 4;
            if (_drag == Drag.Gap && !moved) return;
            _drag = CanSelect && moved ? Drag.Range : Drag.Head;
        }
        if (_drag == Drag.Head) { Seek?.Invoke(t); return; }
        if (_drag == Drag.Range)
        {
            double a = Math.Clamp(Math.Min(_from, t), e.Start, e.End), b = Math.Clamp(Math.Max(_from, t), e.Start, e.End);
            SetRange(b - a >= min ? new Span(a, b) : null);
            Seek?.Invoke(t);
            return;
        }

        Edit next = e;
        if (_drag == Drag.Start) next = e with { Start = t = Math.Clamp(t, 0, Math.Max(0, e.End - min)) };
        if (_drag == Drag.End) next = e with { End = t = Math.Clamp(t, Math.Min(Duration, e.Start + min), Duration) };
        if (_drag is Drag.CutA or Drag.CutB && _index < e.Cuts.Count)
        {
            // Куски не перескакивают через соседей
            var c = e.Cuts[_index];
            double lo = _index > 0 ? e.Cuts[_index - 1].B : 0;
            double hi = _index < e.Cuts.Count - 1 ? e.Cuts[_index + 1].A : Duration;
            c = _drag == Drag.CutA ? c with { A = t = Math.Clamp(t, lo, c.B - min) } : c with { B = t = Math.Clamp(t, c.A + min, hi) };
            next = e with { Cuts = e.Cuts.SetItem(_index, c) };
        }
        if (next == e) return;
        if (!_changed) { _changed = true; BeforeChange?.Invoke(); }
        Changed?.Invoke(next);
        Seek?.Invoke(t);
    }
}
