using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace Obrez;

public sealed class FfmpegException(string message) : Exception(message);

public static class Ffmpeg
{
    static readonly string? Dir = FindDir();
    public static bool Available => Dir != null;

    static string? FindDir()
    {
        var dirs = new List<string> { Path.Combine(AppContext.BaseDirectory, "ffmpeg"), AppContext.BaseDirectory };
        dirs.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries));
        dirs.Add(@"C:\ffmpeg\bin");
        return dirs.Select(d => d.Trim().Trim('"')).FirstOrDefault(d =>
            File.Exists(Path.Combine(d, "ffmpeg.exe")) && File.Exists(Path.Combine(d, "ffprobe.exe")));
    }

    static string N(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);

    static ProcessStartInfo Info(string exe, IEnumerable<string> args)
    {
        var info = new ProcessStartInfo(Path.Combine(Dir ?? throw new FfmpegException(S.NoFfmpeg), exe))
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) info.ArgumentList.Add(a);
        return info;
    }

    // ---------- сведения о файле ----------

    public static async Task<MediaInfo> Probe(string path)
    {
        using var p = Process.Start(Info("ffprobe.exe",
            ["-v", "error", "-of", "json", "-show_format", "-show_streams", path]))!;
        var err = p.StandardError.ReadToEndAsync();
        var json = await p.StandardOutput.ReadToEndAsync();
        await p.WaitForExitAsync();
        if (p.ExitCode != 0) throw new FfmpegException(S.CannotOpen + "\n" + (await err).Trim());

        using var doc = JsonDocument.Parse(json);
        JsonElement? video = null, audio = null;
        foreach (var s in doc.RootElement.GetProperty("streams").EnumerateArray())
        {
            var type = Str(s, "codec_type");
            bool cover = s.TryGetProperty("disposition", out var d) && d.TryGetProperty("attached_pic", out var ap) && ap.GetInt32() == 1;
            if (type == "video" && !cover) video ??= s;
            if (type == "audio") audio ??= s;
        }
        if (video is not { } v) throw new FfmpegException(S.NoVideo);

        var format = doc.RootElement.GetProperty("format");
        double duration = Num(Str(format, "duration"));
        if (duration <= 0) duration = Num(Str(v, "duration"));
        if (duration <= 0) throw new FfmpegException(S.CannotOpen);

        int w = v.GetProperty("width").GetInt32(), h = v.GetProperty("height").GetInt32();
        double sar = Ratio(Str(v, "sample_aspect_ratio").Replace(':', '/'));
        if (sar <= 0) sar = 1;
        bool square = Math.Abs(sar - 1) < 0.001;
        if (!square) w = (int)Math.Round(w * sar / 2) * 2;

        double rotation = 0;
        if (v.TryGetProperty("side_data_list", out var side))
            foreach (var d in side.EnumerateArray())
                if (d.TryGetProperty("rotation", out var r)) rotation = r.GetDouble();
        if (Math.Abs(Math.Abs(rotation) % 180 - 90) < 1) (w, h) = (h, w);

        double fps = Ratio(Str(v, "avg_frame_rate"));
        if (fps is < 1 or > 1000) fps = 30;

        bool direct = square && rotation == 0
            && Str(v, "codec_name") == "h264" && (Str(v, "pix_fmt") is "yuv420p" or "yuvj420p")
            && Str(format, "format_name").Contains("mp4")
            && (audio is null || Str(audio.Value, "codec_name") is "aac" or "mp3");

        string matrix = Str(v, "color_space") switch
        {
            "bt709" => "bt709",
            "smpte170m" or "bt470bg" => "bt601",
            "bt2020nc" => "bt2020",
            _ => Math.Min(w, h) >= 720 ? "bt709" : "bt601",
        };

        return new(path, duration, fps, w, h, v.GetProperty("index").GetInt32(),
            audio?.GetProperty("index").GetInt32() ?? -1, square, direct,
            audio is { } au && au.TryGetProperty("channels", out var ch) ? ch.GetInt32() : 0, matrix);
    }

    /// Число каналов звука, 0 если звука нет.
    public static async Task<int> Channels(string path)
    {
        using var p = Process.Start(Info("ffprobe.exe",
            ["-v", "error", "-select_streams", "a:0", "-show_entries", "stream=channels", "-of", "csv=p=0", path]))!;
        _ = p.StandardError.ReadToEndAsync();
        var text = await p.StandardOutput.ReadToEndAsync();
        await p.WaitForExitAsync();
        return int.TryParse(text.Split(['\n', ','])[0].Trim(), out int n) ? n : 0;
    }

    static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) ? p.ToString() : "";
    static double Num(string s) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
    static double Ratio(string s)
    {
        var p = s.Split('/');
        return p.Length == 2 && Num(p[1]) > 0 ? Num(p[0]) / Num(p[1]) : Num(s);
    }

    // ---------- лёгкая копия для просмотра ----------

    public static Task MakePreview(MediaInfo m, string output, IProgress<double> progress, CancellationToken ct)
    {
        var args = new List<string> { "-i", m.Path, "-map", $"0:{m.VideoStream}" };
        if (m.AudioStream >= 0) args.AddRange(["-map", $"0:{m.AudioStream}", "-c:a", "aac", "-b:a", "128k", "-ac", "2"]);
        args.AddRange(["-vf", $"scale={PreviewSize(m)},setsar=1,format=yuv420p",
            "-c:v", "libx264", "-preset", "ultrafast", "-crf", "26", "-g", "15",
            "-threads", Threads, "-movflags", "+faststart", output]);
        return Run(args, m.Duration, progress, ct);
    }

    // ---------- фильтры ----------

    static string LookFilter(Look l) =>
        $"eq=brightness={N(l.Brightness * 0.4)}:contrast={N(1 + l.Contrast * 0.8)}:saturation={N(l.Gray ? 0 : 1 + l.Saturation)}";

    /// Один кадр с фильтрами: тем же способом, что и при сохранении, поэтому цвета совпадают.
    public static async Task<byte[]?> Still(MediaInfo m, string file, double t, Look look, CancellationToken ct)
    {
        t = Math.Clamp(t - 0.5 / m.Fps, 0, Math.Max(0, m.Duration - 1.5 / m.Fps));
        return await Picture(["-v", "error", "-nostdin", "-ss", N(t), "-i", file, "-frames:v", "1", "-threads", "2",
            "-vf", $"scale={PreviewSize(m)}:out_range=tv,format=yuv420p,{LookFilter(look)}", "-c:v", "bmp", "-f", "image2pipe", "-"], ct);
    }

    /// Маленький кадр для ленты.
    public static async Task<byte[]?> Thumb(MediaInfo m, string file, double t, int height, CancellationToken ct)
    {
        var args = new List<string> { "-v", "error", "-nostdin" };
        // В длинных видео хватает ближайшего опорного кадра: это намного быстрее
        if (m.Duration > 120) args.Add("-noaccurate_seek");
        args.AddRange(["-ss", N(Math.Min(t, Math.Max(0, m.Duration - 1.5 / m.Fps))), "-threads", "1", "-i", file, "-an", "-frames:v", "1",
            "-vf", $"scale={Even(height * (double)m.Width / m.Height)}:{height}", "-c:v", "bmp", "-f", "image2pipe", "-"]);
        return await Picture(args, ct);
    }

    static async Task<byte[]?> Picture(IEnumerable<string> args, CancellationToken ct)
    {
        using var p = Process.Start(Info("ffmpeg.exe", args))!;
        try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
        using var kill = ct.Register(() => { try { p.Kill(); } catch { } });
        _ = p.StandardError.ReadToEndAsync();
        var data = new MemoryStream();
        await p.StandardOutput.BaseStream.CopyToAsync(data);
        await p.WaitForExitAsync();
        return ct.IsCancellationRequested || p.ExitCode != 0 || data.Length == 0 ? null : data.ToArray();
    }

    static string PreviewSize(MediaInfo m)
    {
        double k = Math.Min(1, 1280.0 / Math.Max(m.Width, m.Height));
        return $"{Even(m.Width * k)}:{Even(m.Height * k)}";
    }

    static string Threads => Math.Max(1, Environment.ProcessorCount / 2).ToString();
    static int Even(double v) => Math.Max(2, (int)Math.Round(v / 2) * 2);

    // ---------- сохранение ----------

    /// Пишет во временный файл рядом и переименовывает его только после успеха.
    public static async Task Export(MediaInfo m, Edit e, string output, IProgress<double> progress, CancellationToken ct)
    {
        if (string.Equals(Path.GetFullPath(output), Path.GetFullPath(m.Path), StringComparison.OrdinalIgnoreCase))
            throw new FfmpegException(S.SameFile);
        var kept = e.Kept();
        if (kept.Count == 0) throw new FfmpegException(S.NothingLeft);

        var part = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(output))!, $".obrez-{Guid.NewGuid():N}.mp4");
        var drawDir = Path.Combine(Path.GetTempPath(), "Obrez", "draw-" + Guid.NewGuid().ToString("N"));
        try
        {
            var drawings = new List<(string File, double From, double To)>();
            if (e.Strokes.Count > 0)
            {
                Directory.CreateDirectory(drawDir);
                drawings = Stroke.Render(e.Strokes, m.Width, m.Height, drawDir);
            }
            int musicChannels = e.Sound.Music == null ? 0 : await Channels(e.Sound.Music);
            // Сначала видеокарта: так процессор почти свободен. Если не вышло, обычное кодирование.
            try { await Run(ExportArgs(m, e, kept, drawings, musicChannels, part, gpu: true), kept.Sum(k => k.Length), progress, ct); }
            catch (FfmpegException) { await Run(ExportArgs(m, e, kept, drawings, musicChannels, part, gpu: false), kept.Sum(k => k.Length), progress, ct); }
            File.Move(part, output, true);
        }
        finally
        {
            TryDelete(part);
            try { if (Directory.Exists(drawDir)) Directory.Delete(drawDir, true); } catch { }
        }
    }

    static List<string> ExportArgs(MediaInfo m, Edit e, List<Span> kept,
        List<(string File, double From, double To)> drawings, int musicChannels, string output, bool gpu)
    {
        double from = kept[0].A, to = kept[^1].B;
        bool sound = m.AudioStream >= 0 && e.Sound.Original && e.Sound.Volume > 0;
        bool music = e.Sound.Music != null && e.Sound.MusicVolume > 0;
        double total = kept.Sum(k => k.Length);
        int n = kept.Count;
        var g = new StringBuilder();

        // Порядок: фильтры, рисунок поверх, кадр, нарезка
        g.Append($"[0:{m.VideoStream}]scale={m.Width}:{m.Height}:out_range=tv,setsar=1");
        if (e.Look != Look.None) g.Append($",format=yuv420p,{LookFilter(e.Look)}");
        g.Append("[p0];");
        for (int i = 0; i < drawings.Count; i++)
        {
            var d = drawings[i];
            string when = $"gte(t,{N(d.From - from)})" + (double.IsInfinity(d.To) ? "" : $"*lt(t,{N(d.To - from)})");
            g.Append($"[{i + 1}:v]scale=out_color_matrix={m.Matrix}:out_range=tv,format=yuva444p[d{i}];");
            g.Append($"[p{i}][d{i}]overlay=format=auto:enable='{when}'[p{i + 1}];");
        }
        var chain = new List<string>();
        var (x, y, w, h) = CropPixels(m, e.Crop);
        if (w != m.Width || h != m.Height) chain.Add($"crop={w}:{h}:{x}:{y}");
        chain.Add("format=yuv420p");
        g.Append($"[p{drawings.Count}]{string.Join(',', chain)}");

        if (n == 1)
        {
            g.Append("[v]");
            if (sound) g.Append($";[0:{m.AudioStream}]anull[a0]");
        }
        else
        {
            g.Append($",split={n}{Labels("vs", n)};");
            if (sound) g.Append($"[0:{m.AudioStream}]asplit={n}{Labels("as", n)};");
            for (int i = 0; i < n; i++)
            {
                string range = $"start={N(kept[i].A - from)}:end={N(kept[i].B - from)}";
                g.Append($"[vs{i}]trim={range},setpts=PTS-STARTPTS[v{i}];");
                if (sound) g.Append($"[as{i}]atrim={range},asetpts=PTS-STARTPTS[a{i}];");
            }
            for (int i = 0; i < n; i++) g.Append(sound ? $"[v{i}][a{i}]" : $"[v{i}]");
            g.Append($"concat=n={n}:v=1:a={(sound ? 1 : 0)}[v]{(sound ? "[a0]" : "")}");
        }

        // Обычное превращение моно в стерео делает звук тише на 3 дБ, поэтому копируем канал сами
        static string Stereo(int channels) => "aresample=48000," + (channels == 1 ? "pan=stereo|c0=c0|c1=c0" : "aformat=channel_layouts=stereo");
        if (sound) g.Append($";[a0]{Stereo(m.AudioChannels)},volume={N(e.Sound.Volume)}[{(music ? "a1" : "a")}]");
        if (music) g.Append($";[{drawings.Count + 1}:a:0]{Stereo(musicChannels)},volume={N(e.Sound.MusicVolume)},atrim=end={N(total)}[{(sound ? "a2" : "a")}]");
        // Ограничитель, чтобы сумма двух звуков не хрипела
        if (sound && music) g.Append(";[a1][a2]amix=inputs=2:duration=longest:normalize=0,alimiter=limit=0.97:level=0:latency=1[a]");

        var args = new List<string> { "-ss", N(from), "-t", N(to - from), "-i", m.Path };
        foreach (var d in drawings) args.AddRange(["-i", d.File]);
        if (music) args.AddRange(["-i", e.Sound.Music!]);
        args.AddRange(["-filter_complex", g.ToString(), "-map", "[v]"]);
        if (sound || music) args.AddRange(["-map", "[a]", "-c:a", "aac", "-b:a", "192k"]);
        args.AddRange(gpu
            ? ["-c:v", "h264_nvenc", "-preset", "p5", "-rc", "vbr", "-cq", "21", "-b:v", "0"]
            : ["-c:v", "libx264", "-preset", "veryfast", "-crf", "20", "-threads", Threads]);
        args.AddRange(["-movflags", "+faststart", output]);
        return args;
    }

    static string Labels(string name, int n) => string.Concat(Enumerable.Range(0, n).Select(i => $"[{name}{i}]"));

    /// Кодеку нужны чётные размеры.
    public static (int X, int Y, int W, int H) CropPixels(MediaInfo m, System.Windows.Rect? crop)
    {
        int maxW = m.Width / 2 * 2, maxH = m.Height / 2 * 2;
        if (crop is not { } c) return (0, 0, maxW, maxH);
        int w = Math.Clamp(Even(c.Width), 2, maxW), h = Math.Clamp(Even(c.Height), 2, maxH);
        int x = Math.Clamp((int)Math.Round(c.X / 2) * 2, 0, maxW - w), y = Math.Clamp((int)Math.Round(c.Y / 2) * 2, 0, maxH - h);
        return (x, y, w, h);
    }

    // ---------- запуск ----------

    static async Task Run(List<string> args, double duration, IProgress<double> progress, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        args.InsertRange(0, ["-y", "-hide_banner", "-nostdin", "-v", "error", "-nostats", "-progress", "pipe:1"]);
        using var p = Process.Start(Info("ffmpeg.exe", args))!;
        try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { /* уже завершился */ }
        using var kill = ct.Register(() => { try { p.Kill(true); } catch { } });

        var errors = new ConcurrentQueue<string>();
        p.ErrorDataReceived += (_, a) =>
        {
            if (a.Data == null) return;
            errors.Enqueue(a.Data);
            if (errors.Count > 8) errors.TryDequeue(out string? _);
        };
        p.BeginErrorReadLine();
        while (await p.StandardOutput.ReadLineAsync() is { } line)
            if (line.StartsWith("out_time_us=") && long.TryParse(line[12..], out var us))
                progress.Report(Math.Clamp(us / 1e6 / duration, 0, 1));
        await p.WaitForExitAsync();
        ct.ThrowIfCancellationRequested();
        if (p.ExitCode != 0) throw new FfmpegException(S.CannotSave + "\n" + string.Join('\n', errors));
    }

    public static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}
