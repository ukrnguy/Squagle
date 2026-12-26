using System.Diagnostics;
using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Squagle.Calc;
using Squagle.Ink;
using Squagle.Pages;
using Squagle.Precision;
using Squagle.Rendering;
using Windows.System;

namespace Squagle.Controls;

/// <summary>
/// Turning a 3D graph, or a picture of vectors and solids (build 6; dragging tips is in InkSurface.Scene3D.cs): a tap wakes it, dragging turns it, the corner cube and cells set the view, and a tap
/// outside lets it sleep. The page changes once, when it falls asleep, as one undo step. While awake it is left out of
/// the ink tiles and drawn on top.
/// </summary>
public sealed partial class InkSurface
{
    /// <summary>A tap wakes a 3D picture. Off: a tap draws, as on any block; the keyboard still turns it.</summary>
    public bool TurnGraphs { get; set; } = true;

    private const float DegreesPerDip = 0.5f, TapSlop = 5;

    private sealed class Awake3D
    {
        public required Stroke Block;
        public required Turnable3D Now;  // as turned and dragged so far
        public View3D View { get => Now.View; set => Now = Now with { View = value }; }
        public Tip3D? Tip;               // the vector tip picked, or held by the pen
        public Graph3DPart Pressed;
        public bool Turning;             // the pen is down and has moved: draw fewer patches
        public Vector2 From, Last;       // screen
        public CanvasCommandList? Drawn;
        public CanvasDevice? DrawnOn;
        public bool Changed => Now != (Turnable3D)Block.Block!;
    }

    private Awake3D? _awake;
    private bool _sleptOnPress;
    private readonly StackPanel _view3DButtons = new() { Opacity = 0, IsHitTestVisible = false, Visibility = Visibility.Collapsed };

    private void InitView3D()
    {
        // The cube and cells are drawn on the sheet, where a screen reader can't see them: these stand in for them.
        void Cell(string name, Action run)
        {
            var b = new Button { IsTabStop = false };
            AutomationProperties.SetName(b, name);
            b.Click += (_, _) => run();
            _view3DButtons.Children.Add(b);
        }
        void Press(Graph3DPart part)
        {
            if (_awake is { } a) Look(Graph3DLayout.After(a.View, part), say: true);
        }
        Cell("See the 3D picture from the front", () => Press(Graph3DPart.Front));
        Cell("See the 3D picture from the top", () => Press(Graph3DPart.Top));
        Cell("See the 3D picture from the side", () => Press(Graph3DPart.Side));
        Cell("Make the 3D picture larger", () => Press(Graph3DPart.Larger));
        Cell("Make the 3D picture smaller", () => Press(Graph3DPart.Smaller));
        Cell("Keep the picture like this", () => Sleep3D(keep: true));
        Cell("Put the old picture back", () => Sleep3D(keep: false));
        Children.Add(_view3DButtons);
        PreviewKeyDown += OnView3DKey;
    }

    // ------------------------------------------------------------------ waking and sleeping

    private void Wake3D(Stroke block)
    {
        CommitEdit(); // also puts another graph to sleep
        ClearSelection();
        HideChips();
        _awake = new Awake3D { Block = block, Now = (Turnable3D)block.Block! };
        _view3DButtons.Visibility = Visibility.Visible;
        _tiles?.Invalidate(block.Bounds);
        InvalidateDry();
        Focus(FocusState.Programmatic);
        Say((block.Block is Scene3DContent ? "3D picture. " + Scene3DLayout.Say(SpaceNow(_awake)) + ". Tab picks an arrow, X, Y and Z make it longer that way, with Shift shorter" : "3D graph")
            + ". Arrow keys turn it, F, T and S show the front, top and side, plus and minus zoom. Enter keeps it, Escape puts it back");
        Render();
    }

    /// <summary>Ends turning. True when a changed picture was put back, so Undo undoes just that.</summary>
    private bool Sleep3D(bool keep)
    {
        if (_awake is not { } awake) return false;
        _awake = null;
        awake.Drawn?.Dispose();
        _view3DButtons.Visibility = Visibility.Collapsed;
        if (_gesture == Gesture.Turn3D) _gesture = Gesture.Ignored;
        _tiles?.Invalidate(awake.Block.Bounds);
        InvalidateDry();
        if (keep && awake.Changed) Swap(awake.Block, awake.Block.WithContent(awake.Now));
        Render();
        return !keep && awake.Changed;
    }

    /// <summary>The page's names changed under an awake graph, or the graph itself is gone.</summary>
    private void Refresh3D()
    {
        if (_awake is not { } awake) return;
        if (!Document.Strokes.Contains(awake.Block)) { Sleep3D(keep: false); return; }
        awake.Drawn?.Dispose();
        awake.Drawn = null;
        if (awake.Tip is not null) DropTip(awake);
    }

