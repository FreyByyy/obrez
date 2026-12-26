using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Obrez;

/// Вид «Кинозал»: кадры на ленте, фон под цвет видео, всплывающие панели.
public partial class MainWindow
{
    static readonly Geometry PlayShape = Geometry.Parse("M4,1 L16,9 L4,17 Z"), PauseShape = Geometry.Parse("M3,1 H7 V17 H3 Z M11,1 H15 V17 H11 Z");

    readonly SolidColorBrush _room = new(Theme.Room);
    readonly DispatcherTimer _toastTimer = new();
    CancellationTokenSource? _thumbJob;
    Color _roomColor = Theme.Room;
    RadioButton? _lastTab;
    bool _panelOpen = true;
    string? _savedPath;

    void SetUpRoom()
    {
        Background = _room;
        SourceInitialized += (_, _) => PaintCaption(_roomColor);
        PlayIcon.Data = PlayShape;

        // Повторный щелчок по инструменту прячет его панель
        _lastTab = TrimTab;
        foreach (var tab in new[] { TrimTab, CropTab, DrawTab, SoundTab, LookTab })
            tab.Click += (_, _) => { _panelOpen = _lastTab != tab || !_panelOpen; _lastTab = tab; Refresh(); };

        Player.SizeChanged += (_, _) => Player.Clip = Rounded(Player);
        StillImage.SizeChanged += (_, _) => StillImage.Clip = Rounded(StillImage);

        CutButton.Click += (_, _) => CutRange();
        Line.RangeChanged += PlaceCutButton;
        Line.Restore += RestoreCut;
        _toastTimer.Tick += (_, _) => HideToast();
        ToastButton.Click += (_, _) =>
        {
            if (_savedPath != null && File.Exists(_savedPath)) Process.Start("explorer.exe", $"/select,\"{_savedPath}\"");
            HideToast();
        };
        Closed += (_, _) => _thumbJob?.Cancel();
        SaveButton.Visibility = UndoButton.Visibility = Visibility.Collapsed;    // пока нечего сохранять
    }

    static Geometry Rounded(FrameworkElement e) => new RectangleGeometry(new Rect(e.RenderSize), 10, 10);

    // ---------- панели ----------

    void RefreshPanels()
    {
        bool open = _media != null && _panelOpen && !_playing && Line.Range == null && _pendingCut == null;
        ToolPanel.Visibility = Vis(open);
        // Рисованию и рамке нужен весь кадр: видео приподнимается, панель встаёт под ним
        bool roomy = open && (CropTab.IsChecked == true || DrawTab.IsChecked == true);
        Screen.Margin = new Thickness(16, 0, 16, roomy ? 78 : 4);
    }

