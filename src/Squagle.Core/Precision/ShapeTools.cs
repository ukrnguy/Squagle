using System.Numerics;
using Squagle.Ink;
using Squagle.Pages;

namespace Squagle.Precision;

/// <summary>What a new or edited shape attached itself to, drawn as a small marker while the pen is down.</summary>
public enum BindKind { Vertex, Midpoint, Center, OnEdge, OnCircle, Tangent, Perpendicular, Parallel, Concentric, EqualRadius, Port }

public readonly record struct BindHint(BindKind Kind, Vector2 At, Vector2 Direction = default);

/// <summary>
/// Shapes after they are recognised: rebuilding the exact shape from a saved shape stroke, resizing while the
/// pen is still down, dragging a handle later, and binding to the shapes already on the page.
/// </summary>
public static class ShapeTools
{
    // ------------------------------------------------------------------ shape strokes

    /// <summary>
    /// The exact shape a shape stroke was drawn from. Shape strokes keep their clean outline (polygons as their
    /// corners, round shapes as 13+ samples), so the shape can be rebuilt without storing anything extra.
    /// </summary>
    public static ShapeFit? FromOutline(IReadOnlyList<Vector2> outline)
    {
        int n = outline.Count;
        if (n < 2) return null;
        bool closed = Vector2.Distance(outline[0], outline[^1]) < 1e-3f;
        if (n == 2) return new ShapeFit(ShapeKind.Line, [outline[0], outline[1]]);
        if (n == 5 && !closed && Vector2.Distance(outline[1], outline[3]) < 1e-3f
            && ShapeFit.ArrowHead(outline[0], outline[1]) is var (l, r)
            && (Vector2.Distance(l, outline[2]) < 0.5f || Vector2.Distance(r, outline[2]) < 0.5f))
            return new ShapeFit(ShapeKind.Arrow, [outline[0], outline[1]]);
        if (n <= 9)
        {
            if (!closed) return new ShapeFit(ShapeKind.Polyline, outline.ToList());
            var v = outline.Take(n - 1).ToList();
            return v.Count switch
            {
                3 => new ShapeFit(ShapeKind.Triangle, v),
                4 when IsRectangle(v) => new ShapeFit(ShapeKind.Rectangle, v),
                _ => new ShapeFit(ShapeKind.Polygon, v),
            };
        }
        // Round shapes: sampled exactly, so a fit through them is exact too.
        var pts = closed ? outline.Take(n - 1).ToList() : outline.ToList();
        if (closed)
        {
            var c = new Vector2(pts.Average(p => p.X), pts.Average(p => p.Y));
            var radii = pts.Select(p => Vector2.Distance(p, c)).ToList();
            if (radii.Max() - radii.Min() < 0.01f * radii.Max() + 0.05f)
                return new ShapeFit(ShapeKind.Circle, [], c, radii.Average(), radii.Average());
            // Ellipse: the farthest sample is on the major axis, the nearest on the minor axis.
            int far = radii.IndexOf(radii.Max());
            float a = radii.Max(), b = radii.Min();
            var d = pts[far] - c;
            float rot = MathF.Atan2(d.Y, d.X);
            rot -= MathF.Round(rot / MathF.PI) * MathF.PI; // either end of the major axis: same ellipse
            return new ShapeFit(ShapeKind.Ellipse, [], c, a, b, rot);
        }
        if (ShapeRecognizer.FitCircle(pts) is { } fit)
        {
            var d0 = pts[0] - fit.Center;
            var d1 = pts[1] - fit.Center;
            float step = MathF.Atan2(d0.X * d1.Y - d0.Y * d1.X, Vector2.Dot(d0, d1));
            return new ShapeFit(ShapeKind.Arc, [], fit.Center, fit.Radius, fit.Radius, 0, MathF.Atan2(d0.Y, d0.X), step * (n - 1));
        }
        return new ShapeFit(ShapeKind.Polyline, outline.ToList());
    }

    private static bool IsRectangle(List<Vector2> v)
    {
        for (int i = 0; i < 4; i++)
        {
            var d1 = v[(i + 1) % 4] - v[i];
            var d2 = v[(i + 2) % 4] - v[(i + 1) % 4];
            if (MathF.Abs(Vector2.Dot(Vector2.Normalize(d1), Vector2.Normalize(d2))) > 0.01f) return false;
        }
        return true;
    }

