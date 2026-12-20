using System.Numerics;
using Squagle.Ink;

namespace Squagle.Precision;

/// <summary>
/// v0.17 part A: the pieces that make shaky strokes fit cleanly. Geometric (true distance) circle and ellipse fits,
/// so wobble averages out instead of pulling the shape; hook trimming at both ends; corners found where the pen
/// slowed down; and splitting one stroke into lines and arcs (slots, rounded rectangles, fillets).
/// </summary>
public static class StrokeFitting
{
    private static float Sq(float x) => x * x;

    // ------------------------------------------------------------------ geometric fits

    /// <summary>
    /// Circle that minimises the true distance from each point to the circle (Levenberg-Marquardt, started from the
    /// algebraic fit). The algebraic fit leans toward the side with more points; this one doesn't.
    /// </summary>
    public static (Vector2 Center, float Radius)? Circle(IReadOnlyList<Vector2> pts)
    {
        if (pts.Count < 3 || ShapeRecognizer.FitCircle(pts) is not { } start) return null;
        double cx = start.Center.X, cy = start.Center.Y, r = start.Radius, lambda = 1e-3;
        double Cost(double x, double y, double rr)
        {
            double s = 0;
            foreach (var p in pts) { double d = Math.Sqrt((p.X - x) * (p.X - x) + (p.Y - y) * (p.Y - y)) - rr; s += d * d; }
            return s;
        }
        double cost = Cost(cx, cy, r);
        for (int iter = 0; iter < 30; iter++)
        {
            var jtj = new double[3, 3];
            var jtr = new double[3];
            foreach (var p in pts)
            {
                double dx = p.X - cx, dy = p.Y - cy, d = Math.Sqrt(dx * dx + dy * dy);
                if (d < 1e-9) continue;
                double[] j = [-dx / d, -dy / d, -1];
                double res = d - r;
                for (int a = 0; a < 3; a++)
                {
                    jtr[a] += j[a] * res;
                    for (int b = 0; b < 3; b++) jtj[a, b] += j[a] * j[b];
                }
            }
            for (int a = 0; a < 3; a++) jtj[a, a] *= 1 + lambda;
            if (Solve(jtj, jtr.Select(v => -v).ToArray()) is not { } step) break;
            double nx = cx + step[0], ny = cy + step[1], nr = r + step[2];
            double next = Cost(nx, ny, nr);
            if (next < cost)
            {
                bool done = cost - next < 1e-6 * cost;
                (cx, cy, r, cost) = (nx, ny, nr, next);
                lambda = Math.Max(1e-7, lambda / 4);
                if (done) break;
            }
            else
            {
                lambda *= 8;
                if (lambda > 1e6) break;
            }
        }
        if (!double.IsFinite(r) || r <= 0) return start;
        return (new Vector2((float)cx, (float)cy), (float)r);
    }

    /// <summary>
    /// Refines an ellipse (centre, radii, rotation) to the least true-distance fit of a closed loop.
    /// The distance to the outline is the usual radial approximation, which is exact for circles.
    /// </summary>
    public static ShapeFit RefineEllipse(ShapeFit e, IReadOnlyList<Vector2> loop)
    {
        double[] x = [e.Center.X, e.Center.Y, e.RadiusX, e.RadiusY, e.Rotation];
        double Residual(double[] q, Vector2 p)
        {
            double c = Math.Cos(q[4]), s = Math.Sin(q[4]);
            double dx = p.X - q[0], dy = p.Y - q[1];
            double u = dx * c + dy * s, v = -dx * s + dy * c;
            double rho = Math.Sqrt(u * u / (q[2] * q[2]) + v * v / (q[3] * q[3]));
            if (rho < 1e-9) return -Math.Min(q[2], q[3]);
            return (rho - 1) * Math.Sqrt(u * u + v * v) / rho;
        }
        double Cost(double[] q) => q[2] < 2 || q[3] < 2 ? double.MaxValue : loop.Sum(p => { double r = Residual(q, p); return r * r; });
        double cost = Cost(x), lambda = 1e-3;
        for (int iter = 0; iter < 25; iter++)
        {
            var jtj = new double[5, 5];
            var jtr = new double[5];
            var j = new double[5];
            foreach (var p in loop)
            {
                double r0 = Residual(x, p);
                for (int k = 0; k < 5; k++)
                {
                    double h = k == 4 ? 1e-4 : 1e-3 * Math.Max(1, Math.Abs(x[k]));
                    var q = (double[])x.Clone();
                    q[k] += h;
                    j[k] = (Residual(q, p) - r0) / h;
                }
                for (int a = 0; a < 5; a++)
                {
                    jtr[a] += j[a] * r0;
                    for (int b = 0; b < 5; b++) jtj[a, b] += j[a] * j[b];
                }
            }
            for (int a = 0; a < 5; a++) jtj[a, a] = jtj[a, a] * (1 + lambda) + 1e-9;
            if (Solve(jtj, jtr.Select(v => -v).ToArray()) is not { } step) break;
            var next = x.Zip(step, (a, b) => a + b).ToArray();
            double nc = Cost(next);
            if (nc < cost)
            {
                bool done = cost - nc < 1e-6 * cost;
                (x, cost) = (next, nc);
                lambda = Math.Max(1e-7, lambda / 4);
                if (done) break;
            }
            else
            {
                lambda *= 8;
                if (lambda > 1e6) break;
            }
        }
        if (x.Any(v => !double.IsFinite(v))) return e;
        float a0 = (float)Math.Abs(x[2]), b0 = (float)Math.Abs(x[3]), rot = (float)x[4];
        // Keep RadiusX the longer axis, like the principal-axes fit.
        if (b0 > a0) { (a0, b0) = (b0, a0); rot += MathF.PI / 2; }
        rot = MathF.IEEERemainder(rot, MathF.PI);
        return e with { Center = new Vector2((float)x[0], (float)x[1]), RadiusX = a0, RadiusY = b0, Rotation = rot };
    }

