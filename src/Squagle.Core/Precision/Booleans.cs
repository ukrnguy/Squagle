using System.Numerics;
using Clipper2Lib;

namespace Squagle.Precision;

public enum MergeOp { Union, Subtract, Intersect }

/// <summary>
/// Merging closed outlines (v0.15): union, subtract (the first, lowest shape minus all the others) and
/// intersect. Curved outlines are flattened finely first, so the result is a polygon with holes, which keeps the
/// look at drawing scale and gives exact area and centroid.
/// </summary>
public static class Booleans
{
    /// <summary>Clipper works to this many decimal places of a DIP.</summary>
    private const int Precision = 3;

    /// <summary>The merged regions, each a polygon with its own holes; empty when nothing is left.</summary>
    public static List<ShapeFit> Merge(IReadOnlyList<ShapeFit> shapes, MergeOp op)
    {
        var closed = shapes.Where(s => s.IsClosed).ToList();
        if (closed.Count < 2) return [];
        PathsD subject, clip;
        ClipType type;
        switch (op)
        {
            case MergeOp.Union:
                subject = Paths(closed);
                clip = new PathsD();
                type = ClipType.Union;
                break;
            case MergeOp.Subtract:
                subject = Paths(closed.Take(1));
                clip = Paths(closed.Skip(1));
                type = ClipType.Difference;
                break;
            default:
            {
                // Intersect them one after another, so the result is the area every shape covers.
                var acc = Paths(closed.Take(1));
                foreach (var s in closed.Skip(1))
                    acc = Clipper.BooleanOp(ClipType.Intersection, acc, Paths([s]), FillRule.NonZero, Precision);
                subject = acc;
                clip = new PathsD();
                type = ClipType.Union;
                break;
            }
        }
        var tree = new PolyTreeD();
        Clipper.BooleanOp(type, subject, clip, tree, FillRule.NonZero, Precision);
        var result = new List<ShapeFit>();
        Collect(tree, result);
        return result;
    }

    private static void Collect(PolyPathD node, List<ShapeFit> into)
    {
        for (int i = 0; i < node.Count; i++)
        {
            var outer = node[i];
            if (outer.Polygon is not { Count: > 2 } ring) continue;
            var holes = new List<IReadOnlyList<Vector2>>();
            for (int j = 0; j < outer.Count; j++)
            {
                var hole = outer[j];
                if (hole.Polygon is { Count: > 2 } h) holes.Add(ToVectors(h));
                // Islands inside a hole are regions of their own.
                Collect(hole, into);
            }
            into.Add(new ShapeFit(ShapeKind.Polygon, ToVectors(ring), Holes: holes.Count > 0 ? holes : null));
        }
    }

    private static List<Vector2> ToVectors(PathD p) => p.Select(q => new Vector2((float)q.x, (float)q.y)).ToList();

    private static PathsD Paths(IEnumerable<ShapeFit> shapes)
    {
        var paths = new PathsD();
        foreach (var s in shapes)
        {
            foreach (var ring in Rings(s))
            {
                var path = new PathD(ring.Count);
                foreach (var p in ring) path.Add(new PointD(p.X, p.Y));
                paths.Add(path);
            }
        }
        return paths;
    }

    /// <summary>The outer ring and the holes of a closed shape, as points (curves finely flattened).</summary>
    public static List<List<Vector2>> Rings(ShapeFit s)
    {
        var outer = s.Outline();
        if (outer.Count > 1 && outer[0] == outer[^1]) outer.RemoveAt(outer.Count - 1);
        var rings = new List<List<Vector2>> { outer };
        if (s.Holes is { } holes) rings.AddRange(holes.Select(h => h.ToList()));
        return rings;
    }

    /// <summary>Area (DIPs²) and centroid of a closed shape, holes subtracted.</summary>
    public static (double Area, Vector2 Centroid) Section(ShapeFit s)
    {
        double a = 0, cx = 0, cy = 0;
        var rings = Rings(s);
        for (int r = 0; r < rings.Count; r++)
        {
            var ring = rings[r];
            double ra = 0, rx = 0, ry = 0;
            for (int i = 0; i < ring.Count; i++)
            {
                var p = ring[i];
                var q = ring[(i + 1) % ring.Count];
                double cross = (double)p.X * q.Y - (double)q.X * p.Y;
                ra += cross;
                rx += (p.X + q.X) * cross;
                ry += (p.Y + q.Y) * cross;
            }
            // The outer ring adds, holes take away, whichever way each was wound.
            double sign = (r == 0 ? 1 : -1) * Math.Sign(ra);
            a += sign * ra / 2;
            cx += sign * rx / 6;
            cy += sign * ry / 6;
        }
        return Math.Abs(a) < 1e-9 ? (0, Vector2.Zero) : (a, new Vector2((float)(cx / a), (float)(cy / a)));
    }

    /// <summary>The reflection across the line through <paramref name="a"/> and <paramref name="b"/>.</summary>
    public static Matrix3x2 MirrorAcross(Vector2 a, Vector2 b)
    {
        var d = b - a;
        if (d.LengthSquared() < 1e-9f) d = Vector2.UnitY;
        d = Vector2.Normalize(d);
        // Reflection about a line through the origin with direction d: [[2dx²-1, 2dxdy], [2dxdy, 2dy²-1]].
        float xx = 2 * d.X * d.X - 1, xy = 2 * d.X * d.Y, yy = 2 * d.Y * d.Y - 1;
        var r = new Matrix3x2(xx, xy, xy, yy, 0, 0);
        return Matrix3x2.CreateTranslation(-a) * r * Matrix3x2.CreateTranslation(a);
    }
}
