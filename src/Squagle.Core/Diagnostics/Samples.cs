using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Squagle.Ink;
using Squagle.Precision;
using Squagle.Study;

namespace Squagle.Diagnostics;

/// <summary>
/// v0.17: recorded samples of Vlad's own pen work (shapes, math, words), so every fitter and recogniser change is
/// scored on real handwriting before it ships. Saved on this PC only, as one JSON line per sample in
/// Documents\Squagle\Test reports\Samples\{kind}.jsonl. Nothing is sent anywhere.
/// </summary>
public sealed record Sample
{
    /// <summary>"shape", "math", "word" or "steps".</summary>
    public string Kind { get; init; } = "shape";
    /// <summary>What was asked for: a shape kind ("Circle"), "Writing" (must stay ink), the LaTeX, the word, or lines of LaTeX.</summary>
    public string Label { get; init; } = "";
    /// <summary>What Squagle recognised when it was recorded (for comparison over versions).</summary>
    public string? Result { get; init; }
    public string Version { get; init; } = "";
    public DateTime At { get; init; }
    /// <summary>Strokes as flat arrays: x, y, pressure, tiltX, tiltY, time ms, then the next point.</summary>
    public List<float[]> Strokes { get; init; } = [];

    /// <summary>For "steps": what the formula reader made of each line, by <see cref="Study.WorkingLine.Signature"/>, and how long it took.</summary>
    public Dictionary<string, LineRead>? Reads { get; init; }
    public double? Seconds { get; init; }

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

public sealed record StepScore(int Lines, int Marked, int Off, double SecondsPerLine)
{
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Marked} of {Lines} lines marked, {Off} marks off, {SecondsPerLine:0.0} s a line");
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

    /// <summary>
    /// "steps" samples scored with today's rules on what the reader said when they were recorded. Lines counts every line
    /// that could have a mark; a mark is off when the lines asked for deserve another one.
    /// </summary>
    public static StepScore ScoreSteps(IEnumerable<Sample> samples)
    {
        int lines = 0, marked = 0, off = 0, read = 0;
        double seconds = 0;
        foreach (var s in samples.Where(s => s is { Kind: "steps", Reads: not null }))
        {
            var meant = s.Label.Split('\n');
            lines += meant.Length - 1;
            read += s.Reads!.Count;
            seconds += s.Seconds ?? 0;
            var should = WorkingCheck.Check(new WorkingProblem(meant.Select(m => new WorkingLine(default, [], m, m)).ToList()), meant.Select(LineRead.Typed).ToList());
            var ink = s.Strokes.Select(a => { var stroke = new Stroke(0xFFFFFFFF, 2, false); stroke.AddRange(Sample.Unpack(a)); return stroke; }).ToList();
            var marks = ProblemFinder.Find(ink).Where(p => p.Lines.Count > 1)
                .SelectMany(p => WorkingCheck.Check(p, p.Lines.Select(l => s.Reads.GetValueOrDefault(l.Signature) ?? LineRead.Unreadable).ToList()).Lines).ToList();
            // Lines that were split or joined can't be matched up, so any mark on them counts as off.
            bool match = marks.Count == meant.Length;
            for (int i = 0; i < marks.Count; i++)
            {
                if (marks[i].Mark is not (LineMark.Follows or LineMark.LookAgain)) continue;
                if (i > 0) marked++;
                if (!match || should.Lines[i].Mark != marks[i].Mark) off++;
            }
        }
        return new StepScore(lines, marked, off, read == 0 ? 0 : seconds / read);
    }

    public static string Describe(Dictionary<string, (int Hits, int Total)> score) =>
        string.Join(", ", score.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => string.Create(CultureInfo.InvariantCulture, $"{k.Key} {k.Value.Hits}/{k.Value.Total}")));
}

/// <summary>What the recorder asks for, in order. Each shape is asked for three times; writing twice.</summary>
/// <summary>Is a formula guess the one meant? Spacing, braces around one token and \left/\right don't count.</summary>
public static class FormulaScore
{
    public static bool Same(string? guess, string meant) => guess is not null && Key(guess) == Key(meant);

