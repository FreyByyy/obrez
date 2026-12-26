using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Obrez;

/// Рамка кадра поверх видео.
public sealed class CropOverlay : FrameworkElement
{
    const double Grab = 12, MinSize = 32;
    int _hx, _hy;           // какую сторону тянем: -1, 0, 1
    bool _dragging, _moving, _changed;
    Point _from;
    Rect _start;

    public Size Video { get; private set; }
    public Rect? Crop { get; private set; }
    public bool Active { get; private set; }
    public double Ratio { get; private set; }   // 0: свободно

    public event Action? BeforeChange;
    public event Action<Rect?>? Changed;
    public event Action? Clicked;               // щелчок по видео вне режима кадра

    public void Show(Size video, Rect? crop, bool active)
    {
        Video = video; Crop = crop; Active = active;
        if (!active) Cursor = Cursors.Arrow;
        InvalidateVisual();
    }

    public void SetRatio(double ratio)
    {
        Ratio = ratio;
        if (ratio <= 0 || Video.Width <= 0) return;
        double w = Math.Min(Video.Width, Video.Height * ratio), h = w / ratio;
        BeforeChange?.Invoke();
        Changed?.Invoke(new Rect((Video.Width - w) / 2, (Video.Height - h) / 2, w, h));
    }

    double Scale => Math.Min(ActualWidth / Video.Width, ActualHeight / Video.Height);
    Rect Area
    {
        get
        {
            double w = Video.Width * Scale, h = Video.Height * Scale;
            return new((ActualWidth - w) / 2, (ActualHeight - h) / 2, w, h);
        }
    }
    Rect Current => Crop ?? new Rect(Video);
    Rect ToScreen(Rect r) => new(Area.X + r.X * Scale, Area.Y + r.Y * Scale, r.Width * Scale, r.Height * Scale);
    Point ToVideo(Point p) => new((p.X - Area.X) / Scale, (p.Y - Area.Y) / Scale);

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (Video.Width <= 0 || ActualWidth <= 0 || ActualHeight <= 0 || (!Active && Crop == null)) return;
        Rect r = ToScreen(Current);
        dc.DrawGeometry(Theme.Dim, null, new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(Area), new RectangleGeometry(r)));
        if (!Active) return;

        for (int i = 1; i < 3; i++)
        {
            dc.DrawLine(Theme.Thin, new(r.X + r.Width * i / 3, r.Y), new(r.X + r.Width * i / 3, r.Bottom));
            dc.DrawLine(Theme.Thin, new(r.X, r.Y + r.Height * i / 3), new(r.Right, r.Y + r.Height * i / 3));
        }
        dc.DrawRectangle(null, Theme.Line, r);
        for (int hx = -1; hx <= 1; hx++)
            for (int hy = -1; hy <= 1; hy++)
            {
                if (hx == 0 && hy == 0 || Ratio > 0 && (hx == 0 || hy == 0)) continue;
                dc.DrawRectangle(Theme.Handle, null, new Rect(
                    r.X + r.Width * (hx + 1) / 2 - 5, r.Y + r.Height * (hy + 1) / 2 - 5, 10, 10));
            }
    }

    (int, int, bool) Hit(Point p)
    {
        Rect r = ToScreen(Current);
        int Side(double v, double a, double b) => Math.Abs(v - a) < Grab ? -1 : Math.Abs(v - b) < Grab ? 1 : 0;
        bool near = p.X > r.X - Grab && p.X < r.Right + Grab && p.Y > r.Y - Grab && p.Y < r.Bottom + Grab;
        if (!near) return (0, 0, false);
        int x = Side(p.X, r.X, r.Right), y = Side(p.Y, r.Y, r.Bottom);
        if (Ratio > 0 && (x == 0 || y == 0)) x = y = 0;
        return (x, y, x == 0 && y == 0);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs a)
    {
        if (Video.Width <= 0) return;
        if (!Active) { Clicked?.Invoke(); return; }
        (_hx, _hy, _moving) = Hit(a.GetPosition(this));
        _dragging = _moving || _hx != 0 || _hy != 0;
        _changed = false;
        _from = ToVideo(a.GetPosition(this));
        _start = Current;
        if (_dragging) CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs a)
    {
        if (!Active || Video.Width <= 0) return;
        if (!_dragging)
        {
            var (x, y, move) = Hit(a.GetPosition(this));
            Cursor = move ? Cursors.SizeAll : x == 0 && y == 0 ? Cursors.Arrow
                : x == 0 ? Cursors.SizeNS : y == 0 ? Cursors.SizeWE : x == y ? Cursors.SizeNWSE : Cursors.SizeNESW;
            return;
        }
        Point p = ToVideo(a.GetPosition(this));
        Rect r = Resize(_start, _hx, _hy, p.X - _from.X, p.Y - _from.Y, Video, Ratio);
        if (r == Current) return;
        if (!_changed) { _changed = true; BeforeChange?.Invoke(); }
        Changed?.Invoke(r);
    }

    public static Rect Resize(Rect s, int hx, int hy, double dx, double dy, Size video, double ratio)
    {
        if (hx == 0 && hy == 0)
            return new(Math.Clamp(s.X + dx, 0, Math.Max(0, video.Width - s.Width)), Math.Clamp(s.Y + dy, 0, Math.Max(0, video.Height - s.Height)), s.Width, s.Height);

        double minW = Math.Min(MinSize, video.Width), minH = Math.Min(MinSize, video.Height);
        double maxW = hx < 0 ? s.Right : video.Width - s.X, maxH = hy < 0 ? s.Bottom : video.Height - s.Y;
        double w = hx == 0 ? s.Width : Math.Clamp(s.Width + hx * dx, Math.Min(minW, maxW), maxW);
        double h = hy == 0 ? s.Height : Math.Clamp(s.Height + hy * dy, Math.Min(minH, maxH), maxH);
        if (ratio > 0)
        {
            w = Math.Min(Math.Max(w, h * ratio), Math.Min(maxW, maxH * ratio));
            h = w / ratio;
        }
        return new(hx < 0 ? s.Right - w : s.X, hy < 0 ? s.Bottom - h : s.Y, w, h);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs a) { _dragging = false; ReleaseMouseCapture(); }
    protected override void OnLostMouseCapture(MouseEventArgs e) => _dragging = false;
}
