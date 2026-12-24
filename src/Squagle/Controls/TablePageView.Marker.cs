using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Input;
using Squagle.Ink;
using Squagle.Rendering;
using Squagle.Table;

namespace Squagle.Controls;

/// <summary>
/// Build 14: the marker on a friend's page. The pen always marks; a finger or the mouse marks while <see cref="MarkWithAny"/>
/// is on, and a second finger still zooms. A line goes to the table when the pen lifts.
/// </summary>
public sealed partial class TablePageView
{
    private const int LongestLine = 1200;

    private Stroke? _line;
    private uint _linePointer;
    private bool _penMove;

    /// <summary>A finished line, in the page's own coordinates.</summary>
    public event Action<IReadOnlyList<InkPoint>>? Marked;
    /// <summary>The marks to show: everyone's on this page, mine too.</summary>
    public Func<IReadOnlyList<TableMark>>? Marks { get; set; }
    public uint MarkColour { get; set; } = TableRoom.Colours[0];
    /// <summary>The mouse and a finger draw instead of moving the page.</summary>
    public bool MarkWithAny { get; set; }

    /// <summary>Draws the fading marks again.</summary>
    public void Refresh() => _canvas.Invalidate();

    /// <summary>A ring round what is in the middle: the marker for people on a keyboard.</summary>
    public void MarkMiddle()
    {
        if (Page is not { Arrived: true }) return;
        var c = _view.ToWorld(new Vector2((float)ActualWidth / 2, (float)ActualHeight / 2));
        float r = 40 / _view.Scale;
        Marked?.Invoke(Enumerable.Range(0, 41).Select(i => new InkPoint(c.X + r * MathF.Cos(i * MathF.Tau / 40), c.Y + r * MathF.Sin(i * MathF.Tau / 40), 0.5f)).ToList());
        Refresh();
    }

    private void SetUpMarker()
    {
        PointerPressed += (_, e) =>
        {
            if (_line is not null && e.Pointer.PointerId != _linePointer) { (_line, _penMove) = (null, false); Refresh(); return; } // two fingers: a zoom after all
            if (Page is not { Arrived: true } || !MarkWithAny && e.Pointer.PointerDeviceType != PointerDeviceType.Pen) return;
            if (!CapturePointer(e.Pointer)) return;
            StartLine();
            (_linePointer, _penMove) = (e.Pointer.PointerId, true);
            AddPoints(e);
        };
        PointerMoved += (_, e) => { if (_line is not null && e.Pointer.PointerId == _linePointer) AddPoints(e); };
        PointerReleased += (_, e) => { if (e.Pointer.PointerId == _linePointer) EndLine(send: true); };
        PointerCanceled += (_, e) => { if (e.Pointer.PointerId == _linePointer) EndLine(send: false); };
        PointerCaptureLost += (_, e) => { if (e.Pointer.PointerId == _linePointer) EndLine(send: true); };
        // A quick pen line must not throw the page about after the pen has lifted.
        ManipulationStarted += (_, _) => _penMove = _line is not null;
        ManipulationInertiaStarting += (_, e) => { if (_penMove) e.TranslationBehavior.DesiredDeceleration = 1000; };
    }

    private void StartLine() => _line = new Stroke(MarkColour, 3, false);

    private void AddPoints(PointerRoutedEventArgs e)
    {
        var points = e.GetIntermediatePoints(this);
        for (int i = points.Count - 1; i >= 0; i--) // newest first
        {
            var at = _view.ToWorld(new Vector2((float)points[i].Position.X, (float)points[i].Position.Y));
            var p = new InkPoint(at.X, at.Y, points[i].Properties.Pressure);
            if (_line!.Points.Count > 0 && _line.Points[^1] is var last && Vector2.Distance(new(last.X, last.Y), at) < 1 / _view.Scale) continue;
            _line.Add(p);
            if (_line.Points.Count < LongestLine) continue;
            Marked?.Invoke(_line.Points);
            StartLine();
            _line.Add(p);
        }
        e.Handled = true;
        Refresh();
    }

    private void EndLine(bool send)
    {
        if (_line is not { } line) return;
        _line = null;
        ReleasePointerCaptures();
        if (send && line.Points.Count > 0) Marked?.Invoke(line.Points);
        Refresh();
    }

    private void DrawMarker(CanvasDrawingSession ds)
    {
        if (Marks?.Invoke() is { Count: > 0 } marks) TablePictures.DrawMarks(ds, marks, DateTime.UtcNow);
        if (_line is { Points.Count: > 0 } line) TablePictures.DrawMark(ds, line);
    }
}
