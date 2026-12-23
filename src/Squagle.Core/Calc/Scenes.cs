using System.Text.RegularExpressions;

namespace Squagle.Calc;

/// <summary>The moving scenes (build 4). The numbers are stored in notebooks, so they never change meaning.</summary>
public enum SceneKind : byte { Beam = 1, Cantilever = 2, Spring = 3 }

/// <summary>One answer of a scene. Text is null while something it needs is missing.</summary>
public sealed record SceneAnswer(string Name, Quantity? Value, string? Text);

/// <summary>One line under "given": as written, taken from the page, or still missing.</summary>
/// <param name="SourceLine">The line of the scene's own text, or -1.</param>
public sealed record SceneGiven(string Text, int SourceLine, bool Missing);

/// <summary>What a scene shows.</summary>
/// <param name="Bend">Downward movement along the beam at 60 evenly spaced points, or the spring's stretch as one
/// point: in metres when <paramref name="ToScale"/>, otherwise only the shape is right.</param>
/// <param name="Length">Beam length in metres (1 for a spring): what the bend is compared with.</param>
/// <param name="LoadAt">Where the load is, 0 to 1 along the beam.</param>
/// <param name="Note">What is missing or can't be used, or null.</param>
public sealed record SceneResult(SceneKind Kind, IReadOnlyList<SceneGiven> Givens, IReadOnlyList<SceneAnswer> Answers,
    IReadOnlyList<double> Bend, bool ToScale, double Length, double LoadAt, IReadOnlyDictionary<string, string> Labels, bool LoadUp, string? Note)
{
    public double MaxBend => Bend.Max(Math.Abs);
}

/// <summary>
/// Simply supported beam with a point load, cantilever with an end load, and a mass on a spring. Closed forms only.
/// A scene's text is lines like a plot's (<c>L = 4 m</c>); names it leaves out come from the page above. Plain
/// numbers count as SI.
/// </summary>
public static partial class Scenes
{
    public const int Points = 60;

    private sealed record Input(string Name, string What, Dim Dim, string Unit, string Start);

    private static Dim DimOf(string unit) => Units.All[unit].Dim;
    private static readonly Input Len = new("L", "length", DimOf("m"), "m", "4 m");
    private static readonly Input Load = new("P", "force", DimOf("N"), "N", "10 kN");
    private static readonly Input At = new("a", "length", DimOf("m"), "m", "1.5 m");
    private static readonly Input Stiff = new("E", "pressure", DimOf("Pa"), "Pa", "200 GPa");
    private static readonly Input Area = new("I", "length^4", DimOf("m").Pow(4), "m^4", "8.33e-6 m^4");
    private static readonly Input SpringK = new("k", "force per length", DimOf("N") / DimOf("m"), "N/m", "200 N/m");
    private static readonly Input Mass = new("m", "mass", DimOf("kg"), "kg", "2 kg");

    private static Input[] InputsOf(SceneKind kind) => kind switch
    {
        SceneKind.Beam => [Len, Load, At, Stiff, Area],
        SceneKind.Cantilever => [Len, Load, Stiff, Area],
        _ => [SpringK, Mass],
    };

    /// <summary>The names a scene reads, whether it writes them itself or takes them from the page.</summary>
    public static IReadOnlyList<string> Names(SceneKind kind) => InputsOf(kind).Select(i => i.Name).ToList();

    public static string Title(SceneKind kind) => kind switch
    {
        SceneKind.Beam => "Beam on two supports",
        SceneKind.Cantilever => "Cantilever",
        _ => "Mass on a spring",
    };

    /// <summary>The text of a new scene: numbers to start from, leaving out names the page already gives.</summary>
    public static string Starter(SceneKind kind, Calculator? page = null)
    {
        bool Given(Input i) => page is not null && page.Variables.TryGetValue(i.Name, out var q) && q.Dim == i.Dim;
        bool lengthFromPage = kind == SceneKind.Beam && Given(Len);
        return string.Join("\n", InputsOf(kind).Where(i => !Given(i)).Select(i =>
            // The page's beam may be shorter than 1.5 m, so the load starts at its middle.
            i == At && lengthFromPage ? "a = L / 2" : $"{i.Name} = {i.Start}"));
    }

