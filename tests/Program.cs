// Проверки Obrez. Три независимые части:
//   tests export     сохранение на разных видео
//   tests ui         окно и просмотр
//   tests app <exe>  собранная программа запускается и открывает видео
// И снимки для README: tests shots <видео> <папка> (язык задаёт OBREZ_LANG)
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Obrez;

static class Program
{
    static int _failed;
    static string Dir = "";
    static string F(string n) => Path.Combine(Dir, n);

    [STAThread]
    static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        if (args.FirstOrDefault() == "app") return Built(args[1]);
        bool ui = args.FirstOrDefault() == "ui", shots = args.FirstOrDefault() == "shots";
        Dir = Path.Combine(Path.GetTempPath(), "Obrez-tests-" + (shots ? "shots" : ui ? "ui" : "export"));
        if (Directory.Exists(Dir)) Directory.Delete(Dir, true);
        Directory.CreateDirectory(Dir);
        var app = new App();
        app.InitializeComponent();
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        app.Dispatcher.InvokeAsync(async () =>
        {
            try { await (shots ? Shots(args[1], args[2]) : ui ? Ui() : Task.Run(Export)); }
            catch (Exception e) { _failed++; Console.WriteLine("ОШИБКА " + e); }
            app.Shutdown();
        });
        // Startup из App.xaml тоже откроет окно: используем его
        app.Run();
        Console.WriteLine(_failed == 0 ? "ВСЕ ПРОВЕРКИ ПРОШЛИ" : $"НЕ ПРОШЛО: {_failed}");
        return _failed;
    }

    /// Настройки собранной программы отличаются от настроек проверок, поэтому запускаем её саму.
    static int Built(string exe)
    {
        Dir = Path.Combine(Path.GetTempPath(), "Obrez-tests-app");
        Directory.CreateDirectory(Dir);
        Make(Odd, "640x360", true, H264);
        using var p = Process.Start(exe, [F(Odd)]);
        Thread.Sleep(4000);
        p.Refresh();
        Check(!p.HasExited && p.MainWindowHandle != 0, "собранная программа запускается и открывает видео");
        if (!p.HasExited) { p.CloseMainWindow(); Check(p.WaitForExit(5000) && p.ExitCode == 0, "и закрывается без ошибок"); }
        try { Directory.Delete(Dir, true); } catch { }
        return _failed;
    }

    static void Check(bool ok, string what) { lock (Dir) Console.WriteLine((ok ? "ok    " : "ПЛОХО ") + what); if (!ok) Interlocked.Increment(ref _failed); }

    static byte[] Ff(params string[] args)
    {
        var i = new ProcessStartInfo("ffmpeg") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in (string[])["-y", "-v", "error", .. args]) i.ArgumentList.Add(a);
        using var p = Process.Start(i)!;
        var err = p.StandardError.ReadToEndAsync();
        var ms = new MemoryStream(); p.StandardOutput.BaseStream.CopyTo(ms); p.WaitForExit();
        if (p.ExitCode != 0) throw new Exception(err.Result);
        return ms.ToArray();
    }

    // Секунда n: оттенок серого 20+35n слева, справа синий; тон 300+200n Гц
    const string Pic = "geq=lum='if(lt(X,W/2),20+35*floor(T),41)':cb='if(lt(X,W/2),128,240)':cr='if(lt(X,W/2),128,110)'";
    static void Make(string name, string size, bool sound, params string[] codec)
    {
        var a = new List<string> { "-f", "lavfi", "-i", $"color=black:s={size}:r=30:d=6,format=yuv444p,{Pic}" };
        if (sound) a.AddRange(["-f", "lavfi", "-i", "aevalsrc='0.4*sin(2*PI*(300+200*floor(t))*t)':s=48000:d=6"]);
        a.AddRange(codec); a.Add(F(name)); Ff([.. a]);
    }

    static (byte, byte, byte) Pixel(string f, double t, double x, double y)
    {
        var d = Ff("-ss", t.ToString(System.Globalization.CultureInfo.InvariantCulture), "-i", f, "-frames:v", "1", "-vf", "scale=100:100", "-f", "rawvideo", "-pix_fmt", "rgb24", "-");
        int o = ((int)(y * 99) * 100 + (int)(x * 99)) * 3; return (d[o], d[o + 1], d[o + 2]);
    }
    static int Second(string f, double t, double x = 0.2, double y = 0.5) => (int)Math.Round((Pixel(f, t, x, y).Item1 * 219 / 255.0 + 16 - 20) / 35);
    static bool Blue(string f, double x, double y) { var (r, _, b) = Pixel(f, 0.5, x, y); return b > 150 && r < 90; }
    static int Tone(string f, double t)
    {
        var d = Ff("-ss", t.ToString(System.Globalization.CultureInfo.InvariantCulture), "-t", "0.4", "-i", f, "-ac", "1", "-ar", "48000", "-f", "s16le", "-");
        int z = 0; short prev = 0;
        for (int i = 0; i + 1 < d.Length; i += 2) { short s = BitConverter.ToInt16(d, i); if (prev < 0 && s >= 0) z++; prev = s; }
        return (int)Math.Round((z / (d.Length / 96000.0) - 300) / 200);
    }
    static string Hash(string f) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)));

    static void Shot(Window w, string name)
    {
        w.UpdateLayout();
        var c = (FrameworkElement)w.Content;
        var r = new RenderTargetBitmap((int)c.ActualWidth, (int)c.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen()) { dc.DrawRectangle(w.Background, null, new Rect(c.RenderSize)); dc.DrawRectangle(new VisualBrush(c) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(c.RenderSize) }, null, new Rect(c.RenderSize)); }
        r.Render(v);
        var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(r));
        using var f = File.Create(F(name + ".png")); e.Save(f);
    }

    static readonly string[] H264 = ["-c:v", "libx264", "-preset", "ultrafast", "-crf", "12", "-pix_fmt", "yuv420p", "-c:a", "aac"];
    const string Odd = "тест #1 100%25 & ко.mp4";
    static readonly Progress<double> None = new();
    static readonly Color Red = (Color)ColorConverter.ConvertFromString("#E5383B");

    static bool Near((byte, byte, byte) p, Color c, int d = 14) => Math.Abs(p.Item1 - c.R) <= d && Math.Abs(p.Item2 - c.G) <= d && Math.Abs(p.Item3 - c.B) <= d;
    static bool IsGray((byte, byte, byte) p) => Math.Abs(p.Item1 - p.Item3) < 8 && Math.Abs(p.Item1 - p.Item2) < 8;
    static double Rms(string f, double t, double len = 0.4)
    {
        var d = Ff("-ss", t.ToString(System.Globalization.CultureInfo.InvariantCulture), "-t", len.ToString(System.Globalization.CultureInfo.InvariantCulture), "-i", f, "-map", "0:a", "-ac", "1", "-f", "s16le", "-");
        double sum = 0; for (int i = 0; i + 1 < d.Length; i += 2) { double v = BitConverter.ToInt16(d, i) / 32768.0; sum += v * v; }
        return d.Length == 0 ? 0 : Math.Sqrt(sum / (d.Length / 2));
    }
    static Stroke Line(double y, double from, double to, MediaInfo m) =>
        new([new Point(m.Width * 0.05, m.Height * y), new Point(m.Width * 0.5, m.Height * y), new Point(m.Width * 0.95, m.Height * y)], Red, m.Height * 0.12, from, to);

    static async Task Export()
    {
        // Готовим файлы параллельно, но не больше трёх сразу
        Action[] make = [
            () => { Make(Odd, "640x360", true, H264); Ff("-display_rotation", "90", "-i", F(Odd), "-c", "copy", F("повёрнутое.mp4")); },
            () => Make("немое.mp4", "640x360", false, H264),
            () => Make("hevc.mkv", "640x360", true, "-c:v", "libx265", "-preset", "ultrafast", "-x265-params", "log-level=error", "-pix_fmt", "yuv420p", "-c:a", "libopus"),
            () => Make("нечётное.mkv", "321x241", true, "-c:v", "ffv1", "-c:a", "flac"),
            () => Make("маленькое.mp4", "64x48", true, H264),
            () => Make("sar.mp4", "640x360", true, [.. H264, "-vf", "setsar=3/2"]),
            () => Ff("-f", "lavfi", "-i", "color=gray:s=1280x720:r=30:d=6", "-vf", "scale=out_color_matrix=bt709:out_range=tv,format=yuv420p", "-colorspace", "bt709", "-c:v", "libx264", "-preset", "ultrafast", F("hd709.mp4")),
            () => Ff("-f", "lavfi", "-i", "sine=1000:d=1", F("короткая.mp3")),
            () => Ff("-f", "lavfi", "-i", "aevalsrc='0.4*sin(2*PI*1500*t)':s=44100:d=20", F("длинная музыка.wav")),
        ];
        Parallel.Invoke(new ParallelOptions { MaxDegreeOfParallelism = 3 }, make);

        var m0 = Edit.For(10).AddCut(2, 4).AddCut(3, 5).AddCut(8, 7);
        Check(m0.Cuts.Count == 2 && m0.Cuts[0] == new Span(2, 5) && m0.Cuts[1] == new Span(7, 8), "пересекающиеся куски сливаются");
        Check((m0 with { Start = 3, End = 7.5 }).Kept().SequenceEqual([new Span(5, 7)]), "обрезка поверх вырезанных кусков");
        Check(Math.Abs(m0.OutputTime(6) - 3) < 1e-6 && Math.Abs(m0.OutputTime(10) - 6) < 1e-6, "время в готовом видео");
        var rr = CropOverlay.Resize(new(100, 100, 160, 90), 1, 1, 9999, 9999, new(640, 360), 16 / 9.0);
        Check(rr.Right <= 640.01 && rr.Bottom <= 360.01 && Math.Abs(rr.Width / rr.Height - 16 / 9.0) < 0.001, "рамка с пропорцией не выходит за кадр");

        var files = Directory.GetFiles(Dir).Where(f => Path.GetExtension(f) is ".mp4" or ".mkv" && !f.EndsWith("hd709.mp4")).ToList();
        await Parallel.ForEachAsync(files, new ParallelOptions { MaxDegreeOfParallelism = 3 }, async (f, _) => await Format(f));
        await Parallel.ForEachAsync(new Func<Task>[] { Drawing, Sounds, Looks, Together }, new ParallelOptions { MaxDegreeOfParallelism = 3 }, async (t, _) => await t());

        try { var m = await Ffmpeg.Probe(F("немое.mp4")); await Ffmpeg.Export(m, Edit.For(6), m.Path, None, default); Check(false, "запись поверх исходника"); }
        catch (FfmpegException) { Check(true, "запись поверх исходника запрещена"); }
        Check(!Directory.Exists(Path.Combine(Path.GetTempPath(), "Obrez")) || Directory.GetDirectories(Path.Combine(Path.GetTempPath(), "Obrez"), "draw-*").Length == 0, "временные рисунки удалены");
    }

    static async Task Format(string f)
    {
        string n = Path.GetFileName(f), before = Hash(f), id = Path.GetFileNameWithoutExtension(f);
        var m = await Ffmpeg.Probe(f);
        var e = (Edit.For(m.Duration) with { Start = 1, End = 5 }).AddCut(2, 4);   // остаются секунды 1 и 4
        string o = F("out-" + id + ".mp4");
        await Ffmpeg.Export(m, e, o, None, default);
        var r = await Ffmpeg.Probe(o);
        bool rot = n.StartsWith("пов");
        double x = rot ? 0.5 : 0.2, y = rot ? (Blue(o, 0.5, 0.2) ? 0.8 : 0.2) : 0.5;
        int s1 = Second(o, 0.5, x, y), s2 = Second(o, 1.5, x, y);
        Check(Math.Abs(r.Duration - 2) < 0.1 && s1 == 1 && s2 == 4, $"{n}: {m.Width}x{m.Height} → {r.Width}x{r.Height}, {r.Duration:0.00} с, секунды {s1},{s2}");
        if (m.AudioStream >= 0) { int t1 = Tone(o, 0.3), t2 = Tone(o, 1.3); Check(t1 == 1 && t2 == 4, $"{n}: звук совпадает: {t1},{t2}"); }
        else Check(r.AudioStream < 0, $"{n}: звука нет, как и в исходнике");
        Check(Hash(f) == before, $"{n}: исходник не изменился");
        var half = rot ? new Rect(0, Blue(o, 0.5, 0.2) ? 0 : m.Height / 2.0, m.Width, m.Height / 2.0) : new Rect(m.Width / 2.0 + 2, 0, m.Width / 2.0 - 2, m.Height);
        string oc = F("crop-" + id + ".mp4");
        await Ffmpeg.Export(m, Edit.For(m.Duration) with { Crop = half, End = 1 }, oc, None, default);
        Check(Blue(oc, 0.1, 0.1) && Blue(oc, 0.9, 0.9), $"{n}: кадрирование попало в нужную половину");
    }

    static async Task Drawing()
    {
        foreach (var n in new[] { "hd709.mp4", Odd, "повёрнутое.mp4", "sar.mp4" })
        {
            var m = await Ffmpeg.Probe(F(n));
            // Начало с 1-й секунды: штрих 2–4 должен быть в готовом видео на 1–3, второй виден всегда
            var e = Edit.For(m.Duration) with { Start = 1, Strokes = [Line(0.3, 2, 4, m), Line(0.7, 0, double.PositiveInfinity, m)] };
            string o = F("draw-" + n); await Ffmpeg.Export(m, e, o, None, default);
            var c = Pixel(o, 2, 0.3, 0.3);
            Check(Near(c, Red), $"{n}: цвет рисунка точный {c}");
            Check(!Near(Pixel(o, 0.8, 0.3, 0.3), Red, 40) && Near(Pixel(o, 1.15, 0.3, 0.3), Red) && Near(Pixel(o, 2.85, 0.3, 0.3), Red) && !Near(Pixel(o, 3.2, 0.3, 0.3), Red, 40), $"{n}: рисунок виден только в своё время");
            Check(Near(Pixel(o, 0.1, 0.3, 0.7), Red) && Near(Pixel(o, 4.5, 0.3, 0.7), Red), $"{n}: второй рисунок виден всегда");
        }
    }

    static async Task Sounds()
    {
        var m = await Ffmpeg.Probe(F(Odd)); var silent = await Ffmpeg.Probe(F("немое.mp4"));
        string lng = F("длинная музыка.wav"), shrt = F("короткая.mp3");
        async Task<(string, MediaInfo)> Go(string name, MediaInfo src, Sound s) { string o = F("snd-" + name + ".mp4"); await Ffmpeg.Export(src, Edit.For(6) with { End = 3, Sound = s }, o, None, default); return (o, await Ffmpeg.Probe(o)); }

        var (_, r) = await Go("off", m, new(false)); Check(r.AudioStream < 0, "звук выключен");
        double full = Rms(F(Odd), 1.2); var (o, _) = await Go("half", m, new(true, 0.5)); Check(Math.Abs(Rms(o, 1.2) / full - 0.5) < 0.05, "громкость 50%");
        (o, r) = await Go("only", m, new(false, 1, lng)); Check(Tone(o, 1.2) == 6 && Math.Abs(r.Duration - 3) < 0.1, $"только музыка, лишнее обрезано: {r.Duration:0.00} с");
        (o, r) = await Go("silent", silent, new(true, 1, lng, 0.5)); Check(Tone(o, 1.2) == 6 && Math.Abs(r.Duration - 3) < 0.1, "музыка на немом видео");
        (o, r) = await Go("mix", m, new(true, 1, lng, 1)); double mix = Rms(o, 1.2); Check(mix > full * 1.25 && Math.Abs(r.Duration - 3) < 0.1, $"два звука вместе: {full:0.00} → {mix:0.00}");
        (o, r) = await Go("short", m, new(true, 1, shrt, 1)); Check(Math.Abs(r.Duration - 3) < 0.1 && Tone(o, 2.3) == 2 && Rms(o, 2.3) > full * 0.9, "короткая музыка не обрывает звук видео");
    }

    static async Task Looks()
    {
        var m = await Ffmpeg.Probe(F(Odd)); string o = F("look.mp4");
        var look = new Look(0.3, 0.2, 0, true);
        await Ffmpeg.Export(m, Edit.For(6) with { Look = look, Strokes = [Line(0.3, 0, double.PositiveInfinity, m)] }, o, None, default);
        Check(IsGray(Pixel(o, 2.5, 0.8, 0.7)), "чёрно-белое");
        Check(Near(Pixel(o, 2.5, 0.8, 0.3), Red), "фильтр не трогает рисунок");
        var bmp = F("still.bmp"); File.WriteAllBytes(bmp, (await Ffmpeg.Still(m, m.Path, 2.5, look, default))!);
        var a = Pixel(o, 2.5, 0.2, 0.7); var d = Ff("-i", bmp, "-vf", "scale=100:100", "-f", "rawvideo", "-pix_fmt", "rgb24", "-"); int k = (69 * 100 + 19) * 3;
        Check(Math.Abs(a.Item1 - d[k]) < 8, $"пример на паузе совпадает с файлом: {d[k]} и {a.Item1}");
        Check(await Ffmpeg.Still(m, m.Path, m.Duration, look, default) != null, "пример есть и на последнем кадре");
    }

    static async Task Together()
    {
        var m = await Ffmpeg.Probe(F(Odd)); string o = F("всё сразу.mp4");
        var e = (Edit.For(6) with { Start = 1, End = 5, Crop = new Rect(0, 0, 320, 180), Look = new(0, 0, -1), Sound = new(true, 0.5, F("длинная музыка.wav"), 0.5), Strokes = [Line(0.25, 4, 5, m)] }).AddCut(2, 4);
        await Ffmpeg.Export(m, e, o, None, default); var r = await Ffmpeg.Probe(o);
        Check(r.Width == 320 && r.Height == 180 && Math.Abs(r.Duration - 2) < 0.1 && r.AudioStream >= 0, "все функции вместе: размер, длина, звук");
        Check(!Near(Pixel(o, 0.5, 0.5, 0.5), Red, 40) && Near(Pixel(o, 1.5, 0.5, 0.5), Red) && Second(o, 0.5, 0.3, 0.9) == 1 && Second(o, 1.5, 0.3, 0.9) == 4, "все функции вместе: картинка");
    }

    // ---------- снимки для README ----------

    static async Task Shots(string video, string folder)
    {
        var w = Application.Current.Windows.OfType<MainWindow>().First();
        await w.OpenFile(video);
        var line = Get<Timeline>(w, "Line");
        for (int i = 0; i < 100 && line.Thumbs.Count < 14; i++) await Task.Delay(100);
        double d = w.Media!.Duration;
        w.SeekTo(d * 0.55); w.Cut(); w.SeekTo(d * 0.68); w.Cut(); await Task.Delay(700);
        void Select(double a, double b) { line.Down(new(line.X(a), 30)); line.Move(new(line.X((a + b) / 2), 30)); line.Move(new(line.X(b), 30)); line.Up(); }
        Select(d * 0.2, d * 0.33); await Task.Delay(900); Shot(w, "trim"); line.SetRange(null);
        Tab(w, "DrawTab"); w.UpdateLayout(); await Task.Delay(200);
        var draw = Get<DrawOverlay>(w, "Draw"); double W = w.Media.Width, H = w.Media.Height, k = Math.Min(draw.ActualWidth / W, draw.ActualHeight / H);
        Point P(double x, double y) => new((draw.ActualWidth - W * k) / 2 + W * k * x, (draw.ActualHeight - H * k) / 2 + H * k * y);
        void Curve(int n, Func<double, Point> f) { draw.Down(f(0)); for (int i = 1; i <= n; i++) draw.Move(f((double)i / n)); draw.Up(f(1), false); }
        Curve(60, t => P(0.34 + 0.11 * Math.Cos(t * 6.4 - 1.5), 0.64 + 0.22 * Math.Sin(t * 6.4 - 1.5)));
        Curve(30, t => P(0.64 - 0.17 * t, 0.3 + 0.2 * t + 0.05 * Math.Sin(t * 3)));
        Curve(8, t => P(0.47 + 0.05 * t, 0.5 - 0.07 * t)); Curve(8, t => P(0.47 + 0.06 * t, 0.5 + 0.02 * t));
        await Task.Delay(300); Shot(w, "draw");
        Tab(w, "CropTab"); Get<CropOverlay>(w, "Crop").SetRatio(1); await Task.Delay(300); Shot(w, "crop");
        Directory.CreateDirectory(folder);
        foreach (var n in new[] { "trim", "draw", "crop" }) File.Copy(F(n + ".png"), Path.Combine(folder, n + ".png"), true);
        Check(await w.SaveTo(F("done.mp4")), "снимки готовы");
        w.Close();
    }

    // ---------- окно ----------

    static T Get<T>(Window w, string name) => (T)w.FindName(name);
    static void Tab(Window w, string name) => Get<RadioButton>(w, name).IsChecked = true;
    static void Press(Window w, string name) => Get<Button>(w, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    static async Task Ui()
    {
        Parallel.Invoke(
            () => { Make(Odd, "640x360", true, H264); Ff("-display_rotation", "90", "-i", F(Odd), "-c", "copy", F("повёрнутое.mp4")); },
            () => Make("hevc.mkv", "640x360", true, "-c:v", "libx265", "-preset", "ultrafast", "-x265-params", "log-level=error", "-pix_fmt", "yuv420p", "-c:a", "libopus"),
            () => Ff("-f", "lavfi", "-i", "aevalsrc='0.02*sin(2*PI*1500*t)':s=44100:d=20", F("музыка.wav")));
        var w = Application.Current.Windows.OfType<MainWindow>().First();
        await Task.Delay(400);
        Shot(w, "shot-empty"); Check(!Get<Button>(w, "SaveButton").IsVisible, "на пустом экране нет лишних кнопок");
        foreach (var f in new[] { "hevc.mkv", "повёрнутое.mp4", Odd }) Check(await w.OpenFile(F(f)), "окно открывает " + f);
        Get<Slider>(w, "VolumeSlider").Value = 0.05;    // не шумим во время проверки

        w.SeekTo(2); w.Cut(); w.SeekTo(4); w.Cut();
        w.SeekTo(1); w.SetStart(); w.SeekTo(5); w.SetEnd();
        Check(w.Edit!.Kept().SequenceEqual([new Span(1, 2), new Span(4, 5)]), "кнопки обрезки и вырезания");
        Check(await w.SetMusic(F("музыка.wav")), "наложение звука");
        w.SeekTo(1);
        var seen = new List<double>(); var sw = Stopwatch.StartNew();
        w.TogglePlay();
        while (sw.Elapsed.TotalSeconds < 6 && w.IsPlaying) { seen.Add(w.Position); await Task.Delay(30); }
        Check(!w.IsPlaying && w.Position >= 4.98, $"просмотр дошёл до конца за {sw.Elapsed.TotalSeconds:0.0} с и остановился");
        Check(!seen.Any(t => t > 2.12 && t < 3.95), "вырезанное при просмотре пропускается");

        // Лента: выбор куска одним движением
        var line = Get<Timeline>(w, "Line"); Tab(w, "TrimTab"); w.UpdateLayout();
        Point On(double t) => new(line.X(t), Timeline.Top + 20);
        void Sweep(double a, double b) { line.Down(On(a)); for (int i = 1; i <= 10; i++) line.Move(On(a + (b - a) * i / 10)); line.Up(); }
        var cutsBefore = w.Edit.Cuts; Sweep(4.3, 4.6); w.UpdateLayout();
        Check(line.Range is { } rg && Math.Abs(rg.A - 4.3) < 0.02 && Math.Abs(rg.B - 4.6) < 0.02 && w.Edit.Cuts == cutsBefore, "движение по ленте выбирает кусок");
        var btn = Get<Button>(w, "CutButton"); Check(btn.IsVisible && btn.IsHitTestVisible, "кнопка «Вырезать» появилась"); Shot(w, "shot-range");
        Press(w, "CutButton"); await Task.Delay(180); Shot(w, "shot-drop");
        Check(w.Edit.Cuts.Count == 2 && line.Range == null, "кусок вырезан");
        line.Down(On(4.45)); line.Up(); Check(w.Edit.Cuts.Count == 1, "щелчок по пустому месту возвращает кусок");
        Sweep(2, 2.5); Check(w.Edit.Cuts.Count == 1 && Math.Abs(w.Edit.Cuts[0].A - 2.5) < 0.02, "край вырезанного тянется"); w.Undo();
        Sweep(1, 1.4); Check(Math.Abs(w.Edit.Start - 1.4) < 0.02, "начало тянется"); w.Undo(); Check(w.Edit.Start == 1 && w.Edit.Cuts[0].A == 2, "отмена возвращает края");
        for (int i = 0; i < 60 && line.Thumbs.Count < 6; i++) await Task.Delay(100);
        Check(line.Thumbs.Count >= 6, $"кадры на ленте: {line.Thumbs.Count}");

        // Рисунок: те же методы, что вызывают события мыши, плюс проверка, что мышь попадает в этот слой
        w.SeekTo(1.5); Tab(w, "DrawTab"); w.UpdateLayout();
        var draw = Get<DrawOverlay>(w, "Draw");
        Point At(double x, double y) => new(draw.ActualWidth * x, draw.ActualHeight * y);
        void Swipe(double y) { draw.Down(At(0.3, y)); for (int i = 1; i <= 40; i++) draw.Move(At(0.3 + i * 0.01, y + 0.05 * Math.Sin(i * 0.3))); draw.Up(At(0.7, y), false); }
        Check(w.InputHitTest(draw.TranslatePoint(At(0.5, 0.5), w)) == draw, "на вкладке рисунка мышь попадает в слой рисования");
        Swipe(0.3); Swipe(0.6);
        Check(w.Edit.Strokes.Count == 2 && draw.Selected.Count == 2, "нарисованное подряд выбирается вместе");
        w.SeekTo(4.2); w.SetStrokeFrom(); w.SeekTo(4.8); w.SetStrokeTo();
        Check(w.Edit.Strokes.All(s => Math.Abs(s.From - 4.2) < 1e-6 && Math.Abs(s.To - 4.8) < 1e-6), "время рисунка");
        w.SeekTo(4.5); await Task.Delay(400); Shot(w, "shot-draw");
        draw.Down(At(0.3, 0.3)); draw.Up(At(0.3, 0.3), false);
        Check(w.Edit.Strokes.Count == 2 && draw.Selected.SetEquals([0]), "щелчок по линии выбирает её, а не рисует");
        int before = w.Edit.Strokes.Count; Press(w, "DeleteStrokeButton"); Check(w.Edit.Strokes.Count < before, "удаление рисунка"); w.Undo(); Check(w.Edit.Strokes.Count == before, "отмена удаления");

        Tab(w, "SoundTab"); await Task.Delay(100); Shot(w, "shot-sound");
        Tab(w, "LookTab");
        var sat = Get<Slider>(w, "SaturationSlider"); foreach (var v in new[] { -0.2, -0.4, -0.7 }) sat.Value = v;
        Check(Math.Abs(w.Edit.Look.Saturation + 0.7) < 1e-6, "ползунок фильтра");
        await Task.Delay(1500); Shot(w, "shot-look");
        Check(Get<Image>(w, "StillImage").Visibility == Visibility.Visible, "пример фильтра на паузе");
        w.Undo(); Check(w.Edit.Look == Look.None && Get<Image>(w, "StillImage").Visibility != Visibility.Visible, "движение ползунка отменяется одним шагом");

        Tab(w, "CropTab"); Get<CropOverlay>(w, "Crop").SetRatio(1); await Task.Delay(200); Shot(w, "shot-crop");
        // Вопрос о несохранённых правках
        var ask = Get<Border>(w, "Ask"); bool closed = false; w.Closed += (_, _) => closed = true;
        async Task<bool> Asked() { await Task.Delay(80); return ask.Visibility == Visibility.Visible; }
        Check(w.HasUnsaved, "правки замечены");
        w.Close(); Check(await Asked() && !closed, "закрытие спрашивает про правки"); Shot(w, "shot-ask");
        w.Close(); Check(await Asked() && !closed, "повторное закрытие не обходит вопрос");
        Press(w, "AskCancelButton"); Check(!await Asked() && !closed && w.Edit.Strokes.Count == 2, "«Отмена» оставляет правки");
        var open = w.OpenSafely(F("hevc.mkv")); Check(await Asked(), "открытие другого видео спрашивает"); Press(w, "AskCancelButton"); Check(!await open && w.Edit.Strokes.Count == 2, "отказ от открытия оставляет правки");

        Check(await w.SaveTo(F("окно.mp4")), "сохранение из окна");
        Check(!w.HasUnsaved, "после сохранения вопроса не будет");
        var fin = await Ffmpeg.Probe(F("окно.mp4"));
        Check(fin.Width == 360 && fin.Height == 360 && Math.Abs(fin.Duration - 2) < 0.1, "результат окна 360x360, 2 с");
        var save = w.SaveTo(F("отмена.mp4")); w.Close(); bool stop = ask.Visibility == Visibility.Visible; Press(w, "AskYesButton");
        Check(stop && !closed, "закрытие во время сохранения спрашивает"); Press(w, "CancelButton");
        Check(!await save && !File.Exists(F("отмена.mp4")) && Directory.GetFiles(Dir, ".obrez-*").Length == 0, "отмена сохранения");
        Check(await w.OpenFile(F("hevc.mkv")) && w.Edit!.Strokes.Count == 0 && w.Edit.Sound.Music == null, "новое видео открывается без старых правок");
        w.SeekTo(3); w.SetStart(); w.Undo(); Check(!w.HasUnsaved, "отменённая правка не считается несохранённой");
        w.SeekTo(3); w.SetStart(); w.Close(); await Asked(); Press(w, "AskNoButton"); await Task.Delay(200);
        Check(closed, "«Не сохранять» закрывает окно");
    }
}