    void ShowToast(string text, string? savedPath = null)
    {
        _savedPath = savedPath;
        ToastText.Text = text;
        ToastButton.Visibility = Vis(savedPath != null);
        Toast.Visibility = Visibility.Visible;
        _toastTimer.Interval = TimeSpan.FromSeconds(savedPath != null ? 12 : 5);
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    void HideToast() { _toastTimer.Stop(); Toast.Visibility = Visibility.Collapsed; }

    // ---------- вырезание ----------

    void PlaceCutButton()
    {
        RefreshPanels();
        if (Line.Range is not { } r) { CutButton.Visibility = Visibility.Collapsed; return; }
        CutButton.Content = $"{S.Cut} {Theme.Time(r.Length)}";
        CutButton.Visibility = Visibility.Visible;
        CutButton.IsHitTestVisible = !Line.Dragging;
        CutButton.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double w = CutButton.DesiredSize.Width;
        var at = Line.TranslatePoint(new Point((Line.X(r.A) + Line.X(r.B)) / 2, 0), Fx);
        Canvas.SetLeft(CutButton, Math.Clamp(at.X - w / 2, 8, Math.Max(8, Fx.ActualWidth - w - 8)));
        Canvas.SetTop(CutButton, at.Y - CutButton.DesiredSize.Height - 2);
    }

    public void CutRange()
    {
        if (_edit == null || Line.Range is not { } r) return;
        Line.SetRange(null);
        CutOut(r.A, r.B);
    }

    void CutOut(double a, double b)
    {
        if (_edit == null) return;
        var r = new Span(Math.Min(a, b), Math.Max(a, b));
        var next = _edit.AddCut(a, b);
        if (next == _edit) { Refresh(); return; }
        DropPiece(r);
        Apply(next);
    }

    /// Вырезанный кусок ленты подпрыгивает и падает вниз.
    void DropPiece(Span r)
    {
        if (!SystemParameters.ClientAreaAnimation || Line.ActualWidth < 1) return;
        var turn = new RotateTransform();
        var move = new TranslateTransform();
        var piece = new Image
        {
            Source = Line.Snapshot(r), IsHitTestVisible = false, RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new TransformGroup { Children = { turn, move } },
        };
        var at = Line.TranslatePoint(new Point(Line.X(r.A), Timeline.Top), Fx);
        Canvas.SetLeft(piece, at.X);
        Canvas.SetTop(piece, at.Y);
        Fx.Children.Add(piece);

        var time = TimeSpan.FromMilliseconds(520);
        var fall = new DoubleAnimationUsingKeyFrames { Duration = time };
        fall.KeyFrames.Add(new EasingDoubleKeyFrame(-12, KeyTime.FromPercent(0.25), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        fall.KeyFrames.Add(new EasingDoubleKeyFrame(150, KeyTime.FromPercent(1), new QuadraticEase { EasingMode = EasingMode.EaseIn }));
        fall.Completed += (_, _) => Fx.Children.Remove(piece);
        move.BeginAnimation(TranslateTransform.YProperty, fall);
        turn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 7, time) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } });
        piece.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(220)) { BeginTime = TimeSpan.FromMilliseconds(300) });
    }

    // ---------- кадры на ленте и фон ----------

    async Task LoadThumbs(MediaInfo m, string file)
    {
        _thumbJob?.Cancel();
        var job = _thumbJob = new CancellationTokenSource();
        double aspect = (double)m.Width / m.Height;
        Line.ClearThumbs(aspect);
        int count = Math.Clamp((int)Math.Ceiling(1088 / (Timeline.Strip * aspect)), 6, 28);
        try
        {
            // По одному и вразбивку: лента сразу заполняется целиком, а потом уточняется
            foreach (int step in new[] { 8, 4, 2, 1 })
                for (int i = 0; i < count; i += step)
                {
                    if (step < 8 && i % (step * 2) == 0) continue;
                    double t = (i + 0.5) / count * m.Duration;
                    var data = await Ffmpeg.Thumb(m, file, t, (int)Timeline.Strip * 2, job.Token);
                    if (job.IsCancellationRequested) return;
                    if (data == null) continue;
                    var image = Picture(data);
                    Line.AddThumb(new Thumb(t, image, Average(image)));
                    UpdateRoom();
                }
        }
        catch (Exception e) when (e is not OutOfMemoryException) { /* без кадров лента тоже работает */ }
    }

    static BitmapImage Picture(byte[] data)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = new MemoryStream(data);
        image.EndInit();
        image.Freeze();
        return image;
    }

    static Color Average(BitmapSource image)
    {
        var b = new FormatConvertedBitmap(image, PixelFormats.Bgr32, null, 0);
        var px = new byte[b.PixelWidth * b.PixelHeight * 4];
        b.CopyPixels(px, b.PixelWidth * 4, 0);
        long r = 0, g = 0, bl = 0;
        for (int i = 0; i < px.Length; i += 4) { bl += px[i]; g += px[i + 1]; r += px[i + 2]; }
        int n = px.Length / 4;
        return Color.FromRgb((byte)(r / n), (byte)(g / n), (byte)(bl / n));
    }

    void UpdateRoom()
    {
        var color = _media != null && Line.Nearest(_position) is { } t ? Theme.Ambient(t.Average) : Theme.Room;
        if (color == _roomColor) return;
        _roomColor = color;
        _room.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(color, TimeSpan.FromMilliseconds(400)));
        PaintCaption(color);
    }

    /// Заголовок окна того же цвета (Windows 11; на старых системах просто не сработает).
    void PaintCaption(Color c)
    {
        nint h = new WindowInteropHelper(this).Handle;
        if (h == 0) return;
        int back = c.R | c.G << 8 | c.B << 16, text = 0xFFFFFF;
        DwmSetWindowAttribute(h, 35, ref back, 4);
        DwmSetWindowAttribute(h, 36, ref text, 4);
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
