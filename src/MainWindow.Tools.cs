using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Win32;
using Path = System.IO.Path;

namespace Obrez;

/// Вкладки «Рисунок», «Звук» и «Фильтры».
public partial class MainWindow
{
    static readonly string[] Palette = ["#E5383B", "#F0B94A", "#4CAF6D", "#3B8EEA", "#FFFFFF", "#111111"];

    /// Правка ползунком: всё движение отменяется одним шагом.
    void ApplyLive(Edit e, string key)
    {
        if (e == _edit) return;
        if (_liveKey != key || Stopwatch.GetElapsedTime(_liveAt).TotalSeconds > 1) Remember();
        _liveKey = key;
        _liveAt = Stopwatch.GetTimestamp();
        _edit = e;
        Refresh();
    }

    // ---------- рисунок ----------

    void SetUpDrawing()
    {
        foreach (var code in Palette)
        {
            var color = (Color)ColorConverter.ConvertFromString(code);
            var pick = new RadioButton
            {
                GroupName = "Color", Style = (Style)FindResource("Pick"), Padding = new Thickness(3),
                Content = new Ellipse { Width = 18, Height = 18, Fill = new SolidColorBrush(color), Stroke = Theme.Muted, StrokeThickness = code == "#111111" ? 1 : 0 },
            };
            pick.Checked += (_, _) => Draw.Color = color;
            Colors.Children.Add(pick);
            if (Colors.Children.Count == 1) pick.IsChecked = true;
        }
        foreach (var size in Sizes.Children.OfType<RadioButton>())
            size.Checked += (_, _) => Draw.Thickness = double.Parse((string)size.Tag, CultureInfo.InvariantCulture);

        Draw.Started += Pause;
        Draw.Drawn += AddStroke;
        Draw.SelectionChanged += Refresh;
        FromButton.Click += (_, _) => SetStrokeFrom();
        ToButton.Click += (_, _) => SetStrokeTo();
        AlwaysButton.Click += (_, _) => ChangeStrokes(s => s with { From = 0, To = double.PositiveInfinity });
        DeleteStrokeButton.Click += (_, _) => DeleteStrokes();
    }

    public void AddStroke(Stroke s)
    {
        if (_edit == null) return;
        Apply(_edit with { Strokes = _edit.Strokes.Add(s) });
        Draw.SelectNew(_edit.Strokes.Count - 1);
    }

    // Если новое начало позже конца, конец снимается, и наоборот
    public void SetStrokeFrom() => ChangeStrokes(s => s with { From = _position, To = s.To > _position + Edit.MinLength ? s.To : double.PositiveInfinity });
    public void SetStrokeTo()
    {
        if (_position < Edit.MinLength) return;
        ChangeStrokes(s => s with { To = _position, From = s.From < _position - Edit.MinLength ? s.From : 0 });
    }

    void ChangeStrokes(Func<Stroke, Stroke> change)
    {
        if (_edit == null || Draw.Selected.Count == 0) return;
        Apply(_edit with { Strokes = [.. _edit.Strokes.Select((s, i) => Draw.Selected.Contains(i) ? change(s) : s)] });
    }

    void DeleteStrokes()
    {
        if (_edit == null || Draw.Selected.Count == 0) return;
        var left = _edit.Strokes.Where((_, i) => !Draw.Selected.Contains(i)).ToList();
        Draw.ClearSelection();
        Apply(_edit with { Strokes = [.. left] });
    }

    Span? SelectedTime()
    {
        if (_edit == null || _media == null || DrawTab.IsChecked != true || Draw.Selected.Count == 0) return null;
        var chosen = Draw.Selected.Select(i => _edit.Strokes[i]).ToList();
        return new(chosen.Min(s => s.From), Math.Min(_media.Duration, chosen.Max(s => s.To)));
    }

    void RefreshStrokes()
    {
        bool any = Draw.Selected.Count > 0;
        StrokePanel.Visibility = Vis(any);
        DrawHint.Visibility = Vis(!any);
    }

    // ---------- звук ----------

    void SetUpSound()
    {
        OriginalBox.Click += (_, _) => { if (_edit != null) Apply(_edit with { Sound = _edit.Sound with { Original = OriginalBox.IsChecked == true } }); };
        VolumeSlider.ValueChanged += (_, a) => { if (!_syncing && _edit != null) ApplyLive(_edit with { Sound = _edit.Sound with { Volume = a.NewValue } }, "volume"); };
        MusicSlider.ValueChanged += (_, a) => { if (!_syncing && _edit != null) ApplyLive(_edit with { Sound = _edit.Sound with { MusicVolume = a.NewValue } }, "music"); };
        RemoveMusicButton.Click += (_, _) => { if (_edit != null) Apply(_edit with { Sound = _edit.Sound with { Music = null } }); };
        MusicButton.Click += (_, _) =>
        {
            Pause();
            var d = new OpenFileDialog { Filter = S.SoundFilter };
            if (d.ShowDialog(this) == true) _ = SetMusic(d.FileName);
        };
        _music.MediaFailed += (_, _) => ShowToast(S.MusicSilent);
    }

