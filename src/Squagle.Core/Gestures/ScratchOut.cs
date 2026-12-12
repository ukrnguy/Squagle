using System.Numerics;
using Squagle.Ink;

namespace Squagle.Gestures;

/// <summary>What a scratch-out would do: the strokes it covers, and whether it may erase them without asking.</summary>
public sealed record ScratchResult(IReadOnlyList<Stroke> Covered, bool NeedsConfirm);

/// <summary>
/// Scribbling back and forth over ink erases it, but never too much. A stroke is a scribble only with 4 or more
/// reversals (turns over 150 degrees), drawn in under 1.5 s, at least half its length over existing ink, and passes
/// that go over the same ground (each moves on less than a fifth of its length). Only strokes with 60% of their length inside the
/// swept zone go; more than <see cref="DefaultCap"/>, or anything reaching outside the scribble's box, asks first.
/// </summary>
public static class ScratchOut
{
    public const int MinReversals = 4;
    public const double MaxDurationMs = 1500;
    public const float CoverFraction = 0.6f;
    public const int DefaultCap = 25;

    /// <summary>
    /// Turns sharper than 150 degrees along the path, comparing the direction over <paramref name="span"/> DIPs before
    /// and after each point, so rounded turnarounds count and jitter doesn't.
    /// </summary>
    public static int Reversals(IReadOnlyList<Vector2> pts, float span = 8)
    {
        var s = new List<Vector2> { pts[0] };
        foreach (var p in pts)
            if (Vector2.Distance(p, s[^1]) >= 1.5f) s.Add(p);
        int count = 0;
        float limit = MathF.Cos(150 * MathF.PI / 180);
        int i = 1;
        while (i < s.Count - 1)
        {
            int a = i, b = i;
            while (a > 0 && Vector2.Distance(s[a], s[i]) < span) a--;
            while (b < s.Count - 1 && Vector2.Distance(s[b], s[i]) < span) b++;
            if (a == i || b == i || Vector2.Distance(s[a], s[i]) < span * 0.5f || Vector2.Distance(s[b], s[i]) < span * 0.5f) { i++; continue; }
            var d1 = Vector2.Normalize(s[i] - s[a]);
            var d2 = Vector2.Normalize(s[b] - s[i]);
            if (Vector2.Dot(d1, d2) < limit) { count++; i = b; continue; }
            i++;
        }
        return count;
    }

    /// <summary>The shape test alone (reversals, speed, proportions), before looking at what is underneath.</summary>
    public static bool LooksLikeScribble(IReadOnlyList<Vector2> pts, double durationMs)
    {
        if (pts.Count < 8 || durationMs > MaxDurationMs) return false;
        if (Reversals(pts) < MinReversals) return false;
        // The back-and-forth direction: the main axis of the segment directions (sign ignored).
        float sxx = 0, syy = 0, sxy = 0;
        for (int i = 1; i < pts.Count; i++)
        {
            var d = pts[i] - pts[i - 1];
            float len = d.Length();
            if (len < 1e-3f) continue;
            d /= len;
            sxx += d.X * d.X * len; syy += d.Y * d.Y * len; sxy += d.X * d.Y * len;
        }
        float angle = 0.5f * MathF.Atan2(2 * sxy, sxx - syy);
        var u = new Vector2(MathF.Cos(angle), MathF.Sin(angle)); var w = new Vector2(-u.Y, u.X);
        float along = pts.Max(p => Vector2.Dot(p, u)) - pts.Min(p => Vector2.Dot(p, u));
        float across = pts.Max(p => Vector2.Dot(p, w)) - pts.Min(p => Vector2.Dot(p, w));
        if (along < 6) return false;
        // A scribble goes over the same ground again and again: each pass moves on only a little compared with its
        // length. Springs, zig-zags and m, w, M, W move on a lot with every stroke.
        float advance = across / MathF.Max(1, Reversals(pts));
        return advance <= MaxAdvance * along;
    }

    /// <summary>How far each pass may move on, as a fraction of the pass length.</summary>
    public const float MaxAdvance = 0.2f;

