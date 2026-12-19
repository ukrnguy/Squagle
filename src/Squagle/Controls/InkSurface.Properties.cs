using System.Numerics;
using Squagle.Ink;
using Squagle.Objects;
using Squagle.Precision;

namespace Squagle.Controls;

/// <summary>
/// Exact values of the one selected shape, for the properties chip and panel (v0.13 part 3). Every change is one
/// undo step; bound lines follow, as when a handle is dragged.
/// </summary>
public sealed partial class InkSurface
{
    /// <summary>The one selected shape as a smart object (older shapes are converted on the fly), or null.</summary>
    public SmartObject? SelectedShape =>
        _selection.Count == 1 && ShapeOf(_selection[0]) is { } fit ? _selection[0].Smart ?? SmartObject.For(fit) : null;

    /// <summary>Changes whenever the one selected item is replaced or another is selected (for rebuilding UI only then).</summary>
    public object? SelectionKey => _selection.Count == 1 ? _selection[0] : null;

    public uint SelectedShapeColor => _selection.Count == 1 ? _selection[0].Color : Pen.Color;
    public float SelectedShapeWidth => _selection.Count == 1 ? _selection[0].Width : Pen.Width;

    public void SetShapeValue(string key, float value) =>
        ChangeSelectedShape(o => o.WithGeometry(ShapeProperties.Set(o.Geometry, key, value)), $"Set {key}");

    public void SetGraph(GraphSpec spec) => ChangeSelectedShape(o => o.Graph is null ? o : o with { Graph = spec }, "Changed graph");

    /// <summary>The selected curve in its current frame, or null.</summary>
    public CurveSpec? SelectedCurve => _selection.Count == 1 && _selection[0].Smart is { Curve: not null } o ? Curves.Reframe(o) : null;

    public void SetCurve(CurveSpec spec) => ChangeSelectedShape(o => o.Curve is null ? o
        : o with { Curve = spec, Geometry = Curves.Geometry(spec), Kind = Curves.KindFor(spec.Family) }, "Changed curve");

    /// <summary>Adds a tangent to the selected curve at the x of <paramref name="world"/>; the curve stays selected.</summary>
    public bool AddTangent(Vector2 world)
    {
        if (SelectedCurve is not { } c) return false;
        var curve = _selection[0];
        var line = Stroke.ForSmart(SmartObject.For(Curves.Tangent(c, c.ToGraph(world).X)), curve.Color, MathF.Max(1f, curve.Width * 0.8f));
        Document.Add(line);
        Document.Commit(new AddOp(new[] { line }));
        Diagnostics.Log("Added a tangent line");
        Select(new[] { curve });
        return true;
    }

    /// <summary>Shades the region between the selected curve and the x axis between two x positions; returns its area.</summary>
    public double? AddAreaUnder(Vector2 from, Vector2 to)
    {
        if (SelectedCurve is not { } c) return null;
        var curve = _selection[0];
        var (region, area) = Curves.AreaUnder(c, c.ToGraph(from).X, c.ToGraph(to).X);
        var o = SmartObject.For(region) with { Style = SmartStyle.Default with { Fill = FillStyle.Hatch } };
        var shade = Stroke.ForSmart(o, curve.Color, 0.8f);
        Document.Add(shade);
        Document.Commit(new AddOp(new[] { shade }));
        Diagnostics.Log($"Shaded area under a curve: {area:0.###}");
        Select(new[] { curve });
        return area;
    }

    public void SetShapeStyle(SmartStyle style) => ChangeSelectedShape(o => o with { Style = style }, "Changed shape style");

    public void SetShapeLock(string key, bool locked) => ChangeSelectedShape(o => o with
    {
        Locks = locked ? o.Locks.Append(key).Distinct().ToList() : o.Locks.Where(k => k != key).ToList(),
    }, (locked ? "Locked " : "Unlocked ") + key);

    public void RemoveShapeLink(int index) => ChangeSelectedShape(o => index >= 0 && index < o.Links.Count
        ? o with { Links = o.Links.Where((_, i) => i != index).ToList() }
        : o, "Removed a constraint");

    public void SetShapeWidth(float width) => ChangeSelectedShape(o => o, "Changed width", width: width);

    private void ChangeSelectedShape(Func<SmartObject, SmartObject> change, string log, float? width = null)
    {
        if (_selection.Count != 1 || SelectedShape is not { } so) return;
        var old = _selection[0];
        var updated = change(so);
        if (updated == so && width is null) return;
        var shape = Stroke.ForSmart(updated, old.Color, width ?? old.Width, old.IsHighlighter);
        var removed = new List<Stroke> { old };
        var added = new List<Stroke> { shape };
        var fix = SolveConstraints(added);
        if (fix.Remove(shape, out var adjusted)) added[0] = shape = adjusted;
        shape.GroupId = old.GroupId; // an edit inside a group keeps the part in its group
        foreach (var (o, n) in fix) { removed.Add(o); added.Add(n); }
        Document.Remove(removed);
        Document.Add(added);
        Document.Commit(new ReplaceOp(removed, added));
        Diagnostics.Log(log + (fix.Count > 0 ? $"; {fix.Count} connected shape(s) followed" : ""));
        Select(new[] { shape });
    }
}