    /// <summary>A pen stroke that was only a tap: wakes the 3D graph under it, or just ends turning another.</summary>
    private bool TryTap3D(Stroke stroke)
    {
        var at = stroke.Points[0].Position;
        if (MsSince(_penDownAt3D) > 350 || stroke.Points.Any(p => Vector2.Distance(p.Position, at) * _view.Scale > TapSlop)) return false;
        if (TurnGraphs && Enumerable.Reverse(Document.Strokes).FirstOrDefault(s => s.IsBlock && InkGeometry.HitBlock(s, at, 0)) is { Block: Turnable3D } graph)
        {
            Wake3D(graph);
            return true;
        }
        return _sleptOnPress;
    }

    private long _penDownAt3D;

    // ------------------------------------------------------------------ pen, mouse and wheel

    private Graph3DPart Part3DAt(Awake3D awake, Vector2 screen) =>
        Matrix3x2.Invert(awake.Block.BlockToWorld, out var toBlock)
            ? Graph3DLayout.PartAt(Vector2.Transform(_view.ToWorld(screen), toBlock), awake.Now.Height) : Graph3DPart.None;

    /// <summary>
    /// A press while a graph is awake. Outside it, the pen puts it to sleep and goes on to write. A finger works the
    /// cube and cells, and otherwise moves the page as always.
    /// </summary>
    private bool TryPress3D(Vector2 screen, bool pen)
    {
        if (pen) (_penDownAt3D, _sleptOnPress) = (Now, false);
        if (_awake is not { } awake) return false;
        var part = Part3DAt(awake, screen);
        if (!pen)
        {
            if (part is Graph3DPart.None or Graph3DPart.Turn) return false;
            Look(Graph3DLayout.After(awake.View, part), say: true);
            return true;
        }
        if (part == Graph3DPart.None)
        {
            Sleep3D(keep: true);
            _sleptOnPress = true;
            return false;
        }
        _gesture = Gesture.Turn3D;
        (awake.Pressed, awake.From, awake.Last) = (part, screen, screen);
        Diagnostics.Gesture = "Turning a 3D picture";
        if (part == Graph3DPart.Turn) TryHoldTip(awake, screen);
        return true;
    }

    private void ContinueTurn3D(PointerPoint p)
    {
        if (_awake is not { } awake || !p.IsInContact || awake.Pressed is Graph3DPart.Smaller or Graph3DPart.Larger) return;
        var screen = new Vector2((float)p.Position.X, (float)p.Position.Y);
        _newestTs = p.Timestamp;
        if (!awake.Turning)
        {
            if (Vector2.Distance(screen, awake.From) < TapSlop) return;
            awake.Turning = true;
        }
        if (awake.Tip is { Held: true }) { SlideTip(awake, screen); return; }
        var by = screen - awake.Last;
        awake.Last = screen;
        // Along the block's own sides, so a turned page or block still follows the pen.
        var toScreen = awake.Block.BlockToWorld * _view.WorldToScreen;
        by = Vector2.TransformNormal(by, Matrix3x2.CreateRotation(-MathF.Atan2(toScreen.M12, toScreen.M11))) * DegreesPerDip;
        if (by != Vector2.Zero) Look(awake.View.Turned(by.X, by.Y), say: false);
    }

    private void Turn3DLifted()
    {
        if (_awake is not { } awake) return;
        if (awake.Tip is { Held: true }) { TipLifted(awake); return; }
        bool tap = !awake.Turning;
        awake.Turning = false;
        Look(tap ? Graph3DLayout.After(awake.View, awake.Pressed) : awake.View, say: true);
    }

    private bool TryWheel3D(Vector2 screen, int delta)
    {
        if (_awake is not { } awake || Part3DAt(awake, screen) == Graph3DPart.None) return false;
        Look(awake.View.Zoomed(MathF.Pow(1.0015f, delta)), say: false);
        return true;
    }

    private void Look(View3D view, bool say)
    {
        var awake = _awake!;
        awake.View = view;
        awake.Drawn?.Dispose();
        awake.Drawn = null;
        if (say) Say($"Turned {view.Turn:0} degrees, seen from {view.Tilt:0} degrees up, zoom {view.Zoom * 100:0} percent");
        Render();
    }

    // ------------------------------------------------------------------ keyboard

    /// <summary>3: wakes the selected 3D picture, or the first one in view. Returns what to tell the user when there is none.</summary>
    public string? Turn3DByKeys()
    {
        if (_awake is not null || _editor is not null) return null;
        var view = new RectF(0, 0, (float)ActualWidth, (float)ActualHeight).Transform(_view.ScreenToWorld);
        var graph = Document.Strokes.Where(s => s.Block is Turnable3D && (_selection.Count > 0 ? _selectionSet.Contains(s) : s.Bounds.Intersects(view)))
            .OrderBy(PageOrder).FirstOrDefault();
        if (graph is null) return "No 3D picture here";
        Wake3D(graph);
        return null;
    }

