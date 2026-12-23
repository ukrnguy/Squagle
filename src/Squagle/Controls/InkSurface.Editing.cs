using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.UI.Xaml.Input;
using Squagle.Ink;
using Squagle.Pages;
using Squagle.Precision;
using Squagle.Rendering;
using Windows.Foundation;
using Windows.UI;

namespace Squagle.Controls;

public enum RulerKind { None, Ruler, Protractor }

/// <summary>
/// M2 editing and precision: lasso move, resize and rotate with alignment guides; copy, paste, duplicate,
/// recolour; hold-to-snap shapes with grid and angle snap; the pixel eraser; the ruler and protractor.
/// </summary>
public sealed partial class InkSurface
{
    private static readonly Color Yellow = Color.FromArgb(255, 0xE0, 0xA8, 0x2E);
    private static readonly Color RulerBody = Color.FromArgb(0xE6, 0x21, 0x1F, 0x1D);
    private static readonly Color RulerEdge = Color.FromArgb(255, 0x9C, 0x98, 0x90);
    private static readonly Color RulerTick = Color.FromArgb(255, 0xB8, 0xB4, 0xAD);
    private static readonly CanvasTextFormat SmallText = new() { FontSize = 11, FontFamily = "Segoe UI" };
    private static readonly CanvasTextFormat LabelText = new() { FontSize = 13, FontFamily = "Segoe UI", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };

    private const float HandleHit = 18;   // screen DIPs
    private const float RotateHandleGap = 28;

    // ------------------------------------------------------------------ selection

    private enum SelectMode { Move, Scale, Rotate, Handle }
    private SelectMode _selMode;
    private Matrix3x2 _selMatrix = Matrix3x2.Identity;
    private Vector2 _selStart, _selAnchor, _selCenter;
    private RectF _selBounds;
    private List<Guide> _guides = new();
    private List<RectF> _guideCandidates = new();
    private float _selAngle = float.NaN;

    /// <summary>The selection appeared, moved or went away. The window places the selection bar from it.</summary>
    public event Action? SelectionChanged;

    /// <summary>Screen bounding box of the selection, or null when nothing is selected.</summary>
    public Rect? SelectionScreenBounds
    {
        get
        {
            if (_selection.Count == 0) return null;
            var b = InkDocument.Union(_selection);
            if (b.IsEmpty) return null;
            var m = (_gesture == Gesture.MoveSelection ? _selMatrix : Matrix3x2.Identity) * _view.WorldToScreen;
            var r = b.Transform(m);
            return new Rect(r.X, r.Y, r.Width, r.Height);
        }
    }

    public int SelectionCount => _selection.Count;

    private void Select(IEnumerable<Stroke> strokes)
    {
        if (_selection.Count == 0) _dims = _motion.Start();
        _selection = strokes.ToList();
        // Editing inside a group (tap a part of a selected group): parts of that group select on their own.
        if (_groupEdit is { } inside && !(_selection.Count > 0 && _selection.All(x => x.GroupId == inside))) _groupEdit = null;
        // A group selects as a whole: touching one part selects every part.
        var groups = _selection.Where(x => x.GroupId is not null && x.GroupId != _groupEdit).Select(x => x.GroupId).ToHashSet();
        if (groups.Count > 0)
        {
            var have = new HashSet<Stroke>(_selection);
            _selection.AddRange(Document.Strokes.Where(x => x.GroupId is not null && groups.Contains(x.GroupId) && !have.Contains(x)));
        }
        _selectionSet = new HashSet<Stroke>(_selection);
        Render();
        SelectionChanged?.Invoke();
    }

    public void SelectAll()
    {
        Select(Document.Strokes);
        Diagnostics.Log($"Selected all {_selection.Count} strokes");
    }

    private RectF SelectionFrame(float pad) => InkDocument.Union(_selection).Inflate(pad / _view.Scale);

    private Vector2[] FrameCorners(RectF b) =>
        [new(b.X, b.Y), new(b.Right, b.Y), new(b.Right, b.Bottom), new(b.X, b.Bottom)];

    private Vector2 RotateHandle(RectF b) => new(b.X + b.Width / 2, b.Y - RotateHandleGap / _view.Scale);

