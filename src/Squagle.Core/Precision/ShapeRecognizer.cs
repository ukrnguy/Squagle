using System.Numerics;
using Squagle.Ink;
using Squagle.Pages;

namespace Squagle.Precision;

/// <summary>Curve (added in v0.13) is a smooth open path of cubic Bezier pieces; its vertices are the control
/// points, anchor first: p0, c1, c2, p1, c1, c2, p2... (3n + 1 points for n pieces).</summary>
public enum ShapeKind { Line, Polyline, Arc, Triangle, Rectangle, Polygon, Circle, Ellipse, Arrow, Curve }

/// <summary>
/// A clean shape fitted to a rough stroke. Lines, polylines and polygons use <see cref="Vertices"/>
/// (polygons without repeating the first vertex); circles, ellipses and arcs use the centre and radii.
/// </summary>
public sealed record ShapeFit(ShapeKind Kind, IReadOnlyList<Vector2> Vertices, Vector2 Center = default,
    float RadiusX = 0, float RadiusY = 0, float Rotation = 0, float StartAngle = 0, float Sweep = 0,
    IReadOnlyList<IReadOnlyList<Vector2>>? Holes = null)
{
    public bool IsClosed => Kind is ShapeKind.Triangle or ShapeKind.Rectangle or ShapeKind.Polygon or ShapeKind.Circle or ShapeKind.Ellipse
        || Kind == ShapeKind.Curve && Vertices.Count > 4 && Vector2.DistanceSquared(Vertices[0], Vertices[^1]) < 1e-4f;

    /// <summary>The outline as points to draw.</summary>
    public List<Vector2> Outline()
    {
        switch (Kind)
        {
            case ShapeKind.Line:
            case ShapeKind.Polyline:
                return Vertices.ToList();
            case ShapeKind.Triangle:
            case ShapeKind.Rectangle:
            case ShapeKind.Polygon:
                return Vertices.Append(Vertices[0]).ToList();
            case ShapeKind.Circle:
            case ShapeKind.Ellipse:
                return Ellipse(0, MathF.Tau, 96);
            case ShapeKind.Arc:
                return Ellipse(StartAngle, Sweep, Math.Max(12, (int)(MathF.Abs(Sweep) / MathF.Tau * 96)));
            case ShapeKind.Curve:
                return ShapeGeometry.FlattenCurve(Vertices);
            case ShapeKind.Arrow:
            {
                // Shaft, then both sides of the head drawn from the tip: one continuous path.
                var (tail, tip) = (Vertices[0], Vertices[1]);
                var (left, right) = ArrowHead(tail, tip);
                return [tail, tip, left, tip, right];
            }
            default:
                return Vertices.ToList();
        }
    }

    public static (Vector2 Left, Vector2 Right) ArrowHead(Vector2 tail, Vector2 tip)
    {
        float len = Vector2.Distance(tail, tip);
        if (len < 1e-3f) return (tip, tip);
        var back = Vector2.Normalize(tail - tip);
        float head = Math.Clamp(len * 0.22f, 9, 26);
        var l = Vector2.Transform(back, Matrix3x2.CreateRotation(0.45f)) * head;
        var r = Vector2.Transform(back, Matrix3x2.CreateRotation(-0.45f)) * head;
        return (tip + l, tip + r);
    }

    private List<Vector2> Ellipse(float start, float sweep, int segments)
    {
        var pts = new List<Vector2>(segments + 1);
        var rot = Matrix3x2.CreateRotation(Rotation);
        for (int i = 0; i <= segments; i++)
        {
            float t = start + sweep * i / segments;
            pts.Add(Center + Vector2.Transform(new Vector2(MathF.Cos(t) * RadiusX, MathF.Sin(t) * RadiusY), rot));
        }
        return pts;
    }
}

/// <summary>
/// Hold-to-snap: when the pen pauses at the end of a stroke, the stroke is matched against simple shapes.
/// Nothing is snapped unless one shape fits well, so handwriting never turns into shapes by accident.
/// </summary>
public static class ShapeRecognizer
{
    private const int Samples = 64;

    /// <summary>Tests: explains each closed-shape decision.</summary>
    internal static Action<string>? Debug;

    /// <summary>With pen timing: corners where the pen slowed down count as sharp, the rest as rounded.</summary>
    public static ShapeFit? Recognize(IReadOnlyList<InkPoint> input) =>
        Recognize(input.Select(p => p.Position).ToList(), StrokeFitting.SlowPoints(input));

    public static ShapeFit? Recognize(IReadOnlyList<Vector2> input, IReadOnlyList<Vector2>? slow = null)
    {
        // v0.17: the hook where the pen lands and the flick where it lifts are not part of the shape.
        var pts = StrokeFitting.TrimHooks(Dedupe(input));
        if (pts.Count < 2) return null;
        var bounds = RectF.Bounds(pts.ToArray());
        float diag = MathF.Sqrt(bounds.Width * bounds.Width + bounds.Height * bounds.Height);
        if (diag < 10) return null;
        float length = PathLength(pts);
        var rs = Resample(pts, Samples);

        // Closed when the pen comes back near where it started, even with a gap or an overshoot:
        // cut the loop at its closest return to the start.
        if (length > 1.6f * diag && ClosestReturn(rs, diag) is { } cut)
        {
            var loop = Resample(rs.Take(cut + 1).ToList(), Samples);
            if (RecognizeClosed(loop, diag, slow) is { } closedFit) return Regularize(closedFit);
        }
        return RecognizeOpen(rs, diag, slow) is { } open ? Regularize(open) : null;
    }

