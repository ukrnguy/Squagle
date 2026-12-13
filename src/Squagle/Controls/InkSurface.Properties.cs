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
        foreach (var (o, n) in fix) { removed.Add(o); added.Add(n); }
        Document.Remove(removed);
        Document.Add(added);
        Document.Commit(new ReplaceOp(removed, added));
        Diagnostics.Log(log + (fix.Count > 0 ? $"; {fix.Count} connected shape(s) followed" : ""));
        Select(new[] { shape });
    }
}
