using System.Diagnostics;
using System.Numerics;
using Microsoft.Graphics.Canvas;
using Squagle.Calc;
using Squagle.Ink;
using Squagle.Pages;
using Squagle.Precision;
using Squagle.Rendering;
using Windows.System;

namespace Squagle.Controls;

/// <summary>
/// Dragging the tip of a vector in an awake 3D picture (build 6): it moves along one axis at a time, and the number in
/// the text changes with it. Like turning, the page itself changes once, when the picture falls asleep.
/// </summary>
public sealed partial class InkSurface
{
    private sealed class Tip3D
    {
        public required int Line;        // the vector's line in the text
        public bool Held;                // the pen is on it now
        public int Axis = -1;            // picked by the first movement
        public required Vector3D Start;  // as it was when the pen came down
        public required string Source;
        public required Frame3D Frame;   // kept while the pen is down, so the scale stays put
    }

    private Scene3D? _space;
    private (string Source, LiveSheet Sheet)? _spaceOf;

    /// <summary>The awake picture's vectors and solids, with its text as dragged so far.</summary>
    private Scene3D SpaceNow(Awake3D awake)
    {
        var sheet = Sheet;
        if (_space is null || _spaceOf is not { } of || of.Source != awake.Now.Source || !ReferenceEquals(of.Sheet, sheet))
        {
            _space = Scene3D.Parse(awake.Now.Source, sheet.Scope(SheetId(awake.Block)));
            _spaceOf = (awake.Now.Source, sheet);
        }
        return _space;
    }

    /// <summary>The page changed, so an arrow being dragged may be another one now.</summary>
    private static void DropTip(Awake3D awake)
    {
        awake.Tip = null;
        awake.Turning = false;
    }

    // ------------------------------------------------------------------ pen and mouse

    /// <summary>The pen came down on a tip: it follows the pen instead of the picture turning.</summary>
    private void TryHoldTip(Awake3D awake, Vector2 screen)
    {
        awake.Tip = null;
        if (awake.Now is not Scene3DContent || !Matrix3x2.Invert(awake.Block.BlockToWorld, out var toBlock)) return;
        var scene = SpaceNow(awake);
        var frame = Frame3D.Around(scene);
        float within = 14 / (_view.Scale * BlockScale(awake.Block));
        if (Scene3DLayout.TipAt(scene, awake.View, frame, Vector2.Transform(_view.ToWorld(screen), toBlock), within) is not { } v) return;
        awake.Tip = new Tip3D { Line = v.Line, Held = true, Start = v, Source = awake.Now.Source, Frame = frame };
        Diagnostics.Gesture = "Dragging a vector";
    }

    private void SlideTip(Awake3D awake, Vector2 screen)
    {
        var tip = awake.Tip!;
        if (!Matrix3x2.Invert(awake.Block.BlockToWorld * _view.WorldToScreen, out var toBlock)) return;
        var moved = Vector2.TransformNormal(screen - awake.From, toBlock);
        if (tip.Axis < 0) tip.Axis = Scene3DLayout.AxisOf(tip.Start, awake.View, moved);
        if (tip.Axis < 0) return;
        double value = Scene3DLayout.Slid(tip.Start, tip.Axis, awake.View, tip.Frame, moved);
        Write(awake, Scene3D.WithComponent(tip.Source, tip.Start, tip.Axis, value));
    }

    private void Write(Awake3D awake, string source)
    {
        if (source == awake.Now.Source) return;
        awake.Now = awake.Now with { Source = source };
        Look(awake.View, say: false);
    }

    private void TipLifted(Awake3D awake)
    {
        awake.Turning = false;
        awake.Tip!.Held = false;
        SayTip(awake);
        Look(awake.View, say: false); // fits the picture again
    }

    // ------------------------------------------------------------------ keyboard

    /// <summary>Tab picks a vector; X, Y and Z make it a step longer that way, with Shift shorter.</summary>
    private bool TipKey(Awake3D awake, VirtualKey key)
    {
        if (awake.Now is not Scene3DContent) return false;
        bool shift = KeyHeld(VirtualKey.Shift);
        var scene = SpaceNow(awake);
        var tips = scene.Vectors.Where(v => v.HasTip).ToList();
        if (key == VirtualKey.Tab)
        {
            if (tips.Count == 0) { Say("No arrow here has plain numbers to change"); return true; }
            int at = awake.Tip is { } old ? tips.FindIndex(v => v.Line == old.Line) : shift ? 0 : -1;
            Pick(tips[(at + (shift ? tips.Count - 1 : 1)) % tips.Count]);
            SayTip(awake);
            Look(awake.View, say: false);
            return true;
        }
        int axis = key switch { VirtualKey.X => 0, VirtualKey.Y => 1, VirtualKey.Z => 2, _ => -1 };
        if (axis < 0) return false;
        if (awake.Tip is null && tips.Count > 0) Pick(tips[0]);
        if (awake.Tip is not { } tip || tips.FirstOrDefault(v => v.Line == tip.Line) is not { } vector) return true;
        if (!vector.CanSlide(axis)) { Say($"{"xyz"[axis]} of {vector.Name} is not a plain number"); return true; }
        tip.Axis = axis;
        double step = Scene3DLayout.StepOf(vector, Frame3D.Around(scene));
        Write(awake, Scene3D.WithComponent(awake.Now.Source, vector, axis, vector.V[axis] / vector.Unit + (shift ? -step : step)));
        SayTip(awake);
        return true;

        void Pick(Vector3D v) => awake.Tip = new Tip3D { Line = v.Line, Start = v, Source = awake.Now.Source, Frame = Frame3D.Around(scene) };
    }