    /// <summary>Index where the path returns closest to its start after most of its length, if close enough.</summary>
    private static int? ClosestReturn(List<Vector2> pts, float diag)
    {
        int best = -1;
        float bestD = float.MaxValue;
        for (int i = pts.Count * 55 / 100; i < pts.Count; i++)
        {
            float d = Vector2.Distance(pts[i], pts[0]);
            if (d < bestD) { bestD = d; best = i; }
        }
        return best > 0 && bestD < MathF.Max(12, 0.22f * diag) ? best : null;
    }

    private static ShapeFit? RecognizeOpen(List<Vector2> pts, float diag, IReadOnlyList<Vector2>? slow = null)
    {
        var a = pts[0];
        var b = pts[^1];
        float chord = Vector2.Distance(a, b);
        float maxDev = pts.Max(p => MathF.Sqrt(DistSqToLine(p, a, b)));
        if (chord > 10 && maxDev < MathF.Max(3.5f, 0.05f * chord))
            return new ShapeFit(ShapeKind.Line, [a, b]);

        // Circular arcs; one going nearly all the way round is a circle drawn a little short.
        if (StrokeFitting.Circle(pts) is { } c && c.Radius < 4 * diag)
        {
            float rms = MathF.Sqrt(pts.Average(p => Sq(Vector2.Distance(p, c.Center) - c.Radius)));
            float sweep = Sweep(pts, c.Center);
            if (rms < 0.06f * c.Radius && MathF.Abs(sweep) >= MathF.Tau * 0.83f)
                return RecognizeClosed(pts, diag, mixedOutline: false) is { Kind: ShapeKind.Circle or ShapeKind.Ellipse } round ? round : null;
            if (rms < 0.05f * c.Radius && MathF.Abs(sweep) > MathF.PI / 6)
            {
                var d = a - c.Center;
                return new ShapeFit(ShapeKind.Arc, [], c.Center, c.Radius, c.Radius, 0, MathF.Atan2(d.Y, d.X), sweep);
            }
        }

        // Arrows: the head is small, so look for it with a fine tolerance.
        foreach (float f in new[] { 0.02f, 0.03f, 0.045f })
        {
            var fine = DropFlatCorners(Simplify(pts, MathF.Max(2.5f, f * diag)));
            if (Arrow(fine) is { } arrow) return arrow;
        }

        var corners = BestCorners(pts, diag, closed: false, out float error);
        var curve = FitCurve(pts, diag);
        // Inner corners where the pen kept its speed are rounded: that is a fillet, not a polyline.
        bool rounded = corners is { Count: >= 3 } && StrokeFitting.SharpShare(corners.Skip(1).SkipLast(1).ToList(), slow, diag) < 0.5f;
        if (corners is not null && corners.Count is >= 3 and <= 6 && error < 0.022f * diag && !LooksCurved(pts, corners, diag) && !rounded)
        {
            // A few straight pieces, unless a curve with no corners at all follows the stroke just as well.
            if (curve is null || corners.Count <= 4 && error < 2 || !SmoothJoins(curve.Vertices) || CurveFitter.Pieces(curve.Vertices) > 3)
                return new ShapeFit(ShapeKind.Polyline, corners);
        }
        // v0.17: lines and arcs joined (a fillet, a J, a slot drawn open) beat a free curve when they follow as well.
        if (curve is not null && StrokeFitting.LinesAndArcs(pts, diag, closed: false, slow) is { } mixed
            && mixed.Error < 0.018f * diag && mixed.Lines + mixed.Arcs <= 4 && mixed.Error < 0.8f * CurveError(pts, curve))
            return mixed.Fit;
        return curve;
    }

    /// <summary>
    /// Anything else open and smooth (an S, a parabola, a wave) becomes a Bezier curve, not straight pieces.
    /// A scribble that needs more than <see cref="MaxCurvePieces"/> pieces is left as ink.
    /// </summary>
    public const int MaxCurvePieces = 6;

    internal static ShapeFit? FitCurve(List<Vector2> pts, float diag)
    {
        if (pts.Count < 4) return null;
        float tol = MathF.Max(1.5f, 0.025f * diag);
        var controls = CurveFitter.Fit(pts, tol);
        // v0.17: fewer pieces when they follow the stroke about as well: a looser fit that is hardly worse wins,
        // so a hand-drawn S comes out as two smooth pieces, not five.
        var looser = CurveFitter.Fit(pts, tol * 1.5f);
        if (CurveFitter.Pieces(looser) is > 0 and var fewer && fewer < CurveFitter.Pieces(controls)
            && AverageDistanceToPath(pts, ShapeGeometry.FlattenCurve(looser), closed: false) <= 1.2f * AverageDistanceToPath(pts, ShapeGeometry.FlattenCurve(controls), closed: false) + 0.5f)
            controls = looser;
        int pieces = CurveFitter.Pieces(controls);
        if (pieces == 0 || pieces > MaxCurvePieces) return null;
        // Cursive loops and squiggles stay ink: a curve doesn't cross itself or wind round more than 1.25 turns.
        var smooth = ShapeGeometry.FlattenCurve(controls);
        if (TotalTurning(smooth) > 2.5f * MathF.PI || SelfIntersects(smooth)) return null;
        // A curve that is really a straight line or a single corner is handled by the other kinds.
        if (Vector2.Distance(controls[0], controls[^1]) < 1e-3f) return null;
        return new ShapeFit(ShapeKind.Curve, controls);
    }