    /// <summary>Average true distance from the points to an ellipse (radial approximation).</summary>
    public static float EllipseError(ShapeFit e, IReadOnlyList<Vector2> loop)
    {
        var rot = Matrix3x2.CreateRotation(-e.Rotation);
        float sum = 0;
        foreach (var p in loop)
        {
            var d = Vector2.Transform(p - e.Center, rot);
            float rho = MathF.Sqrt(Sq(d.X / e.RadiusX) + Sq(d.Y / e.RadiusY));
            sum += MathF.Abs(rho - 1) * d.Length() / MathF.Max(rho, 1e-6f);
        }
        return sum / loop.Count;
    }

    /// <summary>Gaussian elimination with partial pivoting; null when the system is singular.</summary>
    private static double[]? Solve(double[,] a, double[] b)
    {
        int n = b.Length;
        var m = (double[,])a.Clone();
        var y = (double[])b.Clone();
        for (int c = 0; c < n; c++)
        {
            int piv = c;
            for (int r = c + 1; r < n; r++) if (Math.Abs(m[r, c]) > Math.Abs(m[piv, c])) piv = r;
            if (Math.Abs(m[piv, c]) < 1e-12) return null;
            if (piv != c)
            {
                for (int k = 0; k < n; k++) (m[c, k], m[piv, k]) = (m[piv, k], m[c, k]);
                (y[c], y[piv]) = (y[piv], y[c]);
            }
            for (int r = c + 1; r < n; r++)
            {
                double f = m[r, c] / m[c, c];
                for (int k = c; k < n; k++) m[r, k] -= f * m[c, k];
                y[r] -= f * y[c];
            }
        }
        var x = new double[n];
        for (int r = n - 1; r >= 0; r--)
        {
            double s = y[r];
            for (int k = r + 1; k < n; k++) s -= m[r, k] * x[k];
            x[r] = s / m[r, r];
        }
        return x;
    }

    // ------------------------------------------------------------------ hooks

    /// <summary>
    /// Drops the little hook where the pen lands and the flick where it lifts: a short end piece (under 5% of the
    /// stroke's size) that turns sharply (over 70 degrees) from the rest. Longer end pieces are real (an arrow's barb).
    /// </summary>
    public static List<Vector2> TrimHooks(IReadOnlyList<Vector2> pts)
    {
        var list = pts.ToList();
        if (list.Count < 8) return list;
        var b = RectF.Bounds(list.ToArray());
        float diag = MathF.Sqrt(b.Width * b.Width + b.Height * b.Height);
        float limit = MathF.Max(3f, 0.05f * diag);
        list = TrimStart(list, limit);
        list.Reverse();
        list = TrimStart(list, limit);
        list.Reverse();
        return list;
    }

    private static List<Vector2> TrimStart(List<Vector2> pts, float limit)
    {
        // Walk in until the path is longer than the limit; the hook ends at the sharpest turn on the way.
        float along = 0;
        int bestAt = -1;
        float bestTurn = 0;
        for (int i = 1; i < pts.Count - 2 && along < limit; i++)
        {
            along += Vector2.Distance(pts[i - 1], pts[i]);
            var before = pts[i] - pts[0];
            // Direction of the path that follows: a little further than the hook itself, for stability.
            int j = i;
            float ahead = 0;
            while (j + 1 < pts.Count && ahead < limit) { ahead += Vector2.Distance(pts[j], pts[j + 1]); j++; }
            var after = pts[j] - pts[i];
            if (before.LengthSquared() < 1e-4f || after.LengthSquared() < 1e-4f) continue;
            float cos = Vector2.Dot(Vector2.Normalize(before), Vector2.Normalize(after));
            float turn = MathF.Acos(Math.Clamp(cos, -1, 1));
            if (turn > bestTurn) { bestTurn = turn; bestAt = i; }
        }
        if (bestAt <= 0 || bestTurn < 70 * MathF.PI / 180) return pts;
        // Keep enough of the stroke to fit.
        return pts.Count - bestAt >= 6 ? pts.Skip(bestAt).ToList() : pts;
    }

