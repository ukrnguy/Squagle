using System.Numerics;

namespace Squagle.Ink;

public static class InkGeometry
{
    public static float DistanceSquaredToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        float len2 = ab.LengthSquared();
        if (len2 < 1e-6f) return Vector2.DistanceSquared(p, a);
        float t = Math.Clamp(Vector2.Dot(p - a, ab) / len2, 0f, 1f);
        return Vector2.DistanceSquared(p, a + t * ab);
    }

    /// <summary>True if the circle (p, radius) touches the stroke's centre line plus its half width.</summary>
    public static bool HitStroke(Stroke s, Vector2 p, float radius)
    {
        if (!s.Bounds.Inflate(radius).Contains(p)) return false;
        if (s.IsBlock) return HitBlock(s, p, radius);

        var pts = s.Points;
        if (pts.Count == 1)
        {
            float r = radius + s.WidthAt(pts[0].Pressure) / 2;
            return Vector2.DistanceSquared(p, pts[0].Position) <= r * r;
        }

        for (int i = 1; i < pts.Count; i++)
        {
            float r = radius + s.WidthAt(pts[i].Pressure) / 2;
            if (DistanceSquaredToSegment(p, pts[i - 1].Position, pts[i].Position) <= r * r) return true;
        }
        return false;
    }

    /// <summary>True if the point is inside the block, or within <paramref name="radius"/> of its edge.</summary>
    public static bool HitBlock(Stroke s, Vector2 p, float radius)
    {
        var c = s.BlockCorners();
        if (PointInPolygon(c, p)) return true;
        float r2 = radius * radius;
        for (int i = 0; i < 4; i++)
            if (DistanceSquaredToSegment(p, c[i], c[(i + 1) % 4]) <= r2) return true;
        return false;
    }

    public static bool PointInPolygon(IReadOnlyList<Vector2> poly, Vector2 p)
    {
        bool inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
        {
            var a = poly[i];
            var b = poly[j];
            if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X)
                inside = !inside;
        }
        return inside;
    }

    /// <summary>A stroke is lassoed when most of its points are inside the loop.</summary>
    public static bool IsLassoed(Stroke s, IReadOnlyList<Vector2> poly)
    {
        if (poly.Count < 3 || s.Points.Count == 0) return false;
        if (s.IsBlock)
        {
            // A block is lassoed when its centre and most of its corners are inside.
            var c = s.BlockCorners();
            var centre = (c[0] + c[2]) / 2;
            return PointInPolygon(poly, centre) && c.Count(v => PointInPolygon(poly, v)) >= 2;
        }
        int inside = 0;
        foreach (var pt in s.Points)
            if (PointInPolygon(poly, pt.Position)) inside++;
        return inside >= Math.Max(1, (int)(s.Points.Count * 0.6f));
    }
}
