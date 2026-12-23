using System.Numerics;

namespace Squagle.Calc;

/// <summary>
/// Where a 3D picture is seen from (build 5): turn around the upright z axis, tilt above the floor, both in degrees,
/// and zoom. Orthographic, so parallel lines stay parallel as in a drawing. At turn 0 x runs right and y runs away
/// from the viewer. Pure numbers; the app only draws the result.
/// </summary>
public readonly record struct View3D
{
    public const float MinTilt = 5, MaxTilt = 85, MinZoom = 0.5f, MaxZoom = 3;

    public static readonly View3D Default = new(35, 30, 1);

    private readonly Vector3 _right, _up, _away;

    public View3D(float turn, float tilt, float zoom)
    {
        Turn = float.IsFinite(turn) ? ((turn % 360) + 360) % 360 : 0;
        Tilt = float.IsFinite(tilt) ? Math.Clamp(tilt, MinTilt, MaxTilt) : Default30;
        Zoom = float.IsFinite(zoom) ? Math.Clamp(zoom, MinZoom, MaxZoom) : 1;
        var (st, ct) = MathF.SinCos(Turn * MathF.PI / 180);
        var (se, ce) = MathF.SinCos(Tilt * MathF.PI / 180);
        _right = new Vector3(ct, st, 0);
        _up = new Vector3(-st * se, ct * se, ce);
        _away = new Vector3(-st * ce, ct * ce, -se);
    }

    private const float Default30 = 30; // not Default.Tilt: Default is made by this constructor

    public float Turn { get; }
    public float Tilt { get; }
    public float Zoom { get; }

    /// <summary>The model's directions that run to the right and up on the picture.</summary>
    public Vector3 Right => _right;
    public Vector3 Up => _up;

    /// <summary>A point on the picture: x to the right, y down, both in the size of the model times the zoom.</summary>
    public Vector2 Project(Vector3 p) => new Vector2(Vector3.Dot(p, _right), -Vector3.Dot(p, _up)) * Zoom;

    /// <summary>How far away a point is; larger is further from the viewer.</summary>
    public float Depth(Vector3 p) => Vector3.Dot(p, _away);

    /// <summary>The order to draw things in so near ones cover far ones: furthest first.</summary>
    public int[] BackToFront(IReadOnlyList<Vector3> centres)
    {
        var depth = new float[centres.Count];
        var order = new int[centres.Count];
        for (int i = 0; i < order.Length; i++) (depth[i], order[i]) = (-Depth(centres[i]), i);
        Array.Sort(depth, order);
        return order;
    }

    /// <summary>The view after the pen slid by some degrees: right turns the near side right, down looks from higher up.</summary>
    public View3D Turned(float right, float down) => new(Turn - right, Tilt + down, Zoom);

    public View3D Zoomed(float by) => new(Turn, Tilt, Zoom * by);

    public View3D From(ViewSide side) => side switch
    {
        ViewSide.Front => new(0, MinTilt, Zoom),
        ViewSide.Side => new(90, MinTilt, Zoom),
        _ => new(0, MaxTilt, Zoom),
    };

    public bool IsFrom(ViewSide side) => this == From(side);

    public bool Equals(View3D o) => Turn == o.Turn && Tilt == o.Tilt && Zoom == o.Zoom;
    public override int GetHashCode() => HashCode.Combine(Turn, Tilt, Zoom);
}

/// <summary>The faces of the corner cube.</summary>
public enum ViewSide : byte { Front, Top, Side }