    // ------------------------------------------------------------------ speed

    /// <summary>
    /// Where the pen slowed right down: local speed minima under 45% of the stroke's median speed. People slow at
    /// a sharp corner and keep speed through a rounded one, so these tell the two apart. Empty without timing.
    /// </summary>
    public static List<Vector2> SlowPoints(IReadOnlyList<InkPoint> pts)
    {
        var result = new List<Vector2>();
        if (pts.Count < 9) return result;
        // Times are milliseconds in 16 bits; differences wrap.
        var t = new double[pts.Count];
        for (int i = 1; i < pts.Count; i++) t[i] = t[i - 1] + (ushort)(pts[i].TimeMs - pts[i - 1].TimeMs);
        if (t[^1] < 30) return result; // no timing recorded
        var speed = new double[pts.Count];
        for (int i = 0; i < pts.Count; i++)
        {
            int a = Math.Max(0, i - 2), b = Math.Min(pts.Count - 1, i + 2);
            double dt = t[b] - t[a];
            float dist = 0;
            for (int k = a + 1; k <= b; k++) dist += Vector2.Distance(pts[k - 1].Position, pts[k].Position);
            speed[i] = dt > 0 ? dist / dt : double.NaN;
        }
        var valid = speed.Where(double.IsFinite).OrderBy(v => v).ToList();
        if (valid.Count < 5) return result;
        double median = valid[valid.Count / 2];
        if (median <= 0) return result;
        // Not the first or last few points: the pen is always slow as it lands and lifts.
        for (int i = 3; i < pts.Count - 3; i++)
        {
            if (!double.IsFinite(speed[i]) || speed[i] > 0.45 * median) continue;
            bool minimum = true;
            for (int k = i - 3; k <= i + 3 && minimum; k++)
                if (k != i && double.IsFinite(speed[k]) && speed[k] < speed[i]) minimum = false;
            if (minimum && (result.Count == 0 || Vector2.Distance(result[^1], pts[i].Position) > 4)) result.Add(pts[i].Position);
        }
        return result;
    }

    /// <summary>Share of <paramref name="corners"/> that have a slow point near them (1 when there is no timing).</summary>
    public static float SharpShare(IReadOnlyList<Vector2> corners, IReadOnlyList<Vector2>? slow, float diag)
    {
        if (slow is null || corners.Count == 0) return 1;
        float near = MathF.Max(6, 0.07f * diag);
        return corners.Count(c => slow.Any(s => Vector2.Distance(s, c) < near)) / (float)corners.Count;
    }

    // ------------------------------------------------------------------ lines and arcs

    private readonly record struct Piece(int From, int To, bool IsArc);

