using System.Diagnostics;
using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Text;
using Squagle.Gestures;
using Squagle.Ink;
using Squagle.Objects;
using Squagle.Pages;
using Squagle.Precision;
using Squagle.Rendering;
using Windows.UI;

namespace Squagle.Controls;

/// <summary>
/// The pen gesture language (v0.13 part 2): one hold engine for every hold, scratch-out to erase, a loop to offer a
/// selection, and the small chips and ring that offer choices. Nothing converts on its own: every offer waits for a tap.
/// </summary>
public sealed partial class InkSurface
{
    /// <summary>How long the pen must stay still before a hold acts (250-700 ms).</summary>
    public int HoldMs
    {
        get => _hold.HoldMs;
        set => _hold.HoldMs = Math.Clamp(value, HoldEngine.MinHoldMs, HoldEngine.MaxHoldMs);
    }

    public bool ScratchOutEnabled { get; set; } = true;
    public int ScratchOutCap { get; set; } = ScratchOut.DefaultCap;
    public bool LoopSelectEnabled { get; set; } = true;
    public bool SuggestionRing { get; set; } = true;

    private bool _measure;

    /// <summary>Shape sizes in grid squares (or mm on plain paper) while drawing and editing. Off by default (D).</summary>
    public new bool Measure
    {
        get => _measure;
        set { _measure = value; Render(); }
    }

    /// <summary>The ring's "More" item: the app opens the shape menu at this screen point.</summary>
    public event Action<Vector2>? MoreShapesRequested;

    private static readonly Color Red = Color.FromArgb(255, 0xCC, 0x3A, 0x30);
    private static readonly Color ChipFill = Color.FromArgb(0xF0, 0x21, 0x1F, 0x1D);
    private static readonly Color ChipEdge = Color.FromArgb(255, 0x2C, 0x2A, 0x27);
    private static readonly Color ChipText = Color.FromArgb(255, 0xE8, 0xE6, 0xE1);

    private readonly HoldEngine _hold = new();
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _holdTick;
    private Vector2 _holdLast;
    private float _wetPathScreen;
    private static double ClockMs => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;

    /// <summary>Grid step that snapping and measurements use: the visible subgrid on squared paper.</summary>
    private float GridStep => Measurement.HasSquares(_settings.Pattern) ? Measurement.Step(_view.Scale) : PageGeometry.GridSpacing;

    // ------------------------------------------------------------------ hold

    private void ArmHold(Vector2 screen)
    {
        _snapped = null;
        _scratch = null;
        _pendingRing = null;
        _wetPathScreen = 0;
        _holdLast = screen;
        if (!ShapeSnapping && !OverLiveNumber(_view.ToWorld(screen))) return;
        _hold.Start(screen, ClockMs);
        if (_holdTick is null)
        {
            _holdTick = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
            _holdTick.Interval = TimeSpan.FromMilliseconds(30);
            _holdTick.IsRepeating = true;
            _holdTick.Tick += (_, _) => HoldTick();
        }
        _holdTick.Start();
    }

    private void StopHold()
    {
        _hold.Stop();
        _holdTick?.Stop();
    }

    /// <summary>The pen moved while inking: leaving the slop circle restarts the hold.</summary>
    private void PenMovedWhileInking(Vector2 screen)
    {
        _wetPathScreen += Vector2.Distance(screen, _holdLast);
        _holdLast = screen;
        if (_snapped is not null || !ShapeSnapping || _shading || _calibrate is not null) return;
        if (_hold.Armed) { _hold.Move(screen, ClockMs); return; }
        // A hold already fired here (nothing snapped): moving on gives the stroke a fresh hold.
        if (Vector2.Distance(screen, _hold.Anchor) < HoldEngine.Slop) return;
        _pendingRing = null;
        _hold.Start(screen, ClockMs);
        _holdTick?.Start();
    }

    private void HoldTick()
    {
        double now = ClockMs;
        if (_gesture != Gesture.Ink || _wet is null) { StopHold(); return; }
        if (_hold.Poll(now))
        {
            _holdTick?.Stop();
            OnHold();
            Render();
            return;
        }
        if (_hold.Progress(now) > 0) Render();
    }