    /// <summary>tail, tip, barb, back to tip, barb: one stroke drawn as shaft then both sides of the head.</summary>
    private static ShapeFit? Arrow(List<Vector2> c)
    {
        if (c.Count != 5) return null;
        var tail = c[0]; var tip = c[1];
        float shaft = Vector2.Distance(tail, tip);
        if (shaft < 20 || Vector2.Distance(c[1], c[3]) > 0.15f * shaft) return null;
        tip = (c[1] + c[3]) / 2;
        var dir = Vector2.Normalize(tip - tail);
        foreach (var barb in new[] { c[2], c[4] })
        {
            float len = Vector2.Distance(barb, tip);
            if (len < 0.05f * shaft || len > 0.5f * shaft) return null;
            float back = Vector2.Dot(Vector2.Normalize(barb - tip), -dir);
            if (back < MathF.Cos(70 * MathF.PI / 180)) return null; // barbs point back along the shaft
        }
        float side1 = Cross(dir, c[2] - tip), side2 = Cross(dir, c[4] - tip);
        if (side1 * side2 >= 0) return null; // one barb each side
        return new ShapeFit(ShapeKind.Arrow, [tail, tip]);
    }

    private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;

    /// <summary>
    /// Corners for the simplest polyline that follows the stroke: tries several tolerances and keeps the one
    /// with the best balance of error and number of corners.
    /// </summary>
    private static List<Vector2>? BestCorners(List<Vector2> pts, float diag, bool closed, out float error)
    {
        List<Vector2>? best = null;
        float bestScore = float.MaxValue;
        error = float.MaxValue;
        foreach (float f in new[] { 0.035f, 0.05f, 0.07f, 0.09f, 0.12f })
        {
            var corners = closed ? SimplifyClosed(pts, MathF.Max(4, f * diag)) : DropFlatCorners(Simplify(pts, MathF.Max(4, f * diag)));
            if (corners.Count < (closed ? 3 : 2)) continue;
            float e = AverageDistanceToPath(pts, corners, closed);
            float score = e / diag + 0.007f * corners.Count;
            if (score < bestScore) { bestScore = score; best = corners; error = e; }
        }
        return best;
    }

    /// <summary>Open polylines: drop corners that barely turn (under 20 degrees).</summary>
    private static List<Vector2> DropFlatCorners(List<Vector2> c)
    {
        for (int i = 1; i < c.Count - 1; i++)
        {
            var d1 = c[i] - c[i - 1]; var d2 = c[i + 1] - c[i];
            if (d1.LengthSquared() < 1e-6f || d2.LengthSquared() < 1e-6f) continue;
            if (Vector2.Dot(Vector2.Normalize(d1), Vector2.Normalize(d2)) > MathF.Cos(20 * MathF.PI / 180))
            {
                c.RemoveAt(i);
                i--;
            }
        }
        return c;
    }

    /// <summary>
    /// A curve cut into a few straight pieces (like the bowl of a "2") is not a polyline: around each corner,
    /// a circle fits the stroke better than the two straight pieces do.
    /// </summary>
    private static bool LooksCurved(List<Vector2> pts, List<Vector2> corners, float diag, bool closed = false)
    {
        int n = corners.Count;
        int curved = 0, checkedCorners = 0;
        for (int i = closed ? 0 : 1; i < (closed ? n : n - 1); i++)
        {
            var prev = corners[(i + n - 1) % n]; var at = corners[i]; var next = corners[(i + 1) % n];
            // Only the stroke near this corner: within the two edges' middle halves either side of it.
            var from = Vector2.Lerp(prev, at, 0.5f); var to = Vector2.Lerp(at, next, 0.5f);
            var window = pts.Where(p =>
                InkGeometry.DistanceSquaredToSegment(p, from, at) < Sq(0.05f * diag + 3) ||
                InkGeometry.DistanceSquaredToSegment(p, at, to) < Sq(0.05f * diag + 3)).ToList();
            if (window.Count < 8) continue;
            checkedCorners++;
            float straight = AverageDistanceToPath(window, new[] { from, at, to }, closed: false);
            if (FitCircle(window) is not { } c) continue;
            float round = window.Average(p => MathF.Abs(Vector2.Distance(p, c.Center) - c.Radius));
            if (round < (closed ? 0.5f : 0.85f) * straight) curved++;
        }
        // Open strokes: any rounded corner gives it away. Closed: most corners must be rounded.
        return closed ? checkedCorners > 0 && curved * 2 > checkedCorners : curved > 0;
    }

    private static float CurveError(List<Vector2> pts, ShapeFit curve)
    {
        var line = ShapeGeometry.FlattenCurve(curve.Vertices);
        return AverageDistanceToPath(pts, line, closed: false);
    }

