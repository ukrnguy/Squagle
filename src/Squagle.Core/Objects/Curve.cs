using System.Globalization;
using System.Numerics;
using Squagle.Precision;

namespace Squagle.Objects;

/// <summary>Function families a curve drawn on a graph can snap to (v0.15).</summary>
public enum CurveFamily { Line, Quadratic, Cubic, Exponential, Sine }

/// <summary>
/// A function y = f(x) in graph units (one unit = one tick of the graph it was drawn on), drawn from
/// <see cref="X0"/> to <see cref="X1"/>. <see cref="Origin"/> and <see cref="Unit"/> place it in the world:
/// world = Origin + (x, -y) * Unit (y points up on paper).
/// Coefficients: Line/Quadratic/Cubic = polynomial c0 + c1 x + c2 x² + c3 x³; Exponential = c0 + c1 e^(c2 x);
/// Sine = c0 + c1 sin(c3 x) + c2 cos(c3 x).
/// </summary>
public sealed record CurveSpec(CurveFamily Family, double[] C, double X0, double X1, Vector2 Origin, float Unit)
{
    public double Eval(double x) => Family switch
    {
        CurveFamily.Exponential => C[0] + C[1] * Math.Exp(C[2] * x),
        CurveFamily.Sine => C[0] + C[1] * Math.Sin(C[3] * x) + C[2] * Math.Cos(C[3] * x),
        _ => C[0] + x * (C[1] + x * (C[2] + x * C[3])),
    };

    public double Slope(double x) => Family switch
    {
        CurveFamily.Exponential => C[1] * C[2] * Math.Exp(C[2] * x),
        CurveFamily.Sine => C[3] * (C[1] * Math.Cos(C[3] * x) - C[2] * Math.Sin(C[3] * x)),
        _ => C[1] + x * (2 * C[2] + x * 3 * C[3]),
    };

    public Vector2 ToWorld(double x, double y) => Origin + new Vector2((float)x, (float)-y) * Unit;
    public (double X, double Y) ToGraph(Vector2 w) => ((w.X - Origin.X) / Unit, -(w.Y - Origin.Y) / Unit);
    public Vector2 At(double x) => ToWorld(x, Eval(x));

    // Records compare arrays by reference; compare values so "nothing changed" checks work.
    public bool Equals(CurveSpec? o) => o is not null && Family == o.Family && C.SequenceEqual(o.C) && X0 == o.X0 && X1 == o.X1 &&
        Origin == o.Origin && Unit == o.Unit;
    public override int GetHashCode() => HashCode.Combine(Family, X0, X1, Origin, Unit);
}

public static class Curves
{
    public static string KindFor(CurveFamily f) => "curve." + f.ToString().ToLowerInvariant();

    public static string Name(CurveFamily f) => f switch
    {
        CurveFamily.Line => "Straight line",
        CurveFamily.Quadratic => "Quadratic curve",
        CurveFamily.Cubic => "Cubic curve",
        CurveFamily.Exponential => "Exponential curve",
        _ => "Sine curve",
    };

    /// <summary>The graph frame a curve drawn on <paramref name="graph"/> uses: its origin and one tick per unit.</summary>
    public static (Vector2 Origin, float Unit) Frame(SmartObject graph) =>
        (graph.Geometry.Vertices[0], MathF.Max(1f, graph.Graph!.Tick));

    /// <summary>True when most of the stroke lies inside the area the graph's arms reach.</summary>
    public static bool Inside(SmartObject graph, IReadOnlyList<Vector2> pts)
    {
        if (graph.Graph is not { Axes: not GraphAxes.ThreeAxis } || graph.Geometry.Vertices.Count < 3 || pts.Count == 0) return false;
        var v = graph.Geometry.Vertices;
        float pad = graph.Graph.Tick * 0.5f;
        float left = v.Count > 3 ? v[3].X : v[0].X, bottom = v.Count > 4 ? v[4].Y : v[0].Y;
        var box = RectF.FromEdges(left - pad, v[2].Y - pad, v[1].X + pad, bottom + pad);
        return pts.Count(box.Contains) >= pts.Count * 0.8;
    }