    private void OnHold()
    {
        if (_wet is null) return;
        if (_scratch is not null) return; // a scribble that stops is still a scribble
        if (_wetPathScreen < 8)
        {
            HoldAtPenDown(_wet.Points[0].Position);
            return;
        }
        if (_shading || !ShapeSnapping) return;
        if (LooksLikeWriting())
        {
            WritingHoldsIgnored++;
            Diagnostics.Log("Hold ignored: the stroke looks like handwriting");
            return;
        }
        SnapHeldStroke();
        if (_snapped is null && SuggestionRing)
        {
            var pts = _wet.Points.Select(p => p.Position).ToList();
            var list = ShapeSuggestions.ForStroke(pts);
            if (list.Count > 0)
            {
                _pendingRing = list;
                Diagnostics.Log($"Hold found no clean shape: offering {string.Join(", ", list.Select(s => s.Label))}");
            }
        }
    }

    /// <summary>A hold without moving: select what is under the pen, or offer shapes to insert here.</summary>
    private void HoldAtPenDown(Vector2 world)
    {
        _wet = null;
        _gesture = Gesture.Ignored;
        var picked = PickAt(world);
        if (picked.Count == 1 && TryHoldNumber(picked[0], world)) return;
        if (!ShapeSnapping) return;
        if (picked.Count > 0)
        {
            Select(picked);
            Diagnostics.Log($"Hold selected {picked.Count} item(s)");
            return;
        }
        if (!SuggestionRing) return;
        var items = ShapeSuggestions.AtPoint(world, 4 * PageGeometry.GridSpacing)
            .Select(s => new Chip(s.Label, s.Shape, () => InsertShape(s.Shape)))
            .Append(new Chip("More", null, () => MoreShapesRequested?.Invoke(_view.ToScreen(_chipAnchor))))
            .ToList();
        ShowChips(items, world, ring: true, ms: 6000);
        Diagnostics.Log("Hold on empty paper: shape ring");
    }

    /// <summary>The shape, object or block under the pen; for handwriting, the nearby cluster of ink.</summary>
    private List<Stroke> PickAt(Vector2 world)
    {
        float r = 8 / _view.Scale;
        var hit = Enumerable.Reverse(Document.Strokes).FirstOrDefault(s =>
            s.IsBlock ? InkGeometry.HitBlock(s, world, r) : InkGeometry.HitStroke(s, world, r));
        if (hit is null) return [];
        if (hit.IsBlock || hit.IsShape || hit.Smart is not null) return [hit];

        // Ink: grow to the strokes within a line height and a half, the word or the equation it belongs to.
        float reach = 0.75f * PageGeometry.GridSpacing * 1.5f;
        var set = new HashSet<Stroke> { hit };
        var box = hit.Bounds;
        for (int pass = 0; pass < 4 && set.Count < 200; pass++)
        {
            var grow = Document.Strokes.Where(s => !s.IsBlock && !s.IsShape && s.Smart is null && !set.Contains(s)
                && s.Bounds.Intersects(box.Inflate(reach))).ToList();
            if (grow.Count == 0) break;
            foreach (var s in grow) { set.Add(s); box = box.Union(s.Bounds); }
        }
        return set.ToList();
    }

    /// <summary>
    /// Places a shape-menu item (registry id) at a screen point, or in the middle of the view: shapes at a default
    /// size of four grid squares, symbols at their natural size.
    /// </summary>
    public void PlaceFromMenu(string kindId, Vector2? screen = null)
    {
        if (Registry.Find(kindId) is not { } kind) return;
        HideChips();
        if (kind.SymbolId is { } sym) { InsertSymbol(sym, screen); return; }
        var at = _view.ToWorld(screen ?? new Vector2((float)ActualWidth / 2, (float)ActualHeight / 2));
        if (Graphs.AxesFor(kindId) is { } axes) { InsertGraph(axes, at); return; }
        if (ShapeMenu.Geometry(kind, at, 4 * PageGeometry.GridSpacing) is { } fit) InsertShape(fit);
    }