    /// <summary>
    /// One stroke as lines and arcs (a slot, a rounded rectangle, a fillet), joined end to end, as a curve whose
    /// pieces are exact lines and circular arcs. Null unless it mixes both and follows the stroke closely.
    /// Closed loops come back with the last anchor on the first.
    /// </summary>
    public static (ShapeFit Fit, float Error, int Lines, int Arcs)? LinesAndArcs(List<Vector2> pts, float diag, bool closed, IReadOnlyList<Vector2>? slow = null)
    {
        // Fine enough that a small corner fillet has points of its own.
        var p = ShapeRecognizer.Resample(pts, closed ? 144 : 112);
        if (closed)
        {
            // Open the loop in the middle of a straight stretch.
            int seam = SeamIndex(p);
            p = p.Skip(seam).Concat(p.Take(seam)).ToList();
            p.Add(p[0]);
        }
        int n = p.Count;
        if (n < 12) return null;

        // Dynamic programming over break points: each piece costs its squared fit error plus a fixed price, so a
        // new piece has to earn its place. A break next to a slow point is cheaper.
        float price = Sq(0.01f * diag) * 10;
        var slowAt = new bool[n];
        if (slow is not null)
            for (int i = 0; i < n; i++) slowAt[i] = slow.Any(s => Vector2.Distance(s, p[i]) < MathF.Max(5, 0.05f * diag));
        const int MinPoints = 4;
        // Two states per break point: the piece that ends there is a line (0) or an arc (1). Two arcs never touch:
        // a corner is one arc, and a stretch that wants two arcs in a row is a curve, not lines and arcs.
        var best = new float[n, 2];
        var from = new int[n, 2];
        var fromState = new int[n, 2];
        for (int i = 0; i < n; i++) { best[i, 0] = float.MaxValue; best[i, 1] = float.MaxValue; }
        best[0, 0] = 0;
        best[0, 1] = 0;
        for (int j = MinPoints - 1; j < n; j++)
        {
            for (int i = 0; i <= j - (MinPoints - 1); i++)
            {
                if (best[i, 0] == float.MaxValue && best[i, 1] == float.MaxValue) continue;
                var (lineCost, arcCost) = PieceCosts(p, i, j);
                float add = slowAt[j] || j == n - 1 ? price * 0.6f : price;
                for (int st = 0; st < 2; st++)
                {
                    if (best[i, st] == float.MaxValue) continue;
                    if (lineCost < float.MaxValue && best[i, st] + lineCost + add < best[j, 0])
                    { best[j, 0] = best[i, st] + lineCost + add; from[j, 0] = i; fromState[j, 0] = st; }
                    if (st == 0 && arcCost < float.MaxValue && best[i, st] + arcCost * 1.4f + add < best[j, 1])
                    { best[j, 1] = best[i, st] + arcCost * 1.4f + add; from[j, 1] = i; fromState[j, 1] = st; }
                }
            }
        }
        int state = best[n - 1, 0] <= best[n - 1, 1] ? 0 : 1;
        if (best[n - 1, state] == float.MaxValue) return null;
        var pieces = new List<Piece>();
        for (int j = n - 1; j > 0;)
        {
            int i = from[j, state];
            pieces.Add(new Piece(i, j, state == 1));
            state = fromState[j, state];
            j = i;
        }
        pieces.Reverse();
        ShapeRecognizer.Debug?.Invoke("raw: " + string.Join(" ", pieces.Select(x => (x.IsArc ? "A" : "L") + (x.To - x.From) + ":" + PieceCost(p, x.From, x.To).Cost.ToString("0"))) + $" price {price:0}");
        pieces = MergeNeighbours(p, pieces);
        ShapeRecognizer.Debug?.Invoke("pieces: " + string.Join(" ", pieces.Select(x => (x.IsArc ? "A" : "L") + (x.To - x.From))));
        int arcs = pieces.Count(x => x.IsArc), lines = pieces.Count - arcs;
        if (arcs == 0 || lines == 0 || pieces.Count > 10) return null;
        if (!closed && pieces.Count > 5) return null;

        var fit = Build(p, pieces, closed, diag);
        if (fit is null) return null;
        var outline = ShapeGeometry.FlattenCurve(fit.Vertices);
        float error = pts.Average(q => MathF.Sqrt(DistanceToPolyline(q, outline)));
        return (fit, error, lines, arcs);
    }

    /// <summary>
    /// Where to open a closed loop: the middle of its straightest stretch, so the seam never cuts through a fillet
    /// or a corner. A seam in the middle of a side only adds a join along a straight line.
    /// </summary>
    private static int SeamIndex(List<Vector2> loop)
    {
        int m = loop.Count, k = Math.Max(2, m / 24);
        int seam = 0;
        float least = float.MaxValue;
        for (int i = 0; i < m; i++)
        {
            float turn = 0;
            for (int w = -k; w < k; w++)
            {
                var a = loop[(i + w + m) % m] - loop[(i + w - 1 + m) % m];
                var b = loop[(i + w + 1 + m) % m] - loop[(i + w + m) % m];
                if (a.LengthSquared() < 1e-6f || b.LengthSquared() < 1e-6f) continue;
                turn += MathF.Abs(MathF.Atan2(a.X * b.Y - a.Y * b.X, Vector2.Dot(a, b)));
            }
            if (turn < least) { least = turn; seam = i; }
        }
        return seam;
    }

    /// <summary>Squared fit error of points i..j as a straight line and as a circular arc (MaxValue when it can't be one).</summary>
    private static (float Line, float Arc) PieceCosts(List<Vector2> p, int i, int j)
    {
        var seg = p.GetRange(i, j - i + 1);
        // Straight: total least squares line.
        var c = new Vector2(seg.Average(q => q.X), seg.Average(q => q.Y));
        float sxx = 0, syy = 0, sxy = 0;
        foreach (var q in seg) { var d = q - c; sxx += d.X * d.X; syy += d.Y * d.Y; sxy += d.X * d.Y; }
        float tr = sxx + syy, det = sxx * syy - sxy * sxy;
        float small = tr / 2 - MathF.Sqrt(MathF.Max(0, tr * tr / 4 - det));
        float lineCost = MathF.Max(0, small);
        // Lines must run the whole way: no doubling back within one piece.
        if (Vector2.Distance(seg[0], seg[^1]) < 0.5f * PathLength(seg)) lineCost = float.MaxValue;

        float arcCost = float.MaxValue;
        if (seg.Count >= 6 && ShapeRecognizer.FitCircle(seg) is { } circle && circle.Radius > 2)
        {
            float sweep = MathF.Abs(SweepAround(seg, circle.Center));
            // An arc turns at least 40 degrees (flatter is a line, or a line and a corner) and less than a full turn.
            if (sweep > 40 * MathF.PI / 180 && sweep < 1.9f * MathF.PI)
                arcCost = seg.Sum(q => Sq(Vector2.Distance(q, circle.Center) - circle.Radius));
        }
        return (lineCost, arcCost);
    }

