using System.Collections.Immutable;
using System.Windows;

namespace Obrez;

public readonly record struct Span(double A, double B)
{
    public double Length => B - A;
}

/// Звук: громкость от 0 до 1. Музыка звучит с начала готового видео.
public sealed record Sound(bool Original = true, double Volume = 1, string? Music = null, double MusicVolume = 1);

/// Фильтры: от -1 до 1, ноль ничего не меняет.
public sealed record Look(double Brightness = 0, double Contrast = 0, double Saturation = 0, bool Gray = false)
{
    public static readonly Look None = new();
}

/// Все правки. Время в секундах исходника, кадр в пикселях исходника.
/// Объект неизменяемый, поэтому отмена это просто стопка прошлых состояний.
public sealed record Edit(double Start, double End, ImmutableList<Span> Cuts, Rect? Crop)
{
    public ImmutableList<Stroke> Strokes { get; init; } = [];
    public Sound Sound { get; init; } = new();
    public Look Look { get; init; } = Look.None;

    public const double MinLength = 0.04;

    public static Edit For(double duration) => new(0, duration, ImmutableList<Span>.Empty, null);

    /// Куски, которые останутся в готовом видео.
    public List<Span> Kept()
    {
        var kept = new List<Span>();
        double pos = Start;
        foreach (var c in Cuts.OrderBy(c => c.A))
        {
            if (c.B <= pos) continue;
            if (c.A >= End) break;
            if (c.A - pos >= MinLength) kept.Add(new(pos, c.A));
            pos = c.B;
        }
        if (End - pos >= MinLength) kept.Add(new(pos, End));
        return kept;
    }

    /// Время в готовом видео для момента исходника.
    public double OutputTime(double t) => Kept().Sum(k => Math.Clamp(t - k.A, 0, k.Length));

    public Edit AddCut(double a, double b)
    {
        if (a > b) (a, b) = (b, a);
        if (b - a < MinLength) return this;
        var merged = ImmutableList.CreateBuilder<Span>();
        foreach (var c in Cuts)
        {
            if (c.B < a || c.A > b) merged.Add(c);
            else { a = Math.Min(a, c.A); b = Math.Max(b, c.B); }
        }
        merged.Add(new(a, b));
        merged.Sort((x, y) => x.A.CompareTo(y.A));
        return this with { Cuts = merged.ToImmutable() };
    }
}

public sealed record MediaInfo(
    string Path, double Duration, double Fps,
    int Width, int Height,          // как видео выглядит на экране, с учётом поворота
    int VideoStream, int AudioStream, // номера потоков, -1 если звука нет
    bool SquarePixels, bool PlaysDirectly,
    int AudioChannels, string Matrix);                 // цветовая матрица, чтобы рисунок не менял оттенок
