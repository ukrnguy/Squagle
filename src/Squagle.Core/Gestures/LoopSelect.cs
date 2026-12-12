using System.Numerics;
using Squagle.Ink;

namespace Squagle.Gestures;

/// <summary>
/// A closed loop drawn around whole items offers to select them (a chip; it never selects by itself, since circling
/// an answer is normal note-taking). The loop must come back near its start and enclose at least one whole item.
/// </summary>
public static class LoopSelect
{
    /// <summary>The items fully inside the loop, or empty when the stroke isn't a closed loop around anything.</summary>
    public static List<Stroke> Enclosed(IReadOnlyList<Vector2> loop, IEnumerable<Stroke> page, Stroke? self = null)
    {
        if (loop.Count < 8) return [];
        var box = RectF.Bounds(loop.ToArray());
        float diag = MathF.Sqrt(box.Width * box.Width + box.Height * box.Height);
        if (diag < 20) return [];
        float gap = Vector2.Distance(loop[0], loop[^1]);
        if (gap > MathF.Max(20, 0.15f * diag)) return [];
        float length = 0;
        for (int i = 1; i < loop.Count; i++) length += Vector2.Distance(loop[i - 1], loop[i]);
        if (length < 1.8f * diag) return [];

        var list = new List<Stroke>();
        foreach (var s in page)
        {
            if (s == self || !Contains(box, s.Bounds)) continue;
            var pts = s.IsBlock ? s.BlockCorners() : s.Points.Select(p => p.Position).ToArray();
            if (pts.All(p => Inside(loop, p))) list.Add(s);
        }
        return list;
    }

    private static bool Contains(RectF outer, RectF inner) =>
        inner.X >= outer.X && inner.Y >= outer.Y && inner.Right <= outer.Right && inner.Bottom <= outer.Bottom;

    /// <summary>Even-odd point in polygon (the loop is closed from its end back to its start).</summary>
    public static bool Inside(IReadOnlyList<Vector2> poly, Vector2 p)
    {
        bool inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
        {
            var a = poly[i]; var b = poly[j];
            if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
        }
        return inside;
    }
}
