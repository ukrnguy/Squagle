using System.Numerics;
using Squagle.Pages;

namespace Squagle.Precision;

/// <summary>
/// Live measurements in grid squares that subdivide with zoom: under 200% one square, 200% to 800% a fifth, above
/// 800% a twenty-fifth. Drawing, snapping and labels all use the same step, so they always agree. Papers without
/// squares measure in millimetres.
/// </summary>
public static class Measurement
{
    /// <summary>How many parts a grid square is split into at this zoom (1, 5 or 25).</summary>
    public static int Subdivisions(float scale) => scale < 2f ? 1 : scale <= 8f ? 5 : 25;

    /// <summary>The snapping and measuring step in page DIPs at this zoom.</summary>
    public static float Step(float scale) => PageGeometry.GridSpacing / Subdivisions(scale);

    public static bool HasSquares(PaperPattern p) =>
        p is PaperPattern.EngineeringGrid or PaperPattern.Grid5mm or PaperPattern.GridQuarterInch or PaperPattern.GraphAxes;

    /// <summary>A length as the label shows it: "4 sq", "4.2 sq", "4.24 sq", or "21.0 mm" on papers without squares.</summary>
    public static string Length(float dips, PaperPattern pattern, float scale)
    {
        if (!HasSquares(pattern)) return $"{dips * 25.4f / 96:0.0} mm";
        int sub = Subdivisions(scale);
        float squares = MathF.Round(dips / PageGeometry.GridSpacing * sub) / sub;
        string format = sub == 1 ? "0" : sub == 5 ? "0.0" : "0.00";
        return squares.ToString(format, System.Globalization.CultureInfo.InvariantCulture) + " sq";
    }

    /// <summary>The live label for a shape being sized: length and angle, radius, width × height, or sweep.</summary>
    public static string Label(ShapeFit f, PaperPattern pattern, float scale)
    {
        string L(float d) => Length(d, pattern, scale);
        switch (f.Kind)
        {
            case ShapeKind.Line:
            case ShapeKind.Arrow:
            {
                var d = f.Vertices[1] - f.Vertices[0];
                return $"{L(d.Length())}  ·  {Snapping.Degrees(d):0}°";
            }
            case ShapeKind.Circle: return $"r {L(f.RadiusX)}";
            case ShapeKind.Ellipse: return $"{L(2 * f.RadiusX)} × {L(2 * f.RadiusY)}";
            case ShapeKind.Arc: return $"r {L(f.RadiusX)}  ·  {MathF.Abs(f.Sweep) * 180 / MathF.PI:0}°";
            case ShapeKind.Rectangle:
                return $"{L(Vector2.Distance(f.Vertices[0], f.Vertices[1]))} × {L(Vector2.Distance(f.Vertices[1], f.Vertices[2]))}";
            case ShapeKind.Curve: return L(ShapeGeometry.Length(f));
            default:
            {
                var v = f.Vertices;
                int edges = f.IsClosed ? v.Count : v.Count - 1;
                return string.Join("  ·  ", Enumerable.Range(0, edges).Select(i => L(Vector2.Distance(v[i], v[(i + 1) % v.Count]))));
            }
        }
    }
}
