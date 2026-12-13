using Squagle.Pages;

namespace Squagle.Precision;

/// <summary>
/// Ticks for the 18 px canvas rulers (Engineering look v2): one tick per grid square, a number every 5 squares,
/// coarser when zoomed out so ticks never crowd closer than <see cref="MinGap"/> screen DIPs.
/// </summary>
public static class RulerTicks
{
    public const float MinGap = 6f;

    public readonly record struct Tick(float Screen, bool Major, string? Label);

    /// <param name="offset">Screen position of world 0 along this axis.</param>
    /// <param name="scale">Screen DIPs per world DIP.</param>
    /// <param name="from">First screen position to cover.</param>
    /// <param name="to">Last screen position to cover.</param>
    public static List<Tick> For(float offset, float scale, float from, float to)
    {
        var ticks = new List<Tick>();
        if (scale <= 0 || to <= from) return ticks;
        float step = PageGeometry.GridSpacing; // world DIPs per tick
        int major = PageGeometry.GridMajorEvery;
        while (step * scale < MinGap) { step *= major; }
        // Finer when zoomed far in: split squares into 5 so ticks stay useful.
        while (step * scale >= MinGap * major * 2 && step > PageGeometry.GridSpacing / 25f * 1.01f) step /= major;
        long first = (long)Math.Floor((from - offset) / (step * scale));
        long last = (long)Math.Ceiling((to - offset) / (step * scale));
        if (last - first > 4000) return ticks;
        for (long i = first; i <= last; i++)
        {
            float s = offset + i * step * scale;
            if (s < from || s > to) continue;
            bool isMajor = i % major == 0;
            string? label = isMajor ? Math.Round(i * step / PageGeometry.DipsPerMm, 2).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) : null;
            ticks.Add(new Tick(s, isMajor, label));
        }
        return ticks;
    }
}
