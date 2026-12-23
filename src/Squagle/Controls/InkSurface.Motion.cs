using System.Numerics;
using Microsoft.Graphics.Canvas;
using Squagle.Calc;
using Squagle.Ink;
using Squagle.Precision;
using Squagle.Rendering;

namespace Squagle.Controls;

/// <summary>
/// Small motions on the page (build 4): a snapped shape settles, sizes and new answers count up, the final answer gets
/// its green line. Ink never moves, and touching the page with the pen ends them all.
/// </summary>
public sealed partial class InkSurface
{
    private readonly Motion _motion = new();
    private MotionClock.Run _settle, _dims, _count;

    // The block whose answers are counting: left out of the tiles and drawn on top until it is done.
    private Stroke? _counting;
    private IReadOnlyList<CalcLine>? _countLines, _countLinesFrom;
    private SceneResult? _countScene;

    public bool MotionOn { get => _motion.On; set => _motion.On = value; }
    public bool TickSound { get => _motion.Sound; set => _motion.Sound = value; }

    private void InitMotion() => Document.HistoryChanged += change =>
    {
        // Only what was just typed; undo, paste and dragged numbers appear at once.
        if (change.Kind != HistoryChangeKind.Committed || !_committing) return;
        if (change.Op is AddOp { Strokes: [var added] }) CountAnswers(added, null);
        else if (change.Op is ReplaceOp { Removed: [var old], Added: [var edited] }) CountAnswers(edited, old);
    };

    /// <summary>What the ink tiles leave out: blocks being edited or dragged, the one counting, and the 3D picture being turned.</summary>
    private HashSet<Stroke>? LeftOut
    {
        get
        {
            if (_counting is null && _awake is null) return _hidden;
            HashSet<Stroke> all = _hidden is null ? [] : [.. _hidden];
            if (_counting is not null) all.Add(_counting);
            if (_awake is not null) all.Add(_awake.Block);
            return all;
        }
    }

    private void CountAnswers(Stroke block, Stroke? old)
    {
        FinishCounting();
        switch (block.Block)
        {
            case CalcContent k:
                _countLines = Calculator.Run(k.Source, ScopeOf(block));
                _countLinesFrom = old?.Block is CalcContent was ? Calculator.Run(was.Source, ScopeOf(block)) : null;
                if (Calculator.FinalLine(_countLines) >= 0) _motion.Tick();
                break;
            case SceneContent sc:
                _countScene = Scenes.Work(sc.Scene, sc.Source, ScopeOf(block));
                break;
            default: return;
        }
        _count = _motion.Start();
        if (_motion.At(_count) >= 1) { FinishCounting(); return; } // motion is off
        _counting = block;
        _tiles?.Invalidate(block.Bounds);
        InvalidateDry();
        Render();
    }

    private void FinishCounting()
    {
        _countLines = _countLinesFrom = null;
        _countScene = null;
        if (_counting is not { } block) return;
        _counting = null;
        _tiles?.Invalidate(block.Bounds);
        InvalidateDry();
        Render();
    }

    private void DrawCounting(CanvasDrawingSession ds)
    {
        if (_counting is not { } block || !Document.Strokes.Contains(block)) return;
        BlockRenderer.DrawCounting(ds, block, _countLines, _countLinesFrom, _countScene, _motion.At(_count));
    }

    /// <summary>The pen touched the page: everything is where it ends up.</summary>
    private void StopMotion()
    {
        _motion.Stop();
        FinishCounting();
    }

    /// <summary>After each frame: asks for the next one while something moves.</summary>
    private void NextMotionFrame()
    {
        if (_counting is not null && _motion.At(_count) >= 1) FinishCounting();
        if (_motion.Moving) RequestFrame();
    }

    private void SettleSnapped()
    {
        _settle = _motion.Start();
        _motion.Tick();
    }

    /// <summary>A snapped shape starts 4% large and settles; sizing it with the pen ends that.</summary>
    private Matrix3x2 SettleTransform()
    {
        float t = _snapSizing ? 1 : _motion.At(_settle);
        return t >= 1 || _snapped is null || !_snapped.Vertices.Any() ? Matrix3x2.Identity
            : Matrix3x2.CreateScale(1 + 0.04f * (1 - t), RectF.Bounds(_snapped.Vertices.ToArray()).Center);
    }

    private string Counted(string size) => CountUp.At(null, size, _motion.At(_dims));
}