    /// <summary>The cheaper of a line and an arc; an arc has more freedom, so it must be clearly better.</summary>
    private static (float Cost, bool IsArc) PieceCost(List<Vector2> p, int i, int j)
    {
        var (line, arc) = PieceCosts(p, i, j);
        return arc * 1.4f < line ? (arc, true) : (line, false);
    }

    /// <summary>Two neighbouring lines along the same direction, or two arcs on the same circle, become one.</summary>
    private static List<Piece> MergeNeighbours(List<Vector2> p, List<Piece> pieces)
    {
        bool changed = true;
        while (changed && pieces.Count > 1)
        {
            changed = false;
            for (int k = 0; k + 1 < pieces.Count; k++)
            {
                var (a, b) = (pieces[k], pieces[k + 1]);
                if (a.IsArc != b.IsArc) continue;
                var joined = new Piece(a.From, b.To, a.IsArc);
                var (cost, isArc) = PieceCost(p, joined.From, joined.To);
                var (ca, _) = PieceCost(p, a.From, a.To);
                var (cb, _) = PieceCost(p, b.From, b.To);
                if (isArc == a.IsArc && cost < (ca + cb) * 1.6f + 2)
                {
                    pieces[k] = joined;
                    pieces.RemoveAt(k + 1);
                    changed = true;
                    break;
                }
            }
        }
        return pieces;
    }

    /// <summary>An arc in the outline: centre, radius, where it starts and how far it turns.</summary>
    private readonly record struct ArcPart(Vector2 Center, float Radius, Vector2 From, Vector2 To, float Sweep);

    /// <summary>
    /// The clean outline. Every line is a least-squares line through its stretch of the stroke. An arc between two
    /// lines is a true fillet: tangent to both, with the radius that best follows the stroke (two parallel lines get
    /// a half circle, as in a slot). Two lines meet where they cross. Any other arc runs through its two ends.
    /// Null when an arc is too small or shallow to be meant (a wobble at a sharp corner) or a line too short.
    /// </summary>
    private static ShapeFit? Build(List<Vector2> p, List<Piece> pieces, bool closed, float diag)
    {
        int m = pieces.Count;
        List<Vector2> Seg(int k) => p.GetRange(pieces[k].From, pieces[k].To - pieces[k].From + 1);
        int Prev(int k) => closed ? (k - 1 + m) % m : k - 1;
        int Next(int k) => closed ? (k + 1) % m : k + 1;
        bool IsLine(int k) => k >= 0 && k < m && !pieces[k].IsArc;

        // Lines, each with its direction of travel.
        var lines = new (Vector2 A, Vector2 Dir)?[m];
        for (int k = 0; k < m; k++)
        {
            if (pieces[k].IsArc) continue;
            var seg = Seg(k);
            var l = FitLine(seg);
            if (Vector2.Dot(l.Dir, seg[^1] - seg[0]) < 0) l = (l.A, -l.Dir);
            lines[k] = l;
        }

        // Two lines in a row make a real corner (25 degrees or more); a gentler bend is a curve, not lines and arcs.
        for (int k = 0; k < m; k++)
        {
            int nk = Next(k);
            if (lines[k] is not { } l1 || nk >= m || nk == k || lines[nk] is not { } l2) continue;
            if (closed && k == m - 1 && nk == 0) continue; // the seam splits one side
            if (Vector2.Dot(l1.Dir, l2.Dir) > MathF.Cos(25 * MathF.PI / 180)) { Debugging("gentle corner"); return null; }
        }

        // Fillets between two lines.
        var arcs = new ArcPart?[m];
        for (int k = 0; k < m; k++)
        {
            if (!pieces[k].IsArc || !IsLine(Prev(k)) || !IsLine(Next(k)) || Prev(k) == Next(k)) continue;
            var pts = Seg(k);
            arcs[k] = Fillet(lines[Prev(k)]!.Value, lines[Next(k)]!.Value, pts, Seg(Prev(k)), Seg(Next(k)));
            if (arcs[k] is null) return null;
        }

        // Line ends: a crossing with the next line, a fillet's tangent point, or the stroke's point projected on.
        var lineFrom = new Vector2[m];
        var lineTo = new Vector2[m];
        for (int k = 0; k < m; k++)
        {
            if (lines[k] is not { } l) continue;
            int pk = Prev(k), nk = Next(k);
            lineFrom[k] = pk >= 0 && arcs[pk] is { } pa ? pa.To
                : IsLine(pk) && pk != k && Intersect(lines[pk]!.Value, l) is { } x1 ? x1
                : Project(p[pieces[k].From], l);
            lineTo[k] = nk < m && nk >= 0 && arcs[nk] is { } na ? na.From
                : IsLine(nk) && nk != k && Intersect(l, lines[nk]!.Value) is { } x2 ? x2
                : Project(p[pieces[k].To], l);
            if (Vector2.Dot(lineTo[k] - lineFrom[k], l.Dir) <= 0)
            {
                Debugging($"reversed line {k}");
                return null;
            }
        }
        // Lines are real sides: at least 8% of the size open, 15% closed (a circle's wobble makes only short ones).
        // The seam of a closed loop splits one side in two, so those two count together.
        for (int k = 0; k < m; k++)
        {
            if (lines[k] is null) continue;
            float len = Vector2.Distance(lineFrom[k], lineTo[k]);
            if (closed && m > 2 && (k == 0 || k == m - 1) && lines[0] is not null && lines[m - 1] is not null)
                len = Vector2.Distance(lineFrom[0], lineTo[0]) + Vector2.Distance(lineFrom[m - 1], lineTo[m - 1]);
            if (len < (closed ? 0.15f : 0.08f) * diag)
            {
                Debugging($"short line {k}: {len / diag:0.00}");
                return null;
            }
        }

        // Free arcs (next to another arc, or at an open end) run between their neighbours' ends.
        for (int k = 0; k < m; k++)
        {
            if (!pieces[k].IsArc || arcs[k] is not null) continue;
            int pk = Prev(k), nk = Next(k);
            var a = pk < 0 ? p[pieces[k].From] : IsLine(pk) ? lineTo[pk] : arcs[pk]?.To ?? p[pieces[k].From];
            var b = nk >= m || nk < 0 ? p[pieces[k].To] : IsLine(nk) ? lineFrom[nk] : p[pieces[k].To];
            // At an open end next to one line, the arc leaves that line smoothly (tangent) and ends where the pen did.
            if (IsLine(pk) && (nk >= m || nk < 0) && TangentArc(a, lines[pk]!.Value.Dir, b, leaving: true) is { } t1) { arcs[k] = t1; continue; }
            if (IsLine(nk) && pk < 0 && TangentArc(b, lines[nk]!.Value.Dir, a, leaving: false) is { } t2) { arcs[k] = t2; continue; }
            if (ArcThrough(a, b, Seg(k)) is not { } arc) return null;
            arcs[k] = new ArcPart(arc.Center, arc.Radius, a, b, arc.Sweep);
        }

        foreach (var arc in arcs)
            if (arc is { } x && (MathF.Abs(x.Sweep) < 40 * MathF.PI / 180 || x.Radius < 0.045f * diag))
            {
                Debugging($"small arc {x.Sweep * 57.3f:0} r {x.Radius / diag:0.000}");
                return null;
            }

        var v = new List<Vector2>();
        for (int k = 0; k < m; k++)
        {
            var (from, to) = arcs[k] is { } arc ? (arc.From, arc.To) : (lineFrom[k], lineTo[k]);
            if (v.Count == 0) v.Add(from);
            else v[^1] = Vector2.Lerp(v[^1], from, 0.5f); // neighbours meet at the same point
            if (arcs[k] is { } c)
            {
                AppendArc(v, c.Center, c.Radius, v[^1], c.Sweep);
                v[^1] = to;
            }
            else
            {
                var start = v[^1];
                v.Add(Vector2.Lerp(start, to, 1f / 3));
                v.Add(Vector2.Lerp(start, to, 2f / 3));
                v.Add(to);
            }
        }
        if (closed) { var seam = Vector2.Lerp(v[^1], v[0], 0.5f); v[0] = seam; v[^1] = seam; }
        return new ShapeFit(ShapeKind.Curve, v);
    }

