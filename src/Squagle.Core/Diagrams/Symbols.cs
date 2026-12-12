using System.Numerics;

namespace Squagle.Diagrams;

public enum PrimKind { Line, Polyline, Polygon, FilledPolygon, Circle, FilledCircle, Arc, Text }

/// <summary>
/// One drawing step of a symbol, in the symbol's own units (DIPs at its natural size).
/// Arc: centre Pts[0], radius R, from angle A0 sweeping A1 (radians, clockwise on screen).
/// </summary>
public sealed record Prim(PrimKind Kind, Vector2[] Pts, float R = 0, float A0 = 0, float A1 = 0, string? Text = null);

/// <summary>An engineering symbol: its drawing and the ports that lines stick to.</summary>
public sealed record Symbol(string Id, string Name, string Category, float Width, float Height, Prim[] Prims, Vector2[] Ports);

/// <summary>
/// Free-body-diagram and circuit symbols. Lines and arrows drawn to a symbol snap to its ports, and stay
/// attached when the symbol is moved, turned or resized.
/// </summary>
public static class Symbols
{
    public const string Mechanics = "Mechanics", Circuits = "Circuits";

    private static Vector2 V(float x, float y) => new(x, y);
    private static Prim L(float x0, float y0, float x1, float y1) => new(PrimKind.Line, [V(x0, y0), V(x1, y1)]);
    private static Prim P(params float[] xy) => new(PrimKind.Polyline, Pairs(xy));
    private static Prim G(params float[] xy) => new(PrimKind.Polygon, Pairs(xy));
    private static Prim F(params float[] xy) => new(PrimKind.FilledPolygon, Pairs(xy));
    private static Prim C(float x, float y, float r) => new(PrimKind.Circle, [V(x, y)], r);
    private static Prim D(float x, float y, float r) => new(PrimKind.FilledCircle, [V(x, y)], r);
    private static Prim A(float x, float y, float r, float a0, float sweep) => new(PrimKind.Arc, [V(x, y)], r, a0, sweep);
    private static Prim T(float x, float y, string text) => new(PrimKind.Text, [V(x, y)], Text: text);

    private static Vector2[] Pairs(float[] xy)
    {
        var v = new Vector2[xy.Length / 2];
        for (int i = 0; i < v.Length; i++) v[i] = V(xy[2 * i], xy[2 * i + 1]);
        return v;
    }

    /// <summary>Short slanted hatching under a ground line from x0 to x1 at y.</summary>
    private static IEnumerable<Prim> Hatch(float x0, float x1, float y, float step = 6, float depth = 6)
    {
        for (float x = x0 + step; x <= x1 + 0.01f; x += step) yield return L(x, y, x - depth, y + depth);
    }

    private static readonly float Pi = MathF.PI;

    public static readonly IReadOnlyList<Symbol> All = Build();

    public static Symbol? Find(string id) => All.FirstOrDefault(s => s.Id == id);

