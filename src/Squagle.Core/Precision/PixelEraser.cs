using System.Numerics;
using Squagle.Ink;

namespace Squagle.Precision;

/// <summary>Cuts the part of a stroke that the eraser passes over, leaving the pieces on either side.</summary>
public static class PixelEraser
{
    /// <summary>
    /// The pieces left after an eraser of radius <paramref name="radius"/> moves from <paramref name="a"/> to
    /// <paramref name="b"/>, or null when the eraser misses the stroke. An empty list means it is all gone.
    /// </summary>
    public static List<List<InkPoint>>? Cut(Stroke s, Vector2 a, Vector2 b, float radius)
    {
        var reach = RectF.Bounds(a, b).Inflate(radius + s.Width);
        if (!s.Bounds.Intersects(reach)) return null;

        // Long segments get extra points so the cut lands where the eraser was, not at the next sample.
        float step = MathF.Max(radius / 2, 0.5f);
        var dense = new List<InkPoint>(s.Points.Count * 2);
        for (int i = 0; i < s.Points.Count; i++)
        {
            var p = s.Points[i];
            if (i > 0)
            {
                var q = s.Points[i - 1];
                float len = Vector2.Distance(q.Position, p.Position);
                int extra = (int)(len / step);
                for (int k = 1; k <= extra; k++)
                {
                    float t = k / (float)(extra + 1);
                    var pos = Vector2.Lerp(q.Position, p.Position, t);
                    dense.Add(new InkPoint(pos.X, pos.Y, q.Pressure + (p.Pressure - q.Pressure) * t, p.TiltX, p.TiltY, p.TimeMs));
                }
            }
            dense.Add(p);
        }

        bool any = false;
        var inside = new bool[dense.Count];
        for (int i = 0; i < dense.Count; i++)
        {
            float r = radius + s.WidthAt(dense[i].Pressure) * 0.25f;
            if (InkGeometry.DistanceSquaredToSegment(dense[i].Position, a, b) <= r * r)
            {
                inside[i] = true;
                any = true;
            }
        }
        if (!any) return null;

        var pieces = new List<List<InkPoint>>();
        List<InkPoint>? run = null;
        for (int i = 0; i < dense.Count; i++)
        {
            if (inside[i])
            {
                if (run is { Count: >= 2 }) pieces.Add(run);
                run = null;
            }
            else
            {
                (run ??= new()).Add(dense[i]);
            }
        }
        if (run is { Count: >= 2 }) pieces.Add(run);
        return pieces;
    }
}
