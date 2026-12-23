using System.Numerics;
using System.Text.RegularExpressions;

namespace Squagle.Calc;

/// <summary>
/// What a 3D graph draws, read from its text like a plot's: <c>z = x^2 - y^2</c> (or just the right side, or
/// <c>f(x, y) = ...</c>), ranges <c>x = -3 .. 3</c> for x, y or z, names it needs, and # notes.
/// </summary>
public sealed class SurfaceSpec
{
    private static readonly Regex Range = new(@"^\s*([xyz])\s*(?:=|:|in)\s*(.+?)\s*(?:\.\.|\bto\b)\s*(.+?)\s*$");
    private static readonly Regex OfXY = new(@"^([A-Za-z_]\w*)\(\s*x\s*,\s*y\s*\)$");
    private static readonly Regex Joined = new(@"(?<![A-Za-z_])[xy]{2,}(?![\w(])");

    public string Label { get; private set; } = "";
    public Func<double, double, double>? F { get; private set; }
    public (double Min, double Max) X { get; private set; } = (-3, 3);
    public (double Min, double Max) Y { get; private set; } = (-3, 3);
    /// <summary>The height range when the text gives one.</summary>
    public (double Min, double Max)? Z { get; private set; }
    public List<string> Errors { get; } = new();

    private Surface? _surface;

    /// <summary>The surface's heights, worked out once.</summary>
    public Surface? Surface => F is null ? null : _surface ??= new Surface(this);

    /// <summary>xy is x times y: handwriting and LaTeX write them side by side.</summary>
    internal static string Split(string text) => Joined.Replace(text, m => string.Join(' ', m.Value.ToCharArray()));

    /// <summary>Whether an expression uses both x and y, so it needs a surface and not a curve.</summary>
    internal static bool UsesXAndY(string expression)
    {
        var uses = Calculator.NamesOf(Split(expression)).Uses;
        return uses.Contains("x") && uses.Contains("y");
    }

    /// <param name="scope">What the page defined above the graph; names the graph defines itself win.</param>
    public static SurfaceSpec Parse(string source, Calculator? scope = null)
    {
        var spec = new SurfaceSpec();
        var calc = Calculator.ForPlot(scope);
        foreach (var raw in source.Replace("\r\n", "\n").Split('\n'))
        {
            string line = Split(raw.Trim());
            if (line.Length == 0 || line.StartsWith('#')) continue;
            try
            {
                if (Range.Match(line) is { Success: true } m) { spec.SetRange(m, calc); continue; }
                if (SurfaceSide(line) is not { } expr)
                {
                    if (calc.RunLine(line).Error is { } error) throw new CalcException(error);
                    continue;
                }
                if (spec.Label.Length > 0) throw new CalcException("one surface to a graph");
                spec.Label = raw.Trim();
                spec.F = calc.Compile2(expr);
                if (OfXY.IsMatch(Left(line))) calc.RunLine(line);
            }
            catch (CalcException ex) { spec.Errors.Add($"{raw.Trim()}: {ex.Message}"); }
        }
        if (spec.Label.Length == 0) spec.Errors.Add("Write a surface, like z = x^2 - y^2");
        return spec;
    }

    private static string Left(string line) => line.IndexOf('=') is > 0 and var eq ? line[..eq].Trim() : "";

    /// <summary>The expression for the height, or null when the line defines something else.</summary>
    private static string? SurfaceSide(string line)
    {
        string left = Left(line);
        return left.Length == 0 ? line : left == "z" || OfXY.IsMatch(left) ? line[(line.IndexOf('=') + 1)..] : null;
    }

    private void SetRange(Match m, Calculator calc)
    {
        double a = calc.Value(m.Groups[2].Value), b = calc.Value(m.Groups[3].Value);
        if (!(b > a) || !double.IsFinite(a) || !double.IsFinite(b)) throw new CalcException("a range needs two numbers, low to high");
        if (m.Groups[1].Value == "x") X = (a, b);
        else if (m.Groups[1].Value == "y") Y = (a, b);
        else Z = (a, b);
    }

    /// <summary>The page names one line reads, and the one it defines; x and y are always the graph's own.</summary>
    internal static Calculator.LineNames NamesOf(string raw)
    {
        string line = Split(raw.Trim());
        if (line.Length == 0 || line.StartsWith('#')) return Calculator.LineNames.None;
        if (Range.Match(line) is { Success: true } m)
            return new(null, false, Calculator.NamesOf(m.Groups[2].Value).Uses.Union(Calculator.NamesOf(m.Groups[3].Value).Uses).ToHashSet());
        if (SurfaceSide(line) is not { } expr) return Calculator.NamesOf(line);
        var uses = Calculator.NamesOf(expr).Uses.Where(n => n is not ("x" or "y")).ToHashSet();
        return new(OfXY.Match(Left(line)) is { Success: true } f ? f.Groups[1].Value : null, false, uses);
    }
}