    private static ShapeFit? RecognizeClosed(List<Vector2> pts, float diag, IReadOnlyList<Vector2>? slow = null, bool mixedOutline = true)
    {
        // Treat the stroke as a loop: drop the last sample when it lands on the first.
        var loop = pts.Take(pts.Count - 1).ToList();

        ShapeFit? polygon = null;
        float polygonError = float.MaxValue;
        var corners = BestCorners(loop, diag, closed: true, out float cornerError);
        // A wobble can leave one corner too many: drop corners whose removal barely changes the fit.
        while (corners is { Count: > 3 })
        {
            int drop = -1;
            float dropError = float.MaxValue;
            for (int i = 0; i < corners.Count; i++)
            {
                var fewer = corners.Where((_, j) => j != i).ToList();
                float fe = AverageDistanceToPath(loop, fewer, closed: true);
                if (fe < dropError) { dropError = fe; drop = i; }
            }
            if (dropError > cornerError * 1.25f + 0.004f * diag) break;
            corners.RemoveAt(drop);
            cornerError = dropError;
        }
        if (corners is { Count: >= 3 and <= 8 })
        {
            polygonError = cornerError + 0.003f * diag * (corners.Count - 3);
            // Many soft corners are a circle drawn as a polygon, not a polygon.
            if (corners.Count >= 5 && LooksCurved(loop, corners, diag, closed: true)) polygonError = float.MaxValue;
            // With pen timing: corners the pen sailed through are rounded, so the polygon is less likely.
            if (StrokeFitting.SharpShare(corners, slow, diag) < 0.5f) polygonError *= 1.6f;
            polygon = corners.Count switch
            {
                3 => new ShapeFit(ShapeKind.Triangle, corners),
                4 when AllRightAngles(corners, 22) => Rectangle(corners),
                _ => new ShapeFit(ShapeKind.Polygon, corners),
            };
        }

        ShapeFit? ellipse = null;
        float ellipseError = float.MaxValue;
        if (FitEllipse(loop) is { } e)
        {
            ellipseError = e.Error;
            ellipse = e.Fit;
        }

        // Sharp corners that survived the roundness test are real: give the polygon the benefit of the doubt.
        var best = polygonError * 0.75f <= ellipseError ? polygon : ellipse;
        float bestError = best == polygon ? polygonError : ellipseError;

        // v0.17: a slot or a rounded rectangle is lines and arcs; it wins only when clearly closer than both.
        // A real slot or rounded rectangle has at least two arcs and two lines; one rounded corner is a wobble.
        if (mixedOutline && StrokeFitting.LinesAndArcs(loop, diag, closed: true, slow) is { } mixed && mixed.Error < 0.02f * diag
            && mixed.Arcs >= 2 && mixed.Lines >= 2 && mixed.Arcs * 2 >= mixed.Lines)
        {
            bool roundCorners = corners is not { Count: >= 3 } || LooksCurved(loop, corners, diag, closed: true)
                || StrokeFitting.SharpShare(corners, slow, diag) < 0.5f;
            Debug?.Invoke($"mixed {mixed.Error / diag:0.0000} poly {polygonError / diag:0.0000} ell {ellipseError / diag:0.0000} round {roundCorners} L{mixed.Lines} A{mixed.Arcs}");
            // Clearly closer than the ellipse, and than the polygon (less clearly when its corners are rounded).
            if (mixed.Error < 0.5f * ellipseError && mixed.Error < (roundCorners ? 0.8f : 0.5f) * polygonError) return mixed.Fit;
        }
        return best is not null && bestError < 0.04f * diag ? best : null;
    }

    private static bool SmoothJoins(IReadOnlyList<Vector2> v)
    {
        for (int i = 3; i + 1 < v.Count; i += 3)
        {
            var a = v[i] - v[i - 1]; var b = v[i + 1] - v[i];
            if (a.LengthSquared() < 1e-6f || b.LengthSquared() < 1e-6f) continue;
            if (Vector2.Dot(Vector2.Normalize(a), Vector2.Normalize(b)) < 0.98f) return false;
        }
        return true;
    }

    private static float TotalTurning(List<Vector2> p)
    {
        float total = 0;
        for (int i = 2; i < p.Count; i++)
        {
            var a = p[i - 1] - p[i - 2]; var b = p[i] - p[i - 1];
            if (a.LengthSquared() < 1e-6f || b.LengthSquared() < 1e-6f) continue;
            total += MathF.Abs(MathF.Atan2(Cross(a, b), Vector2.Dot(a, b)));
        }
        return total;
    }

    private static bool SelfIntersects(List<Vector2> p)
    {
        for (int i = 1; i < p.Count; i++)
            for (int j = i + 2; j < p.Count; j++)
                if (SegmentsCross(p[i - 1], p[i], p[j - 1], p[j])) return true;
        return false;
    }

    private static bool SegmentsCross(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        float d1 = Cross(b - a, c - a), d2 = Cross(b - a, d - a), d3 = Cross(d - c, a - c), d4 = Cross(d - c, b - c);
        return d1 * d2 < 0 && d3 * d4 < 0;
    }

    // ------------------------------------------------------------------ tidying

