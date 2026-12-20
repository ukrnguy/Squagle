using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Squagle.Ink;
using Squagle.Precision;

namespace Squagle.Diagnostics;

/// <summary>
/// v0.17: recorded samples of Vlad's own pen work (shapes, math, words), so every fitter and recogniser change is
/// scored on real handwriting before it ships. Saved on this PC only, as one JSON line per sample in
/// Documents\Squagle\Test reports\Samples\{kind}.jsonl. Nothing is sent anywhere.
/// </summary>
public sealed record Sample
{
    /// <summary>"shape", "math" or "word".</summary>
    public string Kind { get; init; } = "shape";
    /// <summary>What was asked for: a shape kind ("Circle"), "Writing" (must stay ink), the LaTeX, or the word.</summary>
    public string Label { get; init; } = "";
    /// <summary>What Squagle recognised when it was recorded (for comparison over versions).</summary>
    public string? Result { get; init; }
    public string Version { get; init; } = "";
    public DateTime At { get; init; }
    /// <summary>Strokes as flat arrays: x, y, pressure, tiltX, tiltY, time ms, then the next point.</summary>
    public List<float[]> Strokes { get; init; } = [];

    public static float[] Pack(IReadOnlyList<InkPoint> points)
    {
        var a = new float[points.Count * 6];
        for (int i = 0; i < points.Count; i++)
        {
            var p = points[i];
            a[i * 6] = MathF.Round(p.X, 2); a[i * 6 + 1] = MathF.Round(p.Y, 2); a[i * 6 + 2] = MathF.Round(p.Pressure, 3);
            a[i * 6 + 3] = p.TiltX; a[i * 6 + 4] = p.TiltY; a[i * 6 + 5] = p.TimeMs;
        }
        return a;
    }

    public static List<InkPoint> Unpack(float[] a)
    {
        var list = new List<InkPoint>(a.Length / 6);
        for (int i = 0; i + 5 < a.Length; i += 6)
            list.Add(new InkPoint(a[i], a[i + 1], a[i + 2], (sbyte)a[i + 3], (sbyte)a[i + 4], (ushort)a[i + 5]));
        return list;
    }
}

public static class SampleFiles
{
    private static readonly JsonSerializerOptions Options = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public static string DefaultFolder() => Path.Combine(TestReports.DefaultFolder(), "Samples");

    public static string FileFor(string folder, string kind) => Path.Combine(folder, kind + ".jsonl");

    /// <summary>Adds one sample to its kind's file. Never throws; false when it couldn't be written.</summary>
    public static bool Append(string folder, Sample sample)
    {
        try
        {
            Directory.CreateDirectory(folder);
            File.AppendAllText(FileFor(folder, sample.Kind), JsonSerializer.Serialize(sample, Options) + "\n");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Every readable sample in the file; damaged lines are skipped.</summary>
    public static List<Sample> Read(string file)
    {
        var list = new List<Sample>();
        if (!File.Exists(file)) return list;
        foreach (var line in File.ReadLines(file))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            try { if (JsonSerializer.Deserialize<Sample>(line, Options) is { } s) list.Add(s); }
            catch (JsonException) { }
        }
        return list;
    }

    /// <summary>
    /// Shape samples scored with today's recogniser: per label, how many came out as that kind. "Writing" must
    /// come out as nothing (or, at most, a smooth curve, which is what holding a written S asks for).
    /// </summary>
    public static Dictionary<string, (int Hits, int Total)> ScoreShapes(IEnumerable<Sample> samples)
    {
        var score = new Dictionary<string, (int Hits, int Total)>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in samples.Where(s => s.Kind == "shape" && s.Strokes.Count > 0))
        {
            var fit = ShapeRecognizer.Recognize(Sample.Unpack(s.Strokes[0]));
            bool hit = s.Label switch
            {
                "Writing" => fit is null,
                "Slot" or "RoundedRectangle" => fit is { Kind: ShapeKind.Curve, IsClosed: true },
                "Fillet" => fit is { Kind: ShapeKind.Curve, IsClosed: false },
                _ => fit is not null && string.Equals(fit.Kind.ToString(), s.Label, StringComparison.OrdinalIgnoreCase),
            };
            var (h, t) = score.GetValueOrDefault(s.Label);
            score[s.Label] = (h + (hit ? 1 : 0), t + 1);
        }
        return score;
    }

    public static string Describe(Dictionary<string, (int Hits, int Total)> score) =>
        string.Join(", ", score.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => string.Create(CultureInfo.InvariantCulture, $"{k.Key} {k.Value.Hits}/{k.Value.Total}")));
}

/// <summary>What the recorder asks for, in order. Each shape is asked for three times; writing twice.</summary>
public static class SamplePrompts
{
    public sealed record Prompt(string Kind, string Label, string Text, bool OneStroke);

    public static IReadOnlyList<Prompt> Shapes() =>
    [
        .. Times(3, "Line", "Draw a straight line"),
        .. Times(3, "Circle", "Draw a circle"),
        .. Times(3, "Ellipse", "Draw an ellipse (a flat oval)"),
        .. Times(3, "Rectangle", "Draw a rectangle in one stroke"),
        .. Times(3, "Triangle", "Draw a triangle in one stroke"),
        .. Times(3, "Arc", "Draw an arc (part of a circle)"),
        .. Times(3, "Arrow", "Draw an arrow in one stroke: shaft, then both sides of the head"),
        .. Times(3, "Slot", "Draw a slot: two straight sides with round ends, in one stroke"),
        .. Times(3, "RoundedRectangle", "Draw a rectangle with rounded corners, in one stroke"),
        .. Times(3, "Fillet", "Draw an L with a rounded corner"),
        .. Times(3, "Writing", "Write a short word in cursive, in one stroke"),
    ];

    private static IEnumerable<Prompt> Times(int n, string label, string text) =>
        Enumerable.Range(0, n).Select(_ => new Prompt("shape", label, text + ", then lift the pen (no hold).", true));
}