    /// <summary>Pen down on a selection: a corner resizes, the round handle rotates, inside moves.</summary>
    private bool TryBeginSelectionGesture(Vector2 screen, Vector2 world, InkTool tool)
    {
        if (_selection.Count == 0 || tool == InkTool.Eraser) return false;
        if (TryBeginHandle(screen)) return true;
        var b = SelectionFrame(4);
        if (b.IsEmpty) return false;
        var corners = FrameCorners(b);

        SelectMode? mode = null;
        if (Vector2.Distance(_view.ToScreen(RotateHandle(b)), screen) < HandleHit)
        {
            mode = SelectMode.Rotate;
            _selCenter = new Vector2(b.X + b.Width / 2, b.Y + b.Height / 2);
        }
        else
        {
            for (int i = 0; i < 4; i++)
            {
                if (Vector2.Distance(_view.ToScreen(corners[i]), screen) < HandleHit)
                {
                    mode = SelectMode.Scale;
                    _selAnchor = corners[(i + 2) % 4];
                    break;
                }
            }
        }
        if (mode is null && b.Inflate(8 / _view.Scale).Contains(world)) mode = SelectMode.Move;
        if (mode is null) return false;

        _selMode = mode.Value;
        _selStart = world;
        _selBounds = InkDocument.Union(_selection);
        _selMatrix = Matrix3x2.Identity;
        _selAngle = float.NaN;
        _guides.Clear();
        if (_selMode == SelectMode.Move) CollectGuideCandidates();
        _gesture = Gesture.MoveSelection;
        Diagnostics.Gesture = _selMode switch { SelectMode.Scale => "Resizing selection", SelectMode.Rotate => "Rotating selection", _ => "Moving selection" };
        HideSelectionForMove();
        Render();
        return true;
    }

    private void CollectGuideCandidates()
    {
        _guideCandidates.Clear();
        float w = (float)ActualWidth, h = (float)ActualHeight;
        var visible = new RectF(0, 0, w, h).Transform(_view.ScreenToWorld);
        foreach (var s in Document.Strokes)
        {
            if (_selectionSet.Contains(s)) continue;
            var b = s.Bounds;
            if (b.Intersects(visible)) _guideCandidates.Add(b);
            if (_guideCandidates.Count >= 400) break;
        }
        if (_settings.Layout == PageLayout.Pages)
        {
            var (first, last) = PageGeometry.PagesIn(_settings.Size, visible, PageCount);
            for (int i = first; i <= last; i++) _guideCandidates.Add(PageGeometry.PageRect(_settings.Size, i));
        }
    }

    private void ContinueSelectionGesture(Vector2 world)
    {
        switch (_selMode)
        {
            case SelectMode.Handle:
                ContinueHandle(world);
                break;
            case SelectMode.Move:
            {
                var delta = world - _selStart;
                var (nudge, guides) = AlignmentGuides.Find(_selBounds.Offset(delta.X, delta.Y), _guideCandidates, 6 / _view.Scale);
                _guides = guides;
                _selMatrix = Matrix3x2.CreateTranslation(delta + nudge);
                break;
            }
            case SelectMode.Scale:
            {
                var v0 = _selStart - _selAnchor;
                var v = world - _selAnchor;
                float s = v0.LengthSquared() < 1e-4f ? 1 : Math.Clamp(Vector2.Dot(v, v0) / v0.LengthSquared(), 0.05f, 20f);
                _selMatrix = Matrix3x2.CreateScale(s, _selAnchor);
                break;
            }
            case SelectMode.Rotate:
            {
                var a0 = _selStart - _selCenter;
                var a1 = world - _selCenter;
                float angle = MathF.Atan2(a1.Y, a1.X) - MathF.Atan2(a0.Y, a0.X);
                angle = ViewState.NormalizeAngle(angle);
                // Lands exactly on 15 degree steps when close.
                float step = Snapping.AngleStep;
                float nearest = MathF.Round(angle / step) * step;
                if (Ortho || MathF.Abs(angle - nearest) < 3 * MathF.PI / 180) angle = nearest;
                _selAngle = angle;
                _selMatrix = Matrix3x2.CreateRotation(angle, _selCenter);
                break;
            }
        }
        SelectionChanged?.Invoke();
    }