    private static List<Symbol> Build()
    {
        var list = new List<Symbol>();

        // ---------------------------------------------------------------- mechanics
        list.Add(new("pin", "Pin support", Mechanics, 44, 40,
            [C(22, 6, 4), G(22, 10, 6, 30, 38, 30), L(0, 30, 44, 30), .. Hatch(0, 44, 30)],
            [V(22, 6)]));
        list.Add(new("roller", "Roller support", Mechanics, 44, 44,
            [C(22, 6, 4), G(22, 10, 8, 28, 36, 28), C(14, 31.5f, 3.5f), C(30, 31.5f, 3.5f), L(0, 35, 44, 35), .. Hatch(0, 44, 35)],
            [V(22, 6)]));
        list.Add(new("fixed", "Fixed wall", Mechanics, 20, 64,
            [L(14, 0, 14, 64), .. Enumerable.Range(1, 10).Select(i => L(14, i * 6, 8, i * 6 + 6))],
            [V(14, 32), V(14, 8), V(14, 56)]));
        list.Add(new("ground", "Ground surface", Mechanics, 100, 12,
            [L(0, 2, 100, 2), .. Hatch(0, 100, 2, 8, 8)],
            [V(50, 2), V(0, 2), V(100, 2), V(25, 2), V(75, 2)]));
        list.Add(new("mass", "Mass (block)", Mechanics, 56, 44,
            [G(0, 0, 56, 0, 56, 44, 0, 44), T(28, 22, "m")],
            [V(28, 0), V(28, 44), V(0, 22), V(56, 22), V(28, 22)]));
        list.Add(new("spring", "Spring", Mechanics, 90, 24,
            [P(0, 12, 14, 12, 19, 2, 27, 22, 35, 2, 43, 22, 51, 2, 59, 22, 67, 2, 72, 12, 90, 12)],
            [V(0, 12), V(90, 12)]));
        list.Add(new("damper", "Damper (dashpot)", Mechanics, 90, 28,
            [L(0, 14, 30, 14), P(52, 2, 30, 2, 30, 26, 52, 26), L(42, 5, 42, 23), L(42, 14, 90, 14)],
            [V(0, 14), V(90, 14)]));
        list.Add(new("pulley", "Pulley", Mechanics, 44, 44,
            [C(22, 22, 20), D(22, 22, 3)],
            [V(22, 22), V(2, 22), V(42, 22), V(22, 2), V(22, 42)]));
        list.Add(new("hinge", "Hinge / joint", Mechanics, 12, 12,
            [C(6, 6, 4.5f)],
            [V(6, 6)]));
        list.Add(new("moment", "Moment (couple)", Mechanics, 48, 48,
            [A(24, 24, 18, -Pi * 0.75f, Pi * 1.5f), F(7.1f, 32.5f, 14.1f, 33.9f, 8.5f, 39.5f), D(24, 24, 2.5f)],
            [V(24, 24)]));
        list.Add(new("axes", "x-y axes", Mechanics, 70, 70,
            [L(10, 60, 66, 60), F(70, 60, 62, 56, 62, 64), L(10, 60, 10, 4), F(10, 0, 6, 8, 14, 8), T(64, 68, "x"), T(18, 4, "y")],
            [V(10, 60)]));

        // ---------------------------------------------------------------- circuits (two-terminal parts run left to right)
        list.Add(new("resistor", "Resistor", Circuits, 90, 24,
            [P(0, 12, 22, 12, 26, 3, 34, 21, 42, 3, 50, 21, 58, 3, 64, 12, 90, 12)],
            [V(0, 12), V(90, 12)]));
        list.Add(new("capacitor", "Capacitor", Circuits, 90, 32,
            [L(0, 16, 40, 16), L(40, 2, 40, 30), L(50, 2, 50, 30), L(50, 16, 90, 16)],
            [V(0, 16), V(90, 16)]));
        list.Add(new("inductor", "Inductor", Circuits, 90, 24,
            [L(0, 16, 21, 16), A(27, 16, 6, Pi, Pi), A(39, 16, 6, Pi, Pi), A(51, 16, 6, Pi, Pi), A(63, 16, 6, Pi, Pi), L(69, 16, 90, 16)],
            [V(0, 16), V(90, 16)]));
        list.Add(new("battery", "Battery / DC cell", Circuits, 90, 36,
            [L(0, 18, 40, 18), L(40, 2, 40, 34), L(50, 10, 50, 26), L(50, 18, 90, 18), T(32, 6, "+")],
            [V(0, 18), V(90, 18)]));
        list.Add(new("vsource", "Voltage source", Circuits, 90, 40,
            [L(0, 20, 27, 20), C(45, 20, 18), L(63, 20, 90, 20), T(37, 20, "+"), T(54, 20, "−")],
            [V(0, 20), V(90, 20)]));
        list.Add(new("isource", "Current source", Circuits, 90, 40,
            [L(0, 20, 27, 20), C(45, 20, 18), L(63, 20, 90, 20), L(35, 20, 53, 20), F(57, 20, 50, 16, 50, 24)],
            [V(0, 20), V(90, 20)]));
        list.Add(new("diode", "Diode", Circuits, 90, 28,
            [L(0, 14, 34, 14), F(34, 3, 34, 25, 54, 14), L(54, 3, 54, 25), L(54, 14, 90, 14)],
            [V(0, 14), V(90, 14)]));
        list.Add(new("switch", "Switch", Circuits, 90, 28,
            [L(0, 22, 28, 22), D(30, 22, 2.5f), L(31, 21, 58, 6), D(60, 22, 2.5f), L(62, 22, 90, 22)],
            [V(0, 22), V(90, 22)]));
        list.Add(new("cground", "Ground", Circuits, 32, 30,
            [L(16, 0, 16, 14), L(2, 14, 30, 14), L(7, 20, 25, 20), L(12, 26, 20, 26)],
            [V(16, 0)]));
        list.Add(new("node", "Node (junction)", Circuits, 10, 10,
            [D(5, 5, 3.5f)],
            [V(5, 5)]));
        return list;
    }

    /// <summary>Where a symbol's ports are on the page, given its block frame (content size and placement).</summary>
    public static IEnumerable<Vector2> Ports(Symbol s, float width, float height, Matrix3x2 blockToWorld)
    {
        var scale = new Vector2(width / s.Width, height / s.Height);
        foreach (var p in s.Ports) yield return Vector2.Transform(p * scale, blockToWorld);
    }
}