    public static Vector2 Centroid(ShapeFit f) => f.Kind switch
    {
        ShapeKind.Circle or ShapeKind.Ellipse or ShapeKind.Arc => f.Center,
        _ => new Vector2(f.Vertices.Average(p => p.X), f.Vertices.Average(p => p.Y)),
    };

    // ------------------------------------------------------------------ resize while holding

    /// <summary>
    /// After a shape snaps, the pen is still down at <paramref name="grab"/>; moving it to <paramref name="pen"/>
    /// reshapes it. Lines, arrows and polylines: the last point follows. Circles: the radius follows.
    /// Arcs: the end follows round the centre. Rectangles and ellipses stretch along their own axes,
    /// from the side opposite the pen. Triangles and polygons scale and turn about their centre.
    /// </summary>
    public static ShapeFit Resize(ShapeFit original, Vector2 grab, Vector2 pen)
    {
        switch (original.Kind)
        {
            case ShapeKind.Line:
            case ShapeKind.Arrow:
            case ShapeKind.Polyline:
            {
                var v = original.Vertices.ToList();
                v[^1] = pen;
                return Vector2.Distance(v[0], v[^1]) < 1 ? original : original with { Vertices = v };
            }
            case ShapeKind.Curve:
            {
                // The start stays; the curve turns and stretches so its end follows the pen.
                var v = original.Vertices;
                var from = v[^1] - v[0]; var to = pen - v[0];
                if (from.Length() < 1 || to.Length() < 2) return original;
                var m = Matrix3x2.CreateScale(to.Length() / from.Length(), v[0]) * Matrix3x2.CreateRotation(MathF.Atan2(Cross(from, to), Vector2.Dot(from, to)), v[0]);
                return original with { Vertices = v.Select(p => Vector2.Transform(p, m)).ToList() };
            }
            case ShapeKind.Circle:
            {
                float r = MathF.Max(2, Vector2.Distance(original.Center, pen));
                return original with { RadiusX = r, RadiusY = r };
            }
            case ShapeKind.Arc:
            {
                var d = pen - original.Center;
                float r = MathF.Max(2, d.Length());
                float end = MathF.Atan2(d.Y, d.X);
                float sweep = end - original.StartAngle;
                // Keep turning the same way, by the shortest change from the current sweep.
                sweep += MathF.Round((original.Sweep - sweep) / MathF.Tau) * MathF.Tau;
                return original with { RadiusX = r, RadiusY = r, Sweep = sweep };
            }
            case ShapeKind.Ellipse:
            {
                var u = new Vector2(MathF.Cos(original.Rotation), MathF.Sin(original.Rotation));
                var w = new Vector2(-u.Y, u.X);
                var g = grab - original.Center; var p = pen - original.Center;
                float sx = Stretch(Vector2.Dot(g, u), Vector2.Dot(p, u), original.RadiusX);
                float sy = Stretch(Vector2.Dot(g, w), Vector2.Dot(p, w), original.RadiusY);
                return original with { RadiusX = MathF.Max(2, original.RadiusX * sx), RadiusY = MathF.Max(2, original.RadiusY * sy) };
            }
            case ShapeKind.Rectangle:
            {
                var v = original.Vertices;
                var u = Vector2.Normalize(v[1] - v[0]);
                var w = Vector2.Normalize(v[3] - v[0]);
                // The corner nearest the grab point moves; the opposite one stays.
                int moving = Enumerable.Range(0, 4).OrderBy(i => Vector2.DistanceSquared(v[i], grab)).First();
                var anchor = v[(moving + 2) % 4];
                var target = v[moving] + (pen - grab);
                var d = target - anchor;
                float du = Vector2.Dot(d, u), dw = Vector2.Dot(d, w);
                if (MathF.Abs(du) < 2 || MathF.Abs(dw) < 2) return original;
                var a = anchor;
                var b = anchor + u * du;
                var c = anchor + u * du + w * dw;
                var e = anchor + w * dw;
                return original with { Vertices = [a, b, c, e] };
            }
            default:
            {
                var c = Centroid(original);
                var g = grab - c; var p = pen - c;
                if (g.Length() < 4 || p.Length() < 2) return original;
                float scale = p.Length() / g.Length();
                float turn = MathF.Atan2(Cross(g, p), Vector2.Dot(g, p));
                var m = Matrix3x2.CreateScale(scale, c) * Matrix3x2.CreateRotation(turn, c);
                return original with { Vertices = original.Vertices.Select(x => Vector2.Transform(x, m)).ToList() };
            }
        }
    }