    /// <summary>A vector graph centred on <paramref name="at"/>, arms four grid squares long, in the pen's colour.</summary>
    public void InsertGraph(GraphAxes axes, Vector2 at)
    {
        CommitEdit();
        if (SnapToGrid) at = Snapping.ToGrid(at, _settings, GridStep);
        var shape = Stroke.ForSmart(Graphs.New(axes, at, 4 * PageGeometry.GridSpacing), Pen.Color, Pen.Width);
        Document.Add(shape);
        Document.Commit(new AddOp(new[] { shape }));
        Select(new[] { shape });
        Diagnostics.Log($"Inserted graph ({axes})");
    }

    private void InsertShape(ShapeFit fit)
    {
        CommitEdit();
        var shape = Stroke.ForSmart(SmartObject.For(fit), Pen.Color, Pen.Width);
        Document.Add(shape);
        Document.Commit(new AddOp(new[] { shape }));
        AttachConstraints(shape);
        Select(new[] { shape });
        Diagnostics.Log($"Inserted {fit.Kind.ToString().ToLowerInvariant()} from the ring");
    }

    /// <summary>Replaces <paramref name="old"/> with <paramref name="replacement"/> as one undo step.</summary>
    private void Swap(Stroke old, Stroke replacement)
    {
        if (!Document.Strokes.Contains(old)) return;
        Document.Remove(old);
        Document.Add(replacement);
        Document.Commit(new ReplaceOp(new[] { old }, new[] { replacement }));
    }

    // ------------------------------------------------------------------ after the pen lifts

    private List<Suggestion>? _pendingRing;

    /// <summary>
    /// Before a finished stroke is kept: a scribble over ink erases what it covers (one undo step, the scribble is
    /// never kept). Returns true when the stroke was used up this way.
    /// </summary>
    private bool TryScratchErase(Stroke stroke)
    {
        var scratch = _scratch;
        _scratch = null;
        if (scratch is null || scratch.NeedsConfirm) { _confirmScratch = scratch; return false; }
        var gone = scratch.Covered.Where(Document.Strokes.Contains).ToList();
        if (gone.Count == 0) return false;
        Document.Remove(gone);
        Document.Commit(new EraseOp(gone));
        Diagnostics.Log($"Scratch-out erased {gone.Count} stroke(s)");
        // Undo only that erase: if anything else was done since, the chip does nothing.
        var erase = Document.LastOp;
        ShowChips([new Chip("Undo", null, () => { if (Document.LastOp == erase) Document.Undo(); })], stroke.Bounds.Center, ms: 3000);
        return true;
    }

    private ScratchResult? _confirmScratch;

    /// <summary>Called once a hand-drawn stroke is committed as ink: a large scratch-out asks, the ring, loop select.</summary>
    private void AfterInkCommitted(Stroke stroke)
    {
        if (_confirmScratch is { } big)
        {
            _confirmScratch = null;
            _pendingRing = null;
            var gone = big.Covered.ToList();
            Diagnostics.Log($"Scratch-out over {gone.Count} stroke(s): asking first");
            ShowChips([new Chip($"Erase {gone.Count} strokes?", null, () =>
            {
                var all = gone.Append(stroke).Where(Document.Strokes.Contains).ToList();
                Document.Remove(all);
                Document.Commit(new EraseOp(all));
            })], stroke.Bounds.Center, ms: 4000);
            return;
        }

        if (_pendingRing is { Count: > 0 } ring)
        {
            _pendingRing = null;
            var items = ring.Select(s => new Chip(s.Label, s.Shape, () => Swap(stroke, BuildShape(stroke, s.Shape))))
                .Append(new Chip("More", null, () => MoreShapesRequested?.Invoke(_view.ToScreen(_chipAnchor))))
                .ToList();
            ShowChips(items, stroke.Bounds.Center, ring: true, ms: 6000);
            return;
        }

        if (LoopSelectEnabled)
        {
            var pts = stroke.Points.Select(p => p.Position).ToList();
            var inside = LoopSelect.Enclosed(pts, Document.Strokes, stroke);
            if (inside.Count > 0)
                ShowChips([new Chip("Select", null, () =>
                {
                    if (Document.Strokes.Contains(stroke))
                    {
                        Document.Remove(stroke);
                        Document.Commit(new EraseOp(new[] { stroke }));
                    }
                    Select(inside.Where(Document.Strokes.Contains));
                })], new Vector2(stroke.Bounds.Center.X, stroke.Bounds.Y), ms: 2500);
        }
    }