    private void SayTip(Awake3D awake)
    {
        if (awake.Tip is { } tip && SpaceNow(awake).Vectors.FirstOrDefault(v => v.Line == tip.Line) is { } v) Say(Scene3DLayout.Say(v));
    }

    // ------------------------------------------------------------------ drawing

    private void DrawAwakeScene(CanvasDrawingSession ds, Awake3D awake)
    {
        var scene = SpaceNow(awake);
        awake.Drawn = new CanvasCommandList(_device);
        using (var into = awake.Drawn.CreateDrawingSession())
        {
            into.Transform = awake.Block.BlockToWorld;
            var frame = awake.Tip is { Held: true } held ? held.Frame : Frame3D.Around(scene);
            Scene3DRenderer.DrawAwake(into, (Scene3DContent)awake.Now, scene, frame, awake.Tip is { } tip ? (tip.Line, tip.Axis) : null);
        }
        ds.DrawImage(awake.Drawn);
    }

    // ------------------------------------------------------------------ CI

    /// <summary>
    /// CI: puts vectors and every solid on the page, drags a tip and a page number, checks what they leave behind, and
    /// times turning. Leaves one awake for the screenshot.
    /// </summary>
    public string RunScene3DTest()
    {
        const float g = PageGeometry.GridSpacing;
        string[] sources =
        [
            "F1 = 3i + 4j + 5k kN\nF2 = (2, -3, 1) kN\nsum", "r = (2, 1, 0) m\nF = p k at r\nM = r x F",
            "box 2 1 1 m", "cylinder r=1 h=3 m", "cone r=1 h=2", "tube R=1 r=0.8 h=2", "sphere r=1\nF = 3i + 4",
        ];
        CommitEdit();
        var used = InkDocument.Union(Document.Strokes);
        var at = Snapping.ToGrid(new Vector2(used.X, used.Bottom + 4 * g), _settings);
        SetView(new ViewState(60 - at.X * 0.7f, 40 - at.Y * 0.7f, 0.7f, 0), settled: true);
        var page = Stroke.CreateBlock(new CalcContent("p = 4 kN", CalcContent.DefaultFontSize, 200, 30), at - new Vector2(0, 2 * g), Pen.Color);
        var blocks = sources.Select((s, i) => Stroke.CreateBlock(Scene3DContent.Of(s), at + new Vector2(i % 3 * 19 * g, i / 3 * 17 * g), Pen.Color)).ToArray();
        AddBlocks([page, .. blocks]);
        RenderNow(0);
        if (Sheet.SpaceOf(SheetId(blocks[1])).Vectors is not [_, { V.Z: 4000 }, _]) return "FAILED the page's p did not reach the force";

        // Drag the first tip along z, sleep, undo, wake again, as a person would.
        Wake3D(blocks[0]);
        var awake = _awake!;
        var scene = SpaceNow(awake);
        var frame = Frame3D.Around(scene);
        var f1 = scene.Vectors[0];
        Vector2 Screen(Vector3D v) => Vector2.Transform(frame.At(awake.View, frame.Tip(v)), blocks[0].BlockToWorld * _view.WorldToScreen);
        var from = Screen(f1);
        TryPress3D(from, pen: true);
        if (awake.Tip is not { Held: true }) return "FAILED the pen did not find the tip";
        awake.Turning = true;
        SlideTip(awake, Screen(f1 with { V = f1.V.With(2, 7000) }));
        Turn3DLifted();
        _gesture = Gesture.None;
        Sleep3D(keep: true);
        string kept = Document.Strokes.Select(s => s.Block).OfType<Scene3DContent>().FirstOrDefault(c => c.Source.StartsWith("F1"))?.Source ?? "";
        if (!kept.StartsWith("F1 = 3i + 4j + 7k kN\n")) return "FAILED the dragged tip was written as " + kept;
        Undo();
        if (!Document.Strokes.Contains(blocks[0])) return "FAILED undo did not bring the old vector back";
        Wake3D(blocks[0]);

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
        // Not through Look, which shows a frame of its own.
        var turning = Frames(60, i => { _awake!.View = _awake.View.Turned(i < 30 ? 6 : -6, 0); _awake.Drawn?.Dispose(); _awake.Drawn = null; });
        TipKey(_awake!, VirtualKey.Tab);
        RenderNow(0);
        return (turning[30] < Math.Max(OneRefresh, still[15] * 1.2) ? "OK " : "SLOW ") +
            $"turning vectors with seven 3D pictures on the page: median {turning[30]:0.0} ms, p95 {turning[57]:0.0} ms a frame; a frame with no change {still[15]:0.0} ms";
    }
}