    private void OnView3DKey(object sender, KeyRoutedEventArgs e)
    {
        if (_awake is not { Turning: false } awake || KeyHeld(VirtualKey.Control)) return;
        if (TipKey(awake, e.Key)) { e.Handled = true; return; }
        float step = KeyHeld(VirtualKey.Shift) ? 1 : 5;
        var view = awake.View;
        switch (e.Key)
        {
            case VirtualKey.Right: Look(view.Turned(step, 0), say: true); break;
            case VirtualKey.Left: Look(view.Turned(-step, 0), say: true); break;
            case VirtualKey.Up: Look(view.Turned(0, step), say: true); break;
            case VirtualKey.Down: Look(view.Turned(0, -step), say: true); break;
            case VirtualKey.F: Look(view.From(ViewSide.Front), say: true); break;
            case VirtualKey.T: Look(view.From(ViewSide.Top), say: true); break;
            case VirtualKey.S: Look(view.From(ViewSide.Side), say: true); break;
            case VirtualKey.Add or (VirtualKey)187: Look(Graph3DLayout.After(view, Graph3DPart.Larger), say: true); break;
            case VirtualKey.Subtract or (VirtualKey)189: Look(Graph3DLayout.After(view, Graph3DPart.Smaller), say: true); break;
            case VirtualKey.Enter: Sleep3D(keep: true); Say("Kept"); break;
            case VirtualKey.Escape: Sleep3D(keep: false); Say("Put back"); break;
            default: return;
        }
        e.Handled = true;
    }

    // ------------------------------------------------------------------ drawing

    private void DrawAwake3D(CanvasDrawingSession ds)
    {
        if (_awake is not { } awake) return;
        if (!ReferenceEquals(awake.DrawnOn, _device)) { awake.Drawn?.Dispose(); awake.Drawn = null; awake.DrawnOn = _device; }
        if (awake.Drawn is null)
        {
            // Drawn once per view, so other frames only replay it.
            if (awake.Now is Scene3DContent) { DrawAwakeScene(ds, awake); return; }
            var spec = Sheet.SurfaceOf(SheetId(awake.Block));
            awake.Drawn = new CanvasCommandList(_device);
            using var into = awake.Drawn.CreateDrawingSession();
            into.Transform = awake.Block.BlockToWorld;
            View3DRenderer.Draw(into, awake.Block.Color.ToColor(), spec, awake.View, awake: true,
                awake.Turning ? Surface.Coarse : Surface.Fine, spec.Surface?.Z);
        }
        ds.DrawImage(awake.Drawn);
    }

    // ------------------------------------------------------------------ CI

    /// <summary>
    /// CI: ten 3D graphs on the page, the first turned 60 steps, a frame each, and left awake for the screenshot. Starts
    /// with OK when the middle frame fits in one screen refresh, or within a fifth of an unchanged frame (see
    /// <see cref="RunDragTest"/>).
    /// </summary>
    public string RunGraph3DTest()
    {
        const float g = PageGeometry.GridSpacing;
        string[] sources =
        [
            "z = x^2 - y^2", "z = 1/(x^2 + y^2)", "z = sin(x) cos(y)\nx = -pi .. pi\ny = -pi .. pi", "z = sqrt(9 - x^2 - y^2)", "z = xy",
            "z = x + y", "z = exp(-x^2 - y^2)", "z = x^3 - 3 x y^2", "z = q x y", "z = abs(x) + abs(y)",
        ];
        CommitEdit();
        var used = InkDocument.Union(Document.Strokes);
        var at = Snapping.ToGrid(new Vector2(used.X, used.Bottom + 4 * g), _settings);
        SetView(new ViewState(60 - at.X, 40 - at.Y, 1, 0), settled: true);
        var graphs = sources.Select((s, i) => Stroke.CreateBlock(Graph3DContent.Of(s), at + new Vector2(i % 2 * 19 * g, i / 2 * 14 * g), Pen.Color)).ToArray();
        AddBlocks(graphs);

        // Turn, sleep, undo and wake again, as a person would.
        Wake3D(graphs[0]);
        Look(_awake!.View.Turned(40, 10), say: false);
        CommitEdit();
        if (Document.Strokes.Contains(graphs[0])) return "FAILED the turned view was not kept";
        Undo();
        if (!Document.Strokes.Contains(graphs[0])) return "FAILED undo did not bring the old view back";
        Wake3D(graphs[0]);

        double[] Frames(int count, Action<int> before)
        {
            var times = new double[count];
            for (int i = 0; i < count; i++)
            {
                long t = Stopwatch.GetTimestamp();
                before(i);
                RenderNow(0);
                times[i] = (Stopwatch.GetTimestamp() - t) * 1000.0 / Stopwatch.Frequency;
            }
            Array.Sort(times);
            return times;
        }
        RenderNow(0);
        var still = Frames(30, _ => { });
        _awake!.Turning = true;
        var turning = Frames(60, i => { _awake.View = _awake.View.Turned(i < 30 ? 6 : -6, 0); _awake.Drawn?.Dispose(); _awake.Drawn = null; });
        _awake.Turning = false;
        Look(_awake.View, say: false);
        RenderNow(0);
        return (turning[30] < Math.Max(OneRefresh, still[15] * 1.2) ? "OK " : "SLOW ") +
            $"turning a 3D graph with ten on the page: median {turning[30]:0.0} ms, p95 {turning[57]:0.0} ms a frame; a frame with no change {still[15]:0.0} ms";
    }
}
