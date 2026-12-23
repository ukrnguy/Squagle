using System.Numerics;
using System.Runtime.CompilerServices;
using Microsoft.Graphics.Canvas;
using Squagle.Ink;
using Squagle.Objects;
using Squagle.Precision;
using Squagle.Rendering;
using Windows.UI;

namespace Squagle.Controls;

/// <summary>
/// Smart shapes: after a stroke snaps, keep the pen down to size it; it binds to the shapes already there
/// (corners, edges, centres, tangents, parallel and perpendicular); a selected shape shows handles to edit it.
/// </summary>
public sealed partial class InkSurface
{
    /// <summary>How far a corner or end is pulled onto another shape, in screen DIPs.</summary>
    private const float BindPixels = 12;

    private static readonly ConditionalWeakTable<Stroke, ShapeFit> s_shapes = new();
    private Vector2 _snapGrab;
    private ShapeFit? _snapBase;
    private bool _snapSizing;
    private int _snapMoves;
    private List<BindHint> _hints = new();

    // handle editing
    private int _handleIndex = -1;
    private ShapeFit? _handleBase, _handleFit;
    /// <summary>The curve a held stroke on a graph snapped to, and the curve being edited by a handle.</summary>
    private CurveSpec? _snapCurve, _handleCurve, _handleCurveBase;
    private Stroke? _handleStroke;

    /// <summary>
    /// The exact shape behind a shape stroke: its saved smart object, or for shapes from before v0.13, rebuilt from
    /// its outline once and remembered (it becomes a smart object the first time it is edited).
    /// </summary>
    internal static ShapeFit? ShapeOf(Stroke s)
    {
        if (!s.IsShape || s.IsBlock) return null;
        if (s.Smart is { } smart) return smart.Geometry;
        if (s_shapes.TryGetValue(s, out var fit)) return fit;
        fit = ShapeTools.FromOutline(s.Points.Select(p => p.Position).ToList());
        if (fit is not null) s_shapes.AddOrUpdate(s, fit);
        return fit;
    }

    private float BindTolerance => BindPixels / _view.Scale;

    /// <summary>Shapes on the page near <paramref name="area"/>, for binding. Plain ink is never a target.</summary>
    private List<ShapeFit> NearbyShapes(RectF area, Stroke? except = null)
    {
        var list = new List<ShapeFit>();
        var near = area.Inflate(BindTolerance * 2);
        foreach (var s in Document.Strokes)
        {
            if (!s.IsShape || s == except || !s.Bounds.Intersects(near)) continue;
            if (ShapeOf(s) is { } f) list.Add(f);
            if (list.Count >= 200) break;
        }
        return list;
    }

    private static RectF AreaOf(ShapeFit f) => RectF.Bounds(f.Outline().ToArray());

    /// <summary>Grid and angle snapping, then binding to nearby shapes, which wins when it applies.</summary>
    private ShapeFit Settle(ShapeFit fit, Stroke? except = null, int? onlyHandle = null)
    {
        var area = AreaOf(fit);
        var (bound, hints) = ShapeBinder.Bind(fit, NearbyShapes(area, except), BindTolerance, onlyHandle, NearbyPorts(area));
        _hints = hints;
        return bound;
    }

    /// <summary>The pen held still: recognise, tidy, bind. The pen stays down, so the shape can still be sized.</summary>
    private void SnapHeldStroke()
    {
        if (_gesture != Gesture.Ink || _wet is null || _snapped is not null || _wet.Points.Count < 2) return;
        _snapCurve = null;
        if (TrySnapCurve()) return;
        var fit = ShapeRecognizer.Recognize(_wet.Points.ToList());
        if (fit is null) return;
        fit = ShapeRecognizer.Snap(fit, _settings, SnapToGrid, GridStep);
        _snapGrab = _wet.Points[^1].Position;
        _snapBase = fit;
        _snapSizing = false;
        _snapMoves = 0;
        _snapped = Settle(fit);
        _predicted = null;
        SettleSnapped();
        Diagnostics.Log($"Held still: snapped to {fit.Kind.ToString().ToLowerInvariant()}{(_hints.Count > 0 ? ", bound: " + string.Join(", ", _hints.Select(h => h.Kind)) : "")}");
        Render();
    }