    /// <summary>
    /// The full test: a scribble over ink. Returns null when the stroke should stay ink (shading on empty paper,
    /// handwriting, a spring drawn over a line).
    /// </summary>
    public static ScratchResult? Evaluate(IReadOnlyList<Vector2> pts, double durationMs, float penWidth,
        IEnumerable<Stroke> page, int cap = DefaultCap)
    {
        if (!LooksLikeScribble(pts, durationMs)) return null;
        var hull = ConvexHull(pts);
        float pad = penWidth / 2;
        var box = RectF.Bounds(pts.ToArray());
        var near = page.Where(s => s.Bounds.Intersects(box.Inflate(pad))).ToList();
        if (near.Count == 0) return null;

        // At least half the scribble's path lies over existing ink or objects.
        float total = 0, over = 0;
        for (int i = 1; i < pts.Count; i++)
        {
            float len = Vector2.Distance(pts[i - 1], pts[i]);
            total += len;
            var mid = (pts[i - 1] + pts[i]) / 2;
            if (near.Any(s => s.Bounds.Inflate(2).Contains(mid))) over += len;
        }
        if (total <= 0 || over < 0.5f * total) return null;

        var covered = new List<Stroke>();
        foreach (var s in near)
        {
            float frac = s.IsBlock ? BoxCovered(s.Bounds, hull, pad) : LengthCovered(s, hull, pad);
            if (frac >= CoverFraction) covered.Add(s);
        }
        if (covered.Count == 0) return null;
        var reach = box.Inflate(MathF.Max(pad, 0.1f * MathF.Max(box.Width, box.Height)));
        bool confirm = covered.Count > cap || covered.Any(s => !Inside(reach, s.Bounds));
        return new ScratchResult(covered, confirm);
    }

    private static bool Inside(RectF outer, RectF inner) =>
        inner.X >= outer.X && inner.Y >= outer.Y && inner.Right <= outer.Right && inner.Bottom <= outer.Bottom;

    private static float LengthCovered(Stroke s, List<Vector2> hull, float pad)
    {
        var p = s.Points;
        if (p.Count == 1) return InZone(p[0].Position, hull, pad) ? 1 : 0;
        float total = 0, inside = 0;
        for (int i = 1; i < p.Count; i++)
        {
            float len = Vector2.Distance(p[i - 1].Position, p[i].Position);
            total += len;
            if (InZone((p[i - 1].Position + p[i].Position) / 2, hull, pad)) inside += len;
        }
        return total <= 0 ? (InZone(p[0].Position, hull, pad) ? 1 : 0) : inside / total;
    }

    private static float BoxCovered(RectF b, List<Vector2> hull, float pad)
    {
        int n = 0, inside = 0;
        for (int i = 0; i <= 6; i++)
            for (int j = 0; j <= 6; j++)
            {
                n++;
                if (InZone(new Vector2(b.X + b.Width * i / 6, b.Y + b.Height * j / 6), hull, pad)) inside++;
            }
        return (float)inside / n;
    }

    /// <summary>Inside the swept zone: the scribble's convex hull widened by <paramref name="pad"/>.</summary>
    private static bool InZone(Vector2 p, List<Vector2> hull, float pad)
    {
        if (hull.Count < 3) return hull.Count > 0 && hull.Min(h => Vector2.Distance(h, p)) <= pad;
        bool inside = true;
        for (int i = 0; i < hull.Count; i++)
        {
            var a = hull[i]; var b = hull[(i + 1) % hull.Count];
            if ((b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X) < 0) { inside = false; break; }
        }
        if (inside) return true;
        for (int i = 0; i < hull.Count; i++)
        {
            var a = hull[i]; var ab = hull[(i + 1) % hull.Count] - a;
            float t = Math.Clamp(Vector2.Dot(p - a, ab) / MathF.Max(ab.LengthSquared(), 1e-6f), 0, 1);
            if (Vector2.Distance(p, a + ab * t) <= pad) return true;
        }
        return false;
    }

    /// <summary>Counter-clockwise (in y-down screen terms, positive cross) convex hull, Andrew's monotone chain.</summary>
    public static List<Vector2> ConvexHull(IReadOnlyList<Vector2> input)
    {
        var p = input.Distinct().OrderBy(v => v.X).ThenBy(v => v.Y).ToList();
        if (p.Count < 3) return p;
        static float Cross(Vector2 o, Vector2 a, Vector2 b) => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
        var h = new List<Vector2>();
        foreach (var v in p)
        {
            while (h.Count >= 2 && Cross(h[^2], h[^1], v) <= 0) h.RemoveAt(h.Count - 1);
            h.Add(v);
        }
        int lower = h.Count + 1;
        for (int i = p.Count - 2; i >= 0; i--)
        {
            while (h.Count >= lower && Cross(h[^2], h[^1], p[i]) <= 0) h.RemoveAt(h.Count - 1);
            h.Add(p[i]);
        }
        h.RemoveAt(h.Count - 1);
        return h;
    }
}