    /// <summary>
    /// Makes nearly-special shapes exactly special, the way you meant them: near-squares become squares,
    /// near-right angles right, near-equal sides equal, near-level edges level. Only small corrections.
    /// </summary>
    internal static ShapeFit Regularize(ShapeFit fit)
    {
        const float levelTol = 6 * MathF.PI / 180;
        switch (fit.Kind)
        {
            case ShapeKind.Rectangle:
            {
                var v = fit.Vertices;
                float w = Vector2.Distance(v[0], v[1]), h = Vector2.Distance(v[1], v[2]);
                if (MathF.Abs(w - h) < 0.08f * MathF.Max(w, h))
                {
                    var c = (v[0] + v[2]) / 2;
                    float side = (w + h) / 2;
                    var u = Vector2.Normalize(v[1] - v[0]) * side / 2;
                    var n = new Vector2(-u.Y, u.X);
                    if (Cross(v[1] - v[0], v[2] - v[1]) < 0) n = -n;
                    return fit with { Vertices = [c - u - n, c + u - n, c + u + n, c - u + n] };
                }
                return fit;
            }
            case ShapeKind.Triangle:
            {
                var v = fit.Vertices.ToArray();
                float[] sides = [Vector2.Distance(v[0], v[1]), Vector2.Distance(v[1], v[2]), Vector2.Distance(v[2], v[0])];
                if (sides.Max() - sides.Min() < 0.08f * sides.Max())
                    return Level(fit with { Vertices = RegularPolygon(v) }, levelTol);
                for (int i = 0; i < 3; i++)
                {
                    // A corner within 8 degrees of square: move it onto the circle over the opposite side (Thales).
                    var p = v[i]; var a = v[(i + 1) % 3]; var b = v[(i + 2) % 3];
                    float ang = MathF.Acos(Math.Clamp(Vector2.Dot(Vector2.Normalize(a - p), Vector2.Normalize(b - p)), -1, 1));
                    if (MathF.Abs(ang - MathF.PI / 2) < 8 * MathF.PI / 180)
                    {
                        var m = (a + b) / 2;
                        float r = Vector2.Distance(a, b) / 2;
                        v[i] = m + Vector2.Normalize(p - m) * r;
                        // Prefer the legs level: rotate about the hypotenuse midpoint so one leg is axis-aligned if close.
                        return LevelRightTriangle(fit with { Vertices = v }, i, levelTol);
                    }
                }
                return Level(fit, levelTol);
            }
            case ShapeKind.Polygon:
            {
                var v = fit.Vertices.ToArray();
                int n = v.Length;
                var sides = Enumerable.Range(0, n).Select(i => Vector2.Distance(v[i], v[(i + 1) % n])).ToArray();
                var c = new Vector2(v.Average(p => p.X), v.Average(p => p.Y));
                var radii = v.Select(p => Vector2.Distance(p, c)).ToArray();
                if (sides.Max() - sides.Min() < 0.15f * sides.Average() && radii.Max() - radii.Min() < 0.12f * radii.Average())
                    return Level(fit with { Vertices = RegularPolygon(v) }, levelTol);
                return Level(fit, levelTol);
            }
            default:
                return fit;
        }
    }

    /// <summary>A regular polygon with the same centre, mean radius and the first vertex's direction.</summary>
    private static Vector2[] RegularPolygon(Vector2[] v)
    {
        int n = v.Length;
        var c = new Vector2(v.Average(p => p.X), v.Average(p => p.Y));
        float r = v.Average(p => Vector2.Distance(p, c));
        float sign = 0;
        for (int i = 0; i < n; i++) sign += Cross(v[i] - c, v[(i + 1) % n] - c);
        float dir = MathF.Sign(sign == 0 ? 1 : sign);
        // Average the phase of all vertices so no single sloppy corner decides the orientation.
        float sx = 0, sy = 0;
        for (int i = 0; i < n; i++)
        {
            var d = v[i] - c;
            float a = MathF.Atan2(d.Y, d.X) - dir * i * MathF.Tau / n;
            sx += MathF.Cos(a * n); sy += MathF.Sin(a * n);
        }
        float phase0 = MathF.Atan2(sy, sx) / n;
        // Pick the phase branch nearest the first vertex.
        var d0 = v[0] - c;
        float a0 = MathF.Atan2(d0.Y, d0.X);
        float step = MathF.Tau / n;
        phase0 += MathF.Round((a0 - phase0) / step) * step;
        return Enumerable.Range(0, n).Select(i => c + r * new Vector2(MathF.Cos(phase0 + dir * i * step), MathF.Sin(phase0 + dir * i * step))).ToArray();
    }

    /// <summary>When any edge is within the tolerance of level or upright, turn the shape about its centre so it is exactly.</summary>
    private static ShapeFit Level(ShapeFit fit, float tol)
    {
        var v = fit.Vertices;
        float bestTurn = float.MaxValue;
        for (int i = 0; i < v.Count; i++)
        {
            float a = EdgeAngle(v[i], v[(i + 1) % v.Count]);
            float turn = MathF.Round(a / (MathF.PI / 2)) * (MathF.PI / 2) - a;
            if (MathF.Abs(turn) < MathF.Abs(bestTurn)) bestTurn = turn;
        }
        if (MathF.Abs(bestTurn) > tol || MathF.Abs(bestTurn) < 1e-5f) return fit;
        var c = new Vector2(v.Average(p => p.X), v.Average(p => p.Y));
        var m = Matrix3x2.CreateRotation(bestTurn, c);
        return fit with { Vertices = v.Select(p => Vector2.Transform(p, m)).ToList() };
    }

