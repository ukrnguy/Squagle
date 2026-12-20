using System.Text.Json;
using Squagle.Ink;

namespace Squagle.Storage;

/// <summary>
/// Gets a page's handwriting ready for Windows' recogniser in the background (handwriting search). Windows'
/// recogniser runs inside the app and can take the whole app down with it (v0.17.172 closed about 15 s after every
/// start, when the first page was read), so it only gets clean strokes, in small batches.
/// </summary>
public static class InkReading
{
    /// <summary>Strokes per call to the recogniser. A big page is read in several calls.</summary>
    public const int MaxStrokesPerBatch = 60;

    /// <summary>Points per call to the recogniser.</summary>
    public const int MaxPointsPerBatch = 6000;

    /// <summary>A longer stroke is thinned to about this many points.</summary>
    public const int MaxPointsPerStroke = 400;

    /// <summary>Coordinates past this are treated as broken data.</summary>
    public const float MaxCoordinate = 1_000_000f;

    /// <summary>
    /// Strokes that are safe to read: only finite points, no repeats in a row, at least two different points
    /// (taps and dots hold no words), and long strokes thinned.
    /// </summary>
    public static List<List<InkPoint>> Clean(IEnumerable<IReadOnlyList<InkPoint>> strokes)
    {
        var result = new List<List<InkPoint>>();
        foreach (var s in strokes)
        {
            var pts = new List<InkPoint>(s.Count);
            foreach (var p in s)
            {
                if (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || MathF.Abs(p.X) > MaxCoordinate || MathF.Abs(p.Y) > MaxCoordinate) continue;
                if (pts.Count > 0 && pts[^1].X == p.X && pts[^1].Y == p.Y) continue;
                float pressure = float.IsFinite(p.Pressure) ? Math.Clamp(p.Pressure, 0.05f, 1f) : 0.5f;
                pts.Add(p with { Pressure = pressure });
            }
            if (pts.Count < 2) continue;
            if (pts.Count > MaxPointsPerStroke)
            {
                int step = (pts.Count + MaxPointsPerStroke - 1) / MaxPointsPerStroke;
                var thin = new List<InkPoint>(MaxPointsPerStroke + 1);
                for (int i = 0; i < pts.Count; i += step) thin.Add(pts[i]);
                if (thin[^1] != pts[^1]) thin.Add(pts[^1]);
                pts = thin;
            }
            result.Add(pts);
        }
        return result;
    }

    /// <summary>Splits strokes, in writing order, into batches small enough for one call each.</summary>
    public static List<List<List<InkPoint>>> Batches(IReadOnlyList<List<InkPoint>> strokes)
    {
        var batches = new List<List<List<InkPoint>>>();
        var current = new List<List<InkPoint>>();
        int points = 0;
        foreach (var s in strokes)
        {
            if (current.Count > 0 && (current.Count >= MaxStrokesPerBatch || points + s.Count > MaxPointsPerBatch))
            {
                batches.Add(current);
                current = [];
                points = 0;
            }
            current.Add(s);
            points += s.Count;
        }
        if (current.Count > 0) batches.Add(current);
        return batches;
    }
}

/// <summary>
/// Remembers which page the background reader is on, in a small file. If the app dies while reading, the next
/// start finds the page still marked: that page is skipped from then on, and after a second such crash
/// handwriting search turns itself off, so a page Windows can't read never closes the app twice.
/// </summary>
public sealed class InkReadGuard(string path)
{
    public sealed record Reading(string Notebook, string PageId, string Signature);

    private sealed record State(Reading? Pending, int Crashes);

    /// <summary>%LOCALAPPDATA%\Squagle\ink-reading.json.</summary>
    public static string DefaultPath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Squagle", "ink-reading.json");

    /// <summary>How many times the app has closed while reading handwriting.</summary>
    public int Crashes => Load().Crashes;

    /// <summary>Marks a page as being read. Written before Windows sees any stroke.</summary>
    public void Begin(string notebook, string pageId, string signature) =>
        Save(Load() with { Pending = new Reading(notebook, pageId, signature) });

    /// <summary>The page was read (or failed with an ordinary error): nothing is pending.</summary>
    public void End() => Save(Load() with { Pending = null });

    /// <summary>
    /// At start: the page the last run was reading when it closed, or null. Counts the crash and clears the mark,
    /// so the page is reported once.
    /// </summary>
    public Reading? TakeLeftover()
    {
        var state = Load();
        if (state.Pending is null) return null;
        Save(new State(null, state.Crashes + 1));
        return state.Pending;
    }

    private State Load()
    {
        try
        {
            if (File.Exists(path)) return JsonSerializer.Deserialize<State>(File.ReadAllText(path)) ?? new State(null, 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return new State(null, 0);
    }

    private void Save(State state)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(state));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
