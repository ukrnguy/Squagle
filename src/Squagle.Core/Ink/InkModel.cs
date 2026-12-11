using System.Numerics;

namespace Squagle.Ink;

/// <summary>
/// One sampled pen point, in world coordinates (DIPs at 100% zoom).
/// Tilt is in degrees, time is milliseconds since the stroke began (both kept for later features).
/// </summary>
public readonly record struct InkPoint(float X, float Y, float Pressure, sbyte TiltX = 0, sbyte TiltY = 0, ushort TimeMs = 0)
{
    public Vector2 Position => new(X, Y);
}

public enum InkTool
{
    Pen,
    Highlighter,
    Eraser,
    Lasso,
}

/// <summary>A favourite pen: colour (0xAARRGGBB) plus nominal width.</summary>
public sealed record PenPreset(string Name, uint Color, float Width);

public sealed class Stroke
{
    private float _minX = float.MaxValue, _minY = float.MaxValue, _maxX = float.MinValue, _maxY = float.MinValue;

    public Stroke(uint color, float width, bool isHighlighter, bool isShape = false)
        : this(Guid.NewGuid(), 0, color, width, isHighlighter, isShape) { }

    public Stroke(Guid id, long seq, uint color, float width, bool isHighlighter, bool isShape = false)
    {
        Id = id;
        Seq = seq;
        Color = color;
        Width = width;
        IsHighlighter = isHighlighter;
        IsShape = isShape;
    }

    /// <summary>A copy with a new id, for copy and paste. Not yet on any page.</summary>
    public Stroke Clone()
    {
        var c = new Stroke(Color, Width, IsHighlighter, IsShape);
        c.AddRange(Points);
        return c;
    }

    /// <summary>Random id, so strokes from two PCs never collide.</summary>
    public Guid Id { get; }

    /// <summary>Stacking order on the page: higher is drawn on top. Assigned when the stroke is added.</summary>
    public long Seq { get; internal set; }

    public List<InkPoint> Points { get; } = new();

    /// <summary>0xAARRGGBB</summary>
    public uint Color { get; internal set; }

    /// <summary>Width in world DIPs at medium pressure.</summary>
    public float Width { get; internal set; }
    public bool IsHighlighter { get; }

    /// <summary>A snapped shape (line, circle, polygon...): drawn at even width, whatever the pressure.</summary>
    public bool IsShape { get; }

    /// <summary>The renderer's cached drawing of this stroke. Owned by the renderer; the model only clears it.</summary>
    public IDisposable? RenderCache { get; set; }
    public object? RenderCacheOwner { get; set; }

    public RectF Bounds
    {
        get
        {
            if (Points.Count == 0) return RectF.Empty;
            float pad = MaxWidth / 2 + 1;
            return RectF.FromEdges(_minX - pad, _minY - pad, _maxX + pad, _maxY + pad);
        }
    }

    private float MaxWidth => IsHighlighter || IsShape ? Width : Width * 1.65f;

    /// <summary>Pressure shapes the width: light touch is thin, firm is thick. Highlighter is constant.</summary>
    public float WidthAt(float pressure) => WidthFor(Width, IsHighlighter || IsShape, pressure);

    /// <param name="even">Highlighters and shapes keep one width.</param>
    public static float WidthFor(float width, bool even, float pressure)
    {
        if (even) return width;
        pressure = Math.Clamp(pressure, 0f, 1f);
        return width * (0.35f + 1.3f * pressure);
    }

    public void Add(InkPoint p)
    {
        Points.Add(p);
        Grow(p);
    }

    public void AddRange(IEnumerable<InkPoint> points)
    {
        foreach (var p in points) Add(p);
    }

    /// <summary>Moves, scales or rotates the points. Width follows the scale, so a resized shape keeps its look.</summary>
    internal void Transform(Matrix3x2 m)
    {
        for (int i = 0; i < Points.Count; i++)
        {
            var p = Points[i];
            var q = Vector2.Transform(p.Position, m);
            Points[i] = p with { X = q.X, Y = q.Y };
        }
        float scale = MathF.Sqrt(MathF.Abs(m.GetDeterminant()));
        if (scale > 0 && float.IsFinite(scale)) Width *= scale;
        RecomputeBounds();
        InvalidateCache();
    }

    internal void Translate(float dx, float dy)
    {
        for (int i = 0; i < Points.Count; i++)
        {
            var p = Points[i];
            Points[i] = p with { X = p.X + dx, Y = p.Y + dy };
        }
        RecomputeBounds();
        InvalidateCache();
    }

    public void InvalidateCache()
    {
        RenderCache?.Dispose();
        RenderCache = null;
        RenderCacheOwner = null;
    }

    private void RecomputeBounds()
    {
        _minX = _minY = float.MaxValue;
        _maxX = _maxY = float.MinValue;
        foreach (var p in Points) Grow(p);
    }

    private void Grow(InkPoint p)
    {
        if (p.X < _minX) _minX = p.X;
        if (p.Y < _minY) _minY = p.Y;
        if (p.X > _maxX) _maxX = p.X;
        if (p.Y > _maxY) _maxY = p.Y;
    }
}

/// <summary>Moved covers any change of shape or size; Restyled is a colour change only.</summary>
public enum StrokeChangeKind { Added, Removed, Moved, Restyled }

/// <summary>What changed on the page, and the world area that needs redrawing.</summary>
public sealed record StrokeChange(StrokeChangeKind Kind, IReadOnlyList<Stroke> Strokes, RectF Dirty, bool AppendedOnTop);

public enum HistoryChangeKind { Committed, Undone, Redone }

/// <summary>
/// A change to the undo history. On commit, <see cref="Discarded"/> holds the redo entries that the new
/// action replaced and the oldest entries that fell off the end of the history.
/// </summary>
public sealed record HistoryChange(HistoryChangeKind Kind, InkOp Op, IReadOnlyList<InkOp> Discarded);