    private static ShapeFit LevelRightTriangle(ShapeFit fit, int right, float tol)
    {
        var v = fit.Vertices.ToArray();
        var p = v[right];
        float bestTurn = float.MaxValue;
        foreach (var o in new[] { v[(right + 1) % 3], v[(right + 2) % 3] })
        {
            float a = EdgeAngle(p, o);
            float turn = MathF.Round(a / (MathF.PI / 2)) * (MathF.PI / 2) - a;
            if (MathF.Abs(turn) < MathF.Abs(bestTurn)) bestTurn = turn;
        }
        if (MathF.Abs(bestTurn) > tol) return fit with { Vertices = v };
        var m = Matrix3x2.CreateRotation(bestTurn, p);
        return fit with { Vertices = v.Select(x => Vector2.Transform(x, m)).ToList() };
    }

    // ------------------------------------------------------------------ snapping

    /// <summary>
    /// Makes a fitted shape exact: corners and ends on the grid crossings (when grid snap is on),
    /// lines at 15 degree steps when close (when it is off), near-straight rectangles and ellipses straight.
    /// </summary>
    public static ShapeFit Snap(ShapeFit fit, PageSettings paper, bool grid, float step = PageGeometry.GridSpacing)
    {
        const float straighten = 8 * MathF.PI / 180;
        switch (fit.Kind)
        {
            case ShapeKind.Line:
            {
                var a = fit.Vertices[0];
                var b = fit.Vertices[1];
                if (grid) return fit with { Vertices = [Snapping.ToGrid(a, paper, step), Snapping.ToGrid(b, paper, step)] };
                var snapped = Snapping.ToAngle(a, b);
                return Vector2.Distance(snapped, b) < 0.1f * Vector2.Distance(a, b) ? fit with { Vertices = [a, snapped] } : fit;
            }
            case ShapeKind.Rectangle:
            {
                float angle = EdgeAngle(fit.Vertices[0], fit.Vertices[1]);
                float nearest = MathF.Round(angle / (MathF.PI / 2)) * (MathF.PI / 2);
                if (MathF.Abs(angle - nearest) < straighten)
                {
                    var b = RectF.Bounds(fit.Vertices.ToArray());
                    var tl = new Vector2(b.X, b.Y);
                    var br = new Vector2(b.Right, b.Bottom);
                    if (grid) { tl = Snapping.ToGrid(tl, paper, step); br = Snapping.ToGrid(br, paper, step); }
                    if (br.X - tl.X < 1 || br.Y - tl.Y < 1) return fit;
                    return fit with { Vertices = [tl, new(br.X, tl.Y), br, new(tl.X, br.Y)] };
                }
                return grid ? fit with { Vertices = fit.Vertices.Select(v => Snapping.ToGrid(v, paper, step)).ToList() } : fit;
            }
            case ShapeKind.Arrow:
            {
                var a = fit.Vertices[0];
                var b = fit.Vertices[1];
                if (grid) return fit with { Vertices = [Snapping.ToGrid(a, paper, step), Snapping.ToGrid(b, paper, step)] };
                var snapped = Snapping.ToAngle(a, b);
                return Vector2.Distance(snapped, b) < 0.1f * Vector2.Distance(a, b) ? fit with { Vertices = [a, snapped] } : fit;
            }
            case ShapeKind.Triangle:
            case ShapeKind.Polygon:
            case ShapeKind.Polyline:
                if (!grid) return fit;
                var snappedVertices = fit.Vertices.Select(v => Snapping.ToGrid(v, paper, step)).ToList();
                // Two corners on the same crossing would collapse an edge: keep the shape as drawn.
                return snappedVertices.Distinct().Count() == snappedVertices.Count ? fit with { Vertices = snappedVertices } : fit;
            case ShapeKind.Circle:
                return grid ? fit with { Center = Snapping.ToGrid(fit.Center, paper, step) } : fit;
            case ShapeKind.Ellipse:
            {
                float nearest = MathF.Round(fit.Rotation / (MathF.PI / 2)) * (MathF.PI / 2);
                var f = MathF.Abs(fit.Rotation - nearest) < straighten ? fit with { Rotation = nearest } : fit;
                return grid ? f with { Center = Snapping.ToGrid(f.Center, paper, step) } : f;
            }
            default:
                return fit;
        }
    }

    // ------------------------------------------------------------------ fitting helpers

    private static float Sq(float x) => x * x;

    private static List<Vector2> Dedupe(IReadOnlyList<Vector2> input)
    {
        var list = new List<Vector2>(input.Count);
        foreach (var p in input)
            if (list.Count == 0 || Vector2.DistanceSquared(list[^1], p) > 0.01f) list.Add(p);
        return list;
    }

    private static float PathLength(IReadOnlyList<Vector2> pts)
    {
        float l = 0;
        for (int i = 1; i < pts.Count; i++) l += Vector2.Distance(pts[i - 1], pts[i]);
        return l;
    }

