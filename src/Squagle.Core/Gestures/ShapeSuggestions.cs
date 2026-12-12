using System.Numerics;
using Squagle.Objects;
using Squagle.Precision;

namespace Squagle.Gestures;

/// <summary>A shape offered on the suggestion ring or the second-chance chip, already placed.</summary>
public sealed record Suggestion(string Label, ShapeFit Shape);

/// <summary>
/// Likely shapes for a held stroke that matched nothing confidently, each fitted to the stroke's box and ranked by
/// how closely its outline follows the stroke; and shapes to insert at a point on empty paper.
/// </summary>
public static class ShapeSuggestions
{
    public static List<Suggestion> ForStroke(IReadOnlyList<Vector2> stroke, int max = 5, ShapeKind? except = null)
    {
        if (stroke.Count < 2) return [];
        var box = RectF.Bounds(stroke.ToArray());
        float diag = MathF.Max(1, MathF.Sqrt(box.Width * box.Width + box.Height * box.Height));
        if (diag < 8) return [];
        var c = new Vector2(box.X + box.Width / 2, box.Y + box.Height / 2);
        var a = stroke[0]; var z = stroke[^1];
        float w = MathF.Max(box.Width, 4), h = MathF.Max(box.Height, 4);
        var list = new List<ShapeFit>
        {
            new(ShapeKind.Circle, [], c, (w + h) / 4, (w + h) / 4),
            new(ShapeKind.Ellipse, [], c, w / 2, h / 2),
            new(ShapeKind.Rectangle, [new(box.X, box.Y), new(box.X + w, box.Y), new(box.X + w, box.Y + h), new(box.X, box.Y + h)]),
            new(ShapeKind.Triangle, [new(box.X, box.Y + h), new(box.X + w, box.Y + h), new(c.X, box.Y)]),
        };
        if (Vector2.Distance(a, z) > 10)
        {
            list.Add(new ShapeFit(ShapeKind.Line, [a, z]));
            list.Add(new ShapeFit(ShapeKind.Arrow, [a, z]));
            if (ThreePointArc(a, stroke[stroke.Count / 2], z) is { } arc) list.Add(arc);
            var controls = CurveFitter.Fit(ShapeRecognizer.Resample(stroke, 64), MathF.Max(3, 0.05f * diag));
            if (CurveFitter.Pieces(controls) is >= 1 and <= ShapeRecognizer.MaxCurvePieces) list.Add(new ShapeFit(ShapeKind.Curve, controls));
        }
        return list
            .Where(f => f.Kind != except)
            .Select(f => (f, err: MeanDistance(stroke, f)))
            .OrderBy(x => x.err)
            .Take(max)
            .Select(x => new Suggestion(Registry.Find(Registry.KindOf(x.f.Kind))!.Name, x.f))
            .ToList();
    }

    /// <summary>Shapes to insert at <paramref name="at"/> on empty paper, <paramref name="size"/> across.</summary>
    public static List<Suggestion> AtPoint(Vector2 at, float size)
    {
        float r = size / 2;
        var shapes = new[]
        {
            new ShapeFit(ShapeKind.Circle, [], at, r, r),
            new ShapeFit(ShapeKind.Rectangle, [at + new Vector2(-r, -r * 0.6f), at + new Vector2(r, -r * 0.6f), at + new Vector2(r, r * 0.6f), at + new Vector2(-r, r * 0.6f)]),
            new ShapeFit(ShapeKind.Line, [at - new Vector2(r, 0), at + new Vector2(r, 0)]),
            new ShapeFit(ShapeKind.Arrow, [at - new Vector2(r, 0), at + new Vector2(r, 0)]),
            new ShapeFit(ShapeKind.Triangle, [at + new Vector2(-r, r * 0.8f), at + new Vector2(r, r * 0.8f), at + new Vector2(0, -r * 0.8f)]),
        };
        return shapes.Select(f => new Suggestion(Registry.Find(Registry.KindOf(f.Kind))!.Name, f)).ToList();
    }

    private static float MeanDistance(IReadOnlyList<Vector2> stroke, ShapeFit f)
    {
        float sum = 0;
        int n = 0;
        for (int i = 0; i < stroke.Count; i += Math.Max(1, stroke.Count / 48)) { sum += Vector2.Distance(stroke[i], ShapeGeometry.Nearest(f, stroke[i])); n++; }
        // And the other way, so a small shape inside a big stroke doesn't look like a perfect fit.
        var outline = f.Outline();
        var poly = new ShapeFit(ShapeKind.Polyline, stroke.ToList());
        for (int i = 0; i < outline.Count; i += Math.Max(1, outline.Count / 24)) { sum += Vector2.Distance(outline[i], ShapeGeometry.Nearest(poly, outline[i])); n++; }
        return sum / Math.Max(1, n);
    }

    private static ShapeFit? ThreePointArc(Vector2 a, Vector2 b, Vector2 c)
    {
        float d = 2 * (a.X * (b.Y - c.Y) + b.X * (c.Y - a.Y) + c.X * (a.Y - b.Y));
        if (MathF.Abs(d) < 1e-3f) return null;
        float a2 = a.LengthSquared(), b2 = b.LengthSquared(), c2 = c.LengthSquared();
        var o = new Vector2((a2 * (b.Y - c.Y) + b2 * (c.Y - a.Y) + c2 * (a.Y - b.Y)) / d, (a2 * (c.X - b.X) + b2 * (a.X - c.X) + c2 * (b.X - a.X)) / d);
        float r = Vector2.Distance(o, a);
        if (r > 1e5f) return null;
        float t0 = MathF.Atan2(a.Y - o.Y, a.X - o.X), t1 = MathF.Atan2(b.Y - o.Y, b.X - o.X), t2 = MathF.Atan2(c.Y - o.Y, c.X - o.X);
        static float Norm(float x) { while (x < 0) x += MathF.Tau; while (x >= MathF.Tau) x -= MathF.Tau; return x; }
        float s1 = Norm(t1 - t0), s2 = Norm(t2 - t0);
        float sweep = s1 < s2 ? s2 : s2 - MathF.Tau; // go the way that passes through b
        return new ShapeFit(ShapeKind.Arc, [], o, r, r, 0, t0, sweep);
    }
}