    /// <summary>Rows of the table under the picture; the same whatever the page defines, so a scene keeps its size.</summary>
    public static int Rows(SceneKind kind, string source)
    {
        var lines = Lines(source);
        var own = lines.Select(l => Calculator.NamesOf(l).Defines).ToHashSet();
        return Math.Max(lines.Length + InputsOf(kind).Count(i => !own.Contains(i.Name)), kind switch { SceneKind.Beam => 4, SceneKind.Cantilever => 3, _ => 2 });
    }

    private static string[] Lines(string source) =>
        source.Trim().Length == 0 ? [] : source.Replace("\r\n", "\n").TrimEnd().Split('\n');

    /// <summary>The number that sets the load (or the hanging mass), for holding the arrow itself; -1 when the scene doesn't write it.</summary>
    public static int LoadToken(SceneKind kind, string source)
    {
        string name = kind == SceneKind.Spring ? "m" : "P";
        var tokens = NumberTokens.Find(source);
        for (int i = tokens.Count - 1; i >= 0; i--)
        {
            int from = tokens[i].Start == 0 ? 0 : source.LastIndexOf('\n', tokens[i].Start - 1) + 1;
            if (Calculator.NamesOf(source[from..].Split('\n')[0]).Defines == name) return i;
        }
        return -1;
    }

    [GeneratedRegex(@"^\s*\w+\s*=\s*[-−]?\s*\.?\d")]
    private static partial Regex WrittenNumber();

    public static SceneResult Work(SceneKind kind, string source, Calculator? page = null)
    {
        var calc = page?.Clone() ?? new Calculator();
        var givens = new List<SceneGiven>();
        var own = new HashSet<string>();
        string? note = null;
        var lines = Lines(source);
        for (int i = 0; i < lines.Length; i++)
        {
            givens.Add(new SceneGiven(lines[i].Trim(), i, false));
            var line = Run(calc, lines[i]);
            if (Calculator.NamesOf(lines[i]).Defines is { } name)
            {
                own.Add(name);
                if (line.Error is not null) calc.Forget(name); // not the page's value instead
            }
            if (line.Error is not null) note ??= line.Error;
        }

        var have = new Dictionary<string, double>();
        var labels = new Dictionary<string, string>();
        var missing = new List<string>();
        foreach (var input in InputsOf(kind))
        {
            if (!calc.Variables.TryGetValue(input.Name, out var q))
            {
                missing.Add(input.Name);
                if (!own.Contains(input.Name)) givens.Add(new SceneGiven(input.Name + " = ?", -1, true));
                continue;
            }
            if (q.Dim.IsNone) q = q with { Dim = input.Dim };
            string text = Units.Format(q);
            if (!own.Contains(input.Name)) givens.Add(new SceneGiven($"{input.Name} = {text} (page)", -1, false));
            string? bad = q.Dim != input.Dim ? $"{input.Name} should be a {input.What}, like {input.Start}"
                : !double.IsFinite(q.Value) ? $"{input.Name} needs a number"
                : input == Load || input == At ? null
                : input == Mass ? q.Value < 0 ? "m can't be below 0" : null
                : q.Value <= 0 ? $"{input.Name} should be more than 0" : null;
            if (bad is not null) { note ??= bad; continue; }
            have[input.Name] = q.Value;
            labels[input.Name] = text;
        }
        if (kind == SceneKind.Beam && have.TryGetValue("a", out var at) && have.TryGetValue("L", out var span) && (at < 0 || at > span))
        {
            note ??= "a should be between 0 and L";
            have.Remove("a");
        }
        if (missing.Count > 0) note ??= "needs " + (missing.Count == 1 ? missing[0] : string.Join(", ", missing.SkipLast(1)) + " and " + missing[^1]);
        return kind == SceneKind.Spring ? Spring(givens, have, labels, note) : Beam(kind, givens, have, labels, note);
    }

    /// <summary>"L = 4 m" means metres even on a page where m is a mass: a written number reads as units first.</summary>
    private static CalcLine Run(Calculator calc, string line)
    {
        if (WrittenNumber().IsMatch(line) && Calculator.NamesOf(line).Defines is { } name)
        {
            var alone = new Calculator();
            var result = alone.RunLine(line);
            if (result.Error is null)
            {
                calc.SetValue(name, alone.Variables[name]);
                return result;
            }
        }
        return calc.RunLine(line);
    }