    private void EndSelectionGesture()
    {
        if (_selMode == SelectMode.Handle)
        {
            EndHandle();
            _selMode = SelectMode.Move;
            SelectionChanged?.Invoke();
            return;
        }
        var m = _selMatrix;
        _selMatrix = Matrix3x2.Identity;
        _guides.Clear();
        _selAngle = float.NaN;
        ShowHidden();
        if (m.IsIdentity && _selMode == SelectMode.Move && TryEnterGroup(_selStart)) return;
        if (!m.IsIdentity)
        {
            var moved = _selection.ToList();
            var follow = FollowConnectors(moved, m);
            List<Stroke>? copies = null;
            Dictionary<Stroke, Stroke>? fix = null;
            if (moved.Any(s => s.Smart is not null))
            {
                copies = moved.Select(x => x.TransformedCopy(m)).ToList();
                fix = SolveConstraints(copies);
                if (fix.Count == 0) fix = null;
            }
            if (follow is not null || fix is not null)
            {
                // Symbols or shapes with lines bound to them: move all of it in one step, so one undo puts it back.
                copies ??= moved.Select(x => x.TransformedCopy(m)).ToList();
                var old = moved.ToList();
                var added = copies.Select(c => fix is not null && fix.Remove(c, out var adjusted) ? adjusted : c).ToList();
                var selected = added.ToList();
                if (follow is { } f) { old.AddRange(f.Old); added.AddRange(f.New); }
                if (fix is not null)
                    foreach (var (o, n) in fix)
                        if (!old.Contains(o)) { old.Add(o); added.Add(n); }
                Document.Remove(old);
                Document.Add(added);
                Document.Commit(new ReplaceOp(old, added));
                Select(selected);
            }
            else
            {
                Document.Transform(moved, m);
                Document.Commit(new TransformOp(moved, m));
            }
        }
        SelectionChanged?.Invoke();
    }

    private void DrawSelection(CanvasDrawingSession ds)
    {
        if (_selection.Count == 0) return;
        float px = 1f / _view.Scale;
        bool transforming = _gesture == Gesture.MoveSelection;
        var m = transforming ? _selMatrix : Matrix3x2.Identity;

        if (transforming && _selMode == SelectMode.Handle)
        {
            DrawHandlePreview(ds);
            DrawShapeHandles(ds);
            return;
        }
        if (transforming)
        {
            var old = ds.Transform;
            ds.Transform = m * _view.WorldToScreen;
            foreach (var s in _selection) ds.DrawImage(InkRenderer.GetCache(_device, s));
            ds.Transform = old;
        }

        var frame = (transforming ? _selBounds : InkDocument.Union(_selection)).Inflate(4 * px);
        var c = FrameCorners(frame).Select(p => Vector2.Transform(p, m)).ToArray();
        for (int i = 0; i < 4; i++) ds.DrawLine(c[i], c[(i + 1) % 4], Orange, 1.2f * px, Dashed);

        float hs = 9 * px;
        foreach (var p in c)
        {
            // v2: solid orange square grips.
            ds.FillRectangle(p.X - hs / 2, p.Y - hs / 2, hs, hs, Orange);
        }
        var top = Vector2.Transform(new Vector2(frame.X + frame.Width / 2, frame.Y), m);
        var handle = Vector2.Transform(RotateHandle(frame), m);
        ds.DrawLine(top, handle, Orange, px);
        ds.FillCircle(handle, 5.5f * px, PaperRenderer.Paper);
        ds.DrawCircle(handle, 5.5f * px, Orange, 1.2f * px);

        foreach (var g in _guides)
        {
            if (g.Vertical) ds.DrawLine(g.At, g.Start, g.At, g.End, Yellow, px, Dashed);
            else ds.DrawLine(g.Start, g.At, g.End, g.At, Yellow, px, Dashed);
        }
        if (!transforming) DrawShapeHandles(ds);
        if (!transforming) DrawMergeTrace(ds);
    }

    /// <summary>Angle while rotating a selection, drawn in screen space.</summary>
    private void DrawSelectionLabel(CanvasDrawingSession ds)
    {
        DrawShapeLabel(ds);
        if (float.IsNaN(_selAngle) || _gesture != Gesture.MoveSelection) return;
        var at = _view.ToScreen(_selCenter);
        float deg = -_selAngle * 180 / MathF.PI;
        DrawPill(ds, at, $"{deg:0}°");
    }