    private static float Stretch(float grab, float pen, float radius)
    {
        // Only stretch an axis the pen was clearly along when the shape snapped.
        if (MathF.Abs(grab) < 0.3f * radius) return 1;
        return MathF.Max(0.05f, pen / grab);
    }

    private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;

    // ------------------------------------------------------------------ handles (editing later)

    /// <summary>The points you can drag on a finished shape: corners and ends, a circle's rim, an ellipse's axes, an arc's ends.</summary>
    public static List<Vector2> Handles(ShapeFit f)
    {
        switch (f.Kind)
        {
            case ShapeKind.Circle:
                return [f.Center + new Vector2(f.RadiusX, 0), f.Center];
            case ShapeKind.Ellipse:
            {
                var u = new Vector2(MathF.Cos(f.Rotation), MathF.Sin(f.Rotation));
                var w = new Vector2(-u.Y, u.X);
                return [f.Center + u * f.RadiusX, f.Center + w * f.RadiusY, f.Center];
            }
            case ShapeKind.Arc:
            {
                var outline = f.Outline();
                return [outline[0], outline[^1], f.Center];
            }
            case ShapeKind.Curve:
                // The on-curve points; tangent handles come with curve editing.
                return f.Vertices.Where((_, i) => i % 3 == 0).ToList();
            default:
                return f.Vertices.ToList();
        }
    }

    /// <summary>The shape with handle <paramref name="index"/> moved to <paramref name="to"/>.</summary>
    public static ShapeFit MoveHandle(ShapeFit f, int index, Vector2 to)
    {
        switch (f.Kind)
        {
            case ShapeKind.Circle:
                if (index == 1) return f with { Center = to };
                float cr = MathF.Max(2, Vector2.Distance(f.Center, to));
                return f with { RadiusX = cr, RadiusY = cr };
            case ShapeKind.Ellipse:
            {
                if (index == 2) return f with { Center = to };
                var d = to - f.Center;
                float len = MathF.Max(2, d.Length());
                float angle = MathF.Atan2(d.Y, d.X);
                return index == 0
                    ? f with { RadiusX = len, Rotation = angle }
                    : f with { RadiusY = len, Rotation = angle - MathF.PI / 2 };
            }
            case ShapeKind.Arc:
            {
                if (index == 2) return f with { Center = to };
                var d = to - f.Center;
                float r = MathF.Max(2, d.Length());
                float a = MathF.Atan2(d.Y, d.X);
                if (index == 0)
                {
                    float end = f.StartAngle + f.Sweep;
                    float sweep = end - a;
                    sweep += MathF.Round((f.Sweep - sweep) / MathF.Tau) * MathF.Tau;
                    return f with { RadiusX = r, RadiusY = r, StartAngle = a, Sweep = sweep };
                }
                else
                {
                    float sweep = a - f.StartAngle;
                    sweep += MathF.Round((f.Sweep - sweep) / MathF.Tau) * MathF.Tau;
                    return f with { RadiusX = r, RadiusY = r, Sweep = sweep };
                }
            }
            case ShapeKind.Rectangle:
            {
                // Drag a corner: the opposite corner stays and the rectangle keeps its angle.
                var v = f.Vertices;
                var anchor = v[(index + 2) % 4];
                var u = Vector2.Normalize(v[1] - v[0]);
                var w = Vector2.Normalize(v[3] - v[0]);
                var d = to - anchor;
                float du = Vector2.Dot(d, u), dw = Vector2.Dot(d, w);
                if (MathF.Abs(du) < 2 || MathF.Abs(dw) < 2) return f;
                var corners = new Vector2[4];
                corners[(index + 2) % 4] = anchor;
                corners[index] = anchor + u * du + w * dw;
                // The other two corners share one coordinate with each.
                int next = (index + 1) % 4, prev = (index + 3) % 4;
                bool nextAlongU = MathF.Abs(Vector2.Dot(Vector2.Normalize(v[next] - v[index]), u)) > 0.5f;
                corners[next] = nextAlongU ? anchor + w * dw : anchor + u * du;
                corners[prev] = nextAlongU ? anchor + u * du : anchor + w * dw;
                return f with { Vertices = corners };
            }
            case ShapeKind.Curve:
            {
                // An on-curve point carries its two tangent handles with it, so the curve stays smooth there.
                var v = f.Vertices.ToList();
                int at = index * 3;
                if (at >= v.Count) return f;
                var delta = to - v[at];
                for (int i = Math.Max(0, at - 1); i <= Math.Min(v.Count - 1, at + 1); i++) v[i] += delta;
                return f with { Vertices = v };
            }
            default:
            {
                var v = f.Vertices.ToList();
                v[index] = to;
                return f with { Vertices = v };
            }
        }
    }

