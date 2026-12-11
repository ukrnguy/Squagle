using System.Numerics;
using Microsoft.Graphics.Canvas;
using Windows.Foundation;
using Windows.UI;

namespace Squagle.Ink;

/// <summary>One sampled pen point, in world coordinates (DIPs at 100% zoom).</summary>
public readonly record struct InkPoint(float X, float Y, float Pressure)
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

/// <summary>A favourite pen: colour plus nominal width.</summary>
public sealed record PenPreset(string Name, Color Color, float Width);

public sealed class Stroke
{
    private float _minX = float.MaxValue, _minY = float.MaxValue, _maxX = float.MinValue, _maxY = float.MinValue;

    public Stroke(Color color, float width, bool isHighlighter)
    {
        Color = color;
        Width = width;
        IsHighlighter = isHighlighter;
    }

    public List<InkPoint> Points { get; } = new();
    public Color Color { get; }

    /// <summary>Width in world DIPs at medium pressure.</summary>
    public float Width { get; }
    public bool IsHighlighter { get; }

    /// <summary>Cached vector drawing of the stroke, bound to one GPU device. Rebuilt on demand.</summary>
    internal CanvasCommandList? Cache { get; set; }
    internal CanvasDevice? CacheDevice { get; set; }

    public Rect Bounds
    {
        get
        {
            if (Points.Count == 0) return new Rect(0, 0, 0, 0);
            float pad = MaxWidth / 2 + 1;
            return new Rect(_minX - pad, _minY - pad, _maxX - _minX + 2 * pad, _maxY - _minY + 2 * pad);
        }
    }

    private float MaxWidth => IsHighlighter ? Width : Width * 1.65f;

    /// <summary>Pressure shapes the width: light touch is thin, firm is thick. Highlighter is constant.</summary>
    public float WidthAt(float pressure) => WidthFor(Width, IsHighlighter, pressure);

    public static float WidthFor(float width, bool highlighter, float pressure)
    {
        if (highlighter) return width;
        pressure = Math.Clamp(pressure, 0f, 1f);
        return width * (0.35f + 1.3f * pressure);
    }

    public void Add(InkPoint p)
    {
        Points.Add(p);
        Grow(p);
    }

    public void Translate(float dx, float dy)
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
        Cache?.Dispose();
        Cache = null;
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

/// <summary>An undoable change. Every op is applied before it is committed.</summary>
public interface IInkOp
{
    void Undo(InkDocument doc);
    void Redo(InkDocument doc);
}

public sealed class InkDocument
{
    private readonly Stack<IInkOp> _undo = new();
    private readonly Stack<IInkOp> _redo = new();

    public List<Stroke> Strokes { get; } = new();

    /// <summary>Raised whenever the set of strokes or their geometry changes.</summary>
    public event Action? Changed;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    public void Commit(IInkOp op)
    {
        _undo.Push(op);
        _redo.Clear();
        Changed?.Invoke();
    }

    public bool Undo()
    {
        if (_undo.Count == 0) return false;
        var op = _undo.Pop();
        op.Undo(this);
        _redo.Push(op);
        Changed?.Invoke();
        return true;
    }

    public bool Redo()
    {
        if (_redo.Count == 0) return false;
        var op = _redo.Pop();
        op.Redo(this);
        _undo.Push(op);
        Changed?.Invoke();
        return true;
    }

    public void Clear()
    {
        if (Strokes.Count == 0) return;
        // Removed from the end first, so every recorded index is valid at its moment of removal.
        var all = new List<(int, Stroke)>();
        for (int i = Strokes.Count - 1; i >= 0; i--) all.Add((i, Strokes[i]));
        Strokes.Clear();
        Commit(new EraseOp(all));
    }

