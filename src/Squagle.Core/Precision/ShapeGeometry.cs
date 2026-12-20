using System.Numerics;

namespace Squagle.Precision;

/// <summary>One piece of a figure: a straight line to <see cref="To"/>, or a cubic Bezier through C1 and C2.</summary>
public readonly record struct PathSegment(Vector2 C1, Vector2 C2, Vector2 To, bool IsLine)
{
    public static PathSegment Line(Vector2 to) => new(to, to, to, true);
    public static PathSegment Cubic(Vector2 c1, Vector2 c2, Vector2 to) => new(c1, c2, to, false);
}

/// <summary>A connected run of segments from <see cref="Start"/>; closed figures join back to the start.</summary>
public sealed record PathFigure(Vector2 Start, IReadOnlyList<PathSegment> Segments, bool Closed);

/// <summary>
/// Exact drawing geometry for a shape: true curves (cubic Beziers) instead of point lists, so circles, arcs and
/// smooth curves stay smooth at any zoom on screen and in PDF. Also moves shapes exactly (any affine matrix).
/// </summary>
public static class ShapeGeometry
{
    /// <summary>
    /// The exact shape behind a shape stroke: its smart object, or for shapes saved before v0.13, the shape rebuilt
    /// from its outline (exact too, since outlines were sampled from the shape). Null for ink and blocks.
    /// </summary>
    public static ShapeFit? Of(Squagle.Ink.Stroke s)
    {
        if (s.IsBlock || !s.IsShape) return null;
        if (s.Smart is { } o) return o.Geometry;
        if (s.Points.Count < 2) return null;
        var pts = s.Points.Select(p => p.Position).ToList();
        if (ShapeTools.FromOutline(pts) is not { } fit) return null;
        // Only when the rebuilt shape really is this outline (a piece cut by the eraser may not be).
        foreach (var p in pts)
            if (Vector2.DistanceSquared(p, Nearest(fit, p)) > 0.25f) return null;
        return fit;
    }

    /// <summary>The figures that draw <paramref name="f"/>. Arrows have two: the shaft and the head.</summary>
    public static List<PathFigure> Figures(ShapeFit f)
    {
        switch (f.Kind)
        {
            case ShapeKind.Circle:
            case ShapeKind.Ellipse:
            {
                var segs = EllipseArc(f, 0, MathF.Tau, out var start);
                return [new PathFigure(start, segs, true)];
            }
            case ShapeKind.Arc:
            {
                var segs = EllipseArc(f, f.StartAngle, f.Sweep, out var start);
                return [new PathFigure(start, segs, false)];
            }
            case ShapeKind.Curve:
            {
                var v = f.Vertices;
                var segs = new List<PathSegment>();
                for (int i = 0; i + 3 < v.Count; i += 3) segs.Add(PathSegment.Cubic(v[i + 1], v[i + 2], v[i + 3]));
                // Lines and arcs joined end to end (v0.17) can close: a slot or a rounded rectangle.
                return [new PathFigure(v[0], segs, f.IsClosed)];
            }
            case ShapeKind.Arrow:
            {
                var (tail, tip) = (f.Vertices[0], f.Vertices[1]);
                var (l, r) = ShapeFit.ArrowHead(tail, tip);
                return
                [
                    new PathFigure(tail, [PathSegment.Line(tip)], false),
                    new PathFigure(l, [PathSegment.Line(tip), PathSegment.Line(r)], false),
                ];
            }
            default:
            {
                var v = f.Vertices;
                if (v.Count == 0) return [];
                var figs = new List<PathFigure> { new(v[0], v.Skip(1).Select(PathSegment.Line).ToList(), f.IsClosed) };
                // Merged outlines (v0.15): holes are more closed figures, wound the other way.
                if (f.Holes is { } holes)
                    foreach (var h in holes.Where(h => h.Count > 2))
                        figs.Add(new PathFigure(h[0], h.Skip(1).Select(PathSegment.Line).ToList(), true));
                return figs;
            }
        }
    }