    // ------------------------------------------------------------------ measurements

    /// <summary>Size of a shape for the live label, in millimetres (paper is 96 DIPs per inch).</summary>
    public static string Measure(ShapeFit f)
    {
        const float mm = 25.4f / 96;
        static string L(float d) => $"{d * mm:0.0} mm";
        switch (f.Kind)
        {
            case ShapeKind.Line:
            case ShapeKind.Arrow:
            {
                var d = f.Vertices[1] - f.Vertices[0];
                float deg = -MathF.Atan2(d.Y, d.X) * 180 / MathF.PI;
                return $"{L(d.Length())}  ·  {deg:0}°";
            }
            case ShapeKind.Curve: return $"length {L(ShapeGeometry.Length(f))}";
            case ShapeKind.Circle: return $"r {L(f.RadiusX)}  ·  d {L(2 * f.RadiusX)}";
            case ShapeKind.Ellipse: return $"{L(2 * f.RadiusX)} × {L(2 * f.RadiusY)}";
            case ShapeKind.Arc: return $"r {L(f.RadiusX)}  ·  {MathF.Abs(f.Sweep) * 180 / MathF.PI:0}°";
            case ShapeKind.Rectangle:
                return $"{L(Vector2.Distance(f.Vertices[0], f.Vertices[1]))} × {L(Vector2.Distance(f.Vertices[1], f.Vertices[2]))}";
            default:
            {
                var v = f.Vertices;
                int edges = f.IsClosed ? v.Count : v.Count - 1;
                var sides = Enumerable.Range(0, edges).Select(i => L(Vector2.Distance(v[i], v[(i + 1) % v.Count])));
                return string.Join("  ·  ", sides);
            }
        }
    }
}

/// <summary>
/// Makes a new shape meet the shapes already drawn exactly: corners and ends land on other shapes' corners,
/// ends, midpoints, centres, edges and rims; lines turn parallel or perpendicular to nearby lines and meet
/// circles at a tangent; circles share centres, radii or touch lines and other circles.
/// </summary>
public static class ShapeBinder
{
    private readonly record struct Target(BindKind Kind, Vector2 At);