    /// <summary>
    /// A stroke held still inside a graph snaps to the closest function family (line, quadratic, cubic,
    /// exponential, sine) in that graph's units. It isn't sized by moving the pen: the grade handle shapes it after.
    /// </summary>
    private bool TrySnapCurve()
    {
        var pts = _wet!.Points.Select(p => p.Position).ToList();
        var graph = Document.Strokes.Select(s => s.Smart).LastOrDefault(o => o is { Graph: not null } && Curves.Inside(o, pts));
        if (graph is null) return false;
        var (origin, unit) = Curves.Frame(graph);
        if (Curves.Fit(pts, origin, unit) is not { } spec) return false;
        _snapCurve = spec;
        _snapBase = null;
        _snapped = Curves.Geometry(spec);
        _predicted = null;
        _hints.Clear();
        SettleSnapped();
        Diagnostics.Log($"Held still on a graph: snapped to {spec.Family.ToString().ToLowerInvariant()}, {Curves.Equation(spec)}");
        Render();
        return true;
    }

    /// <summary>
    /// After the snap, moving the pen sizes the shape; it keeps snapping and binding as it goes. Only the very first
    /// 3 px are ignored (a trembling hand at the moment of the snap); once sizing starts every move counts.
    /// </summary>
    private void UpdateSnappedShape(Vector2 world)
    {
        if (_snapBase is null) return;
        if (!_snapSizing)
        {
            if (Vector2.Distance(world, _snapGrab) * _view.Scale < 3) return;
            _snapSizing = true;
        }
        _snapMoves++;
        if (_snapMoves <= 3) Diagnostics.Log($"Sizing snapped shape: move {_snapMoves}, {Vector2.Distance(world, _snapGrab) * _view.Scale:0} px from the grab point");
        var fit = ShapeTools.Resize(_snapBase, _snapGrab, world);
        if (fit.Kind is ShapeKind.Line or ShapeKind.Arrow)
        {
            var a = fit.Vertices[0];
            var b = SnapToGrid ? Snapping.ToGrid(world, _settings, GridStep) : Snapping.ToAngle(a, world);
            if (!SnapToGrid && Vector2.Distance(b, world) > 0.1f * Vector2.Distance(a, world)) b = world;
            if (Vector2.Distance(a, b) < 1) return;
            fit = fit with { Vertices = [a, b] };
        }
        else if (fit.Kind is ShapeKind.Rectangle or ShapeKind.Circle or ShapeKind.Ellipse)
        {
            fit = ShapeRecognizer.Snap(fit, _settings, SnapToGrid, GridStep);
        }
        _snapped = Settle(fit);
    }

    /// <summary>
    /// A small "V" drawn at the end of a line shape turns it into an arrow (shaft first, head second, like on paper).
    /// Returns true when it did, so the V isn't kept as a separate shape.
    /// </summary>
    private bool TryMergeArrowHead(ShapeFit v, Stroke freehand)
    {
        if (v.Kind != ShapeKind.Polyline || v.Vertices.Count != 3) return false;
        var apex = v.Vertices[1];
        float barbs = (Vector2.Distance(apex, v.Vertices[0]) + Vector2.Distance(apex, v.Vertices[2])) / 2;
        foreach (var s in Enumerable.Reverse(Document.Strokes))
        {
            if (ShapeOf(s) is not { Kind: ShapeKind.Line } line) continue;
            for (int end = 0; end < 2; end++)
            {
                var tip = line.Vertices[end];
                var tail = line.Vertices[1 - end];
                float shaft = Vector2.Distance(tip, tail);
                if (Vector2.Distance(tip, apex) > MathF.Max(BindTolerance * 1.5f, 0.12f * shaft) || barbs > 0.6f * shaft) continue;
                // Barbs must point back along the shaft, one each side.
                var dir = Vector2.Normalize(tip - tail);
                var b1 = v.Vertices[0] - apex; var b2 = v.Vertices[2] - apex;
                if (Vector2.Dot(Vector2.Normalize(b1), -dir) < 0.2f || Vector2.Dot(Vector2.Normalize(b2), -dir) < 0.2f) continue;
                if ((dir.X * b1.Y - dir.Y * b1.X) * (dir.X * b2.Y - dir.Y * b2.X) >= 0) continue;
                var arrow = new ShapeFit(ShapeKind.Arrow, [tail, tip]);
                var shape = BuildShape(s, arrow, keepWidth: true);
                Document.Remove(s);
                Document.Add(shape);
                Document.Commit(new ReplaceOp(new[] { s }, new[] { shape }));
                Diagnostics.Log("Arrow head added to a line");
                return true;
            }
        }
        return false;
    }