    private static void DrawPill(CanvasDrawingSession ds, Vector2 at, string text)
    {
        using var layout = new CanvasTextLayout(ds, text, LabelText, 200, 30);
        var b = layout.LayoutBounds;
        float w = (float)b.Width + 16, h = (float)b.Height + 8;
        ds.FillRoundedRectangle(at.X - w / 2, at.Y - h / 2, w, h, 6, 6, Color.FromArgb(0xF0, 0x21, 0x1F, 0x1D));
        ds.DrawRoundedRectangle(at.X - w / 2, at.Y - h / 2, w, h, 6, 6, Color.FromArgb(255, 0x2C, 0x2A, 0x27), 1);
        ds.DrawTextLayout(layout, at.X - (float)b.Width / 2, at.Y - (float)b.Height / 2, Color.FromArgb(255, 0xE8, 0xE6, 0xE1));
    }

    // ------------------------------------------------------------------ clipboard and selection commands

    private static List<Stroke> s_clipboard = new();

    public bool CanPaste => s_clipboard.Count > 0;

    public void CopySelection()
    {
        if (_selection.Count == 0) return;
        s_clipboard = _selection.Select(s => s.Clone()).ToList();
        PublishClipboard(s_clipboard);
        Diagnostics.Log($"Copied {s_clipboard.Count} item(s)");
    }

    public void CutSelection()
    {
        CopySelection();
        DeleteSelection();
    }

    /// <summary>Pastes beside the original when it is on screen, otherwise in the middle of the view.</summary>
    public void Paste()
    {
        if (s_clipboard.Count == 0) return;
        var b = InkDocument.Union(s_clipboard);
        float w = (float)ActualWidth, h = (float)ActualHeight;
        var visible = new RectF(0, 0, w, h).Transform(_view.ScreenToWorld);
        Vector2 offset;
        if (b.Intersects(visible)) offset = new Vector2(24, 24) / _view.Scale;
        else
        {
            var centre = _view.ToWorld(new Vector2(w / 2, h / 2));
            offset = centre - new Vector2(b.X + b.Width / 2, b.Y + b.Height / 2);
        }
        var placed = PlaceCopies(s_clipboard, offset);
        s_clipboard = placed.Select(x => x.Clone()).ToList(); // the next paste steps on from here
    }

    public void DuplicateSelection()
    {
        if (_selection.Count == 0) return;
        PlaceCopies(_selection, new Vector2(24, 24) / _view.Scale);
    }

    private List<Stroke> PlaceCopies(IReadOnlyList<Stroke> source, Vector2 offset)
    {
        // Copies of a group form a new group of their own.
        var regroup = source.Where(s => s.GroupId is not null).Select(s => s.GroupId!.Value).Distinct().ToDictionary(g => g, _ => Guid.NewGuid());
        var placed = source.Select(s =>
        {
            var c = new Stroke(Guid.NewGuid(), 0, s.Color, s.Width, s.IsHighlighter, s.IsShape, s.Block)
            {
                GroupId = s.GroupId is { } g ? regroup[g] : null,
            };
            c.AddRange(s.Points.Select(p => p with { X = p.X + offset.X, Y = p.Y + offset.Y }));
            c.Smart = s.Smart?.Copy().Transformed(Matrix3x2.CreateTranslation(offset));
            return c;
        }).ToList();
        Document.Add(placed);
        Document.Commit(new AddOp(placed));
        Select(placed);
        Diagnostics.Log($"Placed {placed.Count} stroke(s)");
        return placed;
    }

    public void RecolorSelection(uint color)
    {
        // Pictures keep their own colours.
        var strokes = _selection.Where(s => s.Block is not ImageContent).ToList();
        if (strokes.Count == 0) return;
        var old = strokes.Select(s => s.Color).ToList();
        Document.Recolor(strokes, strokes.Select(_ => color).ToList());
        Document.Commit(new RecolorOp(strokes, color, old));
        Render();
    }

    // ------------------------------------------------------------------ hold to snap