    /// <param name="others">Shapes already on the page near the new one.</param>
    /// <param name="tolerance">How far (in page units) a point may be pulled; about 12 screen pixels.</param>
    /// <param name="onlyHandle">When editing, only this handle is bound; the rest stay where they are.</param>
    /// <param name="ports">Connection points of engineering symbols nearby; ends snap to these first.</param>
    public static (ShapeFit Fit, List<BindHint> Hints) Bind(ShapeFit fit, IReadOnlyList<ShapeFit> others, float tolerance, int? onlyHandle = null,
        IReadOnlyList<Vector2>? ports = null)
    {
        var hints = new List<BindHint>();
        if (others.Count == 0 && (ports is null || ports.Count == 0)) return (fit, hints);
        var points = PointTargets(others);
        if (ports is not null) points.AddRange(ports.Select(p => new Target(BindKind.Port, p)));

        switch (fit.Kind)
        {
            case ShapeKind.Line:
            case ShapeKind.Arrow:
            case ShapeKind.Polyline:
            case ShapeKind.Triangle:
            case ShapeKind.Polygon:
            {
                var v = fit.Vertices.ToList();
                var bound = new bool[v.Count];
                for (int i = 0; i < v.Count; i++)
                {
                    if (onlyHandle is { } h && h != i) continue;
                    // A line's end near a circle meets it at a tangent, unless a real corner is right there.
                    if (fit.Kind is ShapeKind.Line or ShapeKind.Arrow && v.Count == 2
                        && Tangent(v[1 - i], v[i], others, tolerance) is { } tan
                        && Nearest(v[i], points.Where(t => t.Kind == BindKind.Vertex && !OnAnyCircle(t.At, others)).ToList(), tolerance * 0.5f) is null)
                    {
                        v[i] = tan;
                        bound[i] = true;
                        hints.Add(new BindHint(BindKind.Tangent, tan));
                        continue;
                    }
                    if (SnapPoint(v[i], points, others, tolerance) is { } s)
                    {
                        v[i] = s.At;
                        bound[i] = true;
                        hints.Add(new BindHint(s.Kind, s.At));
                    }
                }
                if (fit.Kind is ShapeKind.Line or ShapeKind.Arrow)
                {
                    // A free end: tangent to a circle, else parallel or perpendicular to a nearby line.
                    for (int end = 1; end >= 0; end--)
                    {
                        if (bound[end] || onlyHandle is { } h2 && h2 != end) continue;
                        var fixedEnd = v[1 - end];
                        if (Tangent(fixedEnd, v[end], others, tolerance) is { } t)
                        {
                            v[end] = t;
                            bound[end] = true;
                            hints.Add(new BindHint(BindKind.Tangent, t));
                            break;
                        }
                        if (end == 1 && Direction(fixedEnd, v[end], others) is { } dir)
                        {
                            v[end] = dir.End;
                            hints.Add(new BindHint(dir.Kind, Vector2.Lerp(fixedEnd, dir.End, 0.5f), Vector2.Normalize(dir.End - fixedEnd)));
                        }
                    }
                }
                if (fit.Kind is ShapeKind.Triangle or ShapeKind.Polygon && v.Distinct().Count() != v.Count) return (fit, new());
                if (Vector2.Distance(v[0], v[^1]) < 1 && fit.Kind is ShapeKind.Line or ShapeKind.Arrow) return (fit, new());
                return (fit with { Vertices = v }, hints);
            }
            case ShapeKind.Rectangle:
            {
                // Rigid: turn to match nearby edges, then slide so the best corner or edge midpoint meets its target.
                var f = AlignToEdges(fit, others, out var turned);
                if (turned) hints.Add(new BindHint(BindKind.Parallel, ShapeTools.Centroid(f)));
                var v = f.Vertices.ToList();
                var probes = v.Concat(Enumerable.Range(0, 4).Select(i => (v[i] + v[(i + 1) % 4]) / 2)).ToList();
                Target? best = null;
                Vector2 shift = Vector2.Zero;
                float bestD = float.MaxValue;
                foreach (var p in probes)
                {
                    if (SnapPoint(p, points, others, tolerance) is { } s && Vector2.Distance(p, s.At) < bestD)
                    {
                        bestD = Vector2.Distance(p, s.At);
                        best = s;
                        shift = s.At - p;
                    }
                }
                if (best is { } b)
                {
                    f = f with { Vertices = v.Select(p => p + shift).ToList() };
                    hints.Add(new BindHint(b.Kind, b.At));
                }
                return (f, hints);
            }
            case ShapeKind.Circle:
            case ShapeKind.Ellipse:
            {
                var f = fit;
                bool centreMoves = onlyHandle is null || (fit.Kind == ShapeKind.Circle ? onlyHandle == 1 : onlyHandle == 2);
                if (centreMoves)
                {
                    // Centre on another centre, corner or end.
                    var centreTargets = points.Where(t => t.Kind is BindKind.Center or BindKind.Vertex or BindKind.Midpoint).ToList();
                    if (Nearest(f.Center, centreTargets, tolerance) is { } c)
                    {
                        f = f with { Center = c.At };
                        hints.Add(new BindHint(c.Kind == BindKind.Center ? BindKind.Concentric : c.Kind, c.At));
                    }
                }
                if (f.Kind == ShapeKind.Circle && onlyHandle is null or 0)
                {
                    float r = f.RadiusX;
                    float? newR = null;
                    BindHint? hint = null;
                    // Through a point (a corner on the rim)…
                    foreach (var t in points)
                    {
                        float d = Vector2.Distance(t.At, f.Center);
                        if (d > 1 && MathF.Abs(d - r) < tolerance && (newR is null || MathF.Abs(d - r) < MathF.Abs(newR.Value - r)))
                        {
                            newR = d;
                            hint = new BindHint(BindKind.Vertex, t.At);
                        }
                    }
                    // …or touching a line or another circle, or the same size as one.
                    if (newR is null)
                    {
                        foreach (var o in others)
                        {
                            if (o.Kind is ShapeKind.Circle or ShapeKind.Arc && Vector2.Distance(o.Center, f.Center) > 1)
                            {
                                float d = Vector2.Distance(o.Center, f.Center);
                                foreach (float candidate in new[] { d - o.RadiusX, o.RadiusX - d, d + o.RadiusX })
                                {
                                    if (candidate > 2 && MathF.Abs(candidate - r) < tolerance && (newR is null || MathF.Abs(candidate - r) < MathF.Abs(newR.Value - r)))
                                    {
                                        newR = candidate;
                                        var dir = Vector2.Normalize(o.Center - f.Center);
                                        hint = new BindHint(BindKind.Tangent, f.Center + dir * candidate * (candidate == o.RadiusX - d ? -1 : 1));
                                    }
                                }
                            }
                            foreach (var (a, b) in Edges(o))
                            {
                                var foot = Foot(f.Center, a, b);
                                float d = Vector2.Distance(foot, f.Center);
                                if (d > 2 && MathF.Abs(d - r) < tolerance && OnSegment(foot, a, b) && (newR is null || MathF.Abs(d - r) < MathF.Abs(newR.Value - r)))
                                {
                                    newR = d;
                                    hint = new BindHint(BindKind.Tangent, foot);
                                }
                            }
                        }
                    }
                    if (newR is null)
                    {
                        foreach (var o in others.Where(o => o.Kind == ShapeKind.Circle))
                            if (MathF.Abs(o.RadiusX - r) < tolerance * 0.6f) { newR = o.RadiusX; hint = new BindHint(BindKind.EqualRadius, f.Center + new Vector2(o.RadiusX, 0)); }
                    }
                    if (newR is { } nr && hint is { } hh)
                    {
                        f = f with { RadiusX = nr, RadiusY = nr };
                        hints.Add(hh);
                    }
                }
                return (f, hints);
            }
            case ShapeKind.Arc:
            {
                var f = fit;
                if (onlyHandle is null or 2)
                {
                    var centreTargets = points.Where(t => t.Kind is BindKind.Center or BindKind.Vertex).ToList();
                    if (Nearest(f.Center, centreTargets, tolerance) is { } c)
                    {
                        f = f with { Center = c.At };
                        hints.Add(new BindHint(BindKind.Concentric, c.At));
                    }
                }
                // Ends onto corners and ends.
                var outline = f.Outline();
                if (onlyHandle is null or 0 && Nearest(outline[0], points, tolerance) is { } s0)
                {
                    f = ShapeTools.MoveHandle(f, 0, s0.At);
                    hints.Add(new BindHint(s0.Kind, s0.At));
                }
                outline = f.Outline();
                if (onlyHandle is null or 1 && Nearest(outline[^1], points, tolerance) is { } s1)
                {
                    // Keep the radius when the start is already bound: only the angle changes.
                    var d = s1.At - f.Center;
                    float a = MathF.Atan2(d.Y, d.X);
                    float sweep = a - f.StartAngle;
                    sweep += MathF.Round((f.Sweep - sweep) / MathF.Tau) * MathF.Tau;
                    f = f with { Sweep = sweep };
                    hints.Add(new BindHint(s1.Kind, f.Outline()[^1]));
                }
                return (f, hints);
            }
            case ShapeKind.Curve:
            {
                // Curve ends land on corners, ends, midpoints, centres, edges and rims; the curve keeps its form.
                var f = fit;
                foreach (var (port, i) in new[] { ("end0", 0), ("end1", 1) })
                {
                    if (onlyHandle is { } h && h != (i == 0 ? 0 : ShapeTools.Handles(f).Count - 1)) continue;
                    var end = i == 0 ? f.Vertices[0] : f.Vertices[^1];
                    if (SnapPoint(end, points, others, tolerance) is not { } s) continue;
                    f = Squagle.Objects.SmartPorts.Move(f, port, s.At);
                    hints.Add(new BindHint(s.Kind, s.At));
                }
                return (f, hints);
            }
            default:
                return (fit, hints);
        }
    }

