using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Obrez;

public partial class MainWindow : Window
{
    static Visibility Vis(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

    // Таймер идёт только во время просмотра: в простое программа ничего не делает
    readonly DispatcherTimer _timer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
    readonly Stack<Edit> _undo = new();
    readonly string _tempDir = Path.Combine(Path.GetTempPath(), "Obrez", Environment.ProcessId.ToString());

    MediaInfo? _media;
    Edit? _edit;
    Edit? _clean;               // состояние, которое уже сохранено или ещё не тронуто
    string? _preview;
    double? _pendingCut;
    double _position, _skipTarget = -1;
    long _skipAt;
    bool _playing;
    CancellationTokenSource? _job;
    TaskCompletionSource<bool>? _opening;

    readonly MediaPlayer _music = new();
    string? _musicFile;
    readonly DispatcherTimer _stillTimer = new() { Interval = TimeSpan.FromMilliseconds(120) };
    CancellationTokenSource? _stillJob;
    (double, Look)? _stillFor;
    bool _syncing;              // ползунки меняет программа, а не человек
    string? _liveKey;           // одно движение ползунка: одна отмена
    long _liveAt;

    public MediaInfo? Media => _media;
    public Edit? Edit => _edit;
    public double Position => _position;
    public bool IsPlaying => _playing;

    public MainWindow()
    {
        InitializeComponent();
        _timer.Tick += (_, _) => Tick();

        SetUpRoom();
        SetUpAsk();
        OpenButton.Click += (_, _) => _ = PickFile();
        DropZone.MouseLeftButtonUp += (_, _) => _ = PickFile();
        SaveButton.Click += (_, _) => _ = PickSave();
        UndoButton.Click += (_, _) => Undo();
        CancelButton.Click += (_, _) => _job?.Cancel();
        PlayButton.Click += (_, _) => TogglePlay();

        StartButton.Click += (_, _) => SetStart();
        EndButton.Click += (_, _) => SetEnd();

        foreach (var tab in new[] { TrimTab, CropTab, DrawTab, SoundTab, LookTab }) tab.Checked += (_, _) => Refresh();
        SetUpDrawing();
        SetUpSound();
        SetUpLook();
        foreach (var b in CropPanel.Children.OfType<Button>().Where(b => b.Tag != null))
            b.Click += (_, _) => { Crop.SetRatio(double.Parse((string)b.Tag, CultureInfo.InvariantCulture)); Refresh(); };
        CropResetButton.Click += (_, _) => { Crop.SetRatio(0); if (_edit?.Crop != null) Apply(_edit with { Crop = null }); };

        Line.Seek += t => { Pause(); SeekTo(t); };
        Line.BeforeChange += Remember;
        Line.Changed += e => { _edit = e; Refresh(); };
        Crop.BeforeChange += Remember;
        Crop.Changed += r => { _edit = _edit! with { Crop = r }; Refresh(); };
        Crop.Clicked += TogglePlay;

        Player.MediaOpened += (_, _) => _opening?.TrySetResult(true);
        Player.MediaFailed += (_, _) => _opening?.TrySetResult(false);
        Player.MediaEnded += (_, _) => { if (_playing) StopAtEnd(); };

        PreviewKeyDown += OnKey;
        DragOver += (_, a) => { a.Effects = a.Data.GetDataPresent(DataFormats.FileDrop) && _job == null && !Asking ? DragDropEffects.Copy : DragDropEffects.None; a.Handled = true; };
        Drop += (_, a) => { if (_job == null && !Asking && a.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } f) _ = OpenSafely(f[0]); };
        Closed += (_, _) =>
        {
            _stillJob?.Cancel();
            _music.Close();
            _job?.Cancel();
            Player.Close();
            try { Directory.Delete(_tempDir, true); } catch { }
        };
    }

    // ---------- открытие ----------

    async Task PickFile()
    {
        if (_job != null || Asking || !await MayDiscard()) return;
        var d = new OpenFileDialog { Filter = S.VideoFilter };
        if (d.ShowDialog(this) == true) _ = OpenFile(d.FileName);
    }