    /// <summary>Hold the pen still at the end of a stroke to turn it into a clean shape.</summary>
    public bool ShapeSnapping { get; set; } = true;

    /// <summary>Snapped shapes put their corners and ends on the grid crossings.</summary>
    public bool SnapToGrid { get; set; } = true;

    private ShapeFit? _snapped;

    /// <summary>
    /// A shape stroke with exact geometry (a smart object). Replacing an existing shape keeps its object id and
    /// constraints; a shape saved before v0.13 becomes a smart object here, the first time it is edited.
    /// </summary>
    private Stroke BuildShape(Stroke freehand, ShapeFit fit, bool keepWidth = false)
    {
        float pressure = freehand.Points.Average(p => p.Pressure);
        float width = keepWidth || freehand.IsHighlighter ? freehand.Width : Stroke.WidthFor(freehand.Width, false, pressure);
        var smart = freehand.Smart?.WithGeometry(fit) ?? Squagle.Objects.SmartObject.For(fit);
        return Stroke.ForSmart(smart, freehand.Color, width, freehand.IsHighlighter);
    }

    private void DrawSnappedPreview(CanvasDrawingSession ds)
    {
        if (_snapped is null || _wet is null) return;
        var rest = ds.Transform;
        ds.Transform = SettleTransform() * rest;
        float pressure = _wet.Points.Average(p => p.Pressure);
        float width = _wet.IsHighlighter ? _wet.Width : Stroke.WidthFor(_wet.Width, false, pressure);
        var color = _wet.Color.ToColor();
        if (_wet.IsHighlighter)
        {
            using (ds.CreateLayer(InkRenderer.HighlighterOpacity))
                InkRenderer.DrawShape(ds, _snapped, color, width);
        }
        else
        {
            InkRenderer.DrawShape(ds, _snapped, color, width);
        }
        ds.Transform = rest;
        DrawHints(ds);
    }

    // ------------------------------------------------------------------ pixel eraser

    /// <summary>Erase only what the eraser touches, cutting strokes, instead of whole strokes.</summary>
    public bool PixelEraser { get; set; }

    /// <summary>Eraser radius in screen DIPs.</summary>
    public float EraserSize { get; set; } = 10f;

    private readonly List<Stroke> _eraseRemoved = new();
    private readonly List<Stroke> _eraseAdded = new();
    private Vector2? _lastErase;

    private void BeginErase(Vector2 world)
    {
        _erased.Clear();
        _eraseRemoved.Clear();
        _eraseAdded.Clear();
        _lastErase = null;
        EraseAt(world);
    }

    private void EraseAt(Vector2 world)
    {
        float r = EraserSize / _view.Scale;
        var from = _lastErase ?? world;
        _lastErase = world;

        if (!PixelEraser)
        {
            List<Stroke>? hits = null;
            for (int i = Document.Strokes.Count - 1; i >= 0; i--)
            {
                var s = Document.Strokes[i];
                // The eraser leaves text, formulas and pictures alone: select them and press Delete instead.
                if (s.IsBlock) continue;
                if (HitsSegment(s, from, world, r)) (hits ??= new()).Add(s);
            }
            if (hits is null) return;
            _erased.AddRange(hits);
            Document.Remove(hits);
            return;
        }

        var removed = new List<Stroke>();
        var added = new List<Stroke>();
        foreach (var s in Document.Strokes)
        {
            if (s.IsBlock) continue;
            var pieces = Precision.PixelEraser.Cut(s, from, world, r);
            if (pieces is null) continue;
            removed.Add(s);
            foreach (var piece in pieces)
            {
                // Pieces keep the original's place in the stacking order.
                var p = new Stroke(Guid.NewGuid(), s.Seq, s.Color, s.Width, s.IsHighlighter, s.IsShape) { GroupId = s.GroupId };
                p.AddRange(piece);
                added.Add(p);
            }
        }
        if (removed.Count == 0) return;
        Document.Remove(removed);
        Document.Add(added);
        foreach (var s in removed)
            if (!_eraseAdded.Remove(s)) _eraseRemoved.Add(s); // a piece cut again in the same sweep was never really there
        _eraseAdded.AddRange(added);
    }