    /// <summary>An elliptical arc as cubic pieces of at most 90 degrees each (error under 0.03% of the radius).</summary>
    private static List<PathSegment> EllipseArc(ShapeFit f, float start, float sweep, out Vector2 first)
    {
        var rot = Matrix3x2.CreateRotation(f.Rotation);
        Vector2 At(float t) => f.Center + Vector2.Transform(new Vector2(MathF.Cos(t) * f.RadiusX, MathF.Sin(t) * f.RadiusY), rot);
        Vector2 Tan(float t) => Vector2.TransformNormal(new Vector2(-MathF.Sin(t) * f.RadiusX, MathF.Cos(t) * f.RadiusY), rot);
        int n = Math.Max(1, (int)MathF.Ceiling(MathF.Abs(sweep) / (MathF.PI / 2) - 1e-4f));
        float step = sweep / n;
        float k = 4f / 3 * MathF.Tan(step / 4);
        var segs = new List<PathSegment>(n);
        first = At(start);
        for (int i = 0; i < n; i++)
        {
            float a = start + step * i, b = a + step;
            segs.Add(PathSegment.Cubic(At(a) + Tan(a) * k, At(b) - Tan(b) * k, At(b)));
        }
        return segs;
    }

    /// <summary>Points along a Bezier curve's control polygon, fine enough for hit testing and the saved outline.</summary>
    public static List<Vector2> FlattenCurve(IReadOnlyList<Vector2> v)
    {
        var pts = new List<Vector2> { v[0] };
        for (int i = 0; i + 3 < v.Count; i += 3)
        {
            float hull = Vector2.Distance(v[i], v[i + 1]) + Vector2.Distance(v[i + 1], v[i + 2]) + Vector2.Distance(v[i + 2], v[i + 3]);
            int n = Math.Clamp((int)(hull / 3), 6, 64);
            for (int k = 1; k <= n; k++) pts.Add(Bezier(v[i], v[i + 1], v[i + 2], v[i + 3], (float)k / n));
        }
        return pts;
    }

    public static Vector2 Bezier(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3, float t)
    {
        float u = 1 - t;
        return u * u * u * p0 + 3 * u * u * t * p1 + 3 * u * t * t * p2 + t * t * t * p3;
    }

    /// <summary>Total length of the drawn outline.</summary>
    public static float Length(ShapeFit f)
    {
        var o = f.Outline();
        float l = 0;
        for (int i = 1; i < o.Count; i++) l += Vector2.Distance(o[i - 1], o[i]);
        return l;
    }

    /// <summary>The point of the drawn outline nearest <paramref name="p"/>.</summary>
    public static Vector2 Nearest(ShapeFit f, Vector2 p)
    {
        if (f.Kind == ShapeKind.Circle)
        {
            var d = p - f.Center;
            return d.LengthSquared() < 1e-8f ? f.Center + new Vector2(f.RadiusX, 0) : f.Center + Vector2.Normalize(d) * f.RadiusX;
        }
        var o = f.Outline();
        if (o.Count == 1) return o[0];
        var best = o[0];
        float bestD = float.MaxValue;
        for (int i = 1; i < o.Count; i++)
        {
            var a = o[i - 1]; var ab = o[i] - a;
            float t = ab.LengthSquared() < 1e-12f ? 0 : Math.Clamp(Vector2.Dot(p - a, ab) / ab.LengthSquared(), 0, 1);
            var q = a + ab * t;
            float d = Vector2.DistanceSquared(p, q);
            if (d < bestD) { bestD = d; best = q; }
        }
        return best;
    }

    // ------------------------------------------------------------------ exact transforms

