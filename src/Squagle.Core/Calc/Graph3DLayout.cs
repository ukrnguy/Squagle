using System.Numerics;
using Squagle.Ink;
using Squagle.Pages;

namespace Squagle.Calc;

/// <summary>One labelled axis of a 3D graph: its ends in the block's own coordinates, and which way its labels go.</summary>
public readonly record struct Axis3D(string Name, Vector2 From, Vector2 To, Vector2 Out, double Min, double Max)
{
    /// <summary>Seen nearly end on there is no room for its labels.</summary>
    public bool Readable => Vector2.Distance(From, To) > 2.5f * PageGeometry.GridSpacing;
}

/// <summary>What a press on an awake 3D graph does.</summary>
public enum Graph3DPart : byte { None, Turn, Front, Top, Side, Smaller, Larger }

/// <summary>
/// Where the parts of a 3D graph go, in the block's own coordinates: the picture, with the cube in its corner while
/// it is awake, and under it a ruled row with the equation and the zoom cells. Every edge is on the 5 mm grid.
/// </summary>
public static class Graph3DLayout
{
    private const float G = PageGeometry.GridSpacing;
    public const float Width = 18 * G, PictureHeight = 12 * G, Height = PictureHeight + G;
    /// <summary>Half the side of the graph's floor at zoom 1; it fits from every side.</summary>
    public const float Size = 3.3f * G;
    public static readonly Vector2 Centre = new(9 * G, 6 * G);
    public static readonly RectF Larger = new(Width - 2 * G, PictureHeight, 2 * G, G);
    public static readonly RectF Smaller = new(Width - 4 * G, PictureHeight, 2 * G, G);

    /// <summary>The corner cube always shows the same three faces, so each can be tapped whatever the view is.</summary>
    private static readonly View3D CubeView = new(45, 35, 1);
    private static readonly Vector2 CubeCentre = new(Width - 1.75f * G, 1.75f * G);
    private const float CubeSize = 0.85f * G;

    public static Vector2 At(View3D view, Vector3 p) => Centre + view.Project(p) * Size;

    /// <summary>The corners of one face of the corner cube.</summary>
    public static Vector2[] CubeFace(ViewSide side)
    {
        Vector3[] c = side switch
        {
            ViewSide.Front => [new(-1, -1, -1), new(1, -1, -1), new(1, -1, 1), new(-1, -1, 1)],
            ViewSide.Side => [new(1, -1, -1), new(1, 1, -1), new(1, 1, 1), new(1, -1, 1)],
            _ => [new(-1, -1, 1), new(1, -1, 1), new(1, 1, 1), new(-1, 1, 1)],
        };
        return c.Select(p => CubeCentre + CubeView.Project(p) * CubeSize).ToArray();
    }

    /// <param name="height">The block's height, when more rows than the graph's one are under the picture.</param>
    public static Graph3DPart PartAt(Vector2 at, float height = Height)
    {
        if (Smaller.Contains(at)) return Graph3DPart.Smaller;
        if (Larger.Contains(at)) return Graph3DPart.Larger;
        foreach (var side in Enum.GetValues<ViewSide>())
            if (InkGeometry.PointInPolygon(CubeFace(side), at))
                return side switch { ViewSide.Front => Graph3DPart.Front, ViewSide.Top => Graph3DPart.Top, _ => Graph3DPart.Side };
        return new RectF(0, 0, Width, height).Contains(at) ? Graph3DPart.Turn : Graph3DPart.None;
    }

    /// <summary>The view after a tap on a part; dragging is separate.</summary>
    public static View3D After(View3D view, Graph3DPart part) => part switch
    {
        Graph3DPart.Front => view.From(ViewSide.Front),
        Graph3DPart.Top => view.From(ViewSide.Top),
        Graph3DPart.Side => view.From(ViewSide.Side),
        Graph3DPart.Smaller => view.Zoomed(1 / 1.25f),
        Graph3DPart.Larger => view.Zoomed(1.25f),
        _ => view,
    };

    /// <summary>
    /// The lines behind the surface: the floor, the three upright edges that aren't nearest, and the top of the two
    /// walls behind. None of them can cover the surface, so they are drawn first.
    /// </summary>
    public static List<(Vector2 From, Vector2 To)> Box(View3D view)
    {
        Vector3[] floor = [new(-1, -1, -Surface.Half), new(1, -1, -Surface.Half), new(1, 1, -Surface.Half), new(-1, 1, -Surface.Half)];
        var up = new Vector3(0, 0, 2 * Surface.Half);
        int near = Enumerable.Range(0, 4).MinBy(i => view.Depth(floor[i]));
        var lines = new List<(Vector2, Vector2)>();
        for (int i = 0; i < 4; i++)
        {
            int next = (i + 1) % 4;
            lines.Add((At(view, floor[i]), At(view, floor[next])));
            if (i != near) lines.Add((At(view, floor[i]), At(view, floor[i] + up)));
            if (i != near && next != near) lines.Add((At(view, floor[i] + up), At(view, floor[next] + up)));
        }
        return lines;
    }

    /// <summary>x and y along the near edges of the floor, z up the leftmost edge, labels on the outside.</summary>
    public static Axis3D[] Axes(View3D view, SurfaceSpec spec, (double Min, double Max) z)
    {
        const float h = Surface.Half;
        float nearY = view.Depth(new(0, -1, 0)) <= view.Depth(new(0, 1, 0)) ? -1 : 1;
        float nearX = view.Depth(new(-1, 0, 0)) < view.Depth(new(1, 0, 0)) ? -1 : 1;
        var left = new[] { new Vector3(-1, -1, 0), new(1, -1, 0), new(1, 1, 0), new(-1, 1, 0) }.MinBy(c => view.Project(c).X);
        Axis3D Along(string name, Vector3 a, Vector3 b, Vector3 outward, (double Min, double Max) range)
        {
            var o = view.Project(outward);
            return new(name, At(view, a), At(view, b), o.Length() < 1e-3f ? Vector2.UnitY : Vector2.Normalize(o), range.Min, range.Max);
        }
        return
        [
            Along("x", new(-1, nearY, -h), new(1, nearY, -h), new(0, nearY, 0), spec.X),
            Along("y", new(nearX, -1, -h), new(nearX, 1, -h), new(nearX, 0, 0), spec.Y),
            Along("z", left with { Z = -h }, left with { Z = h }, Vector3.Zero, z) with { Out = -Vector2.UnitX },
        ];
    }
}