    // ------------------------------------------------------------------ drawing

    private static readonly Microsoft.Graphics.Canvas.Text.CanvasTextFormat HintText =
        new() { FontSize = 11, FontFamily = "Segoe UI", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };

    /// <summary>Markers for what the shape bound to, in page space, sized for the screen.</summary>
    private void DrawHints(CanvasDrawingSession ds)
    {
        float px = 1f / _view.Scale;
        foreach (var h in _hints)
        {
            switch (h.Kind)
            {
                case BindKind.Vertex:
                case BindKind.Midpoint:
                case BindKind.Center:
                case BindKind.Concentric:
                case BindKind.Port:
                    ds.FillCircle(h.At, 3.5f * px, Orange);
                    ds.DrawCircle(h.At, 7f * px, Orange, 1.2f * px);
                    break;
                default:
                    ds.DrawCircle(h.At, 5f * px, Orange, 1.4f * px);
                    break;
            }
            string? label = h.Kind switch
            {
                BindKind.Tangent => "tangent",
                BindKind.Perpendicular => "⊥",
                BindKind.Parallel => "∥",
                BindKind.Concentric => "concentric",
                BindKind.EqualRadius => "same r",
                BindKind.Midpoint => "midpoint",
                BindKind.Center => "centre",
                BindKind.Port => "connected",
                _ => null,
            };
            if (label is null) continue;
            var old = ds.Transform;
            var at = Vector2.Transform(h.At, old);
            ds.Transform = Matrix3x2.Identity;
            ds.DrawText(label, at.X + 9, at.Y - 18, Orange, HintText);
            ds.Transform = old;
        }
    }

    /// <summary>The size of the shape being drawn or edited, next to the pen, in screen space.</summary>
    private void DrawShapeLabel(CanvasDrawingSession ds)
    {
        var fit = _gesture == Gesture.Ink ? _snapped : _handleFit;
        if (fit is null || !Measure) return;
        var at = _view.ToScreen(_gesture == Gesture.Ink && _wet is not null && _lastPenScreen != default ? _view.ToWorld(_lastPenScreen) : AreaCentre(fit));
        DrawPill(ds, at + new Vector2(0, -42), Measurement.Label(fit, _settings.Pattern, _view.Scale));
    }

    private static Vector2 AreaCentre(ShapeFit f)
    {
        var b = AreaOf(f);
        return new Vector2(b.X + b.Width / 2, b.Y);
    }

    private void DrawShapeHandles(CanvasDrawingSession ds)
    {
        if (_selection.Count != 1) return;
        var fit = _handleFit ?? ShapeOf(_selection[0]);
        if (fit is null) return;
        float px = 1f / _view.Scale;
        // Saved constraints show only while the shape is selected: a small orange dot on each bound end.
        if (_handleFit is null && _selection[0].Smart is { Links.Count: > 0 } smart)
        {
            var ports = smart.Ports;
            foreach (var l in smart.Links)
                if (ports.TryGetValue(l.Port, out var at)) ds.FillCircle(at, 3.5f * px, Orange);
        }
        foreach (var p in HandlesOf(_selection[0], fit))
        {
            ds.FillCircle(p, 6f * px, PaperRenderer.Paper);
            ds.DrawCircle(p, 6f * px, Yellow, 1.6f * px);
        }
    }

    // ------------------------------------------------------------------ editing a finished shape

    /// <summary>A curve's handles are start, grade and end, not its Bezier points; a graph's are its origin and tips.</summary>
    private List<Vector2> HandlesOf(Stroke s, ShapeFit fit)
    {
        if (s.Smart?.Curve is not null && (_handleCurve ?? Curves.Reframe(s.Smart)) is { } c) return Curves.Handles(c);
        // Merged outlines and grouped parts move with the selection frame, not by their vertices.
        if (s.Smart?.Kind == SmartObject.MergedKind || (s.GroupId is not null && s.GroupId != _groupEdit)) return [];
        return ShapeTools.Handles(fit);
    }