    /// <summary>
    /// v0.17 hover preview: the corners, ends, midpoints and centres the next stroke would snap to on these shapes.
    /// Tangent points depend on the next stroke, so they show while drawing, not here.
    /// </summary>
    public static List<(BindKind Kind, Vector2 At)> SnapPoints(IReadOnlyList<ShapeFit> shapes) =>
        PointTargets(shapes).Select(t => (t.Kind, t.At)).Distinct().ToList();

    private static List<Target> PointTargets(IReadOnlyList<ShapeFit> others)
    {
        var list = new List<Target>();
        foreach (var o in others)
        {
            switch (o.Kind)
            {
                case ShapeKind.Circle:
                    list.Add(new(BindKind.Center, o.Center));
                    for (int i = 0; i < 4; i++)
                        list.Add(new(BindKind.Vertex, o.Center + o.RadiusX * new Vector2(MathF.Cos(i * MathF.PI / 2), MathF.Sin(i * MathF.PI / 2))));
                    break;
                case ShapeKind.Ellipse:
                {
                    list.Add(new(BindKind.Center, o.Center));
                    var u = new Vector2(MathF.Cos(o.Rotation), MathF.Sin(o.Rotation));
                    var w = new Vector2(-u.Y, u.X);
                    foreach (var p in new[] { u * o.RadiusX, -u * o.RadiusX, w * o.RadiusY, -w * o.RadiusY }) list.Add(new(BindKind.Vertex, o.Center + p));
                    break;
                }
                case ShapeKind.Curve:
                    list.Add(new(BindKind.Vertex, o.Vertices[0]));
                    list.Add(new(BindKind.Vertex, o.Vertices[^1]));
                    break;
                case ShapeKind.Arc:
                {
                    list.Add(new(BindKind.Center, o.Center));
                    var outline = o.Outline();
                    list.Add(new(BindKind.Vertex, outline[0]));
                    list.Add(new(BindKind.Vertex, outline[^1]));
                    break;
                }
                default:
                {
                    foreach (var v in o.Vertices) list.Add(new(BindKind.Vertex, v));
                    foreach (var (a, b) in Edges(o)) list.Add(new(BindKind.Midpoint, (a + b) / 2));
                    if (o.IsClosed) list.Add(new(BindKind.Center, ShapeTools.Centroid(o)));
                    break;
                }
            }
        }
        return list;
    }