    private static bool HitsSegment(Stroke s, Vector2 a, Vector2 b, float r)
    {
        if (Vector2.DistanceSquared(a, b) < 1e-4f) return InkGeometry.HitStroke(s, b, r);
        float len = Vector2.Distance(a, b);
        int steps = Math.Max(1, (int)(len / Math.Max(r, 0.5f)));
        for (int i = 0; i <= steps; i++)
            if (InkGeometry.HitStroke(s, Vector2.Lerp(a, b, i / (float)steps), r)) return true;
        return false;
    }

    private void EndErase()
    {
        if (PixelEraser)
        {
            if (_eraseRemoved.Count > 0 || _eraseAdded.Count > 0)
                Document.Commit(new ReplaceOp(_eraseRemoved.ToList(), _eraseAdded.ToList()));
        }
        else if (_erased.Count > 0)
        {
            Document.Commit(new EraseOp(_erased.ToList()));
        }
        _erased.Clear();
        _eraseRemoved.Clear();
        _eraseAdded.Clear();
        _lastErase = null;
    }

    // ------------------------------------------------------------------ ruler and protractor

    private const float RulerLength = 640, RulerThickness = 64, ProtractorRadius = 180, EdgeReach = 26;

    private RulerKind _ruler;
    private Vector2 _rulerCenter;
    private float _rulerAngle;
    private readonly Dictionary<uint, Vector2> _rulerTouches = new();
    private Vector2 _rulerGrabCentroid;
    private float _rulerGrabAngle;

    private enum Constraint { None, Edge, Arc }
    private Constraint _constraint;
    private Vector2 _edgeA, _edgeB, _constraintStart;

    /// <summary>Ruler or protractor on screen. Pen strokes started along an edge follow it exactly.</summary>
    public RulerKind Ruler
    {
        get => _ruler;
        set
        {
            if (_ruler == RulerKind.None && value != RulerKind.None)
            {
                _rulerCenter = new Vector2((float)ActualWidth / 2, (float)ActualHeight / 2);
                _rulerAngle = 0;
            }
            _ruler = value;
            _rulerTouches.Clear();
            Render();
        }
    }

    private Vector2 RulerAxis => new(MathF.Cos(_rulerAngle), MathF.Sin(_rulerAngle));
    private Vector2 RulerNormal => new(-MathF.Sin(_rulerAngle), MathF.Cos(_rulerAngle));

    /// <summary>Position in the ruler's own frame: x along it, y across it (positive is "down" in its frame).</summary>
    private Vector2 RulerLocal(Vector2 screen)
    {
        var d = screen - _rulerCenter;
        return new Vector2(Vector2.Dot(d, RulerAxis), Vector2.Dot(d, RulerNormal));
    }

    private bool HitsRuler(Vector2 screen)
    {
        var l = RulerLocal(screen);
        return _ruler switch
        {
            RulerKind.Ruler => MathF.Abs(l.X) <= RulerLength / 2 && MathF.Abs(l.Y) <= RulerThickness / 2,
            RulerKind.Protractor => l.Y <= 0 && l.Length() <= ProtractorRadius,
            _ => false,
        };
    }

    /// <summary>Fingers on the ruler move and turn it, even while the pen is near, so you can hold it while drawing.</summary>
    private bool TryRulerTouchPressed(PointerRoutedEventArgs e, Vector2 pos, Windows.Foundation.Rect contact)
    {
        if (_ruler == RulerKind.None || (!HitsRuler(pos) && _rulerTouches.Count == 0)) return false;
        if (contact.Width > 70 || contact.Height > 70) return false;
        if (!HitsRuler(pos) && _rulerTouches.Count >= 2) return false;
        CapturePointer(e.Pointer);
        _rulerTouches[e.Pointer.PointerId] = pos;
        ResetRulerGrab();
        return true;
    }

    private void ResetRulerGrab()
    {
        if (_rulerTouches.Count == 0) return;
        var pts = _rulerTouches.Values.ToList();
        _rulerGrabCentroid = pts.Aggregate(Vector2.Zero, (a, b) => a + b) / pts.Count;
        _rulerGrabAngle = pts.Count >= 2 ? MathF.Atan2(pts[1].Y - pts[0].Y, pts[1].X - pts[0].X) : 0;
    }