    private static SceneAnswer Answer(string name, double? value, Dim dim)
    {
        if (value is not { } v || !double.IsFinite(v)) return new SceneAnswer(name, null, null);
        var q = new Quantity(v == 0 ? 0 : v, dim); // no "-0"
        return new SceneAnswer(name, q, Units.Format(q));
    }

    private static SceneResult Beam(SceneKind kind, List<SceneGiven> givens, Dictionary<string, double> have, Dictionary<string, string> labels, string? note)
    {
        double? Get(string n) => have.TryGetValue(n, out var v) ? v : null;
        double? L = Get("L"), P = Get("P"), a = Get("a"), EI = Get("E") * Get("I");
        double length = L ?? 1, load = P ?? 1, stiff = EI ?? 1;
        bool known = L is not null && P is not null && EI is not null;
        Dim force = Load.Dim, moment = Load.Dim * Len.Dim;
        var bend = new double[Points];
        var answers = new List<SceneAnswer>();
        double loadAt = 1;
        if (kind == SceneKind.Cantilever)
        {
            for (int i = 0; i < Points; i++)
            {
                double x = length * i / (Points - 1);
                bend[i] = load * x * x * (3 * length - x) / (6 * stiff);
            }
            answers.Add(Answer("R", P, force));
            answers.Add(Answer("M wall", P * L, moment));
            answers.Add(Answer("Bend", known ? load * length * length * length / (3 * stiff) : null, Len.Dim));
        }
        else
        {
            known &= a is not null;
            double from = a ?? length / 2, rest = length - from;
            loadAt = from / length;
            for (int i = 0; i < Points; i++) bend[i] = BeamBend(length * i / (Points - 1), length, load, from, stiff);
            // The lowest point is on the longer side of the load.
            double b = Math.Min(from, rest);
            double most = load * b * Math.Pow(length * length - b * b, 1.5) / (9 * Math.Sqrt(3) * length * stiff);
            answers.Add(Answer("RA", P * (L - a) / L, force));
            answers.Add(Answer("RB", P * a / L, force));
            answers.Add(Answer("M max", P * a * (L - a) / L, moment));
            answers.Add(Answer("Bend max", known ? most : null, Len.Dim));
        }
        return new SceneResult(kind, givens, answers, bend, known, length, loadAt, labels, load < 0, note);
    }

    private static double BeamBend(double x, double L, double P, double a, double EI)
    {
        if (x > a) (x, a) = (L - x, L - a); // seen from the other end
        double b = L - a;
        return P * b * x * (L * L - b * b - x * x) / (6 * L * EI);
    }

    private static SceneResult Spring(List<SceneGiven> givens, Dictionary<string, double> have, Dictionary<string, string> labels, string? note)
    {
        double? k = have.TryGetValue("k", out var kv) ? kv : null, m = have.TryGetValue("m", out var mv) ? mv : null;
        double? stretch = m * Calculator.Constants["g"] / k;
        double? period = m / k is { } r ? 2 * Math.PI * Math.Sqrt(r) : null;
        return new SceneResult(SceneKind.Spring, givens, [Answer("Stretch", stretch, Len.Dim), Answer("Period", period, DimOf("s"))],
            [stretch ?? 0.1], stretch is not null, 1, 1, labels, false, note);
    }

    /// <summary>
    /// How many times bigger than life the bend is drawn: 1, 2 or 5 times a power of ten, so the largest bend is at
    /// most half of <paramref name="limit"/> (as a part of the length). While a number slides, <paramref name="was"/>
    /// keeps its factor for as long as the bend fits, so more load is seen to bend more.
    /// </summary>
    public static double Exaggeration(SceneResult now, double limit, SceneResult? was = null)
    {
        double part = now.MaxBend / now.Length;
        if (was is not null && was.ToScale == now.ToScale && was.MaxBend > 0)
        {
            double kept = Exaggeration(was, limit);
            if (part * kept <= limit) return kept;
        }
        if (!(part > 0) || !double.IsFinite(part)) return 1;
        double most = limit / 2 / part, ten = Math.Pow(10, Math.Floor(Math.Log10(most)));
        double lead = most / ten;
        return (lead >= 5 ? 5 : lead >= 2 ? 2 : 1) * ten;
    }

    /// <summary>The factor in words, for beside the beam.</summary>
    public static string ExaggerationText(SceneResult now, double factor) =>
        now.ToScale ? $"bend drawn ×{Units.Sig3(factor)}" : "shape only";
}