    /// <summary>Evenly spaced points along the path, so slow and fast parts of a stroke count equally.</summary>
    internal static List<Vector2> Resample(IReadOnlyList<Vector2> pts, int n)
    {
        float total = PathLength(pts);
        if (total <= 0) return pts.ToList();
        float step = total / (n - 1);
        var result = new List<Vector2> { pts[0] };
        float carried = 0;
        for (int i = 1; i < pts.Count; i++)
        {
            var a = pts[i - 1];
            var b = pts[i];
            float seg = Vector2.Distance(a, b);
            while (carried + seg >= step && result.Count < n)
            {
                float t = (step - carried) / seg;
                a = Vector2.Lerp(a, b, t);
                result.Add(a);
                seg = Vector2.Distance(a, b);
                carried = 0;
            }
            carried += seg;
        }
        while (result.Count < n) result.Add(pts[^1]);
        result[^1] = pts[^1];
        return result;
    }

    private static float DistSqToLine(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        float len2 = ab.LengthSquared();
        if (len2 < 1e-6f) return Vector2.DistanceSquared(p, a);
        float cross = ab.X * (p.Y - a.Y) - ab.Y * (p.X - a.X);
        return cross * cross / len2;
    }

    private static float DistToSegment(Vector2 p, Vector2 a, Vector2 b) =>
        MathF.Sqrt(Ink.InkGeometry.DistanceSquaredToSegment(p, a, b));

    private static float AverageDistanceToPath(List<Vector2> pts, IReadOnlyList<Vector2> path, bool closed)
    {
        int edges = closed ? path.Count : path.Count - 1;
        float sum = 0;
        foreach (var p in pts)
        {
            float best = float.MaxValue;
            for (int i = 0; i < edges; i++) best = MathF.Min(best, DistToSegment(p, path[i], path[(i + 1) % path.Count]));
            sum += best;
        }
        return sum / pts.Count;
    }

    /// <summary>Ramer–Douglas–Peucker: keeps the corners, drops the wobble.</summary>
    private static List<Vector2> Simplify(List<Vector2> pts, float eps)
    {
        var keep = new bool[pts.Count];
        keep[0] = keep[^1] = true;
        var stack = new Stack<(int, int)>();
        stack.Push((0, pts.Count - 1));
        while (stack.Count > 0)
        {
            var (s, e) = stack.Pop();
            float best = 0;
            int index = -1;
            for (int i = s + 1; i < e; i++)
            {
                float d = DistToSegment(pts[i], pts[s], pts[e]);
                if (d > best) { best = d; index = i; }
            }
            if (index >= 0 && best > eps)
            {
                keep[index] = true;
                stack.Push((s, index));
                stack.Push((index, e));
            }
        }
        var result = new List<Vector2>();
        for (int i = 0; i < pts.Count; i++) if (keep[i]) result.Add(pts[i]);
        return result;
    }

    /// <summary>Corners of a closed loop: start from the point farthest from the first, so the seam isn't a fake corner.</summary>
    private static List<Vector2> SimplifyClosed(List<Vector2> loop, float eps)
    {
        int far = 0;
        float farD = 0;
        for (int i = 0; i < loop.Count; i++)
        {
            float d = Vector2.DistanceSquared(loop[i], loop[0]);
            if (d > farD) { farD = d; far = i; }
        }
        // Rotate the loop to start at the far point, then simplify both halves.
        var rotated = loop.Skip(far).Concat(loop.Take(far)).ToList();
        rotated.Add(rotated[0]);
        var corners = Simplify(rotated, eps);
        corners.RemoveAt(corners.Count - 1);

        // Drop near-straight corners (under 32 degrees of turn) that RDP kept; an octagon still turns 45.
        bool changed = true;
        while (changed && corners.Count > 3)
        {
            changed = false;
            for (int i = 0; i < corners.Count; i++)
            {
                var prev = corners[(i + corners.Count - 1) % corners.Count];
                var next = corners[(i + 1) % corners.Count];
                var d1 = Vector2.Normalize(corners[i] - prev);
                var d2 = Vector2.Normalize(next - corners[i]);
                if (Vector2.Dot(d1, d2) > MathF.Cos(32 * MathF.PI / 180))
                {
                    corners.RemoveAt(i);
                    changed = true;
                    break;
                }
            }
        }
        return corners;
    }

    private static bool AllRightAngles(List<Vector2> c, float toleranceDegrees)
    {
        for (int i = 0; i < c.Count; i++)
        {
            var d1 = Vector2.Normalize(c[i] - c[(i + c.Count - 1) % c.Count]);
            var d2 = Vector2.Normalize(c[(i + 1) % c.Count] - c[i]);
            float angle = MathF.Acos(Math.Clamp(Vector2.Dot(d1, d2), -1, 1)) * 180 / MathF.PI;
            if (MathF.Abs(angle - 90) > toleranceDegrees) return false;
        }
        return true;
    }

    private static float EdgeAngle(Vector2 a, Vector2 b) => MathF.Atan2(b.Y - a.Y, b.X - a.X);