    private bool RulerTouchMoved(uint id, Vector2 pos)
    {
        if (!_rulerTouches.ContainsKey(id)) return false;
        _rulerTouches[id] = pos;
        var pts = _rulerTouches.Values.ToList();
        var centroid = pts.Aggregate(Vector2.Zero, (a, b) => a + b) / pts.Count;
        _rulerCenter += centroid - _rulerGrabCentroid;
        if (pts.Count >= 2)
        {
            float angle = MathF.Atan2(pts[1].Y - pts[0].Y, pts[1].X - pts[0].X);
            float turn = ViewState.NormalizeAngle(angle - _rulerGrabAngle);
            _rulerCenter = centroid + Vector2.Transform(_rulerCenter - centroid, Matrix3x2.CreateRotation(turn));
            _rulerRawAngle = ViewState.NormalizeAngle((float.IsNaN(_rulerRawAngle) ? _rulerAngle : _rulerRawAngle) + turn);
            // Clicks onto whole 15 degree steps when close, measured against the page.
            float pageAngle = _rulerRawAngle - _view.Rotation;
            float nearest = MathF.Round(pageAngle / Snapping.AngleStep) * Snapping.AngleStep;
            _rulerAngle = MathF.Abs(pageAngle - nearest) < 2.5f * MathF.PI / 180 ? nearest + _view.Rotation : _rulerRawAngle;
            _rulerGrabAngle = angle;
        }
        _rulerGrabCentroid = centroid;
        Render();
        return true;
    }

    private float _rulerRawAngle = float.NaN;

    private bool RulerTouchReleased(uint id)
    {
        if (!_rulerTouches.Remove(id)) return false;
        _rulerRawAngle = float.NaN;
        ResetRulerGrab();
        return true;
    }

    /// <summary>Pen down near a ruler edge or the protractor's arc: the stroke follows it.</summary>
    private void PickConstraint(Vector2 screen)
    {
        _constraint = Constraint.None;
        if (_ruler == RulerKind.None) return;
        var l = RulerLocal(screen);
        var axis = RulerAxis;
        var n = RulerNormal;
        if (_ruler == RulerKind.Ruler)
        {
            if (MathF.Abs(l.X) > RulerLength / 2 + 20) return;
            foreach (float side in new[] { -1f, 1f })
            {
                float edge = side * RulerThickness / 2;
                if (MathF.Abs(l.Y - edge) < EdgeReach && side * l.Y > side * edge - EdgeReach && side * l.Y >= 0)
                {
                    var origin = _rulerCenter + n * edge;
                    _edgeA = origin - axis * RulerLength;
                    _edgeB = origin + axis * RulerLength;
                    _constraint = Constraint.Edge;
                    break;
                }
            }
        }
        else
        {
            float r = l.Length();
            if (l.Y <= 6 && MathF.Abs(r - ProtractorRadius) < EdgeReach) _constraint = Constraint.Arc;
            else if (MathF.Abs(l.Y) < EdgeReach && l.Y >= -2 && MathF.Abs(l.X) <= ProtractorRadius + 20)
            {
                _edgeA = _rulerCenter - axis * ProtractorRadius * 2;
                _edgeB = _rulerCenter + axis * ProtractorRadius * 2;
                _constraint = Constraint.Edge;
            }
        }
        if (_constraint != Constraint.None)
        {
            _constraintStart = Constrain(screen);
            Diagnostics.Log(_constraint == Constraint.Edge ? "Drawing along the ruler edge" : "Drawing along the protractor arc");
        }
    }

    private Vector2 Constrain(Vector2 screen)
    {
        switch (_constraint)
        {
            case Constraint.Edge:
            {
                var ab = _edgeB - _edgeA;
                float t = Vector2.Dot(screen - _edgeA, ab) / ab.LengthSquared();
                return _edgeA + ab * t;
            }
            case Constraint.Arc:
            {
                var d = screen - _rulerCenter;
                if (d.LengthSquared() < 1) return screen;
                return _rulerCenter + Vector2.Normalize(d) * ProtractorRadius;
            }
            default:
                return screen;
        }
    }