    /// <summary>
    /// The circle that touches a line at <paramref name="t"/> (travel direction <paramref name="d"/>) and passes
    /// through <paramref name="e"/>. Leaving: the arc starts at t and ends at e; otherwise it starts at e and ends at t.
    /// </summary>
    private static ArcPart? TangentArc(Vector2 t, Vector2 d, Vector2 e, bool leaving)
    {
        var n = new Vector2(-d.Y, d.X);
        var te = t - e;
        float den = 2 * Vector2.Dot(n, te);
        if (MathF.Abs(den) < 1e-4f) return null; // e lies straight ahead: no arc
        float off = -te.LengthSquared() / den;
        var c = t + n * off;
        float r = MathF.Abs(off);
        var rt = t - c;
        float sign = MathF.Sign(rt.X * d.Y - rt.Y * d.X); // the turning direction that keeps the tangent along d
        var re = e - c;
        float ang = MathF.Atan2(leaving ? rt.X * re.Y - rt.Y * re.X : re.X * rt.Y - re.Y * rt.X, leaving ? Vector2.Dot(rt, re) : Vector2.Dot(re, rt));
        if (ang * sign < 0) ang += sign * MathF.Tau;
        return leaving ? new ArcPart(c, r, t, e, ang) : new ArcPart(c, r, e, t, ang);
    }

    private static void Debugging(string text) => ShapeRecognizer.Debug?.Invoke(text);