    /// <summary>
    /// Fits a hand-drawn stroke on a graph to the simplest family that matches it nearly as well as the best one.
    /// Null when the stroke isn't a function of x (it doubles back), so ordinary shape recognition takes over.
    /// </summary>
    public static CurveSpec? Fit(IReadOnlyList<Vector2> world, Vector2 origin, float unit, CurveFamily? only = null)
    {
        if (world.Count < 6 || unit <= 0) return null;
        var pts = world.Select(w => ((double)(w.X - origin.X) / unit, -(double)(w.Y - origin.Y) / unit)).ToList();
        // Drawn right to left: same function, just reverse.
        if (pts[^1].Item1 < pts[0].Item1) pts.Reverse();
        double x0 = pts.Min(p => p.Item1), x1 = pts.Max(p => p.Item1);
        if (x1 - x0 < 0.75) return null;
        // A function of x moves forward: allow small wobbles back, not a loop.
        double back = 0, maxX = double.MinValue;
        foreach (var (x, _) in pts) { maxX = Math.Max(maxX, x); back = Math.Max(back, maxX - x); }
        if (back > 0.15 * (x1 - x0)) return null;

        var xs = pts.Select(p => p.Item1).ToArray();
        var ys = pts.Select(p => p.Item2).ToArray();
        double yRange = Math.Max(ys.Max() - ys.Min(), 0.25);

        var fits = new List<(CurveFamily F, double[] C, double Rms)>();
        void Add(CurveFamily f, double[]? c) { if (c is not null && (only is null || only == f)) fits.Add((f, c, Rms(new CurveSpec(f, c, x0, x1, origin, unit), xs, ys))); }
        Add(CurveFamily.Line, Poly(xs, ys, 1));
        Add(CurveFamily.Quadratic, Poly(xs, ys, 2));
        Add(CurveFamily.Cubic, Poly(xs, ys, 3));
        Add(CurveFamily.Exponential, Exponential(xs, ys, x1 - x0));
        Add(CurveFamily.Sine, Sine(xs, ys, x1 - x0));
        if (fits.Count == 0) return null;
        if (only is not null) return new CurveSpec(fits[0].F, fits[0].C, x0, x1, origin, unit);
        // Information criterion: error against the number of parameters, so a cubic only wins when its extra
        // term really helps. Points along a pen stroke are not independent, so count at most 40.
        double n = Math.Min(40, xs.Length), floor = 1e-4 * yRange;
        int Params(CurveFamily f) => f switch { CurveFamily.Line => 2, CurveFamily.Quadratic or CurveFamily.Exponential => 3, _ => 4 };
        var win = fits.MinBy(f => n * Math.Log(Math.Max(f.Rms, floor) * Math.Max(f.Rms, floor)) + 2.5 * Params(f.F) * Math.Log(n));
        return new CurveSpec(win.F, win.C, x0, x1, origin, unit);
    }

    private static double Rms(CurveSpec s, double[] xs, double[] ys)
    {
        double sum = 0;
        for (int i = 0; i < xs.Length; i++) { double d = s.Eval(xs[i]) - ys[i]; sum += d * d; }
        return Math.Sqrt(sum / xs.Length);
    }

    /// <summary>Least squares polynomial; always returns four coefficients (unused ones zero).</summary>
    private static double[]? Poly(double[] xs, double[] ys, int degree)
    {
        var rows = xs.Select(x => Enumerable.Range(0, degree + 1).Select(k => Math.Pow(x, k)).ToArray()).ToArray();
        if (Solve(rows, ys) is not { } c) return null;
        var r = new double[4];
        Array.Copy(c, r, c.Length);
        return r;
    }