    private void DrawRuler(CanvasDrawingSession ds)
    {
        if (_ruler == RulerKind.None) return;
        var axis = RulerAxis;
        var n = RulerNormal;
        float mm = PageGeometry.DipsPerMm * _view.Scale; // screen DIPs per millimetre on the page
        var old = ds.Transform;
        ds.Transform = Matrix3x2.CreateRotation(_rulerAngle) * Matrix3x2.CreateTranslation(_rulerCenter);

        if (_ruler == RulerKind.Ruler)
        {
            float half = RulerLength / 2, t = RulerThickness / 2;
            ds.FillRoundedRectangle(-half, -t, RulerLength, RulerThickness, 6, 6, RulerBody);
            ds.DrawLine(-half, -t, half, -t, RulerEdge, 1);
            ds.DrawLine(-half, t, half, t, RulerEdge, 1);
            int every = mm >= 4 ? 1 : mm >= 0.8f ? 5 : 10;
            int count = (int)(RulerLength / (mm * every));
            for (int i = 0; i <= count; i++)
            {
                int unit = i * every;
                float x = -half + 8 + unit * mm;
                if (x > half - 4) break;
                float len = unit % 10 == 0 ? 14 : unit % 5 == 0 ? 9 : 5;
                ds.DrawLine(x, -t, x, -t + len, RulerTick, 1);
                ds.DrawLine(x, t, x, t - len, RulerTick, 1);
                if (unit % 10 == 0 && mm * 10 >= 22)
                    ds.DrawText((unit / 10).ToString(), x + 2, -t + 13, RulerTick, SmallText);
            }
            float pageDeg = -(_rulerAngle - _view.Rotation) * 180 / MathF.PI;
            pageDeg = (pageDeg % 360 + 360) % 360;
            ds.DrawText($"{pageDeg:0}°", -14, -8, RulerTick, SmallText);
        }
        else
        {
            float r = ProtractorRadius;
            using (var path = new Microsoft.Graphics.Canvas.Geometry.CanvasPathBuilder(ds))
            {
                path.BeginFigure(-r, 0);
                path.AddArc(new Vector2(r, 0), r, r, 0, Microsoft.Graphics.Canvas.Geometry.CanvasSweepDirection.Clockwise,
                    Microsoft.Graphics.Canvas.Geometry.CanvasArcSize.Small);
                path.EndFigure(Microsoft.Graphics.Canvas.Geometry.CanvasFigureLoop.Closed);
                using var geo = Microsoft.Graphics.Canvas.Geometry.CanvasGeometry.CreatePath(path);
                ds.FillGeometry(geo, RulerBody);
                ds.DrawGeometry(geo, RulerEdge, 1);
            }
            for (int deg = 0; deg <= 180; deg++)
            {
                float a = -deg * MathF.PI / 180;
                var dir = new Vector2(MathF.Cos(a), MathF.Sin(a));
                float len = deg % 10 == 0 ? 14 : deg % 5 == 0 ? 9 : 5;
                ds.DrawLine(dir * r, dir * (r - len), RulerTick, 1);
                if (deg % 30 == 0)
                {
                    var at = dir * (r - 28);
                    ds.DrawText(deg.ToString(), at.X - 9, at.Y - 7, RulerTick, SmallText);
                }
            }
            ds.FillCircle(0, 0, 3, Yellow);
        }
        ds.Transform = old;
    }

    /// <summary>Length along the ruler in mm, or the angle along the protractor, while drawing with it.</summary>
    private void DrawConstraintLabel(CanvasDrawingSession ds, Vector2 penScreen)
    {
        if (_constraint == Constraint.None || _gesture != Gesture.Ink) return;
        var p = Constrain(penScreen);
        string text;
        if (_constraint == Constraint.Edge)
        {
            float mm = Vector2.Distance(p, _constraintStart) / (PageGeometry.DipsPerMm * _view.Scale);
            text = $"{mm:0} mm";
        }
        else
        {
            float a0 = Snapping.Degrees(Vector2.Transform(_constraintStart - _rulerCenter, Matrix3x2.CreateRotation(-_rulerAngle)));
            float a1 = Snapping.Degrees(Vector2.Transform(p - _rulerCenter, Matrix3x2.CreateRotation(-_rulerAngle)));
            text = $"{MathF.Abs(a1 - a0):0}°";
        }
        DrawPill(ds, p + new Vector2(0, -36), text);
    }
}
