using System.Numerics;
using Squagle.Pages;

namespace Squagle.Precision;

public enum ShapeKind { Line, Polyline, Arc, Triangle, Rectangle, Polygon, Circle, Ellipse }

/// <summary>
/// A clean shape fitted to a rough stroke. Lines, polylines and polygons use <see cref="Vertices"/>
/// (polygons without repeating the first vertex); circles, ellipses and arcs use the centre and radii.
/// </summary>
public sealed record ShapeFit(ShapeKind Kind, IReadOnlyList<Vector2> Vertices, Vector2 Center = default,
    float RadiusX = 0, float RadiusY = 0, float Rotation = 0, float StartAngle = 0, float Sweep = 0)
{
    public bool IsClosed => Kind is ShapeKind.Triangle or ShapeKind.Rectangle or ShapeKind.Polygon or ShapeKind.Circle or ShapeKind.Ellipse;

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
                return Ellipse(StartAngle, Sweep, Math.Max(8, (int)(MathF.Abs(Sweep) / MathF.Tau * 96)));
            default:
                return Vertices.ToList();
        }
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

    public static ShapeFit? Recognize(IReadOnlyList<Vector2> input)
    {
        var pts = Dedupe(input);
        if (pts.Count < 2) return null;
        var bounds = RectF.Bounds(pts.ToArray());
        float diag = MathF.Sqrt(bounds.Width * bounds.Width + bounds.Height * bounds.Height);
        if (diag < 10) return null;
        float length = PathLength(pts);
        var rs = Resample(pts, Samples);

        float gap = Vector2.Distance(pts[0], pts[^1]);
        bool closed = gap < MathF.Max(12, 0.2f * diag) && length > 1.6f * diag;
        return closed ? RecognizeClosed(rs, diag) : RecognizeOpen(rs, diag);
    }

    private static ShapeFit? RecognizeOpen(List<Vector2> pts, float diag)
    {
        var a = pts[0];
        var b = pts[^1];
        float chord = Vector2.Distance(a, b);
        float maxDev = pts.Max(p => MathF.Sqrt(DistSqToLine(p, a, b)));
        if (chord > 10 && maxDev < MathF.Max(3, 0.05f * chord))
            return new ShapeFit(ShapeKind.Line, [a, b]);

        // Arc of a circle
        if (FitCircle(pts) is { } c && c.Radius < 4 * diag)
        {
            float rms = MathF.Sqrt(pts.Average(p => Sq(Vector2.Distance(p, c.Center) - c.Radius)));
            float sweep = Sweep(pts, c.Center);
            if (rms < 0.05f * c.Radius && MathF.Abs(sweep) > MathF.PI / 6 && MathF.Abs(sweep) < MathF.Tau * 0.92f)
            {
                var d = a - c.Center;
                return new ShapeFit(ShapeKind.Arc, [], c.Center, c.Radius, c.Radius, 0, MathF.Atan2(d.Y, d.X), sweep);
            }
        }

        // A few straight segments, like an angle bracket or a zig-zag
        var corners = Simplify(pts, MathF.Max(4, 0.06f * diag));
        if (corners.Count is >= 3 and <= 6 && AverageDistanceToPath(pts, corners, closed: false) < 0.02f * diag)
            return new ShapeFit(ShapeKind.Polyline, corners);
        return null;
    }

    private static ShapeFit? RecognizeClosed(List<Vector2> pts, float diag)
    {
        // Treat the stroke as a loop: drop the last sample when it lands on the first.
        var loop = pts.Take(pts.Count - 1).ToList();

        ShapeFit? polygon = null;
        float polygonError = float.MaxValue;
        var corners = SimplifyClosed(loop, MathF.Max(5, 0.08f * diag));
        if (corners.Count is >= 3 and <= 8)
        {
            polygonError = AverageDistanceToPath(loop, corners, closed: true);
            polygon = corners.Count switch
            {
                3 => new ShapeFit(ShapeKind.Triangle, corners),
                4 when AllRightAngles(corners, 20) => Rectangle(corners),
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

        var best = polygonError <= ellipseError ? polygon : ellipse;
        float bestError = MathF.Min(polygonError, ellipseError);
        return best is not null && bestError < 0.035f * diag ? best : null;
    }

    // ------------------------------------------------------------------ snapping

    /// <summary>
    /// Makes a fitted shape exact: corners and ends on the grid crossings (when grid snap is on),
    /// lines at 15 degree steps when close (when it is off), near-straight rectangles and ellipses straight.
    /// </summary>
    public static ShapeFit Snap(ShapeFit fit, PageSettings paper, bool grid)
    {
        const float straighten = 8 * MathF.PI / 180;
        switch (fit.Kind)
        {
            case ShapeKind.Line:
            {
                var a = fit.Vertices[0];
                var b = fit.Vertices[1];
                if (grid) return fit with { Vertices = [Snapping.ToGrid(a, paper), Snapping.ToGrid(b, paper)] };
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
                    if (grid) { tl = Snapping.ToGrid(tl, paper); br = Snapping.ToGrid(br, paper); }
                    if (br.X - tl.X < 1 || br.Y - tl.Y < 1) return fit;
                    return fit with { Vertices = [tl, new(br.X, tl.Y), br, new(tl.X, br.Y)] };
                }
                return grid ? fit with { Vertices = fit.Vertices.Select(v => Snapping.ToGrid(v, paper)).ToList() } : fit;
            }
            case ShapeKind.Triangle:
            case ShapeKind.Polygon:
            case ShapeKind.Polyline:
                if (!grid) return fit;
                var snappedVertices = fit.Vertices.Select(v => Snapping.ToGrid(v, paper)).ToList();
                // Two corners on the same crossing would collapse an edge: keep the shape as drawn.
                return snappedVertices.Distinct().Count() == snappedVertices.Count ? fit with { Vertices = snappedVertices } : fit;
            case ShapeKind.Circle:
                return grid ? fit with { Center = Snapping.ToGrid(fit.Center, paper) } : fit;
            case ShapeKind.Ellipse:
            {
                float nearest = MathF.Round(fit.Rotation / (MathF.PI / 2)) * (MathF.PI / 2);
                var f = MathF.Abs(fit.Rotation - nearest) < straighten ? fit with { Rotation = nearest } : fit;
                return grid ? f with { Center = Snapping.ToGrid(f.Center, paper) } : f;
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

        // Drop near-straight corners (under 25 degrees of turn) that RDP kept.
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
                if (Vector2.Dot(d1, d2) > MathF.Cos(25 * MathF.PI / 180))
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