    private static double[]? Exponential(double[] xs, double[] ys, double span)
    {
        double[]? best = null;
        double bestErr = double.MaxValue;
        // Rate b so that the curve grows or decays by e^0.5 to e^8 across the drawing.
        for (int i = -60; i <= 60; i++)
        {
            if (Math.Abs(i) < 4) continue;
            double b = i / 7.5 / span;
            var rows = xs.Select(x => new[] { 1.0, Math.Exp(b * x) }).ToArray();
            if (Solve(rows, ys) is not { } c) continue;
            double err = 0;
            for (int k = 0; k < xs.Length; k++) { double d = c[0] + c[1] * Math.Exp(b * xs[k]) - ys[k]; err += d * d; }
            if (err < bestErr) { bestErr = err; best = [c[0], c[1], b, 0]; }
        }
        return best;
    }

    private static double[]? Sine(double[] xs, double[] ys, double span)
    {
        double[]? best = null;
        double bestErr = double.MaxValue;
        // Between three quarters of a period and six periods across the drawing.
        for (int i = 0; i <= 80; i++)
        {
            double periods = 0.75 + i * (6 - 0.75) / 80;
            double k = 2 * Math.PI * periods / span;
            var rows = xs.Select(x => new[] { 1.0, Math.Sin(k * x), Math.Cos(k * x) }).ToArray();
            if (Solve(rows, ys) is not { } c) continue;
            double err = 0;
            for (int j = 0; j < xs.Length; j++) { double d = c[0] + c[1] * Math.Sin(k * xs[j]) + c[2] * Math.Cos(k * xs[j]) - ys[j]; err += d * d; }
            if (err < bestErr) { bestErr = err; best = [c[0], c[1], c[2], k]; }
        }
        return best;
    }