/// <summary>One patch of a surface: its corners in the picture's cube, and its height from 0 (low) to 1 (high).</summary>
public readonly record struct Patch(Vector3 A, Vector3 B, Vector3 C, Vector3 D, float Height);

/// <summary>
/// The heights of a surface on a grid. The picture's cube runs -1 to 1 along x and y, and -<see cref="Half"/> to
/// <see cref="Half"/> along z.
/// </summary>
public sealed class Surface
{
    /// <summary>Patches along each side at rest, and while turning.</summary>
    public const int Fine = 40, Coarse = 20;
    public const float Half = 0.7f;

    private readonly double[,] _z = new double[Fine + 1, Fine + 1];

    public Surface(SurfaceSpec spec)
    {
        var all = new List<double>();
        for (int i = 0; i <= Fine; i++)
            for (int j = 0; j <= Fine; j++)
            {
                double x = spec.X.Min + (spec.X.Max - spec.X.Min) * i / Fine, y = spec.Y.Min + (spec.Y.Max - spec.Y.Min) * j / Fine;
                double z = spec.F!(x, y);
                _z[i, j] = z;
                if (double.IsFinite(z)) all.Add(z);
            }
        Z = spec.Z ?? Fit(all);
    }

    /// <summary>The heights shown.</summary>
    public (double Min, double Max) Z { get; }

    /// <summary>
    /// Everything, or from the 2nd to the 98th percentile when a few points shoot off (1/x near 0) and would
    /// squash the rest flat.
    /// </summary>
    private static (double, double) Fit(List<double> z)
    {
        if (z.Count == 0) return (-1, 1);
        z.Sort();
        double lo = z[0], hi = z[^1];
        double low = z[(int)(z.Count * 0.02)], high = z[Math.Min(z.Count - 1, (int)(z.Count * 0.98))];
        // Not hi - lo: two huge ends can overflow.
        if (hi / 2 - lo / 2 > high - low && high > low) (lo, hi) = (low, high);
        // A level surface sits in the middle, however large its height is.
        double least = Math.Max(1e-9, Math.Max(Math.Abs(lo), Math.Abs(hi)) * 1e-9);
        if (hi - lo < least)
        {
            double pad = Math.Max(1, Math.Abs(hi) * 0.1);
            (lo, hi) = (lo - pad, hi + pad);
        }
        return (lo, hi);
    }

    /// <summary>
    /// The patches, furthest first. One with a corner that has no value is left out, and so is one wholly above or
    /// below the range; one that crosses the edge of the range is cut level with it.
    /// </summary>
    /// <param name="range">Heights to show instead of the surface's own, so two surfaces can share one scale.</param>
    public List<Patch> Patches(View3D view, int along = Fine, (double Min, double Max)? range = null)
    {
        var (lo, hi) = range ?? Z;
        int step = Fine / along;
        var patches = new List<Patch>(along * along);
        var centres = new List<Vector3>(along * along);
        for (int i = 0; i < Fine; i += step)
            for (int j = 0; j < Fine; j += step)
            {
                double a = _z[i, j], b = _z[i + step, j], c = _z[i + step, j + step], d = _z[i, j + step];
                if (!double.IsFinite(a) || !double.IsFinite(b) || !double.IsFinite(c) || !double.IsFinite(d)) continue;
                if (Math.Min(Math.Min(a, b), Math.Min(c, d)) > hi || Math.Max(Math.Max(a, b), Math.Max(c, d)) < lo) continue;
                float U(double z) => (float)((Math.Clamp(z, lo, hi) - lo) / (hi - lo));
                float X(int n) => 2f * n / Fine - 1;
                Vector3 P(int n, int m, float u) => new(X(n), X(m), (2 * u - 1) * Half);
                float ua = U(a), ub = U(b), uc = U(c), ud = U(d);
                patches.Add(new Patch(P(i, j, ua), P(i + step, j, ub), P(i + step, j + step, uc), P(i, j + step, ud), (ua + ub + uc + ud) / 4));
                // Patches stand on equal squares, so the squares' own order is the right one whatever the heights are.
                centres.Add(new Vector3(X(i) + (float)step / Fine, X(j) + (float)step / Fine, 0));
            }
        return view.BackToFront(centres).Select(n => patches[n]).ToList();
    }
}
