using System.Numerics;
using Squagle.Objects;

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
    Text,
    Math,
}

/// <summary>
/// A favourite pen: colour (0xAARRGGBB), nominal width, and how much pressure varies the width (0 = none,
/// 1 = the full range of earlier versions; 0.15 = "a little", the default).
/// </summary>
public sealed record PenPreset(string Name, uint Color, float Width, float Pressure = PenPreset.DefaultPressure)
{
    public const float DefaultPressure = 0.15f;

    /// <summary>Page DIPs per millimetre of nominal pen width, as the first presets were tuned (0.5 mm = 2.4).</summary>
    public const float DipsPerMm = 4.8f;

    public float WidthMm => Width / DipsPerMm;

    /// <summary>
    /// The pressure stored for a pen sample: pulled towards 0.5 (where the width is exactly nominal) so the width
    /// varies by about <see cref="Pressure"/> either way. Stored strokes and their rendering are unchanged.
    /// </summary>
    public float MapPressure(float raw)
    {
        float k = Math.Clamp(Pressure / 0.65f, 0f, 1f);
        return Math.Clamp(0.5f + (raw - 0.5f) * k, 0f, 1f);
    }
}

public sealed class Stroke
{
    private float _minX = float.MaxValue, _minY = float.MaxValue, _maxX = float.MinValue, _maxY = float.MinValue;

    public Stroke(uint color, float width, bool isHighlighter, bool isShape = false)
        : this(Guid.NewGuid(), 0, color, width, isHighlighter, isShape) { }

    public Stroke(Guid id, long seq, uint color, float width, bool isHighlighter, bool isShape = false, BlockContent? block = null)
    {
        Id = id;
        Seq = seq;
        Color = color;
        Width = width;
        IsHighlighter = isHighlighter;
        IsShape = isShape;
        Block = block;
    }

    /// <summary>A new text, formula or picture block with its top-left corner at <paramref name="topLeft"/>.</summary>
    public static Stroke CreateBlock(BlockContent content, Vector2 topLeft, uint color)
    {
        var s = new Stroke(Guid.NewGuid(), 0, color, 1, false, false, content);
        s.Add(new InkPoint(topLeft.X, topLeft.Y, 0.5f));
        s.Add(new InkPoint(topLeft.X + content.Width, topLeft.Y, 0.5f));
        s.Add(new InkPoint(topLeft.X, topLeft.Y + content.Height, 0.5f));
        return s;
    }

    /// <summary>
    /// The same block with new content (an edit). It keeps its place in the stack, its position, scale and
    /// rotation; a change of size grows it along its own axes. Not yet on any page.
    /// </summary>
    public Stroke WithContent(BlockContent content)
    {
        var old = Block ?? throw new InvalidOperationException("Not a block.");
        var (o, x, y) = (Points[0].Position, Points[1].Position, Points[2].Position);
        float sx = old.Width > 0 ? content.Width / old.Width : 1;
        float sy = old.Height > 0 ? content.Height / old.Height : 1;
        var c = new Stroke(Guid.NewGuid(), Seq, Color, Width, false, false, content) { GroupId = GroupId };
        c.Add(new InkPoint(o.X, o.Y, 0.5f));
        var nx = o + (x - o) * sx;
        var ny = o + (y - o) * sy;
        c.Add(new InkPoint(nx.X, nx.Y, 0.5f));
        c.Add(new InkPoint(ny.X, ny.Y, 0.5f));
        return c;
    }

    /// <summary>A copy with a new id, for copy and paste. Not yet on any page. A smart object gets a new id and no constraints.</summary>
    public Stroke Clone()
    {
        var c = new Stroke(Guid.NewGuid(), 0, Color, Width, IsHighlighter, IsShape, Block) { Smart = Smart?.Copy(), GroupId = GroupId };
        c.AddRange(Points);
        return c;
    }

    /// <summary>
    /// A moved, turned or scaled copy with a new id, for replacing in one undoable step. A smart object keeps its id
    /// and constraints: it is the same object, moved.
    /// </summary>
    public Stroke TransformedCopy(Matrix3x2 m)
    {
        var c = new Stroke(Guid.NewGuid(), 0, Color, Width, IsHighlighter, IsShape, Block) { Smart = Smart, GroupId = GroupId };
        c.AddRange(Points);
        c.Transform(m);
        return c;
    }

    /// <summary>
    /// The exact object behind a snapped shape (schema 4). Null for plain ink, blocks, and shapes saved before v0.13,
    /// which are rebuilt from their outline when first edited. <see cref="Points"/> always holds the drawn outline.
    /// </summary>
    public SmartObject? Smart { get; set; }

    /// <summary>A shape stroke for <paramref name="smart"/>: its outline as points, its geometry kept exactly.</summary>
    public static Stroke ForSmart(SmartObject smart, uint color, float width, bool isHighlighter = false)
    {
        var s = new Stroke(color, width, isHighlighter, isShape: true) { Smart = smart };
        // A graph's points run out and back along each arm (a star), so hit tests touch the axes, not the gaps.
        var pts = smart.Graph is not null && smart.Geometry.Vertices.Count > 1
            ? smart.Geometry.Vertices.Skip(1).SelectMany(t => new[] { smart.Geometry.Vertices[0], t }).Append(smart.Geometry.Vertices[0])
            : smart.Geometry.Outline();
        foreach (var p in pts) s.Add(new InkPoint(p.X, p.Y, 0.5f));
        return s;
    }

    /// <summary>The same stroke (new id, same place in the stack) for a changed smart object.</summary>
    public Stroke WithSmart(SmartObject smart)
    {
        var s = ForSmart(smart, Color, Width, IsHighlighter);
        s.Seq = Seq;
        s.GroupId = GroupId;
        return s;
    }

    /// <summary>
    /// Strokes with the same group id select, move, turn and scale as one (v0.15, schema 5). Null when ungrouped.
    /// Set only on a stroke that isn't on a page yet: grouping replaces strokes with grouped copies (one undo step).
    /// </summary>
    public Guid? GroupId { get; set; }

    /// <summary>The same stroke (new id, same place in the stack) in group <paramref name="group"/>, or ungrouped.</summary>
    public Stroke WithGroup(Guid? group)
    {
        var c = new Stroke(Guid.NewGuid(), Seq, Color, Width, IsHighlighter, IsShape, Block) { Smart = Smart, GroupId = group };
        c.AddRange(Points);
        return c;
    }

    /// <summary>Text, formula or picture; null for ink.</summary>
    public BlockContent? Block { get; }

    public bool IsBlock => Block is not null;

    /// <summary>Maps the block's own coordinates (0..Width, 0..Height) to the page.</summary>
    public Matrix3x2 BlockToWorld
    {
        get
        {
            var b = Block!;
            var o = Points[0].Position;
            var ax = (Points[1].Position - o) / MathF.Max(b.Width, 1e-3f);
            var ay = (Points[2].Position - o) / MathF.Max(b.Height, 1e-3f);
            return new Matrix3x2(ax.X, ax.Y, ay.X, ay.Y, o.X, o.Y);
        }
    }

    /// <summary>The block's four corners on the page, clockwise from its top left.</summary>
    public Vector2[] BlockCorners()
    {
        var o = Points[0].Position;
        var x = Points[1].Position;
        var y = Points[2].Position;
        return [o, x, x + y - o, y];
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
            if (Block is not null && Points.Count >= 3) return RectF.Bounds(BlockCorners()).Inflate(1);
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
        if (Smart is not null) Smart = Smart.Transformed(m);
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
        if (Smart is not null) Smart = Smart.Transformed(Matrix3x2.CreateTranslation(dx, dy));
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
