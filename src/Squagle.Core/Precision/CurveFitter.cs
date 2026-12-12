using System.Numerics;

namespace Squagle.Precision;

/// <summary>
/// Fits smooth cubic Bezier curves to a hand-drawn stroke (Schneider's algorithm, "An Algorithm for Automatically
/// Fitting Digitized Curves", Graphics Gems 1990): corners split the stroke; each run between corners is fitted by
/// least squares and split where the error is largest until every sample is within the tolerance.
/// </summary>
public static class CurveFitter
{
    /// <summary>Turning sharper than this within <see cref="CornerSpan"/> DIPs is a corner.</summary>
    public const float CornerDegrees = 60;
    public const float CornerSpan = 6;

    /// <summary>
    /// Control points (p0, c1, c2, p1, c1, c2, p2...) for a curve through <paramref name="input"/> with every sample
    /// within <paramref name="tolerance"/> DIPs. Smooth joins keep their tangents continuous.
    /// </summary>
    public static List<Vector2> Fit(IReadOnlyList<Vector2> input, float tolerance = 1.5f)
    {
        var pts = Smooth(Dedupe(input));
        if (pts.Count < 2) return pts.Count == 1 ? [pts[0], pts[0], pts[0], pts[0]] : [];
        var result = new List<Vector2> { pts[0] };
        var corners = Corners(pts);
        for (int c = 0; c + 1 < corners.Count; c++)
        {
            int first = corners[c], last = corners[c + 1];
            var t1 = LeftTangent(pts, first, last);
            var t2 = RightTangent(pts, first, last);
            FitCubic(pts, first, last, t1, t2, tolerance, result, 0);
        }
        return result;
    }

    /// <summary>The number of cubic pieces in a control-point list.</summary>
    public static int Pieces(IReadOnlyList<Vector2> controls) => Math.Max(0, (controls.Count - 1) / 3);

    /// <summary>Largest distance from any sample to the fitted curve.</summary>
    public static float MaxError(IReadOnlyList<Vector2> samples, IReadOnlyList<Vector2> controls)
    {
        var flat = ShapeGeometry.FlattenCurve(controls);
        var fit = new ShapeFit(ShapeKind.Polyline, flat);
        float max = 0;
        foreach (var p in samples) max = MathF.Max(max, Vector2.Distance(p, ShapeGeometry.Nearest(fit, p)));
        return max;
    }

    private static List<Vector2> Dedupe(IReadOnlyList<Vector2> input)
    {
        var list = new List<Vector2>(input.Count);
        foreach (var p in input)
            if (list.Count == 0 || Vector2.DistanceSquared(list[^1], p) > 0.25f) list.Add(p);
        return list;
    }

    /// <summary>A light 3-tap smoothing that keeps both ends where they are.</summary>
    private static List<Vector2> Smooth(List<Vector2> p)
    {
        if (p.Count < 5) return p;
        var s = new List<Vector2>(p.Count) { p[0] };
        for (int i = 1; i < p.Count - 1; i++) s.Add(p[i - 1] * 0.25f + p[i] * 0.5f + p[i + 1] * 0.25f);
        s.Add(p[^1]);
        return s;
    }

    /// <summary>Sample indices of the ends and of every sharp corner between them.</summary>
    private static List<int> Corners(List<Vector2> p)
    {
        var list = new List<int> { 0 };
        float limit = MathF.Cos(CornerDegrees * MathF.PI / 180);
        int i = 1;
        while (i < p.Count - 1)
        {
            int a = Back(p, i, CornerSpan), b = Ahead(p, i, CornerSpan);
            if (a == i || b == i) { i++; continue; }
            var d1 = Vector2.Normalize(p[i] - p[a]);
            var d2 = Vector2.Normalize(p[b] - p[i]);
            if (Vector2.Dot(d1, d2) < limit)
            {
                // The sharpest sample in the neighbourhood is the corner.
                int best = i; float bestDot = Vector2.Dot(d1, d2);
                for (int j = i + 1; j < b; j++)
                {
                    int ja = Back(p, j, CornerSpan), jb = Ahead(p, j, CornerSpan);
                    if (ja == j || jb == j) continue;
                    float dot = Vector2.Dot(Vector2.Normalize(p[j] - p[ja]), Vector2.Normalize(p[jb] - p[j]));
                    if (dot < bestDot) { bestDot = dot; best = j; }
                }
                if (best - list[^1] >= 2 && p.Count - 1 - best >= 2) list.Add(best);
                i = Math.Max(best + 1, b);
                continue;
            }
            i++;
        }
        list.Add(p.Count - 1);
        return list;
    }

    private static int Back(List<Vector2> p, int i, float span)
    {
        int j = i;
        while (j > 0 && Vector2.Distance(p[j], p[i]) < span) j--;
        return j;
    }

    private static int Ahead(List<Vector2> p, int i, float span)
    {
        int j = i;
        while (j < p.Count - 1 && Vector2.Distance(p[j], p[i]) < span) j++;
        return j;
    }

    private static Vector2 Dir(Vector2 v) => v.LengthSquared() < 1e-12f ? Vector2.UnitX : Vector2.Normalize(v);

