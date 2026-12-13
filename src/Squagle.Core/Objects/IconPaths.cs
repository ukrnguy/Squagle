using System.Globalization;
using System.Numerics;
using System.Text;
using Squagle.Diagrams;
using Squagle.Precision;

namespace Squagle.Objects;

/// <summary>One path of a menu icon: SVG-style path data, filled or stroked.</summary>
public sealed record IconPath(string Data, bool Filled);

/// <summary>
/// Icons for the shape menu, drawn from the objects themselves (the shape's exact geometry, or the symbol's own
/// drawing) and fitted into a square box, so the menu always shows what will be placed.
/// </summary>
public static class IconPaths
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static List<IconPath> For(ObjectKind kind, float box = 28)
    {
        if (kind.Shape is not null && ShapeMenu.Geometry(kind, new Vector2(0, 0), 40) is { } fit)
            return ForShape(fit, box);
        if (kind.SymbolId is { } id && Symbols.Find(id) is { } sym) return ForSymbol(sym, box);
        if (Graphs.AxesFor(kind.Id) is { } axes)
        {
            var g = Graphs.Create(axes, Vector2.Zero, 40);
            // Each arm as its own open path, so the icon shows a cross (or three arms), not a zigzag.
            var all = RectF.Bounds(g.Vertices.ToArray());
            var m = Fit(all, box);
            var sb = new StringBuilder();
            foreach (var t in g.Vertices.Skip(1)) sb.Append('M').Append(P(g.Vertices[0], m)).Append(" L").Append(P(t, m)).Append(' ');
            return [new IconPath(sb.ToString().Trim(), false)];
        }
        return [];
    }

    public static List<IconPath> ForShape(ShapeFit fit, float box)
    {
        var figures = ShapeGeometry.Figures(fit);
        var pts = figures.SelectMany(f => f.Segments.SelectMany(g => g.IsLine ? new[] { g.To } : new[] { g.C1, g.C2, g.To }).Prepend(f.Start)).ToList();
        if (pts.Count == 0) return [];
        var m = Fit(RectF.Bounds(pts.ToArray()), box);
        var sb = new StringBuilder();
        foreach (var f in figures)
        {
            sb.Append('M').Append(P(f.Start, m));
            foreach (var g in f.Segments)
            {
                if (g.IsLine) sb.Append(" L").Append(P(g.To, m));
                else sb.Append(" C").Append(P(g.C1, m)).Append(' ').Append(P(g.C2, m)).Append(' ').Append(P(g.To, m));
            }
            if (f.Closed) sb.Append(" Z");
            sb.Append(' ');
        }
        return [new IconPath(sb.ToString().Trim(), false)];
    }

    public static List<IconPath> ForSymbol(Symbol sym, float box)
    {
        var m = Fit(new RectF(0, 0, sym.Width, sym.Height), box);
        var stroked = new StringBuilder();
        var list = new List<IconPath>();
        foreach (var p in sym.Prims)
        {
            switch (p.Kind)
            {
                case PrimKind.Line:
                case PrimKind.Polyline:
                    Poly(stroked, p.Pts, m, false);
                    break;
                case PrimKind.Polygon:
                    Poly(stroked, p.Pts, m, true);
                    break;
                case PrimKind.FilledPolygon:
                {
                    var f = new StringBuilder();
                    Poly(f, p.Pts, m, true);
                    list.Add(new IconPath(f.ToString().Trim(), true));
                    break;
                }
                case PrimKind.Circle:
                    Circle(stroked, p.Pts[0], p.R, m);
                    break;
                case PrimKind.FilledCircle:
                {
                    var f = new StringBuilder();
                    Circle(f, p.Pts[0], p.R, m);
                    list.Add(new IconPath(f.ToString().Trim(), true));
                    break;
                }
                case PrimKind.Arc:
                {
                    int n = Math.Max(4, (int)(MathF.Abs(p.A1) / 0.3f));
                    var arc = Enumerable.Range(0, n + 1)
                        .Select(i => p.Pts[0] + p.R * new Vector2(MathF.Cos(p.A0 + p.A1 * i / n), MathF.Sin(p.A0 + p.A1 * i / n)))
                        .ToArray();
                    Poly(stroked, arc, m, false);
                    break;
                }
                // Text labels are too small to read at icon size.
            }
        }
        if (stroked.Length > 0) list.Insert(0, new IconPath(stroked.ToString().Trim(), false));
        return list;
    }

    private static void Poly(StringBuilder sb, IReadOnlyList<Vector2> pts, Matrix3x2 m, bool closed)
    {
        if (pts.Count == 0) return;
        sb.Append('M').Append(P(pts[0], m));
        for (int i = 1; i < pts.Count; i++) sb.Append(" L").Append(P(pts[i], m));
        if (closed) sb.Append(" Z");
        sb.Append(' ');
    }

    private static void Circle(StringBuilder sb, Vector2 c, float r, Matrix3x2 m)
    {
        float rr = r * m.M11;
        var a = Vector2.Transform(c + new Vector2(r, 0), m);
        var b = Vector2.Transform(c - new Vector2(r, 0), m);
        string R = $"{rr.ToString("0.##", Inv)},{rr.ToString("0.##", Inv)}";
        sb.Append($"M{N(a)} A{R} 0 1 1 {N(b)} A{R} 0 1 1 {N(a)} Z ");
    }

    /// <summary>Uniform scale into the box with a 2-unit margin, centred.</summary>
    private static Matrix3x2 Fit(RectF b, float box)
    {
        float inner = box - 4;
        float k = inner / MathF.Max(1, MathF.Max(b.Width, b.Height));
        var c = new Vector2(b.X + b.Width / 2, b.Y + b.Height / 2);
        return Matrix3x2.CreateTranslation(-c) * Matrix3x2.CreateScale(k) * Matrix3x2.CreateTranslation(box / 2, box / 2);
    }

    private static string P(Vector2 p, Matrix3x2 m) => N(Vector2.Transform(p, m));
    private static string N(Vector2 p) => $"{p.X.ToString("0.##", Inv)},{p.Y.ToString("0.##", Inv)}";
}
