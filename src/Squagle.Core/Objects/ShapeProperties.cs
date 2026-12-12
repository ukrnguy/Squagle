using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using Squagle.Pages;
using Squagle.Precision;

namespace Squagle.Objects;

public enum PropUnit { Length, Angle }

/// <summary>One exact value of a shape, as the properties panel shows it: page DIPs for lengths, degrees for angles.</summary>
public sealed record ShapeProp(string Key, string Label, PropUnit Unit, float Value);

/// <summary>
/// The exact values of a shape (length, angle, radius, width, height, sweep), setting one of them, and keeping
/// locked ones fixed while the shape is edited by hand. Angles are in degrees, counter-clockwise from the page's
/// right (up is positive, as on paper).
/// </summary>
public static class ShapeProperties
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private const float Deg = 180f / MathF.PI;

    public static List<ShapeProp> Of(ShapeFit f)
    {
        var list = new List<ShapeProp>();
        void Add(string key, string label, PropUnit unit) => list.Add(new ShapeProp(key, label, unit, Value(f, key)));
        switch (f.Kind)
        {
            case ShapeKind.Line:
            case ShapeKind.Arrow:
                Add("length", "Length", PropUnit.Length);
                Add("angle", "Angle", PropUnit.Angle);
                break;
            case ShapeKind.Circle:
                Add("radius", "Radius", PropUnit.Length);
                Add("diameter", "Diameter", PropUnit.Length);
                break;
            case ShapeKind.Ellipse:
                Add("width", "Width", PropUnit.Length);
                Add("height", "Height", PropUnit.Length);
                Add("angle", "Angle", PropUnit.Angle);
                break;
            case ShapeKind.Arc:
                Add("radius", "Radius", PropUnit.Length);
                Add("sweep", "Sweep", PropUnit.Angle);
                break;
            case ShapeKind.Rectangle:
                Add("width", "Width", PropUnit.Length);
                Add("height", "Height", PropUnit.Length);
                Add("angle", "Angle", PropUnit.Angle);
                break;
        }
        return list;
    }

    public static float Value(ShapeFit f, string key)
    {
        var v = f.Vertices;
        switch (f.Kind, key)
        {
            case (ShapeKind.Line or ShapeKind.Arrow, "length"): return Vector2.Distance(v[0], v[1]);
            case (ShapeKind.Line or ShapeKind.Arrow, "angle"): return AngleOf(v[1] - v[0]);
            case (ShapeKind.Circle or ShapeKind.Arc, "radius"): return f.RadiusX;
            case (ShapeKind.Circle, "diameter"): return 2 * f.RadiusX;
            case (ShapeKind.Ellipse, "width"): return 2 * f.RadiusX;
            case (ShapeKind.Ellipse, "height"): return 2 * f.RadiusY;
            case (ShapeKind.Ellipse, "angle"): return Normalize(-f.Rotation * Deg);
            case (ShapeKind.Arc, "sweep"): return MathF.Abs(f.Sweep) * Deg;
            case (ShapeKind.Rectangle, "width"): return Vector2.Distance(v[0], v[1]);
            case (ShapeKind.Rectangle, "height"): return Vector2.Distance(v[1], v[2]);
            case (ShapeKind.Rectangle, "angle"): return AngleOf(v[1] - v[0]);
            default: return float.NaN;
        }
    }

    /// <summary>The shape with one value set. Lengths keep the first end or corner (or the centre) in place.</summary>
    public static ShapeFit Set(ShapeFit f, string key, float value)
    {
        var v = f.Vertices;
        switch (f.Kind, key)
        {
            case (ShapeKind.Line or ShapeKind.Arrow, "length"):
            {
                if (value <= 0) return f;
                var dir = Dir(v[1] - v[0]);
                return f with { Vertices = [v[0], v[0] + dir * value] };
            }
            case (ShapeKind.Line or ShapeKind.Arrow, "angle"):
            {
                float len = Vector2.Distance(v[0], v[1]);
                return f with { Vertices = [v[0], v[0] + len * FromAngle(value)] };
            }
            case (ShapeKind.Circle, "radius") when value > 0: return f with { RadiusX = value, RadiusY = value };
            case (ShapeKind.Circle, "diameter") when value > 0: return f with { RadiusX = value / 2, RadiusY = value / 2 };
            case (ShapeKind.Arc, "radius") when value > 0: return f with { RadiusX = value, RadiusY = value };
            case (ShapeKind.Arc, "sweep") when value > 0:
                return f with { Sweep = (f.Sweep < 0 ? -1 : 1) * MathF.Min(value, 359.9f) / Deg };
            case (ShapeKind.Ellipse, "width") when value > 0: return f with { RadiusX = value / 2 };
            case (ShapeKind.Ellipse, "height") when value > 0: return f with { RadiusY = value / 2 };
            case (ShapeKind.Ellipse, "angle"): return f with { Rotation = -value / Deg };
            case (ShapeKind.Rectangle, "width" or "height" or "angle"):
            {
                var u = Dir(v[1] - v[0]);
                var n = Dir(v[3] - v[0]);
                float w = Vector2.Distance(v[0], v[1]), h = Vector2.Distance(v[1], v[2]);
                if (key == "width") { if (value <= 0) return f; w = value; }
                if (key == "height") { if (value <= 0) return f; h = value; }
                if (key == "angle")
                {
                    // Keep the corner order's handedness (n is u turned one way or the other).
                    float side = MathF.Sign(u.X * n.Y - u.Y * n.X);
                    u = FromAngle(value);
                    n = side >= 0 ? new Vector2(-u.Y, u.X) : new Vector2(u.Y, -u.X);
                }
                return f with { Vertices = [v[0], v[0] + u * w, v[0] + u * w + n * h, v[0] + n * h] };
            }
            default: return f;
        }
    }

    /// <summary>
    /// After a hand edit (a handle drag), puts the locked values back. The end or corner that didn't move stays
    /// where it was, so dragging one end of a length-locked line swings it about the other.
    /// </summary>
    public static ShapeFit Enforce(ShapeFit edited, ShapeFit before, IReadOnlyCollection<string> locks)
    {
        if (locks.Count == 0 || edited.Kind != before.Kind) return edited;
        var result = edited;
        foreach (var key in locks)
        {
            float want = Value(before, key);
            if (float.IsNaN(want) || MathF.Abs(Value(result, key) - want) < 1e-3f) continue;
            result = Set(result, key, want);
        }
        if (ReferenceEquals(result, edited)) return edited;

        // Anchor on a corner/end that the edit left alone.
        if (edited.Vertices.Count == before.Vertices.Count && edited.Vertices.Count == result.Vertices.Count)
        {
            for (int i = 0; i < edited.Vertices.Count; i++)
            {
                if (Vector2.Distance(edited.Vertices[i], before.Vertices[i]) > 1e-3f) continue;
                var offset = before.Vertices[i] - result.Vertices[i];
                if (offset.LengthSquared() < 1e-8f) break;
                return result with { Vertices = result.Vertices.Select(p => p + offset).ToList(), Center = result.Center + offset };
            }
        }
        return result;
    }

    /// <summary>The 1 or 2 key values for the chip next to the selection.</summary>
    public static string Chip(ShapeFit f)
    {
        string L(string key) => FormatLength(Value(f, key));
        string A(string key) => FormatAngle(Value(f, key));
        return f.Kind switch
        {
            ShapeKind.Line or ShapeKind.Arrow => $"L {L("length")} · {A("angle")}",
            ShapeKind.Circle => $"r {L("radius")}",
            ShapeKind.Arc => $"r {L("radius")} · {A("sweep")}",
            ShapeKind.Ellipse or ShapeKind.Rectangle => $"{FormatMm(Value(f, "width"))} × {L("height")}",
            ShapeKind.Curve => $"length {FormatLength(ShapeGeometry.Length(f))}",
            _ => "",
        };
    }

    // ------------------------------------------------------------------ units

    public static string FormatLength(float dips) => FormatMm(dips) + " mm";
    private static string FormatMm(float dips) => (dips / PageGeometry.DipsPerMm).ToString("0.0#", Inv);
    public static string FormatAngle(float deg) => deg.ToString("0.#", Inv) + "°";
    public static string Format(ShapeProp p) => p.Unit == PropUnit.Length ? FormatLength(p.Value) : FormatAngle(p.Value);

    private static readonly Regex Number = new(@"^\s*([-+]?(?:\d+\.?\d*|\.\d+))\s*([a-z°""]*)\s*$", RegexOptions.IgnoreCase);

    /// <summary>
    /// A typed length in page DIPs: "12", "12 mm", "1.2 cm", "0.5 in", "3 sq" (grid squares), "10 pt". A bare
    /// number is millimetres. Null for anything else, or for zero and negative lengths.
    /// </summary>
    public static float? ParseLength(string text)
    {
        var m = Number.Match(text.Replace(',', '.'));
        if (!m.Success || !float.TryParse(m.Groups[1].Value, NumberStyles.Float, Inv, out float n)) return null;
        float? dips = m.Groups[2].Value.ToLowerInvariant() switch
        {
            "" or "mm" => n * PageGeometry.DipsPerMm,
            "cm" => n * 10 * PageGeometry.DipsPerMm,
            "m" => n * 1000 * PageGeometry.DipsPerMm,
            "in" or "\"" => n * 96,
            "sq" => n * PageGeometry.GridSpacing,
            "pt" => n * 96 / 72,
            "px" or "dip" => n,
            _ => null,
        };
        return dips is > 0 ? dips : null;
    }

    /// <summary>A typed angle in degrees: "30", "30°", "30 deg", "0.5 rad".</summary>
    public static float? ParseAngle(string text)
    {
        var m = Number.Match(text.Replace(',', '.'));
        if (!m.Success || !float.TryParse(m.Groups[1].Value, NumberStyles.Float, Inv, out float n)) return null;
        return m.Groups[2].Value.ToLowerInvariant() switch
        {
            "" or "°" or "deg" or "degrees" => n,
            "rad" => n * Deg,
            _ => null,
        };
    }

    public static float? Parse(ShapeProp p, string text) => p.Unit == PropUnit.Length ? ParseLength(text) : ParseAngle(text);

    private static Vector2 Dir(Vector2 d) => d.LengthSquared() < 1e-8f ? Vector2.UnitX : Vector2.Normalize(d);
    private static float AngleOf(Vector2 d) => Normalize(-MathF.Atan2(d.Y, d.X) * Deg);
    private static Vector2 FromAngle(float deg) => new(MathF.Cos(-deg / Deg), MathF.Sin(-deg / Deg));
    private static float Normalize(float deg)
    {
        deg %= 360;
        if (deg < 0) deg += 360;
        return MathF.Abs(deg - 360) < 0.05f ? 0 : deg;
    }
}