    /// <summary>Normal equations with Gaussian elimination; null when singular.</summary>
    private static double[]? Solve(double[][] rows, double[] ys)
    {
        int n = rows[0].Length;
        var a = new double[n, n + 1];
        for (int r = 0; r < rows.Length; r++)
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < n; j++) a[i, j] += rows[r][i] * rows[r][j];
                a[i, n] += rows[r][i] * ys[r];
            }
        for (int col = 0; col < n; col++)
        {
            int piv = col;
            for (int r = col + 1; r < n; r++) if (Math.Abs(a[r, col]) > Math.Abs(a[piv, col])) piv = r;
            if (Math.Abs(a[piv, col]) < 1e-12) return null;
            for (int j = 0; j <= n; j++) (a[col, j], a[piv, j]) = (a[piv, j], a[col, j]);
            for (int r = 0; r < n; r++)
            {
                if (r == col) continue;
                double f = a[r, col] / a[col, col];
                for (int j = col; j <= n; j++) a[r, j] -= f * a[col, j];
            }
        }
        var c = new double[n];
        for (int i = 0; i < n; i++) c[i] = a[i, n] / a[i, i];
        return c.Any(double.IsNaN) ? null : c;
    }

    // ------------------------------------------------------------------ geometry

    /// <summary>
    /// The curve as cubic Bezier segments (Hermite from the exact slope), so it draws as a true smooth curve at any
    /// zoom and in the PDF.
    /// </summary>
    public static ShapeFit Geometry(CurveSpec s)
    {
        int n = s.Family == CurveFamily.Line ? 1 : s.Family == CurveFamily.Sine ? 48 : 24;
        var v = new List<Vector2> { s.At(s.X0) };
        double h = (s.X1 - s.X0) / n;
        for (int i = 0; i < n; i++)
        {
            double a = s.X0 + i * h, b = a + h;
            var pa = s.At(a);
            var pb = s.At(b);
            var ta = new Vector2((float)(h / 3), (float)(-s.Slope(a) * h / 3)) * s.Unit;
            var tb = new Vector2((float)(h / 3), (float)(-s.Slope(b) * h / 3)) * s.Unit;
            v.Add(pa + ta);
            v.Add(pb - tb);
            v.Add(pb);
        }
        return new ShapeFit(ShapeKind.Curve, v);
    }

    /// <summary>The closest curve of another family over the same span (Inspector: change family).</summary>
    public static CurveSpec Refit(CurveSpec s, CurveFamily family)
    {
        if (family == s.Family) return s;
        var pts = Enumerable.Range(0, 61).Select(i => s.At(s.X0 + (s.X1 - s.X0) * i / 60)).ToList();
        return Fit(pts, s.Origin, s.Unit, family) is { } f ? f with { X0 = s.X0, X1 = s.X1 } : s;
    }

    public static SmartObject New(CurveSpec s) =>
        new(Guid.NewGuid(), KindFor(s.Family), Geometry(s), SmartStyle.Default, [], [], Curve: s);

    /// <summary>
    /// The spec placed where the object's geometry is now: after the curve was moved (or scaled) as a whole, the
    /// saved frame is shifted (and scaled) to match, so editing it afterwards starts from where it is.
    /// </summary>
    public static CurveSpec Reframe(SmartObject o)
    {
        var s = o.Curve!;
        var v = o.Geometry.Vertices;
        if (v.Count < 2) return s;
        Vector2 a = s.At(s.X0), b = s.At(s.X1);
        float was = Vector2.Distance(a, b), now = Vector2.Distance(v[0], v[^1]);
        float scale = was > 1e-3f && now > 1e-3f ? now / was : 1f;
        var origin = v[0] - (a - s.Origin) * scale;
        return s with { Origin = origin, Unit = s.Unit * scale };
    }

    /// <summary>Handles: start, grade (three quarters along), end.</summary>
    public static List<Vector2> Handles(CurveSpec s) => [s.At(s.X0), s.At(GradeX(s)), s.At(s.X1)];

    public static double GradeX(CurveSpec s) => s.X0 + 0.75 * (s.X1 - s.X0);

    /// <summary>
    /// Dragging a handle. Ends slide along x (never closer than one unit). The grade handle bends the curve
    /// through the pen while its start stays put: slope for a line, the leading term for a polynomial, the rate
    /// for an exponential, the amplitude for a sine.
    /// </summary>
    public static CurveSpec MoveHandle(CurveSpec s, int index, Vector2 to)
    {
        var (x, y) = s.ToGraph(to);
        if (index == 0) return s with { X0 = Math.Min(x, s.X1 - 1) };
        if (index == 2) return s with { X1 = Math.Max(x, s.X0 + 1) };
        if (index != 1) return s;
        return SetGrade(s, y) ?? s;
    }

    /// <summary>The curve passing through (grade x, <paramref name="y"/>) with the start point kept.</summary>
    public static CurveSpec? SetGrade(CurveSpec s, double y)
    {
        double xh = GradeX(s), d = xh - s.X0;
        if (Math.Abs(d) < 1e-9) return null;
        var c = (double[])s.C.Clone();
        double delta = y - s.Eval(xh);
        switch (s.Family)
        {
            case CurveFamily.Line:
            case CurveFamily.Quadratic:
            case CurveFamily.Cubic:
            {
                // Add delta * ((x - x0) / d)^n: zero at the start, delta at the grade point.
                int n = s.Family == CurveFamily.Line ? 1 : s.Family == CurveFamily.Quadratic ? 2 : 3;
                for (int k = 0; k <= n; k++)
                    c[k] += delta * Binomial(n, k) * Math.Pow(-s.X0, n - k) / Math.Pow(d, n);
                break;
            }
            case CurveFamily.Exponential:
            {
                double a = s.Eval(s.X0) - c[0];
                double ratio = (y - c[0]) / a;
                if (Math.Abs(a) < 1e-9 || ratio <= 0) return null;
                double b = Math.Log(ratio) / d;
                if (Math.Abs(b) < 1e-6) return null;
                c[2] = b;
                c[1] = a / Math.Exp(b * s.X0);
                break;
            }
            case CurveFamily.Sine:
            {
                double now = s.Eval(xh) - c[0];
                if (Math.Abs(now) < 1e-6) return null;
                double k = (y - c[0]) / now;
                c[1] *= k;
                c[2] *= k;
                break;
            }
        }
        return s with { C = c };
    }

    private static double Binomial(int n, int k) => k switch
    {
        _ when k == 0 || k == n => 1,
        _ => Binomial(n - 1, k - 1) + Binomial(n - 1, k),
    };

    /// <summary>The value that describes how steep the curve is, for the Inspector.</summary>
    public static (string Name, double Value) Grade(CurveSpec s) => s.Family switch
    {
        CurveFamily.Line => ("Slope", s.C[1]),
        CurveFamily.Quadratic => ("a (x²)", s.C[2]),
        CurveFamily.Cubic => ("a (x³)", s.C[3]),
        CurveFamily.Exponential => ("Rate b", s.C[2]),
        _ => ("Amplitude", Math.Sqrt(s.C[1] * s.C[1] + s.C[2] * s.C[2])),
    };

    public static string Equation(CurveSpec s)
    {
        string N(double v) => Sig3(v);
        string Term(double v, string x, bool first) =>
            Math.Abs(v) < 5e-4 ? "" : (first ? (v < 0 ? "−" : "") : v < 0 ? " − " : " + ") + N(Math.Abs(v)) + x;
        switch (s.Family)
        {
            case CurveFamily.Exponential:
                return "y = " + N(s.C[1]) + " e^(" + N(s.C[2]) + "x)" + Term(s.C[0], "", false);
            case CurveFamily.Sine:
            {
                double amp = Math.Sqrt(s.C[1] * s.C[1] + s.C[2] * s.C[2]);
                double phase = Math.Atan2(s.C[2], s.C[1]);
                return "y = " + N(amp) + " sin(" + N(s.C[3]) + "x" + Term(phase, "", false) + ")" + Term(s.C[0], "", false);
            }
            default:
            {
                var parts = new List<string>();
                bool first = true;
                for (int k = 3; k >= 0; k--)
                {
                    string x = k switch { 0 => "", 1 => "x", 2 => "x²", _ => "x³" };
                    string t = Term(s.C[k], x, first);
                    if (t.Length == 0) continue;
                    parts.Add(t);
                    first = false;
                }
                return "y = " + (parts.Count == 0 ? "0" : string.Concat(parts));
            }
        }
    }

    /// <summary>Three significant figures, the number format used across the app.</summary>
    public static string Sig3(double v)
    {
        if (v == 0 || double.IsNaN(v)) return "0";
        int digits = Math.Max(0, 2 - (int)Math.Floor(Math.Log10(Math.Abs(v))));
        return Math.Round(v, Math.Min(digits, 10)).ToString("0.##########", CultureInfo.InvariantCulture);
    }

    // ------------------------------------------------------------------ tangent and area

    /// <summary>A tangent line at <paramref name="x"/>, three units long, centred on the curve.</summary>
    public static ShapeFit Tangent(CurveSpec s, double x)
    {
        x = Math.Clamp(x, s.X0, s.X1);
        var p = s.At(x);
        var dir = Vector2.Normalize(new Vector2(1, (float)-s.Slope(x)));
        float half = 1.5f * s.Unit;
        return new ShapeFit(ShapeKind.Line, [p - dir * half, p + dir * half]);
    }

    /// <summary>
    /// The region between the curve and the x axis from <paramref name="a"/> to <paramref name="b"/>, as a closed
    /// polygon, with its signed area in graph units squared (Simpson's rule).
    /// </summary>
    public static (ShapeFit Region, double Area) AreaUnder(CurveSpec s, double a, double b)
    {
        if (b < a) (a, b) = (b, a);
        a = Math.Clamp(a, s.X0, s.X1);
        b = Math.Clamp(b, s.X0, s.X1);
        const int n = 64;
        var v = new List<Vector2> { s.ToWorld(a, 0) };
        for (int i = 0; i <= n; i++) v.Add(s.At(a + (b - a) * i / n));
        v.Add(s.ToWorld(b, 0));
        double h = (b - a) / n, sum = s.Eval(a) + s.Eval(b);
        for (int i = 1; i < n; i++) sum += s.Eval(a + i * h) * (i % 2 == 1 ? 4 : 2);
        return (new ShapeFit(ShapeKind.Polygon, v), sum * h / 3);
    }
}