    public async Task<bool> SetMusic(string file)
    {
        var media = _media;
        try
        {
            if (await Ffmpeg.Channels(file) == 0) throw new FfmpegException(S.BadMusic);
            if (_edit == null || _media != media || _job != null) return false;     // пока проверяли, открыли другое видео
            Pause();
            Apply(_edit with { Sound = _edit.Sound with { Music = file } });
            return true;
        }
        catch (Exception e) { Fail(e); return false; }
    }

    void RefreshSound()
    {
        var s = _edit?.Sound ?? new Sound();
        bool has = _media is { AudioStream: >= 0 };
        _syncing = true;
        OriginalBox.IsEnabled = has;
        OriginalBox.Content = has || _media == null ? S.OriginalSound : S.NoSound;
        OriginalBox.IsChecked = has && s.Original;
        VolumeSlider.IsEnabled = has && s.Original;
        VolumeSlider.Value = s.Volume;
        MusicSlider.Value = s.MusicVolume;
        _syncing = false;
        MusicSlider.Visibility = RemoveMusicButton.Visibility = Vis(s.Music != null);
        MusicName.Text = s.Music == null ? S.MusicHint : Path.GetFileName(s.Music);

        Player.Volume = s.Original ? s.Volume : 0;
        _music.Volume = s.MusicVolume;
        if (_musicFile == s.Music) return;
        _musicFile = s.Music;
        _music.Close();
        if (s.Music == null) return;
        _music.Open(new Uri(s.Music));
        if (_playing && _edit != null) { _music.Position = TimeSpan.FromSeconds(_edit.OutputTime(_position)); _music.Play(); }
    }

    // ---------- фильтры ----------

    void SetUpLook()
    {
        void Slide(Slider slider, string key, Func<Look, double, Look> set) => slider.ValueChanged += (_, a) =>
        {
            if (_syncing || _edit == null) return;
            double v = Math.Abs(a.NewValue) < 0.04 ? 0 : a.NewValue;    // к нулю прилипает
            ApplyLive(_edit with { Look = set(_edit.Look, v) }, key);
        };
        Slide(BrightnessSlider, "brightness", (l, v) => l with { Brightness = v });
        Slide(ContrastSlider, "contrast", (l, v) => l with { Contrast = v });
        Slide(SaturationSlider, "saturation", (l, v) => l with { Saturation = v });
        GrayBox.Click += (_, _) => { if (_edit != null) Apply(_edit with { Look = _edit.Look with { Gray = GrayBox.IsChecked == true } }); };
        LookResetButton.Click += (_, _) => { if (_edit != null) Apply(_edit with { Look = Look.None }); };
        _stillTimer.Tick += (_, _) => { _stillTimer.Stop(); _ = MakeStill(); };
    }

    void RefreshLook()
    {
        var l = _edit?.Look ?? Look.None;
        _syncing = true;
        BrightnessSlider.Value = l.Brightness;
        ContrastSlider.Value = l.Contrast;
        SaturationSlider.Value = l.Saturation;
        GrayBox.IsChecked = l.Gray;
        SaturationSlider.IsEnabled = !l.Gray;
        LookResetButton.IsEnabled = l != Look.None;
        _syncing = false;
        UpdateStill();
    }

    /// На паузе поверх плеера лежит кадр с фильтрами. Считается один раз, когда движение остановилось.
    void UpdateStill()
    {
        if (_playing) return;
        if (_edit == null || _media == null || _edit.Look == Look.None) { HideStill(); return; }
        if (_stillFor == (_position, _edit.Look)) return;
        if (_stillFor?.Item1 != _position) StillImage.Visibility = Visibility.Collapsed;   // старый кадр не показываем
        _stillFor = (_position, _edit.Look);
        _stillJob?.Cancel();
        _stillTimer.Stop();
        _stillTimer.Start();
    }

    void HideStill()
    {
        _stillTimer.Stop();
        _stillJob?.Cancel();
        _stillFor = null;
        StillImage.Visibility = Visibility.Collapsed;
        StillImage.Source = null;
    }

    async Task MakeStill()
    {
        if (_media == null || _stillFor is not { } want) return;
        var job = _stillJob = new CancellationTokenSource();
        byte[]? data;
        try { data = await Ffmpeg.Still(_media, _preview ?? _media.Path, want.Item1, want.Item2, job.Token); }
        catch { return; }
        if (data == null || job.IsCancellationRequested || _stillFor != want) return;
        StillImage.Source = Picture(data);
        StillImage.Visibility = Visibility.Visible;
    }
}