    public static string Key(string latex)
    {
        var tokens = Squagle.Recognition.FormulaFixes.Tokens(latex)
            .Where(t => t is not ("{" or "}" or @"\left" or @"\right" or @"\," or @"\;" or @"\!" or @"\ " or @"\displaystyle"));
        return string.Join(" ", tokens);
    }

    /// <summary>How many of the math samples a reader gets right.</summary>
    public static int Hits(IEnumerable<(string Guess, string Meant)> pairs) => pairs.Count(p => Same(p.Guess, p.Meant));
}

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

    /// <summary>
    /// Formulas to write by hand (v0.17 part D). The label is the LaTeX meant, so the formula models can be scored
    /// on this hand. Engineering first-year staples: fractions, powers, roots, Greek, integrals, units.
    /// </summary>
    public static IReadOnlyList<Prompt> Math() =>
    [
        M(@"x^{2}+3x-4=0", "x² + 3x − 4 = 0"),
        M(@"\frac{a+b}{2}", "(a + b) over 2, as a fraction"),
        M(@"F=ma", "F = ma"),
        M(@"\sqrt{x^{2}+y^{2}}", "the square root of x² + y²"),
        M(@"\sigma=\frac{F}{A}", "σ = F over A"),
        M(@"\int_{0}^{1}x^{2}dx", "the integral from 0 to 1 of x² dx"),
        M(@"\sum_{i=1}^{n}i", "the sum from i = 1 to n of i"),
        M(@"v=v_{0}+at", "v = v₀ + at"),
        M(@"\theta=\tan^{-1}\left(\frac{y}{x}\right)", "θ = tan⁻¹(y / x), with y over x as a fraction"),
        M(@"E=\frac{1}{2}mv^{2}", "E = ½ m v²"),
        M(@"\Delta x=x_{2}-x_{1}", "Δx = x₂ − x₁"),
        M(@"\frac{dy}{dx}=2x", "dy/dx = 2x, as a fraction"),
        M(@"\lim_{x\to0}\frac{\sin x}{x}=1", "the limit as x → 0 of sin x over x = 1"),
        M(@"\vec{F}=q\vec{v}\times\vec{B}", "F = q v × B, with vector arrows"),
        M(@"a\cdot b=|a||b|\cos\theta", "a · b = |a||b| cos θ"),
    ];

    /// <summary>
    /// Short pieces of working (build 8), some with a slip on purpose, to score the marks on this hand: the lines asked
    /// for say which marks there should be.
    /// </summary>
    public static IReadOnlyList<Prompt> Steps() =>
    [
        S("2x+1=5", "2x=4", "x=2"),
        S("3x-6=9", "3x=15", "x=6"),
        S("F=ma", @"a=\frac{F}{m}", @"a=\frac{12}{3}", "a=4"),
        S("x^{2}-9=0", "x^{2}=9", @"x=\pm3"),
        S("2(x+3)=10", "2x+3=10", "2x=7"),
        S("A+B=12", "A=12-B", "B=5", "A=7"),
        S("5y-20=0", "5y=-20", "y=-4"),
        S(@"\frac{x}{4}=3", "x=12"),
        S("M=(2)(4)+5", "M=8+5", "M=13"),
        S("R=(3)(4)-2", "R=12-2", "R=11"),
        S("v=u+at", "v=2+(3)(4)", "v=14"),
        S("(x+1)^{2}=x^{2}+2x+1", "4x-8=2x", "2x=8", "x=4"),
    ];

    private static Prompt S(params string[] lines) => new("steps", string.Join('\n', lines),
        "Copy these lines under each other, slips and all, then tap Next.\n" + string.Join('\n', lines.Select(l => "    " + l.Replace(@"\frac{12}{3}", "12/3 (as a fraction)").Replace(@"\frac{F}{m}", "F/m (as a fraction)")
            .Replace(@"\frac{x}{4}", "x/4 (as a fraction)").Replace("^{2}", "²").Replace(@"\pm", "±").Replace("-", " − ").Replace("=", " = ").Replace("+", " + "))), false);

    private static Prompt M(string latex, string text) =>
        new("math", latex, "Write " + text + ", then tap Next.", false);

    private static IEnumerable<Prompt> Times(int n, string label, string text) =>
        Enumerable.Range(0, n).Select(_ => new Prompt("shape", label, text + ", then lift the pen (no hold).", true));
}