    public async Task<bool> OpenFile(string path)
    {
        if (_job != null) return false;
        Pause();
        string? preview = null;
        var job = Begin(S.Opening);
        try
        {
            var media = await Ffmpeg.Probe(path);
            bool ok = media.PlaysDirectly && await Load(path, job.Token);
            if (!ok)
            {
                BusyText.Text = S.Preparing;
                Directory.CreateDirectory(_tempDir);
                preview = Path.Combine(_tempDir, Guid.NewGuid().ToString("N") + ".mp4");
                await Ffmpeg.MakePreview(media, preview, BarProgress(), job.Token);
                if (!await Load(preview, job.Token)) throw new FfmpegException(S.CannotOpen);
            }
            if (_preview != null) Ffmpeg.TryDelete(_preview);
            _preview = preview;
            _media = media;
            _edit = _clean = Edit.For(media.Duration);
            _undo.Clear();
            _liveKey = null;
            HideStill();
            Draw.ClearSelection();
            _pendingCut = null;
            Crop.SetRatio(0);
            Line.SetRange(null);
            FileName.Text = Path.GetFileName(path);
            HideToast();
            DropZone.Visibility = Visibility.Collapsed;
            Controls.Visibility = Visibility.Visible;
            _ = LoadThumbs(media, preview ?? path);
            Player.Play();
            Player.Pause();
            SeekTo(0);
            Refresh();
            return true;
        }
        catch (Exception e)
        {
            // Плеер мог уже переключиться на новый файл, поэтому начинаем с чистого окна
            Player.Close();
            Player.Source = null;
            HideStill();
            if (preview != null) Ffmpeg.TryDelete(preview);
            _media = null; _edit = _clean = null;
            FileName.Text = "";
            _thumbJob?.Cancel();
            Line.ClearThumbs(1);
            UpdateRoom();
            Controls.Visibility = Visibility.Hidden;
            DropZone.Visibility = Visibility.Visible;
            Refresh();
            if (e is not OperationCanceledException) Fail(e);
            return false;
        }
        finally { Finish(); }
    }

    async Task<bool> Load(string path, CancellationToken ct)
    {
        _opening = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Player.Source = new Uri(path);
        Player.Play();
        Player.Pause();
        var done = await Task.WhenAny(_opening.Task, Task.Delay(8000, ct));
        ct.ThrowIfCancellationRequested();
        return done == _opening.Task && _opening.Task.Result && Player.NaturalVideoWidth > 0;
    }

    // ---------- просмотр ----------

    public void TogglePlay() { if (_playing) Pause(); else Play(); }

    void Play()
    {
        if (_edit == null || _job != null) return;
        var kept = _edit.Kept();
        // Пока отмечаем кусок, показываем всё подряд
        if (_pendingCut == null)
        {
            if (kept.Count == 0) return;
            if (_position >= kept[^1].B - 0.05) SeekTo(kept[0].A);
        }
        else if (_position >= _media!.Duration - 0.05) return;
        _playing = true;
        PlayIcon.Data = PauseShape;
        Line.SetRange(null);
        RefreshPanels();
        HideStill();
        if (_edit.Sound.Music != null)
        {
            _music.Position = TimeSpan.FromSeconds(_edit.OutputTime(_position));
            _music.Play();
        }
        Player.Play();
        _timer.Start();
    }

    void Pause()
    {
        if (!_playing) return;
        _playing = false;
        _timer.Stop();
        Player.Pause();
        _music.Pause();
        PlayIcon.Data = PlayShape;
        RefreshPanels();
        UpdateStill();
    }

    void StopAtEnd()
    {
        Pause();
        if (_edit != null) SeekTo(_pendingCut != null ? _media!.Duration : _edit.Kept().LastOrDefault().B);
    }

