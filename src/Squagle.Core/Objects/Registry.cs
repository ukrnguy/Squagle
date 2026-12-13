using System.Numerics;
using Squagle.Diagrams;
using Squagle.Precision;

namespace Squagle.Objects;

/// <summary>How an object is placed from the shape menu or the library.</summary>
public enum Placement { Point, TwoPoints, Box, Stroke }

/// <summary>One kind of object: what the shape menu, the library, suggestions and the context engine list.</summary>
public sealed record ObjectKind(string Id, string Name, string Discipline, string[] Keywords, Placement Placement,
    ShapeKind? Shape = null, string? SymbolId = null);

/// <summary>
/// The one catalogue of object kinds. Basic shapes come from the recogniser's kinds; engineering symbols are wrapped
/// from <see cref="Symbols"/> so the existing ones keep working. Later releases add library parts here.
/// </summary>
public static class Registry
{
    public const string Basic = "Basic shapes";

    private static readonly (ShapeKind Kind, string Id, string Name, Placement Placement, string[] Keywords)[] ShapeKinds =
    [
        (ShapeKind.Line, "shape.line", "Line", Placement.TwoPoints, ["line", "segment", "straight"]),
        (ShapeKind.Arrow, "shape.arrow", "Arrow", Placement.TwoPoints, ["arrow", "vector", "force", "direction"]),
        (ShapeKind.Polyline, "shape.polyline", "Polyline", Placement.Stroke, ["polyline", "zigzag", "path"]),
        (ShapeKind.Curve, "shape.curve", "Curve", Placement.Stroke, ["curve", "bezier", "spline", "smooth", "wave"]),
        (ShapeKind.Arc, "shape.arc", "Arc", Placement.Stroke, ["arc", "angle", "bend"]),
        (ShapeKind.Triangle, "shape.triangle", "Triangle", Placement.Box, ["triangle", "wedge"]),
        (ShapeKind.Rectangle, "shape.rectangle", "Rectangle", Placement.Box, ["rectangle", "square", "box", "block"]),
        (ShapeKind.Polygon, "shape.polygon", "Polygon", Placement.Stroke, ["polygon", "pentagon", "hexagon"]),
        (ShapeKind.Circle, "shape.circle", "Circle", Placement.Box, ["circle", "round", "wheel", "disc"]),
        (ShapeKind.Ellipse, "shape.ellipse", "Ellipse", Placement.Box, ["ellipse", "oval"]),
    ];

    public static readonly IReadOnlyList<ObjectKind> All = Build();

    private static List<ObjectKind> Build()
    {
        var list = ShapeKinds.Select(k => new ObjectKind(k.Id, k.Name, Basic, k.Keywords, k.Placement, Shape: k.Kind)).ToList();
        list.Add(new ObjectKind(Graphs.Kind2D, "Graph, four quadrants", "Graphs", ["graph", "axes", "plot", "quadrants", "xy"], Placement.Point));
        list.Add(new ObjectKind(Graphs.KindFirst, "Graph, first quadrant", "Graphs", ["graph", "axes", "plot", "first"], Placement.Point));
        list.Add(new ObjectKind(Graphs.Kind3D, "Graph, three axes", "Graphs", ["graph", "axes", "3d", "xyz", "three"], Placement.Point));
        foreach (var s in Symbols.All)
            list.Add(new ObjectKind("symbol." + s.Id, s.Name, s.Category, [s.Name.ToLowerInvariant(), s.Id], Placement.Point, SymbolId: s.Id));
        return list;
    }

    public static ObjectKind? Find(string id) => All.FirstOrDefault(k => k.Id == id);

    public static string KindOf(ShapeKind shape) => ShapeKinds.First(k => k.Kind == shape).Id;

    /// <summary>Kinds whose name or keywords start with <paramref name="query"/>, best match first.</summary>
    public static IEnumerable<ObjectKind> Search(string query)
    {
        query = query.Trim().ToLowerInvariant();
        if (query.Length == 0) return All;
        return All
            .Select(k => (k, score: k.Name.StartsWith(query, StringComparison.OrdinalIgnoreCase) ? 0
                : k.Keywords.Any(w => w.StartsWith(query, StringComparison.Ordinal)) ? 1
                : k.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ? 2 : 3))
            .Where(x => x.score < 3)
            .OrderBy(x => x.score)
            .Select(x => x.k);
    }
}