    public void NotifyChanged() => Changed?.Invoke();
}

public sealed class AddStrokesOp : IInkOp
{
    private readonly List<Stroke> _strokes;
    public AddStrokesOp(List<Stroke> strokes) => _strokes = strokes;
    public void Undo(InkDocument doc) { foreach (var s in _strokes) doc.Strokes.Remove(s); }
    public void Redo(InkDocument doc) => doc.Strokes.AddRange(_strokes);
}

public sealed class EraseOp : IInkOp
{
    // Strokes in the order they were removed, each with its index in the list at that moment.
    // Undo re-inserts in reverse order, which restores the exact stacking order.
    private readonly List<(int Index, Stroke Stroke)> _removed;
    public EraseOp(List<(int Index, Stroke Stroke)> removedInOrder) => _removed = removedInOrder;

    public void Undo(InkDocument doc)
    {
        for (int i = _removed.Count - 1; i >= 0; i--)
        {
            var (index, stroke) = _removed[i];
            doc.Strokes.Insert(Math.Min(index, doc.Strokes.Count), stroke);
        }
    }

    public void Redo(InkDocument doc)
    {
        foreach (var (_, stroke) in _removed) doc.Strokes.Remove(stroke);
    }
}

public sealed class MoveOp : IInkOp
{
    private readonly List<Stroke> _strokes;
    private readonly float _dx, _dy;
    public MoveOp(List<Stroke> strokes, float dx, float dy) { _strokes = strokes; _dx = dx; _dy = dy; }
    public void Undo(InkDocument doc) { foreach (var s in _strokes) s.Translate(-_dx, -_dy); }
    public void Redo(InkDocument doc) { foreach (var s in _strokes) s.Translate(_dx, _dy); }
}

public static class InkGeometry
{
    public static float DistanceSquaredToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        float len2 = ab.LengthSquared();
        if (len2 < 1e-6f) return Vector2.DistanceSquared(p, a);
        float t = Math.Clamp(Vector2.Dot(p - a, ab) / len2, 0f, 1f);
        return Vector2.DistanceSquared(p, a + t * ab);
    }

    /// <summary>True if the circle (p, radius) touches the stroke's centre line plus its half width.</summary>
    public static bool HitStroke(Stroke s, Vector2 p, float radius)
    {
        var b = s.Bounds;
        if (p.X < b.X - radius || p.Y < b.Y - radius || p.X > b.X + b.Width + radius || p.Y > b.Y + b.Height + radius)
            return false;

        var pts = s.Points;
        if (pts.Count == 1)
        {
            float r = radius + s.WidthAt(pts[0].Pressure) / 2;
            return Vector2.DistanceSquared(p, pts[0].Position) <= r * r;
        }

        for (int i = 1; i < pts.Count; i++)
        {
            float r = radius + s.WidthAt(pts[i].Pressure) / 2;
            if (DistanceSquaredToSegment(p, pts[i - 1].Position, pts[i].Position) <= r * r) return true;
        }
        return false;
    }

    public static bool PointInPolygon(IReadOnlyList<Vector2> poly, Vector2 p)
    {
        bool inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
        {
            var a = poly[i];
            var b = poly[j];
            if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X)
                inside = !inside;
        }
        return inside;
    }

    /// <summary>A stroke is lassoed when most of its points are inside the loop.</summary>
    public static bool IsLassoed(Stroke s, IReadOnlyList<Vector2> poly)
    {
        if (poly.Count < 3 || s.Points.Count == 0) return false;
        int inside = 0;
        foreach (var pt in s.Points)
            if (PointInPolygon(poly, pt.Position)) inside++;
        return inside >= Math.Max(1, (int)(s.Points.Count * 0.6f));
    }

    /// <summary>Bounding box of all strokes, or null when there are none.</summary>
    public static Rect? Union(IEnumerable<Stroke> strokes)
    {
        double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
        bool any = false;
        foreach (var s in strokes)
        {
            if (s.Points.Count == 0) continue;
            var b = s.Bounds;
            x0 = Math.Min(x0, b.X);
            y0 = Math.Min(y0, b.Y);
            x1 = Math.Max(x1, b.X + b.Width);
            y1 = Math.Max(y1, b.Y + b.Height);
            any = true;
        }
        return any ? new Rect(x0, y0, x1 - x0, y1 - y0) : null;
    }
}