    /// <summary>A true rectangle from four rough corners: average edge direction, then the extents along it.</summary>
    private static ShapeFit Rectangle(List<Vector2> c)
    {
        float sum = 0;
        float reference = EdgeAngle(c[0], c[1]);
        for (int i = 0; i < 4; i++)
        {
            float a = EdgeAngle(c[i], c[(i + 1) % 4]) - reference;
            a -= MathF.Round(a / (MathF.PI / 2)) * (MathF.PI / 2);
            sum += a;
        }
        float angle = reference + sum / 4;
        var u = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
        var v = new Vector2(-u.Y, u.X);
        var center = (c[0] + c[1] + c[2] + c[3]) / 4;
        float minU = c.Min(p => Vector2.Dot(p - center, u)), maxU = c.Max(p => Vector2.Dot(p - center, u));
        float minV = c.Min(p => Vector2.Dot(p - center, v)), maxV = c.Max(p => Vector2.Dot(p - center, v));
        return new ShapeFit(ShapeKind.Rectangle,
        [
            center + u * minU + v * minV, center + u * maxU + v * minV,
            center + u * maxU + v * maxV, center + u * minU + v * maxV,
        ]);
    }

    /// <summary>Least-squares circle (Kåsa).</summary>
    internal static (Vector2 Center, float Radius)? FitCircle(IReadOnlyList<Vector2> pts)
    {
        double mx = pts.Average(p => p.X), my = pts.Average(p => p.Y);
        double suu = 0, svv = 0, suv = 0, suuu = 0, svvv = 0, suvv = 0, svuu = 0;
        foreach (var p in pts)
        {
            double u = p.X - mx, v = p.Y - my;
            suu += u * u; svv += v * v; suv += u * v;
            suuu += u * u * u; svvv += v * v * v; suvv += u * v * v; svuu += v * u * u;
        }
        double det = suu * svv - suv * suv;
        if (Math.Abs(det) < 1e-9) return null;
        double b1 = 0.5 * (suuu + suvv), b2 = 0.5 * (svvv + svuu);
        double uc = (b1 * svv - b2 * suv) / det;
        double vc = (b2 * suu - b1 * suv) / det;
        double r = Math.Sqrt(uc * uc + vc * vc + (suu + svv) / pts.Count);
        if (!double.IsFinite(r)) return null;
        return (new Vector2((float)(uc + mx), (float)(vc + my)), (float)r);
    }

    /// <summary>Angle swept around a centre along the path, signed.</summary>
    private static float Sweep(List<Vector2> pts, Vector2 c)
    {
        float total = 0;
        for (int i = 1; i < pts.Count; i++)
        {
            var a = pts[i - 1] - c;
            var b = pts[i] - c;
            total += MathF.Atan2(a.X * b.Y - a.Y * b.X, Vector2.Dot(a, b));
        }
        return total;
    }

    /// <summary>Ellipse from the loop's principal axes; error is the average distance to the fitted outline.</summary>
    private static (ShapeFit Fit, float Error)? FitEllipse(List<Vector2> loop)
    {
        var c = new Vector2(loop.Average(p => p.X), loop.Average(p => p.Y));
        float sxx = 0, syy = 0, sxy = 0;
        foreach (var p in loop)
        {
            var d = p - c;
            sxx += d.X * d.X; syy += d.Y * d.Y; sxy += d.X * d.Y;
        }
        float angle = 0.5f * MathF.Atan2(2 * sxy, sxx - syy);
        var u = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
        var v = new Vector2(-u.Y, u.X);
        // For points spread evenly around an ellipse, the RMS along an axis is the semi-axis over root 2.
        float a = MathF.Sqrt(2 * loop.Average(p => Sq(Vector2.Dot(p - c, u))));
        float b = MathF.Sqrt(2 * loop.Average(p => Sq(Vector2.Dot(p - c, v))));
        if (a < 3 || b < 3) return null;

        // v0.17: refine to the least true-distance ellipse, so a wobble on one side doesn't pull the whole shape.
        var refined = StrokeFitting.RefineEllipse(new ShapeFit(ShapeKind.Ellipse, [], c, a, b, angle), loop);
        if (refined.RadiusX > 3 && refined.RadiusY > 3 && refined.RadiusX < 4 * MathF.Max(a, b))
        {
            float refinedError = StrokeFitting.EllipseError(refined, loop);
            if (MathF.Min(refined.RadiusX, refined.RadiusY) / MathF.Max(refined.RadiusX, refined.RadiusY) > 0.82f)
            {
                // Round enough: the best circle by true distance.
                if (StrokeFitting.Circle(loop) is { } circle)
                {
                    float ce = loop.Average(p => MathF.Abs(Vector2.Distance(p, circle.Center) - circle.Radius));
                    return (new ShapeFit(ShapeKind.Circle, [], circle.Center, circle.Radius, circle.Radius), ce);
                }
                float r0 = (refined.RadiusX + refined.RadiusY) / 2;
                return (new ShapeFit(ShapeKind.Circle, [], refined.Center, r0, r0), refinedError);
            }
            return (refined, refinedError);
        }

        float error = 0;
        foreach (var p in loop)
        {
            var d = p - c;
            float x = Vector2.Dot(d, u), y = Vector2.Dot(d, v);
            float rho = MathF.Sqrt(Sq(x / a) + Sq(y / b));
            error += MathF.Abs(rho - 1) * MathF.Sqrt((x * x + y * y) / MathF.Max(rho * rho, 1e-6f)) ;
        }
        error /= loop.Count;

        if (MathF.Min(a, b) / MathF.Max(a, b) > 0.82f)
        {
            float r = (a + b) / 2;
            return (new ShapeFit(ShapeKind.Circle, [], c, r, r), error);
        }
        return (new ShapeFit(ShapeKind.Ellipse, [], c, a, b, angle), error);
    }
}