    /// <summary>
    /// The fillet between two lines (in travel order) that best follows <paramref name="pts"/>: tangent to both,
    /// radius found by golden-section search. Parallel lines running opposite ways get a half circle.
    /// </summary>
    private static ArcPart? Fillet((Vector2 A, Vector2 Dir) l1, (Vector2 A, Vector2 Dir) l2, List<Vector2> pts, List<Vector2> seg1, List<Vector2> seg2)
    {
        float cross = l1.Dir.X * l2.Dir.Y - l1.Dir.Y * l2.Dir.X;
        float dot = Vector2.Dot(l1.Dir, l2.Dir);
        if (MathF.Abs(cross) < 0.17f)
        {
            if (dot > 0) return null; // same direction: not a turn
            // Half circle: centre midway between the lines, as far along as the stroke reaches.
            var n = new Vector2(-l1.Dir.Y, l1.Dir.X);
            float off1 = Vector2.Dot(l1.A, n), off2 = Vector2.Dot(l2.A, n);
            float r = MathF.Abs(off2 - off1) / 2;
            if (r < 1) return null;
            float reach = pts.Max(q => Vector2.Dot(q, l1.Dir));
            float along = reach - r;
            var c = n * ((off1 + off2) / 2) + l1.Dir * (along - Vector2.Dot(n * ((off1 + off2) / 2), l1.Dir));
            var from = Project(c, l1);
            var to = Project(c, l2);
            float sweep = MathF.PI * MathF.Sign((from - c).X * l1.Dir.Y - (from - c).Y * l1.Dir.X);
            return new ArcPart(c, r, from, to, sweep);
        }
        if (Intersect(l1, l2) is not { } x) return null;
        var uP = -l1.Dir; // from the corner back along the first line
        var uN = l2.Dir;  // from the corner on along the second
        float half = MathF.Acos(Math.Clamp(Vector2.Dot(uP, uN), -1, 1)) / 2;
        if (half < 0.05f) return null;
        var bis = Vector2.Normalize(uP + uN);
        // The tangent points must stay on the drawn lines.
        float room = MathF.Min(seg1.Max(q => Vector2.Dot(q - x, uP)), seg2.Max(q => Vector2.Dot(q - x, uN)));
        float maxR = MathF.Max(1, room * MathF.Tan(half));
        ArcPart Make(float r)
        {
            float t = r / MathF.Tan(half);
            var c = x + bis * (r / MathF.Sin(half));
            var from = x + uP * t;
            var to = x + uN * t;
            float sweep = (MathF.PI - 2 * half) * MathF.Sign((from - c).X * l1.Dir.Y - (from - c).Y * l1.Dir.X);
            return new ArcPart(c, r, from, to, sweep);
        }
        float Cost(float r)
        {
            var f = Make(r);
            float sum = 0;
            foreach (var q in pts)
            {
                // Distance to the corner made of: line in, arc, line out.
                float d = MathF.Min(MathF.Sqrt(InkGeometry.DistanceSquaredToSegment(q, f.From + uP * 1e4f, f.From)),
                                    MathF.Sqrt(InkGeometry.DistanceSquaredToSegment(q, f.To, f.To + uN * 1e4f)));
                var rel = q - f.Center;
                // On the arc's side of both tangent points: distance to the circle.
                if (Vector2.Dot(q - f.From, -uP) >= 0 && Vector2.Dot(q - f.To, -uN) >= 0) d = MathF.Min(d, MathF.Abs(rel.Length() - r));
                sum += d * d;
            }
            return sum;
        }
        float lo = 0.5f, hi = maxR;
        for (int i = 0; i < 50; i++)
        {
            float m1 = lo + (hi - lo) * 0.382f, m2 = lo + (hi - lo) * 0.618f;
            if (Cost(m1) < Cost(m2)) hi = m2; else lo = m1;
        }
        return Make((lo + hi) / 2);
    }

    /// <summary>Direction of travel along a circle at <paramref name="at"/>, for an arc turning by <paramref name="sweep"/>.</summary>
    private static Vector2 ArcTangent(Vector2 c, Vector2 at, float sweep)
    {
        var r = at - c;
        var t = new Vector2(-r.Y, r.X);
        return sweep < 0 ? -t : t;
    }

    private static bool Tangent(Vector2 a, Vector2 b) =>
        a.LengthSquared() > 1e-6f && b.LengthSquared() > 1e-6f && Vector2.Dot(Vector2.Normalize(a), Vector2.Normalize(b)) > MathF.Cos(30 * MathF.PI / 180);

    private static (Vector2 A, Vector2 Dir) FitLine(List<Vector2> seg)
    {
        var c = new Vector2(seg.Average(q => q.X), seg.Average(q => q.Y));
        float sxx = 0, syy = 0, sxy = 0;
        foreach (var q in seg) { var d = q - c; sxx += d.X * d.X; syy += d.Y * d.Y; sxy += d.X * d.Y; }
        float angle = 0.5f * MathF.Atan2(2 * sxy, sxx - syy);
        return (c, new Vector2(MathF.Cos(angle), MathF.Sin(angle)));
    }