    private static Vector2 LeftTangent(List<Vector2> p, int first, int last) => Dir(p[Math.Min(first + 2, last)] - p[first]);
    private static Vector2 RightTangent(List<Vector2> p, int first, int last) => Dir(p[Math.Max(last - 2, first)] - p[last]);

    private static void FitCubic(List<Vector2> p, int first, int last, Vector2 t1, Vector2 t2, float tol, List<Vector2> result, int depth)
    {
        int n = last - first + 1;
        if (n == 2)
        {
            float d = Vector2.Distance(p[first], p[last]) / 3;
            result.Add(p[first] + t1 * d);
            result.Add(p[last] + t2 * d);
            result.Add(p[last]);
            return;
        }
        var u = ChordParams(p, first, last);
        var bez = Generate(p, first, last, u, t1, t2);
        var (err, split) = MaxErr(p, first, last, bez, u);
        if (err < tol * tol) { Emit(bez, result); return; }

        if (err < 16 * tol * tol)
        {
            for (int k = 0; k < 6; k++)
            {
                u = Reparameterize(p, first, last, u, bez);
                bez = Generate(p, first, last, u, t1, t2);
                (err, split) = MaxErr(p, first, last, bez, u);
                if (err < tol * tol) { Emit(bez, result); return; }
            }
        }

        if (depth > 12) { Emit(bez, result); return; }
        split = Math.Clamp(split, first + 1, last - 1);
        var centre = Dir(p[split - 1] - p[split + 1]);
        FitCubic(p, first, split, t1, centre, tol, result, depth + 1);
        FitCubic(p, split, last, -centre, t2, tol, result, depth + 1);
    }

    private static void Emit(Vector2[] bez, List<Vector2> result)
    {
        result.Add(bez[1]);
        result.Add(bez[2]);
        result.Add(bez[3]);
    }

    private static float[] ChordParams(List<Vector2> p, int first, int last)
    {
        var u = new float[last - first + 1];
        for (int i = first + 1; i <= last; i++) u[i - first] = u[i - first - 1] + Vector2.Distance(p[i], p[i - 1]);
        float total = u[^1];
        if (total <= 0) return u;
        for (int i = 1; i < u.Length; i++) u[i] /= total;
        return u;
    }

    private static Vector2[] Generate(List<Vector2> p, int first, int last, float[] u, Vector2 t1, Vector2 t2)
    {
        var p0 = p[first]; var p3 = p[last];
        double c00 = 0, c01 = 0, c11 = 0, x0 = 0, x1 = 0;
        for (int i = 0; i < u.Length; i++)
        {
            float t = u[i], s = 1 - t;
            float b0 = s * s * s, b1 = 3 * t * s * s, b2 = 3 * t * t * s, b3 = t * t * t;
            var a1 = t1 * b1; var a2 = t2 * b2;
            c00 += Vector2.Dot(a1, a1); c01 += Vector2.Dot(a1, a2); c11 += Vector2.Dot(a2, a2);
            var tmp = p[first + i] - (p0 * (b0 + b1) + p3 * (b2 + b3));
            x0 += Vector2.Dot(a1, tmp); x1 += Vector2.Dot(a2, tmp);
        }
        double det = c00 * c11 - c01 * c01;
        double alpha1 = 0, alpha2 = 0;
        if (Math.Abs(det) > 1e-12)
        {
            alpha1 = (x0 * c11 - c01 * x1) / det;
            alpha2 = (c00 * x1 - c01 * x0) / det;
        }
        float seg = Vector2.Distance(p0, p3);
        float eps = 1e-6f * seg;
        if (alpha1 < eps || alpha2 < eps || double.IsNaN(alpha1) || double.IsNaN(alpha2))
            alpha1 = alpha2 = seg / 3; // Wu/Barsky heuristic
        return [p0, p0 + t1 * (float)alpha1, p3 + t2 * (float)alpha2, p3];
    }

    private static (float Err, int Split) MaxErr(List<Vector2> p, int first, int last, Vector2[] bez, float[] u)
    {
        float max = 0; int split = (first + last) / 2;
        for (int i = 1; i < u.Length - 1; i++)
        {
            float d = Vector2.DistanceSquared(ShapeGeometry.Bezier(bez[0], bez[1], bez[2], bez[3], u[i]), p[first + i]);
            if (d >= max) { max = d; split = first + i; }
        }
        return (max, split);
    }

    private static float[] Reparameterize(List<Vector2> p, int first, int last, float[] u, Vector2[] bez)
    {
        var r = new float[u.Length];
        for (int i = 0; i < u.Length; i++) r[i] = Newton(bez, p[first + i], u[i]);
        return r;
    }

    private static float Newton(Vector2[] q, Vector2 p, float u)
    {
        float s = 1 - u;
        var q1 = 3 * (s * s * (q[1] - q[0]) + 2 * s * u * (q[2] - q[1]) + u * u * (q[3] - q[2]));
        var q2 = 6 * (s * (q[2] - 2 * q[1] + q[0]) + u * (q[3] - 2 * q[2] + q[1]));
        var d = ShapeGeometry.Bezier(q[0], q[1], q[2], q[3], u) - p;
        float num = Vector2.Dot(d, q1);
        float den = Vector2.Dot(q1, q1) + Vector2.Dot(d, q2);
        if (MathF.Abs(den) < 1e-9f) return u;
        return Math.Clamp(u - num / den, 0, 1);
    }
}