    /// <summary>Pen down on a handle of the one selected shape: drag it to reshape.</summary>
    private bool TryBeginHandle(Vector2 screen)
    {
        if (_selection.Count != 1 || ShapeOf(_selection[0]) is not { } fit) return false;
        var handles = HandlesOf(_selection[0], fit);
        for (int i = 0; i < handles.Count; i++)
        {
            if (Vector2.Distance(_view.ToScreen(handles[i]), screen) >= HandleHit) continue;
            _handleIndex = i;
            _handleBase = fit;
            _handleFit = fit;
            _handleStroke = _selection[0];
            _handleCurve = _handleCurveBase = _handleStroke.Smart?.Curve is not null ? Curves.Reframe(_handleStroke.Smart) : null;
            _selMode = SelectMode.Handle;
            _selMatrix = Matrix3x2.Identity;
            _gesture = Gesture.MoveSelection;
            Diagnostics.Gesture = "Editing a shape";
            HideSelectionForMove();
            Render();
            return true;
        }
        return false;
    }

    private void ContinueHandle(Vector2 world)
    {
        if (_handleBase is null) return;
        var to = SnapToGrid ? Snapping.ToGrid(world, _settings, GridStep) : world;
        if (_handleCurveBase is not null)
        {
            _handleCurve = Curves.MoveHandle(_handleCurveBase, _handleIndex, world);
            _handleFit = Curves.Geometry(_handleCurve);
            return;
        }
        if (_handleStroke?.Smart?.Graph is not null)
        {
            // Graph arms slide along their own axis; no binding, no settling.
            _handleFit = Graphs.MoveHandle(_handleBase, _handleIndex, to);
            return;
        }
        var fit = ShapeTools.MoveHandle(_handleBase, _handleIndex, to);
        int? only = fit.Kind switch
        {
            ShapeKind.Circle or ShapeKind.Ellipse or ShapeKind.Arc => _handleIndex,
            ShapeKind.Rectangle => null, // rigid: the whole edited rectangle may slide onto a target
            _ => _handleIndex,
        };
        _handleFit = fit.Kind == ShapeKind.Rectangle ? fit : Settle(fit, _handleStroke, only);
        if (fit.Kind == ShapeKind.Rectangle) _hints.Clear();
        // Locked values (properties panel) stay put while the rest of the shape follows the handle.
        if (_handleStroke?.Smart is { Locks.Count: > 0 } locked)
            _handleFit = ShapeProperties.Enforce(_handleFit, _handleBase, locked.Locks.ToList());
    }

    private void EndHandle()
    {
        var old = _handleStroke;
        var fit = _handleFit;
        var curve = _handleCurve;
        _handleCurve = _handleCurveBase = null;
        _handleStroke = null;
        _handleFit = null;
        _handleBase = null;
        _handleIndex = -1;
        _hints.Clear();
        ShowHidden();
        if (old is null || fit is null || fit == ShapeOf(old)) return;
        var shape = curve is not null && old.Smart is { } co
            ? Stroke.ForSmart(co with { Curve = curve, Geometry = fit, Kind = Curves.KindFor(curve.Family) }, old.Color, old.Width, old.IsHighlighter)
            : BuildShape(old, fit, keepWidth: true);
        var removed = new List<Stroke> { old };
        var added = new List<Stroke> { shape };
        // Lines bound to this shape follow it, in the same undo step.
        var fix = SolveConstraints(added);
        if (fix.Remove(shape, out var adjusted)) added[0] = shape = adjusted;
        shape.GroupId = old.GroupId;
        foreach (var (o, n) in fix) { removed.Add(o); added.Add(n); }
        Document.Remove(removed);
        Document.Add(added);
        Document.Commit(new ReplaceOp(removed, added));
        if (fix.Count > 0) Diagnostics.Log($"Edited shape moved {fix.Count} connected shape(s)");
        Select(new[] { shape });
    }

    // ------------------------------------------------------------------ constraints (saved bindings)

    /// <summary>Smart shapes near an area (with ids, so constraints can name them).</summary>
    private List<SmartObject> NearbySmart(RectF area, Stroke? except = null)
    {
        var near = area.Inflate(BindTolerance * 2);
        var list = new List<SmartObject>();
        foreach (var s in Document.Strokes)
            if (s != except && s.Smart is { } o && s.Bounds.Intersects(near)) list.Add(o);
        return list;
    }