    private static bool OnAnyCircle(Vector2 p, IReadOnlyList<ShapeFit> others) =>
        others.Any(o => o.Kind is ShapeKind.Circle or ShapeKind.Arc or ShapeKind.Ellipse
            && MathF.Abs(Vector2.Distance(p, o.Center) - MathF.Max(o.RadiusX, o.RadiusY)) < 0.5f + MathF.Abs(o.RadiusX - o.RadiusY));

    private static IEnumerable<(Vector2 A, Vector2 B)> Edges(ShapeFit o)
    {
        if (o.Kind is ShapeKind.Circle or ShapeKind.Ellipse or ShapeKind.Arc) yield break;
        var v = o.Kind == ShapeKind.Curve ? o.Outline() : o.Vertices;
        int n = v.Count;
        int edges = o.IsClosed ? n : n - 1;
        for (int i = 0; i < edges; i++) yield return (v[i], v[(i + 1) % n]);
    }

    private static Target? Nearest(Vector2 p, List<Target> targets, float tolerance)
    {
        Target? best = null;
        float bestD = tolerance;
        foreach (var t in targets)
        {
            // Corners and ends win a near-tie against midpoints and centres.
            float d = Vector2.Distance(p, t.At) * (t.Kind == BindKind.Port ? 0.6f : t.Kind == BindKind.Vertex ? 0.85f : 1f);
            if (d < bestD) { bestD = d; best = t; }
        }
        return best;
    }

    /// <summary>A corner or end, else a point on an edge or rim.</summary>
    private static Target? SnapPoint(Vector2 p, List<Target> points, IReadOnlyList<ShapeFit> others, float tolerance)
    {
        if (Nearest(p, points, tolerance) is { } t) return t;
        Target? best = null;
        float bestD = tolerance * 0.8f;
        foreach (var o in others)
        {
            if (o.Kind is ShapeKind.Circle or ShapeKind.Arc)
            {
                var d = p - o.Center;
                if (d.LengthSquared() < 1e-6f) continue;
                var on = o.Center + Vector2.Normalize(d) * o.RadiusX;
                float dist = Vector2.Distance(p, on);
                if (dist < bestD && (o.Kind == ShapeKind.Circle || InSweep(o, on))) { bestD = dist; best = new(BindKind.OnCircle, on); }
                continue;
            }
            if (o.Kind == ShapeKind.Ellipse)
            {
                var near = o.Outline().OrderBy(q => Vector2.DistanceSquared(q, p)).First();
                float dist = Vector2.Distance(p, near);
                if (dist < bestD) { bestD = dist; best = new(BindKind.OnCircle, near); }
                continue;
            }
            foreach (var (a, b) in Edges(o))
            {
                var foot = Foot(p, a, b);
                if (!OnSegment(foot, a, b)) continue;
                float dist = Vector2.Distance(p, foot);
                if (dist < bestD) { bestD = dist; best = new(BindKind.OnEdge, foot); }
            }
        }
        return best;
    }

