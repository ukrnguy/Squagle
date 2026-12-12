using System.Numerics;

namespace Squagle;

/// <summary>An axis-aligned rectangle in floats. Used for bounds in world space (DIPs at 100% zoom).</summary>
public readonly record struct RectF(float X, float Y, float Width, float Height)
{
    public static readonly RectF Empty = new(0, 0, -1, -1);

    public float Right => X + Width;
    public float Bottom => Y + Height;
    public bool IsEmpty => Width < 0 || Height < 0;

    public static RectF FromEdges(float left, float top, float right, float bottom) =>
        new(left, top, right - left, bottom - top);

    public bool Intersects(RectF o) =>
        !IsEmpty && !o.IsEmpty && X <= o.Right && o.X <= Right && Y <= o.Bottom && o.Y <= Bottom;

    public Vector2 Center => new(X + Width / 2, Y + Height / 2);

    public bool Contains(Vector2 p) => !IsEmpty && p.X >= X && p.X <= Right && p.Y >= Y && p.Y <= Bottom;

    public RectF Union(RectF o)
    {
        if (IsEmpty) return o;
        if (o.IsEmpty) return this;
        return FromEdges(MathF.Min(X, o.X), MathF.Min(Y, o.Y), MathF.Max(Right, o.Right), MathF.Max(Bottom, o.Bottom));
    }

    public RectF Inflate(float d) => IsEmpty ? this : new(X - d, Y - d, Width + 2 * d, Height + 2 * d);

    public RectF Offset(float dx, float dy) => IsEmpty ? this : this with { X = X + dx, Y = Y + dy };

    /// <summary>Bounding box of this rectangle after a transform (rotation makes it grow).</summary>
    public RectF Transform(Matrix3x2 m)
    {
        if (IsEmpty) return this;
        return Bounds(
            Vector2.Transform(new Vector2(X, Y), m),
            Vector2.Transform(new Vector2(Right, Y), m),
            Vector2.Transform(new Vector2(X, Bottom), m),
            Vector2.Transform(new Vector2(Right, Bottom), m));
    }

    public static RectF Bounds(params ReadOnlySpan<Vector2> points)
    {
        if (points.Length == 0) return Empty;
        float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
        foreach (var p in points)
        {
            x0 = MathF.Min(x0, p.X); y0 = MathF.Min(y0, p.Y);
            x1 = MathF.Max(x1, p.X); y1 = MathF.Max(y1, p.Y);
        }
        return FromEdges(x0, y0, x1, y1);
    }
}

/// <summary>
/// Where the page is on screen: screen = rotate(world * scale) + offset.
/// Rotation is in radians, clockwise on screen.
/// </summary>
public readonly record struct ViewState(float OffsetX, float OffsetY, float Scale, float Rotation)
{
    public const float MinScale = 0.1f, MaxScale = 8f;

    public Vector2 Offset => new(OffsetX, OffsetY);

    public Matrix3x2 WorldToScreen =>
        Matrix3x2.CreateScale(Scale) * Matrix3x2.CreateRotation(Rotation) * Matrix3x2.CreateTranslation(OffsetX, OffsetY);

    public Matrix3x2 ScreenToWorld
    {
        get
        {
            Matrix3x2.Invert(WorldToScreen, out var inv);
            return inv;
        }
    }

    public Vector2 ToWorld(Vector2 screen) => Vector2.Transform(screen, ScreenToWorld);
    public Vector2 ToScreen(Vector2 world) => Vector2.Transform(world, WorldToScreen);

    public ViewState WithOffset(Vector2 o) => this with { OffsetX = o.X, OffsetY = o.Y };

    /// <summary>Zoom by <paramref name="factor"/> keeping the world point under <paramref name="screen"/> fixed.</summary>
    public ViewState ZoomAround(Vector2 screen, float factor)
    {
        float s = Math.Clamp(Scale * factor, MinScale, MaxScale);
        float f = s / Scale;
        var o = screen - (screen - Offset) * f;
        return new ViewState(o.X, o.Y, s, Rotation);
    }

    /// <summary>Rotate by <paramref name="radians"/> keeping the world point under <paramref name="screen"/> fixed.</summary>
    public ViewState RotateAround(Vector2 screen, float radians)
    {
        var o = screen + Vector2.Transform(Offset - screen, Matrix3x2.CreateRotation(radians));
        return new ViewState(o.X, o.Y, Scale, NormalizeAngle(Rotation + radians));
    }

    public static float NormalizeAngle(float a)
    {
        a %= MathF.Tau;
        if (a > MathF.PI) a -= MathF.Tau;
        if (a <= -MathF.PI) a += MathF.Tau;
        return a;
    }

    /// <summary>
    /// The rotation snapped to the nearest quarter turn when it is within <paramref name="toleranceRadians"/>
    /// of it, so a page you meant to put straight ends up exactly straight.
    /// </summary>
    public static float SnapRotation(float rotation, float toleranceRadians)
    {
        float quarter = MathF.PI / 2;
        float nearest = MathF.Round(rotation / quarter) * quarter;
        return MathF.Abs(rotation - nearest) <= toleranceRadians ? NormalizeAngle(nearest) : rotation;
    }
}
