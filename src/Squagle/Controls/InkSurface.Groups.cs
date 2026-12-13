using System.Numerics;
using Squagle.Ink;
using Squagle.Objects;
using Squagle.Pages;
using Squagle.Precision;

namespace Squagle.Controls;

/// <summary>Groups, merged outlines and mirror copies (v0.15 part E). Each is one undo step.</summary>
public sealed partial class InkSurface
{
    /// <summary>The whole selection is one group.</summary>
    public bool SelectionIsGroup => _selection.Count > 1 && _selection[0].GroupId is { } g && _selection.All(s => s.GroupId == g);

    public bool CanGroup => _selection.Count > 1 && !SelectionIsGroup;

    /// <summary>Two or more closed shapes are selected (Merge applies to those).</summary>
    public bool CanMerge => _selection.Count(s => ShapeOf(s) is { IsClosed: true }) >= 2;

    public void GroupSelection()
    {
        if (!CanGroup) return;
        Regroup(Guid.NewGuid(), "Grouped");
    }

    public void UngroupSelection()
    {
        if (!_selection.Any(s => s.GroupId is not null)) return;
        Regroup(null, "Ungrouped");
    }

    private void Regroup(Guid? group, string log)
    {
        CommitEdit();
        var removed = _selection.ToList();
        var added = removed.Select(s => s.WithGroup(group)).ToList();
        Document.Remove(removed);
        Document.Add(added);
        Document.Commit(new ReplaceOp(removed, added));
        Diagnostics.Log($"{log} {added.Count} item(s)");
        // Select only the new strokes: after ungrouping, the old group id is gone, so nothing extra is pulled in.
        _selection = added;
        _selectionSet = new HashSet<Stroke>(added);
        Render();
        SelectionChanged?.Invoke();
    }

    /// <summary>
    /// Merges the selected closed shapes (union, the lowest minus the rest, or their common area). The result takes
    /// the lowest shape's colour, width and style; several separate pieces become one group. Returns the area in
    /// mm², or null when nothing was merged.
    /// </summary>
    public double? MergeSelection(MergeOp op)
    {
        var inputs = _selection.Where(s => ShapeOf(s) is { IsClosed: true }).OrderBy(s => s.Seq).ToList();
        if (inputs.Count < 2) return null;
        CommitEdit();
        var regions = Booleans.Merge(inputs.Select(s => ShapeOf(s)!).ToList(), op);
        var first = inputs[0];
        var style = first.Smart?.Style ?? SmartStyle.Default;
        Guid? group = regions.Count > 1 ? Guid.NewGuid() : first.GroupId;
        var added = regions.Select(r =>
        {
            var o = SmartObject.For(r) with { Kind = SmartObject.MergedKind, Style = style };
            var s = Stroke.ForSmart(o, first.Color, first.Width, first.IsHighlighter);
            s.GroupId = group;
            return s;
        }).ToList();
        Document.Remove(inputs);
        Document.Add(added);
        Document.Commit(new ReplaceOp(inputs, added));
        double area = regions.Sum(r => Booleans.Section(r).Area) / (PageGeometry.DipsPerMm * PageGeometry.DipsPerMm);
        Diagnostics.Log($"Merged {inputs.Count} shape(s) ({op}) into {added.Count} outline(s), {area:0.#} mm²");
        _mergeTrace = (added, Environment.TickCount64);
        Select(added);
        return area;
    }

    /// <summary>
    /// Mirror copies of the selection across the line shape under <paramref name="world"/> (if there is one that
    /// isn't selected), otherwise across a vertical line through it. The originals stay; copies are selected.
    /// </summary>
    public bool MirrorSelectionAt(Vector2 world)
    {
        if (_selection.Count == 0) return false;
        float r = 8 / _view.Scale;
        var line = Document.Strokes.LastOrDefault(s => !_selectionSet.Contains(s) && ShapeOf(s) is { Kind: ShapeKind.Line or ShapeKind.Arrow }
            && InkGeometry.HitStroke(s, world, r));
        var (a, b) = line is not null && ShapeOf(line) is { } l ? (l.Vertices[0], l.Vertices[1]) : (world, world + Vector2.UnitY);
        var m = Booleans.MirrorAcross(a, b);
        CommitEdit();
        var regroup = _selection.Where(s => s.GroupId is not null).Select(s => s.GroupId!.Value).Distinct().ToDictionary(g => g, _ => Guid.NewGuid());
        var copies = _selection.Select(s =>
        {
            var c = s.Clone();
            c.GroupId = s.GroupId is { } g ? regroup[g] : null;
            var moved = c.TransformedCopy(m);
            // A mirrored curve is no longer y = f(x) in its graph: it stays a smooth curve, without the function.
            if (moved.Smart is { Curve: not null } so) moved.Smart = so with { Curve = null, Kind = Registry.KindOf(so.Geometry.Kind) };
            return moved;
        }).ToList();
        Document.Add(copies);
        Document.Commit(new AddOp(copies));
        Diagnostics.Log($"Mirrored {copies.Count} item(s) across {(line is not null ? "a line" : "a vertical line")}");
        Select(copies);
        return true;
    }

    /// <summary>A merged outline traces its perimeter once (140 ms) in orange, so you see what was computed.</summary>
    private (List<Stroke> Strokes, long Start)? _mergeTrace;

    private void DrawMergeTrace(Microsoft.Graphics.Canvas.CanvasDrawingSession ds)
    {
        if (_mergeTrace is not { } t) return;
        float k = (Environment.TickCount64 - t.Start) / 140f;
        if (k >= 1) { _mergeTrace = null; return; }
        float px = 1f / _view.Scale;
        foreach (var s in t.Strokes)
        {
            if (ShapeOf(s) is not { } f) continue;
            var ring = Booleans.Rings(f)[0];
            int n = Math.Max(2, (int)(ring.Count * k));
            for (int i = 1; i < n; i++) ds.DrawLine(ring[i - 1], ring[i], Orange, 2.5f * px);
        }
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, Render);
    }
}