    /// <summary>A newly snapped shape remembers what it bound to: its ends on other shapes' ports and edges.</summary>
    private void AttachConstraints(Stroke shape)
    {
        if (shape.Smart is not { } so) return;
        var links = Constraints.Detect(so, NearbySmart(shape.Bounds, shape), MathF.Max(0.5f, 1f / _view.Scale));
        if (links.Count == 0) return;
        shape.Smart = so with { Links = links };
        Diagnostics.Log($"Shape bound: {string.Join(", ", links.Select(l => $"{l.Port} {l.Kind.ToString().ToLowerInvariant()}"))}");
    }

    /// <summary>
    /// After <paramref name="edited"/> (new versions, not yet on the page) changed, the replacements that keep every
    /// constraint true: connected strokes on the page whose ends follow, and edited ones nudged back onto a neighbour.
    /// Keys are the strokes to replace (on the page, or in <paramref name="edited"/>).
    /// </summary>
    private Dictionary<Stroke, Stroke> SolveConstraints(IReadOnlyList<Stroke> edited)
    {
        var result = new Dictionary<Stroke, Stroke>();
        var editedIds = edited.Where(s => s.Smart is not null).Select(s => s.Smart!.Id).ToHashSet();
        if (editedIds.Count == 0) return result;
        var byId = new Dictionary<Guid, Stroke>();
        foreach (var s in Document.Strokes) if (s.Smart is { } o) byId[o.Id] = s;
        foreach (var s in edited) if (s.Smart is { } o) byId[o.Id] = s;
        var objects = byId.Values.Select(s => s.Smart!).ToList();
        if (!objects.Any(o => o.Links.Count > 0)) return result;
        var solved = Constraints.Solve(objects, editedIds, Constraints.ReleaseDistance / _view.Scale);
        foreach (var (id, o) in solved.Changed) result[byId[id]] = byId[id].WithSmart(o);
        return result;
    }

    private void DrawHandlePreview(CanvasDrawingSession ds)
    {
        if (_handleFit is null || _handleStroke is null) return;
        var color = _handleStroke.Color.ToColor();
        if (_handleStroke.Smart?.Graph is { } spec)
        {
            InkRenderer.DrawGraph(ds, Graphs.Build(_handleFit, spec, _handleStroke.Width), (_handleStroke.Color | 0xFF000000).ToColor(), _handleStroke.Width);
            return;
        }
        if (_handleStroke.IsHighlighter)
            using (ds.CreateLayer(InkRenderer.HighlighterOpacity))
                InkRenderer.DrawShape(ds, _handleFit, color, _handleStroke.Width);
        else
            InkRenderer.DrawShape(ds, _handleFit, color, _handleStroke.Width);
        DrawHints(ds);
    }

    // ------------------------------------------------------------------ selecting and properties

    /// <summary>A tap with the lasso selects what is under it, so a shape can be picked without circling it.</summary>
    private bool TapSelect(Vector2 world)
    {
        float r = 8 / _view.Scale;
        foreach (var s in Enumerable.Reverse(Document.Strokes))
        {
            bool hit = s.IsBlock ? InkGeometry.HitBlock(s, world, r) : InkGeometry.HitStroke(s, world, r);
            if (!hit) continue;
            Select(new[] { s });
            return true;
        }
        return false;
    }

    /// <summary>Line thickness of the selected ink and shapes (in page DIPs, before pressure).</summary>
    public void RewidthSelection(float width)
    {
        var old = _selection.Where(s => !s.IsBlock && MathF.Abs(s.Width - width) > 0.01f).ToList();
        if (old.Count == 0) return;
        var replaced = old.Select(s =>
        {
            var copy = new Stroke(s.Color, width, s.IsHighlighter, s.IsShape) { Smart = s.Smart, GroupId = s.GroupId };
            copy.AddRange(s.Points);
            return copy;
        }).ToList();
        Document.Remove(old);
        Document.Add(replaced);
        Document.Commit(new ReplaceOp(old, replaced));
        var keep = _selection.Except(old).Concat(replaced).ToList();
        Select(keep);
    }

    public float? SelectionWidth => _selection.FirstOrDefault(s => !s.IsBlock)?.Width;
}