    void Tick()
    {
        double t = Player.Position.TotalSeconds;
        // После прыжка плеер ещё немного сообщает старое время
        if (_skipTarget >= 0)
        {
            if (t < _skipTarget - 0.1 && Stopwatch.GetElapsedTime(_skipAt).TotalSeconds < 1) return;
            _skipTarget = -1;
        }
        if (_pendingCut == null)
        {
            var kept = _edit!.Kept();
            if (kept.Count == 0 || t >= kept[^1].B) { StopAtEnd(); return; }
            foreach (var k in kept)
            {
                if (t < k.A - 0.02) { SeekTo(k.A); _skipTarget = k.A; _skipAt = Stopwatch.GetTimestamp(); return; }
                if (t < k.B) break;
            }
        }
        ShowPosition(t);
    }

    public void SeekTo(double t)
    {
        if (_media == null) return;
        t = Math.Clamp(t, 0, _media.Duration);
        // На самом конце плеер показывает пустоту, держим последний кадр
        Player.Position = TimeSpan.FromSeconds(Math.Min(t, Math.Max(0, _media.Duration - 1 / _media.Fps)));
        ShowPosition(t);
    }

    void ShowPosition(double t)
    {
        _position = t;
        Line.MoveHead(t);
        Draw.SetTime(t);
        UpdateRoom();
        UpdateStill();
        TimeText.Text = $"{Theme.Time(t)} / {Theme.Time(_media?.Duration ?? 0)}";
    }

    // ---------- правки ----------

    void Remember() { _liveKey = null; if (_edit != null) _undo.Push(_edit); }
    void Apply(Edit e) { if (e == _edit) return; Remember(); _edit = e; Refresh(); }

    public void Undo()
    {
        if (_pendingCut != null) _pendingCut = null;
        else if (_undo.Count > 0) { _edit = _undo.Pop(); _liveKey = null; Draw.ClearSelection(); }
        Refresh();
    }

    public void SetStart() { if (_edit != null && _position < _edit.End - Edit.MinLength) Apply(_edit with { Start = _position }); }
    public void SetEnd() { if (_edit != null && _position > _edit.Start + Edit.MinLength) Apply(_edit with { End = _position }); }

    public void Cut()
    {
        if (_edit == null) return;
        if (Line.Range != null) { CutRange(); return; }
        if (_pendingCut is not { } from) { _pendingCut = _position; Refresh(); return; }
        _pendingCut = null;
        CutOut(from, _position);
    }

    public void RestoreCut(int i)
    {
        if (_edit != null && i >= 0 && i < _edit.Cuts.Count) Apply(_edit with { Cuts = _edit.Cuts.RemoveAt(i) });
    }

    void Refresh()
    {
        if (Ask == null) return;
        bool crop = CropTab.IsChecked == true;
        bool draw = DrawTab.IsChecked == true;
        TrimPanel.Visibility = Vis(TrimTab.IsChecked == true);
        CropPanel.Visibility = Vis(crop);
        DrawPanel.Visibility = Vis(draw);
        SoundPanel.Visibility = Vis(SoundTab.IsChecked == true);
        LookPanel.Visibility = Vis(LookTab.IsChecked == true);
        var size = _media == null ? default : new Size(_media.Width, _media.Height);
        Draw.Show(size, _edit?.Strokes ?? [], draw && _media != null);
        Crop.IsHitTestVisible = !draw;      // иначе рамка кадра забирает мышь у кисти
        RefreshStrokes();
        RefreshSound();
        RefreshLook();
        Line.Show(_media?.Duration ?? 0, _edit, _pendingCut, SelectedTime(), TrimTab.IsChecked == true);
        Crop.Show(size, _edit?.Crop, crop && _media != null);

        double left = _edit?.Kept().Sum(k => k.Length) ?? 0;
        ResultText.Text = _edit == null ? "" : $"{S.Result} {Theme.Time(left)}";
        if (_media != null)
        {
            var c = Ffmpeg.CropPixels(_media, _edit!.Crop);
            CropSize.Text = $"{c.W} × {c.H}";
        }
        RefreshPanels();
        SaveButton.Visibility = UndoButton.Visibility = Vis(_media != null);
        SaveButton.IsEnabled = _job == null && left > 0;
        UndoButton.IsEnabled = _job == null && (_undo.Count > 0 || _pendingCut != null);
    }

