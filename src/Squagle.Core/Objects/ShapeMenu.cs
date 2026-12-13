using System.Numerics;
using Squagle.Diagrams;
using Squagle.Precision;

namespace Squagle.Objects;

/// <summary>A heading inside a category of the shape menu, with its items (registry ids).</summary>
public sealed record MenuGroup(string Title, IReadOnlyList<string> Items);

public sealed record MenuCategory(string Title, IReadOnlyList<MenuGroup> Groups)
{
    public IEnumerable<string> Items => Groups.SelectMany(g => g.Items);
}

/// <summary>
/// What the shape menu shows: categories in Vlad's course order (statics, physics, calculus first), recents and
/// favourites, and the default geometry for placing a shape with one tap.
/// </summary>
public static class ShapeMenu
{
    public const int RecentCount = 8;

    public static readonly IReadOnlyList<MenuCategory> Categories =
    [
        new("Statics",
        [
            new("Supports", ["symbol.pin", "symbol.roller", "symbol.fixed", "symbol.ground"]),
            new("Loads", ["shape.arrow", "symbol.moment"]),
            new("Members", ["shape.line", "shape.rectangle", "symbol.hinge"]),
            new("Axes", [Graphs.Kind2D, Graphs.Kind3D]),
        ]),
        new("Physics",
        [
            new("Bodies", ["symbol.mass", "shape.circle"]),
            new("Elements", ["symbol.spring", "symbol.damper", "symbol.pulley"]),
            new("Vectors", ["shape.arrow", Graphs.Kind3D]),
        ]),
        new("Calculus and graphs",
        [
            new("Graphs", [Graphs.Kind2D, Graphs.KindFirst, Graphs.Kind3D, "shape.curve", "shape.line"]),
        ]),
        new(Registry.Basic,
        [
            new("Closed", ["shape.rectangle", "shape.circle", "shape.ellipse", "shape.triangle", "shape.polygon"]),
            new("Open", ["shape.line", "shape.arc", "shape.curve", "shape.polyline"]),
        ]),
        new("Lines and arrows",
        [
            new("Lines", ["shape.line", "shape.polyline", "shape.curve"]),
            new("Arrows", ["shape.arrow"]),
        ]),
        new("Circuits",
        [
            new("Passive", ["symbol.resistor", "symbol.capacitor", "symbol.inductor"]),
            new("Sources", ["symbol.battery", "symbol.vsource", "symbol.isource"]),
            new("Other", ["symbol.diode", "symbol.switch", "symbol.cground", "symbol.node"]),
        ]),
    ];

    /// <summary><paramref name="id"/> moved to the front, without duplicates, at most <paramref name="max"/> long.</summary>
    public static List<string> Push(IReadOnlyList<string>? list, string id, int max = RecentCount) =>
        new[] { id }.Concat((list ?? []).Where(x => x != id)).Where(x => Registry.Find(x) is not null).Take(max).ToList();

    /// <summary>Adds or removes a favourite.</summary>
    public static List<string> Toggle(IReadOnlyList<string>? list, string id)
    {
        var l = (list ?? []).ToList();
        if (!l.Remove(id)) l.Add(id);
        return l;
    }

    /// <summary>
    /// A shape placed with one tap at <paramref name="at"/>, <paramref name="size"/> across (or filling
    /// <paramref name="box"/> when a held stroke gave one). Null for symbols, which place as blocks.
    /// </summary>
    public static ShapeFit? Geometry(ObjectKind kind, Vector2 at, float size, RectF? box = null)
    {
        if (kind.Shape is not { } shape) return null;
        float w = size, h = size * 0.6f;
        if (box is { Width: > 4, Height: > 4 } b)
        {
            at = new Vector2(b.X + b.Width / 2, b.Y + b.Height / 2);
            w = b.Width;
            h = b.Height;
        }
        float hw = w / 2, hh = h / 2;
        Vector2 P(float x, float y) => at + new Vector2(x, y);
        return shape switch
        {
            ShapeKind.Line => new ShapeFit(ShapeKind.Line, [P(-hw, 0), P(hw, 0)]),
            ShapeKind.Arrow => new ShapeFit(ShapeKind.Arrow, [P(-hw, 0), P(hw, 0)]),
            ShapeKind.Polyline => new ShapeFit(ShapeKind.Polyline, [P(-hw, hh), P(-hw / 3, -hh), P(hw / 3, hh), P(hw, -hh)]),
            ShapeKind.Curve => new ShapeFit(ShapeKind.Curve, [P(-hw, hh), P(-hw / 3, -hh * 2), P(hw / 3, hh * 2), P(hw, -hh)]),
            ShapeKind.Arc => new ShapeFit(ShapeKind.Arc, [], at, hw, hw, 0, MathF.PI, MathF.PI),
            ShapeKind.Triangle => new ShapeFit(ShapeKind.Triangle, [P(-hw, hh), P(hw, hh), P(0, -hh)]),
            ShapeKind.Rectangle => new ShapeFit(ShapeKind.Rectangle, [P(-hw, -hh), P(hw, -hh), P(hw, hh), P(-hw, hh)]),
            ShapeKind.Polygon => new ShapeFit(ShapeKind.Polygon,
                Enumerable.Range(0, 6).Select(i => at + MathF.Min(hw, hh * 1.5f) * new Vector2(MathF.Cos(i * MathF.PI / 3), MathF.Sin(i * MathF.PI / 3))).ToList()),
            ShapeKind.Circle => new ShapeFit(ShapeKind.Circle, [], at, MathF.Min(hw, box is null ? hw : hh), MathF.Min(hw, box is null ? hw : hh)),
            ShapeKind.Ellipse => new ShapeFit(ShapeKind.Ellipse, [], at, hw, hh),
            _ => null,
        };
    }
}
