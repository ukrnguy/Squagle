using System.Text.RegularExpressions;

namespace Squagle.Calc;

/// <summary>One curve of a plot: its label and the function of x.</summary>
public sealed record PlotCurve(string Label, Func<double, double> F);

/// <summary>
/// What a plot block draws, read from its text. Each line is one of:
/// <c>y = sin(x)</c> or just <c>x^2/4</c> (a curve), <c>x = -5 .. 5</c> or <c>y = -2 .. 2</c> (axis ranges),
/// a name or function definition used by the curves (<c>k = 3</c>, <c>f(x) = k x</c>), or a # note.
/// </summary>
public sealed class PlotSpec
{
    public List<PlotCurve> Curves { get; } = new();
    public double XMin { get; private set; } = -10;
    public double XMax { get; private set; } = 10;
    public double? YMin { get; private set; }
    public double? YMax { get; private set; }
    public List<string> Errors { get; } = new();

    private static readonly Regex Range = new(@"^\s*([xy])\s*(?:=|:|in)\s*(.+?)\s*(?:\.\.|\bto\b|,)\s*(.+?)\s*$");

    /// <summary>
    /// Reads a plot's text. <paramref name="scope"/> holds what the page defined above the plot; names the plot
    /// defines itself win, and never leave the plot.
    /// </summary>
    public static PlotSpec Parse(string source, Calculator? scope = null)
    {
        var spec = new PlotSpec();
        var calc = Calculator.ForPlot(scope);
        var own = new HashSet<string>();
        foreach (var raw in source.Replace("\r\n", "\n").Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var m = Range.Match(line);
            if (m.Success)
            {
                double a, b;
                try { a = calc.Value(m.Groups[2].Value); b = calc.Value(m.Groups[3].Value); }
                catch (CalcException) { a = b = double.NaN; }
                if (!(b > a) || !double.IsFinite(a) || !double.IsFinite(b))
                {
                    spec.Errors.Add($"{line}: a range needs two numbers, low to high");
                    continue;
                }
                if (m.Groups[1].Value == "x") { spec.XMin = a; spec.XMax = b; }
                else { spec.YMin = a; spec.YMax = b; }
                continue;
            }
            string expr = line;
            string label = line;
            int eq = line.IndexOf('=');
            if (eq > 0)
            {
                string left = line[..eq].Trim();
                if (left is "y" || Regex.IsMatch(left, @"^[A-Za-z_]\w*\(\s*x\s*\)$") && own.Add(left[..left.IndexOf('(')].Trim()))
                {
                    expr = line[(eq + 1)..];
                    if (left != "y") calc.RunLine(line); // f(x) = ... is plotted and also usable by later lines
                }
                else
                {
                    var r = calc.RunLine(line);
                    if (r.Error is not null) spec.Errors.Add($"{line}: {r.Error}");
                    else own.Add(left.Split('(')[0].Trim());
                    continue;
                }
            }
            try
            {
                spec.Curves.Add(new PlotCurve(label, calc.Compile(expr)));
            }
            catch (CalcException ex)
            {
                spec.Errors.Add($"{line}: {ex.Message}");
            }
        }
        return spec;
    }

    /// <summary>The page names one line of a plot reads, and the one it defines; x is always the plot's own.</summary>
    internal static Calculator.LineNames NamesOf(string raw)
    {
        string line = raw.Trim();
        if (line.Length == 0 || line.StartsWith('#')) return Calculator.LineNames.None;
        var m = Range.Match(line);
        if (m.Success)
            return new(null, false, Calculator.NamesOf(m.Groups[2].Value).Uses.Union(Calculator.NamesOf(m.Groups[3].Value).Uses).ToHashSet());
        int eq = line.IndexOf('=');
        bool curve = eq < 0 || line[..eq].Trim() == "y";
        var names = Calculator.NamesOf(curve ? line[(eq + 1)..] : line);
        return curve ? names with { Uses = names.Uses.Where(n => n != "x").ToHashSet() } : names;
    }

    /// <summary>
    /// Samples a curve across the x range. Points where it is undefined, or jumps off the chart between two
    /// samples (like tan at π/2), become gaps so no false vertical line is drawn.
    /// </summary>
    public List<List<(double X, double Y)>> Sample(PlotCurve c, int n, double yMin, double yMax)
    {
        var runs = new List<List<(double, double)>>();
        List<(double, double)>? run = null;
        double span = yMax - yMin;
        double? lastY = null;
        for (int i = 0; i <= n; i++)
        {
            double x = XMin + (XMax - XMin) * i / n;
            double y = c.F(x);
            bool ok = double.IsFinite(y) && Math.Abs(y - (yMin + yMax) / 2) < span * 50;
            if (ok && lastY is { } ly && Math.Abs(y - ly) > span * 2 && (Math.Abs(y) > Math.Abs(yMax) + span || Math.Abs(ly) > Math.Abs(yMax) + span))
                ok = false; // a pole between samples
            if (!ok) { run = null; lastY = null; continue; }
            if (run is null) runs.Add(run = new());
            run.Add((x, y));
            lastY = y;
        }
        return runs;
    }

    /// <summary>The y range: as written, or fitted to the curves (ignoring spikes) with a little margin.</summary>
    public (double Min, double Max) YRange() => _yRange ??= FitY();

    private (double Min, double Max)? _yRange;

    private (double Min, double Max) FitY()
    {
        if (YMin is { } a && YMax is { } b) return (a, b);
        var ys = new List<double>();
        foreach (var c in Curves)
            for (int i = 0; i <= 200; i++)
            {
                double y = c.F(XMin + (XMax - XMin) * i / 200);
                if (double.IsFinite(y)) ys.Add(y);
            }
        if (ys.Count == 0) return (-1, 1);
        ys.Sort();
        double lo = ys[(int)(ys.Count * 0.02)], hi = ys[(int)Math.Min(ys.Count - 1, ys.Count * 0.98)];
        if (hi - lo < 1e-9) { lo -= 1; hi += 1; }
        double pad = (hi - lo) * 0.08;
        return (YMin ?? lo - pad, YMax ?? hi + pad);
    }

    /// <summary>Round tick positions (1, 2 or 5 × 10ⁿ apart), about <paramref name="count"/> of them.</summary>
    public static List<double> Ticks(double min, double max, int count = 6)
    {
        double raw = (max - min) / Math.Max(1, count);
        double mag = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        double step = new[] { 1, 2, 5, 10 }.Select(f => f * mag).First(s => s >= raw);
        var ticks = new List<double>();
        for (double t = Math.Ceiling(min / step) * step; t <= max + step * 1e-9; t += step)
            ticks.Add(Math.Abs(t) < step * 1e-9 ? 0 : t);
        return ticks;
    }
}