    void OnKey(object sender, KeyEventArgs a)
    {
        if (Asking)
        {
            if (a.Key == Key.Escape) Answer(Choice.Cancel);
            if (a.Key == Key.Enter) Answer(Choice.Yes);
            a.Handled = true;
            return;
        }
        if (_edit == null || _job != null) return;
        bool ctrl = Keyboard.Modifiers == ModifierKeys.Control;
        if (!ctrl && Keyboard.Modifiers is not (ModifierKeys.None or ModifierKeys.Shift)) return;
        double step = Keyboard.Modifiers == ModifierKeys.Shift ? 1 : 1 / _media!.Fps;
        switch (a.Key)
        {
            case Key.Z when ctrl: Undo(); break;
            case Key.S when ctrl: _ = PickSave(); break;
            case Key.O when ctrl: _ = PickFile(); break;
            case var _ when ctrl: return;
            case Key.Space: TogglePlay(); break;
            case Key.Left: Pause(); SeekTo(_position - step); break;
            case Key.Right: Pause(); SeekTo(_position + step); break;
            case Key.Home: Pause(); SeekTo(_edit.Start); break;
            case Key.End: Pause(); SeekTo(_edit.End); break;
            case Key.I: SetStart(); break;
            case Key.O: SetEnd(); break;
            case Key.X: Cut(); break;
            case Key.Delete when DrawTab.IsChecked == true: DeleteStrokes(); break;
            case Key.Delete when Line.Range != null: CutRange(); break;
            case Key.Escape when Line.Range != null: Line.SetRange(null); break;
            case >= Key.D1 and <= Key.D5: new[] { TrimTab, CropTab, DrawTab, SoundTab, LookTab }[a.Key - Key.D1].IsChecked = true; _panelOpen = true; Refresh(); break;
            case Key.Escape when Draw.Selected.Count > 0: Draw.ClearSelection(); break;
            case Key.Escape when _pendingCut != null: _pendingCut = null; Refresh(); break;
            default: return;
        }
        a.Handled = true;
    }

    // ---------- сохранение ----------

    async Task<bool> PickSave()
    {
        if (_media == null || _job != null || !SaveButton.IsEnabled) return false;
        Pause();
        var d = new SaveFileDialog
        {
            Filter = S.SaveFilter, DefaultExt = ".mp4", AddExtension = true,
            InitialDirectory = Path.GetDirectoryName(_media.Path),
            FileName = Path.GetFileNameWithoutExtension(_media.Path) + S.Suffix + ".mp4",
        };
        return d.ShowDialog(this) == true && await SaveTo(d.FileName);
    }

    public async Task<bool> SaveTo(string path)
    {
        if (_media == null || _edit == null || _job != null) return false;
        Pause();
        var job = Begin(S.Exporting);
        var edit = _edit;
        try
        {
            await Ffmpeg.Export(_media, edit, path, BarProgress(), job.Token);
            _clean = edit;
            ShowToast(S.Saved + Path.GetFileName(path), path);
            return true;
        }
        catch (OperationCanceledException) { ShowToast(S.Cancelled); return false; }
        catch (Exception e) { Fail(e); return false; }
        finally { Finish(); }
    }

    // ---------- долгие действия ----------

    CancellationTokenSource Begin(string text)
    {
        _job = new();
        BusyText.Text = text;
        BusyBar.Value = 0;
        BusyPercent.Text = "";
        Busy.Visibility = Visibility.Visible;
        HideToast();
        OpenButton.IsEnabled = Controls.IsEnabled = false;
        Refresh();
        return _job;
    }

    void Finish()
    {
        _job?.Dispose();
        _job = null;
        Busy.Visibility = Visibility.Collapsed;
        OpenButton.IsEnabled = true;
        Controls.IsEnabled = _media != null;
        Refresh();
    }

    Progress<double> BarProgress() => new(v => { BusyBar.Value = v; BusyPercent.Text = $"{v * 100:0}%"; });
    void Fail(Exception e) => MessageBox.Show(this, e.Message, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
}