    private static Vector2 Project(Vector2 q, (Vector2 A, Vector2 Dir) l) => l.A + l.Dir * Vector2.Dot(q - l.A, l.Dir);

    private static Vector2? Intersect((Vector2 A, Vector2 Dir) l1, (Vector2 A, Vector2 Dir) l2)
    {
        float den = l1.Dir.X * l2.Dir.Y - l1.Dir.Y * l2.Dir.X;
        if (MathF.Abs(den) < 0.17f) return null; // under ~10 degrees apart: no clean corner
        var d = l2.A - l1.A;
        float t = (d.X * l2.Dir.Y - d.Y * l2.Dir.X) / den;
        return l1.A + l1.Dir * t;
    }

    /// <summary>The circle through <paramref name="a"/> and <paramref name="b"/> that best follows the points between.</summary>
    private static (Vector2 Center, float Radius, float Sweep)? ArcThrough(Vector2 a, Vector2 b, List<Vector2> seg)
    {
        float half = Vector2.Distance(a, b) / 2;
        if (half < 0.5f) return null;
        var mid = (a + b) / 2;
        var dir = Vector2.Normalize(b - a);
        var normal = new Vector2(-dir.Y, dir.X);
        float Cost(float t)
        {
            var c = mid + normal * t;
            float r = Vector2.Distance(c, a);
            return seg.Sum(q => Sq(Vector2.Distance(q, c) - r));
        }
        // Coarse search over the centre's offset along the bisector (as an angle, so far-away centres are reachable),
        // then golden-section refinement around the best.
        float bestTheta = 0, bestCost = float.MaxValue;
        for (int i = -59; i <= 59; i++)
        {
            float th = i / 60f * (MathF.PI / 2);
            float c = Cost(half * MathF.Tan(th));
            if (c < bestCost) { bestCost = c; bestTheta = th; }
        }
        float lo = bestTheta - MathF.PI / 120, hi = bestTheta + MathF.PI / 120;
        for (int i = 0; i < 40; i++)
        {
            float m1 = lo + (hi - lo) * 0.382f, m2 = lo + (hi - lo) * 0.618f;
            if (Cost(half * MathF.Tan(m1)) < Cost(half * MathF.Tan(m2))) hi = m2; else lo = m1;
        }
        float tBest = half * MathF.Tan((lo + hi) / 2);
        var center = mid + normal * tBest;
        float radius = Vector2.Distance(center, a);
        float pathSweep = SweepAround(seg, center);
        var da = a - center; var db = b - center;
        float s = MathF.Atan2(da.X * db.Y - da.Y * db.X, Vector2.Dot(da, db));
        if (MathF.Sign(s) != MathF.Sign(pathSweep) && MathF.Abs(pathSweep) > 0.1f) s += MathF.Sign(pathSweep) * MathF.Tau;
        return (center, radius, s);
    }

    /// <summary>Appends a circular arc from <paramref name="start"/> around <paramref name="c"/> as cubic pieces of at most 90 degrees.</summary>
    private static void AppendArc(List<Vector2> v, Vector2 c, float r, Vector2 start, float sweep)
    {
        float a0 = MathF.Atan2(start.Y - c.Y, start.X - c.X);
        int n = Math.Max(1, (int)MathF.Ceiling(MathF.Abs(sweep) / (MathF.PI / 2) - 1e-4f));
        float step = sweep / n;
        float k = 4f / 3 * MathF.Tan(step / 4);
        Vector2 At(float t) => c + new Vector2(MathF.Cos(t), MathF.Sin(t)) * r;
        Vector2 Tan(float t) => new Vector2(-MathF.Sin(t), MathF.Cos(t)) * r;
        for (int i = 0; i < n; i++)
        {
            float a = a0 + step * i, b = a + step;
            v.Add(At(a) + Tan(a) * k);
            v.Add(At(b) - Tan(b) * k);
            v.Add(At(b));
        }
    }

    private static float PieceLength(List<Vector2> p, Piece piece) => PathLength(p.GetRange(piece.From, piece.To - piece.From + 1));

    private static float PathLength(IReadOnlyList<Vector2> pts)
    {
        float l = 0;
        for (int i = 1; i < pts.Count; i++) l += Vector2.Distance(pts[i - 1], pts[i]);
        return l;
    }

    private static float SweepAround(IReadOnlyList<Vector2> pts, Vector2 c)
    {
        float total = 0;
        for (int i = 1; i < pts.Count; i++)
        {
            var a = pts[i - 1] - c; var b = pts[i] - c;
            total += MathF.Atan2(a.X * b.Y - a.Y * b.X, Vector2.Dot(a, b));
        }
        return total;
    }

    private static float DistanceToPolyline(Vector2 q, List<Vector2> line)
    {
        float best = float.MaxValue;
        for (int i = 1; i < line.Count; i++) best = MathF.Min(best, InkGeometry.DistanceSquaredToSegment(q, line[i - 1], line[i]));
        return best;
    }
}