    /// <summary>
    /// <paramref name="f"/> moved, turned, scaled or stretched by <paramref name="m"/>, exactly: a stretched circle
    /// becomes an ellipse, a skewed rectangle a parallelogram, a curve keeps its control points.
    /// </summary>
    public static ShapeFit Transform(ShapeFit f, Matrix3x2 m)
    {
        if (m.IsIdentity) return f;
        switch (f.Kind)
        {
            case ShapeKind.Circle:
            case ShapeKind.Ellipse:
            case ShapeKind.Arc:
            {
                // The ellipse is centre + K (cos t, sin t), K = R(rotation) diag(rx, ry). After the matrix, K' = M K;
                // its singular value decomposition U S V^T gives the new radii, rotation and angle offset.
                var rot = Matrix3x2.CreateRotation(f.Rotation);
                var a = Vector2.TransformNormal(Vector2.TransformNormal(new Vector2(f.RadiusX, 0), rot), m);
                var b = Vector2.TransformNormal(Vector2.TransformNormal(new Vector2(0, f.RadiusY), rot), m);
                var (rx, ry, uAngle, vAngle, vMirror) = Svd(a.X, b.X, a.Y, b.Y);
                var centre = Vector2.Transform(f.Center, m);
                bool round = MathF.Abs(rx - ry) < 1e-3f * MathF.Max(rx, 1);
                var kind = f.Kind == ShapeKind.Arc ? ShapeKind.Arc : round ? ShapeKind.Circle : ShapeKind.Ellipse;
                if (round && kind == ShapeKind.Circle) ry = rx;
                // Parameter t maps to t' with (cos t', sin t') = V^T (cos t, sin t).
                float start = vMirror ? vAngle - f.StartAngle : f.StartAngle - vAngle;
                float sweep = vMirror ? -f.Sweep : f.Sweep;
                return f with { Kind = kind, Center = centre, RadiusX = rx, RadiusY = ry, Rotation = uAngle, StartAngle = start, Sweep = sweep };
            }
            default:
            {
                var v = f.Vertices.Select(p => Vector2.Transform(p, m)).ToList();
                var kind = f.Kind;
                if (kind == ShapeKind.Rectangle && !RightAngles(v)) kind = ShapeKind.Polygon;
                var holes = f.Holes?.Select(h => (IReadOnlyList<Vector2>)h.Select(p => Vector2.Transform(p, m)).ToList()).ToList();
                return f with { Kind = kind, Vertices = v, Holes = holes };
            }
        }
    }

    private static bool RightAngles(List<Vector2> v)
    {
        for (int i = 0; i < 4; i++)
        {
            var d1 = v[(i + 1) % 4] - v[i];
            var d2 = v[(i + 2) % 4] - v[(i + 1) % 4];
            if (MathF.Abs(Vector2.Dot(Vector2.Normalize(d1), Vector2.Normalize(d2))) > 1e-3f) return false;
        }
        return true;
    }

    /// <summary>
    /// SVD of [[a, b], [c, d]] = U S V^T with U a rotation by <c>uAngle</c> and V a rotation by <c>vAngle</c>
    /// (times a mirror when <c>vMirror</c>), singular values sx &gt;= sy &gt;= 0.
    /// </summary>
    internal static (float Sx, float Sy, float UAngle, float VAngle, bool VMirror) Svd(float a, float b, float c, float d)
    {
        double e = (a + d) / 2.0, f = (a - d) / 2.0, g = (c + b) / 2.0, h = (c - b) / 2.0;
        double q = Math.Sqrt(e * e + h * h), r = Math.Sqrt(f * f + g * g);
        double sx = q + r, sy = q - r;
        double a1 = Math.Atan2(g, f), a2 = Math.Atan2(h, e);
        double theta = (a2 - a1) / 2, phi = (a2 + a1) / 2;
        // M = R(phi) diag(sx, sy) R(theta); sy < 0 means a mirror: fold it into V.
        bool mirror = sy < 0;
        if (mirror) sy = -sy;
        // V^T = R(theta) (or diag(1,-1) R(theta) when mirrored), so V = R(-theta) (or R(-theta) diag(1,-1)).
        return ((float)sx, (float)sy, (float)phi, (float)-theta, mirror);
    }
}