    private static bool InSweep(ShapeFit arc, Vector2 p)
    {
        var d = p - arc.Center;
        float a = MathF.Atan2(d.Y, d.X) - arc.StartAngle;
        if (arc.Sweep < 0) a = -a;
        a %= MathF.Tau;
        if (a < 0) a += MathF.Tau;
        return a <= MathF.Abs(arc.Sweep) + 0.01f;
    }

    private static Vector2 Foot(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        float len2 = ab.LengthSquared();
        if (len2 < 1e-6f) return a;
        return a + ab * (Vector2.Dot(p - a, ab) / len2);
    }

    private static bool OnSegment(Vector2 foot, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        float t = Vector2.Dot(foot - a, ab) / MathF.Max(ab.LengthSquared(), 1e-6f);
        return t is >= -0.001f and <= 1.001f;
    }

    /// <summary>The point on a circle where a line from <paramref name="from"/> just touches it, if the end is near it.</summary>
    private static Vector2? Tangent(Vector2 from, Vector2 end, IReadOnlyList<ShapeFit> others, float tolerance)
    {
        foreach (var o in others.Where(o => o.Kind == ShapeKind.Circle))
        {
            var dc = from - o.Center;
            float dist = dc.Length();
            float r = o.RadiusX;
            if (dist <= r + 1) continue;
            float alpha = MathF.Acos(r / dist);
            float baseAngle = MathF.Atan2(dc.Y, dc.X);
            foreach (float s in new[] { 1f, -1f })
            {
                float a = baseAngle + s * alpha;
                var t = o.Center + r * new Vector2(MathF.Cos(a), MathF.Sin(a));
                if (Vector2.Distance(t, end) < tolerance * 1.5f) return t;
            }
        }
        return null;
    }

    /// <summary>Turns a line about its fixed end to be parallel or perpendicular to a nearby line, within 6 degrees.</summary>
    private static (Vector2 End, BindKind Kind)? Direction(Vector2 from, Vector2 end, IReadOnlyList<ShapeFit> others)
    {
        var d = end - from;
        float len = d.Length();
        if (len < 10) return null;
        float angle = MathF.Atan2(d.Y, d.X);
        (Vector2, BindKind)? best = null;
        float bestDiff = 6 * MathF.PI / 180;
        foreach (var o in others)
        {
            foreach (var (a, b) in Edges(o))
            {
                var e = b - a;
                if (e.LengthSquared() < 25) continue;
                float ea = MathF.Atan2(e.Y, e.X);
                foreach (var (offset, kind) in new[] { (0f, BindKind.Parallel), (MathF.PI / 2, BindKind.Perpendicular) })
                {
                    float target = ea + offset;
                    float diff = angle - target;
                    diff -= MathF.Round(diff / MathF.PI) * MathF.PI;
                    // Level and upright lines are already handled by angle snapping: only bind to slanted ones.
                    float level = target - MathF.Round(target / (MathF.PI / 2)) * (MathF.PI / 2);
                    if (MathF.Abs(level) < 0.01f) continue;
                    if (MathF.Abs(diff) < bestDiff)
                    {
                        bestDiff = MathF.Abs(diff);
                        float na = angle - diff;
                        best = (from + len * new Vector2(MathF.Cos(na), MathF.Sin(na)), kind);
                    }
                }
            }
        }
        return best;
    }

    private static ShapeFit AlignToEdges(ShapeFit rect, IReadOnlyList<ShapeFit> others, out bool turned)
    {
        turned = false;
        var v = rect.Vertices;
        float angle = MathF.Atan2(v[1].Y - v[0].Y, v[1].X - v[0].X);
        float best = 6 * MathF.PI / 180;
        float? turn = null;
        foreach (var o in others)
            foreach (var (a, b) in Edges(o))
            {
                if ((b - a).LengthSquared() < 25) continue;
                float ea = MathF.Atan2(b.Y - a.Y, b.X - a.X);
                float diff = ea - angle;
                diff -= MathF.Round(diff / (MathF.PI / 2)) * (MathF.PI / 2);
                if (MathF.Abs(diff) < best && MathF.Abs(diff) > 1e-4f) { best = MathF.Abs(diff); turn = diff; }
            }
        if (turn is not { } t) return rect;
        turned = true;
        var c = ShapeTools.Centroid(rect);
        var m = Matrix3x2.CreateRotation(t, c);
        return rect with { Vertices = v.Select(p => Vector2.Transform(p, m)).ToList() };
    }
}
