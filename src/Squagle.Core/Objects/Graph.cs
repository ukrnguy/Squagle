using System.Globalization;
using System.Numerics;
using Squagle.Pages;
using Squagle.Precision;

namespace Squagle.Objects;

public enum GraphAxes { FirstQuadrant = 1, FourQuadrants = 2, ThreeAxis = 3 }

/// <summary>
/// A graph's own settings (v0.15). The axes themselves are the smart object's polyline vertices: origin first,
/// then the arm tips (+x, +y, then -x, -y for four quadrants, or +z for three axes), so dragging a tip changes an
/// arm's length while the line width stays the same and the ticks re-space.
/// </summary>
public sealed record GraphSpec(GraphAxes Axes = GraphAxes.FourQuadrants, float Tick = 2 * PageGeometry.GridSpacing, bool Grid = false)
{
    public const float MinArm = PageGeometry.GridSpacing;
}

/// <summary>Everything a graph draws, in world DIPs, so the screen and the PDF draw the same thing.</summary>
public sealed record GraphDrawing(
    List<(Vector2 A, Vector2 B)> Axes,
    List<Vector2[]> Heads,
    List<(Vector2 A, Vector2 B)> Ticks,
    List<(Vector2 A, Vector2 B)> Grid,
    List<(string Text, Vector2 At)> Labels);

public static class Graphs
{
    public const string Kind2D = "graph.2d", KindFirst = "graph.1q", Kind3D = "graph.3d";

    public static string KindFor(GraphAxes a) => a switch
    {
        GraphAxes.FirstQuadrant => KindFirst,
        GraphAxes.ThreeAxis => Kind3D,
        _ => Kind2D,
    };

    public static GraphAxes? AxesFor(string kind) => kind switch
    {
        Kind2D => GraphAxes.FourQuadrants,
        KindFirst => GraphAxes.FirstQuadrant,
        Kind3D => GraphAxes.ThreeAxis,
        _ => null,
    };

    /// <summary>Oblique projection for the third axis: down-left at 225°.</summary>
    private static readonly Vector2 ZDir = Vector2.Normalize(new Vector2(-1, 1));

    public static ShapeFit Create(GraphAxes axes, Vector2 origin, float arm)
    {
        var v = new List<Vector2> { origin, origin + new Vector2(arm, 0), origin + new Vector2(0, -arm) };
        if (axes == GraphAxes.FourQuadrants) { v.Add(origin + new Vector2(-arm, 0)); v.Add(origin + new Vector2(0, arm)); }
        if (axes == GraphAxes.ThreeAxis) v.Add(origin + ZDir * arm * 0.7f);
        return new ShapeFit(ShapeKind.Polyline, v);
    }

    public static SmartObject New(GraphAxes axes, Vector2 origin, float arm) =>
        new(Guid.NewGuid(), KindFor(axes), Create(axes, origin, arm), SmartStyle.Default, [], [], Graph: new GraphSpec(axes));

    /// <summary>
    /// Dragging handle <paramref name="index"/>: the origin (0) moves the whole graph; a tip slides along its own
    /// arm, never shorter than one grid square, so the axis direction never changes.
    /// </summary>
    public static ShapeFit MoveHandle(ShapeFit f, int index, Vector2 to)
    {
        var v = f.Vertices.ToList();
        if (v.Count < 3 || index < 0 || index >= v.Count) return f;
        if (index == 0)
        {
            var d = to - v[0];
            return f with { Vertices = v.Select(p => p + d).ToList() };
        }
        var dir = v[index] - v[0];
        if (dir.LengthSquared() < 1e-6f) return f;
        dir = Vector2.Normalize(dir);
        float len = MathF.Max(GraphSpec.MinArm, Vector2.Dot(to - v[0], dir));
        v[index] = v[0] + dir * len;
        return f with { Vertices = v };
    }

    public static GraphDrawing Build(ShapeFit f, GraphSpec spec, float width)
    {
        var d = new GraphDrawing([], [], [], [], []);
        var v = f.Vertices;
        if (v.Count < 3) return d;
        var o = v[0];
        float tick = MathF.Max(PageGeometry.GridSpacing / 2, spec.Tick);
        float tickLen = MathF.Max(3f, width * 2.5f);
        string[] names = spec.Axes == GraphAxes.ThreeAxis ? ["x", "y", "z"] : ["x", "y"];

        for (int i = 1; i < v.Count; i++)
        {
            var tip = v[i];
            d.Axes.Add((o, tip));
            var arm = tip - o;
            float len = arm.Length();
            if (len < 1e-3f) continue;
            var dir = arm / len;
            var n = new Vector2(-dir.Y, dir.X);
            bool positive = i <= 2 || (spec.Axes == GraphAxes.ThreeAxis && i == 3);
            if (positive)
            {
                float hl = Arrowheads.Length(width), hw = hl / 3;
                var back = tip - dir * hl;
                d.Heads.Add([tip + dir * 0.01f, back + n * hw, back - n * hw]);
                if (i - 1 < names.Length) d.Labels.Add((names[i - 1], tip + dir * (hl * 0.6f) + n * (hl * 1.4f)));
            }
            // Ticks every step, stopping short of the arrowhead.
            float stop = len - (positive ? Arrowheads.Length(width) * 1.5f : tick * 0.25f);
            for (float t = tick; t <= stop; t += tick)
                d.Ticks.Add((o + dir * t - n * tickLen / 2, o + dir * t + n * tickLen / 2));
        }

        if (spec.Grid && spec.Axes != GraphAxes.ThreeAxis)
        {
            // Gridlines span the rectangle the arms reach.
            float right = v[1].X, top = v[2].Y;
            float left = spec.Axes == GraphAxes.FourQuadrants && v.Count > 3 ? v[3].X : o.X;
            float bottom = spec.Axes == GraphAxes.FourQuadrants && v.Count > 4 ? v[4].Y : o.Y;
            for (float x = o.X + tick; x < right - tick * 0.5f; x += tick) d.Grid.Add((new Vector2(x, top), new Vector2(x, bottom)));
            for (float x = o.X - tick; x > left + tick * 0.5f; x -= tick) d.Grid.Add((new Vector2(x, top), new Vector2(x, bottom)));
            for (float y = o.Y - tick; y > top + tick * 0.5f; y -= tick) d.Grid.Add((new Vector2(left, y), new Vector2(right, y)));
            for (float y = o.Y + tick; y < bottom - tick * 0.5f; y += tick) d.Grid.Add((new Vector2(left, y), new Vector2(right, y)));
        }
        d.Labels.Add(("O", o + new Vector2(-tickLen * 2.2f, tickLen * 2.2f)));
        return d;
    }

    /// <summary>Tick steps the chip cycles through: 5, 10 and 20 mm.</summary>
    public static float NextTick(float tick)
    {
        float[] steps = [PageGeometry.GridSpacing, 2 * PageGeometry.GridSpacing, 4 * PageGeometry.GridSpacing];
        int i = Array.FindIndex(steps, s => MathF.Abs(s - tick) < 0.1f);
        return steps[(i + 1) % steps.Length];
    }

    public static string TickLabel(float tick) =>
        (tick / PageGeometry.DipsPerMm).ToString("0", CultureInfo.InvariantCulture) + " mm";
}