    /// <summary>After a snap: a short-lived chip with the next two likely shapes and "Keep ink".</summary>
    private void OfferSecondChance(Stroke freehand, Stroke shape, ShapeKind snapped)
    {
        var pts = freehand.Points.Select(p => p.Position).ToList();
        var items = ShapeSuggestions.ForStroke(pts, 2, snapped)
            .Select(s => new Chip(s.Label, null, () => Swap(shape, BuildShape(freehand, s.Shape))))
            .Append(new Chip("Keep ink", null, () => Swap(shape, freehand.Clone())))
            .ToList();
        ShowChips(items, new Vector2(shape.Bounds.Center.X, shape.Bounds.Y), ms: 3000);
    }

    // ------------------------------------------------------------------ scratch-out

    private ScratchResult? _scratch;

    /// <summary>While inking: is this a scribble over ink? Re-checked every few points, previewed in red.</summary>
    private void UpdateScratch()
    {
        if (!ScratchOutEnabled || _wet is null || _snapped is not null || _wet.IsHighlighter) { _scratch = null; return; }
        int n = _wet.Points.Count;
        if (n < 12 || n % 4 != 0) return;
        double ms = _wet.Points[^1].TimeMs - _wet.Points[0].TimeMs;
        if (ms > ScratchOut.MaxDurationMs) { _scratch = null; return; }
        var pts = _wet.Points.Select(p => p.Position).ToList();
        _scratch = ScratchOut.Evaluate(pts, ms, _wet.Width, Document.Strokes, ScratchOutCap);
    }

    private void DrawScratchPreview(CanvasDrawingSession ds)
    {
        if (_scratch is not { } sc || _gesture != Gesture.Ink) return;
        var tint = Color.FromArgb(0x80, Red.R, Red.G, Red.B);
        foreach (var s in sc.Covered.Take(200))
        {
            if (ShapeOf(s) is { } fit) InkRenderer.DrawShape(ds, fit, tint, s.Width + 1);
            else if (s.IsBlock) ds.FillRectangle(s.Bounds.X, s.Bounds.Y, s.Bounds.Width, s.Bounds.Height, Color.FromArgb(0x40, Red.R, Red.G, Red.B));
            else InkRenderer.DrawPoints(ds, s.Points, tint, s.Width + 1, false, null);
        }
    }

    // ------------------------------------------------------------------ chips and the ring

    private sealed record Chip(string Label, ShapeFit? Shape, Action OnTap);

    private List<Chip> _chips = [];
    private readonly List<(RectF Hit, Chip Chip)> _chipHits = [];
    private Vector2 _chipAnchor;
    private bool _chipRing;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _chipTimer;
    private static readonly CanvasTextFormat ChipFont = new() { FontSize = 12, FontFamily = "Segoe UI Variable Text" };

    private void ShowChips(List<Chip> chips, Vector2 world, bool ring = false, int ms = 3000)
    {
        _chips = chips;
        _chipAnchor = world;
        _chipRing = ring;
        _chipHits.Clear();
        if (_chipTimer is null)
        {
            _chipTimer = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
            _chipTimer.IsRepeating = false;
            _chipTimer.Tick += (_, _) => HideChips();
        }
        _chipTimer.Stop();
        _chipTimer.Interval = TimeSpan.FromMilliseconds(ms);
        _chipTimer.Start();
        Render();
    }

    private void HideChips()
    {
        if (_chips.Count == 0) return;
        _chips = [];
        _chipHits.Clear();
        _chipTimer?.Stop();
        Render();
    }

    /// <summary>A pen, mouse or finger press on a chip runs it. Any other press closes the chips.</summary>
    private bool TryTapChip(Vector2 screen)
    {
        if (_chips.Count == 0) return false;
        foreach (var (hit, chip) in _chipHits)
        {
            if (!hit.Inflate(4).Contains(screen)) continue;
            HideChips();
            chip.OnTap();
            Render();
            return true;
        }
        HideChips();
        return false;
    }