/// <summary>
/// Named anchor points of an object, computed from its geometry and never stored: ends (<c>end0</c>, <c>end1</c>),
/// corners (<c>v0</c>...), edge midpoints (<c>m0</c>...), <c>mid</c>, <c>centre</c> and a round shape's quadrants
/// (<c>quadrant.e</c>, <c>.n</c>, <c>.w</c>, <c>.s</c>; north is up on the page).
/// </summary>
public static class SmartPorts
{
    public static IReadOnlyDictionary<string, Vector2> Of(ShapeFit f)
    {
        var d = new Dictionary<string, Vector2>();
        switch (f.Kind)
        {
            case ShapeKind.Line:
            case ShapeKind.Arrow:
                d["end0"] = f.Vertices[0];
                d["end1"] = f.Vertices[1];
                d["mid"] = (f.Vertices[0] + f.Vertices[1]) / 2;
                break;
            case ShapeKind.Polyline:
                d["end0"] = f.Vertices[0];
                d["end1"] = f.Vertices[^1];
                for (int i = 1; i < f.Vertices.Count - 1; i++) d["v" + i] = f.Vertices[i];
                break;
            case ShapeKind.Curve:
                d["end0"] = f.Vertices[0];
                d["end1"] = f.Vertices[^1];
                break;
            case ShapeKind.Arc:
            {
                var o = f.Outline();
                d["end0"] = o[0];
                d["end1"] = o[^1];
                d["mid"] = o[o.Count / 2];
                d["centre"] = f.Center;
                break;
            }
            case ShapeKind.Circle:
            case ShapeKind.Ellipse:
            {
                d["centre"] = f.Center;
                var u = new Vector2(MathF.Cos(f.Rotation), MathF.Sin(f.Rotation)) * f.RadiusX;
                var w = new Vector2(-MathF.Sin(f.Rotation), MathF.Cos(f.Rotation)) * f.RadiusY;
                d["quadrant.e"] = f.Center + u;
                d["quadrant.s"] = f.Center + w;
                d["quadrant.w"] = f.Center - u;
                d["quadrant.n"] = f.Center - w;
                break;
            }
            default:
            {
                var v = f.Vertices;
                for (int i = 0; i < v.Count; i++)
                {
                    d["v" + i] = v[i];
                    d["m" + i] = (v[i] + v[(i + 1) % v.Count]) / 2;
                }
                d["centre"] = ShapeTools.Centroid(f);
                break;
            }
        }
        return d;
    }

    /// <summary>Ports a new constraint may start from on this object: its free ends and corners, not derived points.</summary>
    public static bool IsEndOrVertex(string port) => port is "end0" or "end1" || (port.Length > 1 && port[0] == 'v' && char.IsDigit(port[1]));

    /// <summary>
    /// Open shapes (lines, arrows, polylines, curves) can have an end dragged by a constraint; closed shapes and arcs
    /// keep their form and are never pulled by a neighbour.
    /// </summary>
    public static bool CanFollow(ShapeFit f, string port) =>
        f.Kind is ShapeKind.Line or ShapeKind.Arrow or ShapeKind.Polyline or ShapeKind.Curve && IsEndOrVertex(port);

    /// <summary><paramref name="f"/> with port <paramref name="port"/> moved to <paramref name="to"/>, the rest kept.</summary>
    public static ShapeFit Move(ShapeFit f, string port, Vector2 to)
    {
        if (!Of(f).TryGetValue(port, out var at)) return f;
        if (port == "centre" || port == "mid" || !IsEndOrVertex(port))
            return ShapeGeometry.Transform(f, Matrix3x2.CreateTranslation(to - at));
        var v = f.Vertices.ToList();
        if (f.Kind == ShapeKind.Curve)
        {
            // Keep the curve's form: turn and scale it about the other end so this end lands on the target.
            var pivot = port == "end0" ? v[^1] : v[0];
            var from = at - pivot; var dest = to - pivot;
            if (from.LengthSquared() < 1e-6f || dest.LengthSquared() < 1e-6f) return f;
            float scale = dest.Length() / from.Length();
            float turn = MathF.Atan2(from.X * dest.Y - from.Y * dest.X, Vector2.Dot(from, dest));
            var m = Matrix3x2.CreateScale(scale, pivot) * Matrix3x2.CreateRotation(turn, pivot);
            return f with { Vertices = v.Select(p => Vector2.Transform(p, m)).ToList() };
        }
        int index = port == "end0" ? 0 : port == "end1" ? v.Count - 1 : int.Parse(port.AsSpan(1));
        if (index < 0 || index >= v.Count) return f;
        v[index] = to;
        return f with { Vertices = v };
    }
}