    /// <summary>The hold ring while waiting, the scratch-out preview, and any chips; screen space.</summary>
    private void DrawGestureOverlay(CanvasDrawingSession ds)
    {
        if (_gesture == Gesture.Ink && _hold.Armed && _snapped is null)
        {
            float p = _hold.Progress(ClockMs);
            if (p > 0)
            {
                var at = _hold.Anchor;
                ds.DrawCircle(at, 14, Color.FromArgb(0x40, Muted.R, Muted.G, Muted.B), 2);
                using var pb = new Microsoft.Graphics.Canvas.Geometry.CanvasPathBuilder(ds);
                float a0 = -MathF.PI / 2;
                pb.BeginFigure(at + 14 * new Vector2(MathF.Cos(a0), MathF.Sin(a0)));
                pb.AddArc(at, 14, 14, a0, p * 2 * MathF.PI);
                pb.EndFigure(Microsoft.Graphics.Canvas.Geometry.CanvasFigureLoop.Open);
                using var g = Microsoft.Graphics.Canvas.Geometry.CanvasGeometry.CreatePath(pb);
                ds.DrawGeometry(g, Orange, 2);
            }
        }

        _chipHits.Clear();
        if (_chips.Count == 0) return;
        var anchor = _view.ToScreen(_chipAnchor);
        if (_chipRing)
        {
            float radius = 64;
            for (int i = 0; i < _chips.Count; i++)
            {
                float a = -MathF.PI / 2 + i * 2 * MathF.PI / _chips.Count;
                var c = anchor + radius * new Vector2(MathF.Cos(a), MathF.Sin(a));
                ds.FillCircle(c, 20, ChipFill);
                ds.DrawCircle(c, 20, ChipEdge, 1);
                var chip = _chips[i];
                if (chip.Shape is { } shape) DrawThumbnail(ds, shape, c, 22);
                else DrawCentredText(ds, chip.Label == "More" ? "•••" : chip.Label, c);
                _chipHits.Add((new RectF(c.X - 20, c.Y - 20, 40, 40), chip));
            }
            return;
        }

        // A row of pills above the anchor, kept on screen.
        var sizes = _chips.Select(c =>
        {
            using var l = new CanvasTextLayout(ds, c.Label, ChipFont, 300, 30);
            return new Vector2((float)l.LayoutBounds.Width + 20, 30);
        }).ToList();
        float total = sizes.Sum(s => s.X) + 6 * (sizes.Count - 1);
        float x = Math.Clamp(anchor.X - total / 2, 8, Math.Max(8, (float)ActualWidth - total - 8));
        float y = Math.Clamp(anchor.Y - 48, 8, Math.Max(8, (float)ActualHeight - 38));
        for (int i = 0; i < _chips.Count; i++)
        {
            var r = new RectF(x, y, sizes[i].X, sizes[i].Y);
            ds.FillRoundedRectangle(r.X, r.Y, r.Width, r.Height, 6, 6, ChipFill);
            ds.DrawRoundedRectangle(r.X, r.Y, r.Width, r.Height, 6, 6, i == 0 ? Orange : ChipEdge, 1);
            DrawCentredText(ds, _chips[i].Label, r.Center);
            _chipHits.Add((r, _chips[i]));
            x += r.Width + 6;
        }
    }

    private static void DrawCentredText(CanvasDrawingSession ds, string text, Vector2 at)
    {
        using var l = new CanvasTextLayout(ds, text, ChipFont, 300, 30);
        var b = l.LayoutBounds;
        ds.DrawTextLayout(l, at.X - (float)b.Width / 2, at.Y - (float)b.Height / 2, ChipText);
    }

    /// <summary>A shape scaled into a <paramref name="size"/> box centred on <paramref name="at"/>.</summary>
    private static void DrawThumbnail(CanvasDrawingSession ds, ShapeFit shape, Vector2 at, float size)
    {
        var outline = shape.Outline();
        if (outline.Count < 2) return;
        var b = RectF.Bounds(outline.ToArray());
        float k = size / MathF.Max(1, MathF.Max(b.Width, b.Height));
        var m = Matrix3x2.CreateTranslation(-b.Center) * Matrix3x2.CreateScale(k) * Matrix3x2.CreateTranslation(at);
        InkRenderer.DrawShape(ds, ShapeGeometry.Transform(shape, m), ChipText, 1.5f);
    }
}
