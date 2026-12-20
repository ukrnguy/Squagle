using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.UI.Input;
using Squagle.Ink;
using Squagle.Objects;
using Squagle.Precision;
using Windows.Foundation;
using Windows.UI;

namespace Squagle.Controls;

/// <summary>
/// The smarter pen (v0.17 part B): writing is told apart from drawing so a pause mid-word never snaps, a firm press
/// snaps without waiting, a very light stroke that snaps becomes a construction line, a tilted pen shades (and shading
/// inside a closed shape hatches it), hovering shows the snap point the pen would land on, and the upper button's tap
/// does what fits the selection.
/// </summary>
public sealed partial class InkSurface
{
    /// <summary>Raw pressure (0-1) that counts as a firm press; 0 = off until calibrated.</summary>
    public float FirmPress { get; set; }
    public bool LightConstruction { get; set; } = true;
    public bool TiltShading { get; set; } = true;
    public bool HoverPreview { get; set; } = true;
    public bool WritingGuard { get; set; } = true;

    public enum UpperContext { None, Shape, Ink }

    /// <summary>Upper button tapped while hovering with something selected: the app shows what fits it.</summary>
    public event Action<Point, UpperContext>? UpperButtonTapped;

    /// <summary>Strokes the hand pressed, rejected and drew today, for the test report.</summary>
    public int FirmSnaps { get; private set; }
    public int LightConstructions { get; private set; }
    public int HatchFills { get; private set; }
    public int WritingHoldsIgnored { get; private set; }

    private readonly List<float> _rawPressures = new();
    private float _rawPeak;
    private readonly Queue<float> _peaks = new();
    private readonly List<RecentStroke> _recentStrokes = new();
    private bool _shading;
    private bool _firmSnapped;
    private bool _lightStroke;
    private double _strokeStartClock;
    private Action<float?>? _calibrate;
    private readonly List<float> _calibrationPeaks = new();
    private (BindKind Kind, Vector2 At)? _hoverSnap;

    /// <summary>The next three strokes are firm presses: their peaks set the firm-press threshold.</summary>
    public void StartFirmCalibration(Action<float?> done)
    {
        _calibrationPeaks.Clear();
        _calibrate = done;
        Diagnostics.Log("Firm-press calibration started");
    }

    public void CancelFirmCalibration()
    {
        _calibrate = null;
        _calibrationPeaks.Clear();
    }

    public bool Calibrating => _calibrate is not null;

    /// <summary>The usual stroke peak (raw pressure) for this hand today.</summary>
    public float UsualPressure => PenSense.Usual(_peaks);

    private void PenStrokeStarted(PointerPoint pt)
    {
        _rawPressures.Clear();
        _rawPeak = 0;
        _shading = false;
        _firmSnapped = false;
        _lightStroke = false;
        _hoverSnap = null;
        _strokeStartClock = ClockMs;
        PenRaw(pt.Properties.Pressure);
        if (_calibrate is not null) StopHold();
    }

    private void PenRaw(float pressure)
    {
        _rawPressures.Add(pressure);
        if (_rawPressures.Count > 64) _rawPressures.RemoveAt(0);
        _rawPeak = MathF.Max(_rawPeak, pressure);
    }

    /// <summary>A point was added to the wet stroke: tilt shading and firm-press snapping.</summary>
    private void PenSampled(PointerPoint p)
    {
        PenRaw(p.Properties.Pressure);
        if (_wet is null || _snapped is not null || _calibrate is not null) return;
        if (!_shading && TiltShading && !_wet.IsHighlighter && _wet.Points.Count == 5 && PenSense.IsFlat(_wet.Points))
            StartShading();
        if (_shading) return;
        if (FirmPress > 0 && ShapeSnapping && !_firmSnapped && _wetPathScreen >= 20
            && PenSense.IsFirm(_rawPressures, FirmPress) && !LooksLikeWriting())
        {
            _firmSnapped = true;
            StopHold();
            SnapHeldStroke();
            if (_snapped is not null)
            {
                FirmSnaps++;
                Diagnostics.Log($"Firm press ({_rawPressures[^1]:0.00}): snapped without waiting");
            }
        }
    }

    /// <summary>A pen tilted flat shades: a wide, translucent stroke that never snaps.</summary>
    private void StartShading()
    {
        var old = _wet!;
        var first = old.Points[0];
        float factor = PenSense.ShadingWidthFactor(PenSense.TiltDegrees(first.TiltX, first.TiltY));
        var shade = new Stroke((old.Color & 0x00FFFFFF) | 0x60000000, old.Width * factor, false);
        foreach (var pt in old.Points) shade.Add(pt);
        _wet = shade;
        _shading = true;
        StopHold();
        _pendingRing = null;
        Diagnostics.Log($"Pen tilted flat: shading at {factor:0.0}x width");
    }

    /// <summary>Is the wet stroke handwriting? Then a pause is a pause, not a request to snap.</summary>
    private bool LooksLikeWriting() =>
        WritingGuard && _wet is not null
        && PenSense.Classify(_wet.Points, _strokeStartClock, ClockMs, _recentStrokes) == StrokeIntent.Writing;

    /// <summary>
    /// The pen lifted with a stroke: calibration presses are consumed, shading inside a closed shape hatches it,
    /// and the stroke's peak joins this hand's history. True when the stroke was consumed.
    /// </summary>
    private bool PenStrokeEnding(Stroke stroke)
    {
        if (_calibrate is { } done)
        {
            _calibrationPeaks.Add(_rawPeak);
            Diagnostics.Log($"Calibration press {_calibrationPeaks.Count}: peak {_rawPeak:0.00}");
            if (_calibrationPeaks.Count >= 3)
            {
                var threshold = PenSense.FirmThreshold(_calibrationPeaks, UsualPressure);
                _calibrate = null;
                _calibrationPeaks.Clear();
                done(threshold);
            }
            return true;
        }

        float usual = UsualPressure;
        _lightStroke = LightConstruction && !_shading && PenSense.IsLight(_rawPeak, usual);
        if (_rawPeak > 0)
        {
            _peaks.Enqueue(_rawPeak);
            while (_peaks.Count > 40) _peaks.Dequeue();
        }
        _recentStrokes.Add(new RecentStroke(stroke.Bounds, _strokeStartClock, ClockMs));
        if (_recentStrokes.Count > 12) _recentStrokes.RemoveAt(0);

        return _shading && TryHatch(stroke);
    }

    /// <summary>Shading that lies mostly inside a closed shape fills that shape with hatching instead.</summary>
    private bool TryHatch(Stroke shading)
    {
        Stroke? target = null;
        float best = float.MaxValue;
        foreach (var s in Document.Strokes)
        {
            if (s.Smart is not { Graph: null } o || !o.Geometry.IsClosed || !s.Bounds.Intersects(shading.Bounds)) continue;
            var outline = o.Geometry.Outline();
            if (PenSense.ShareInside(shading.Points, outline) < 0.8f) continue;
            float area = s.Bounds.Width * s.Bounds.Height;
            if (area < best) { best = area; target = s; }
        }
        if (target?.Smart is not { } smart) return false;
        var hatched = Stroke.ForSmart(smart with { Style = smart.Style with { Fill = FillStyle.Hatch } }, target.Color, target.Width, target.IsHighlighter);
        hatched.GroupId = target.GroupId;
        Document.Remove(target);
        Document.Add(hatched);
        Document.Commit(new ReplaceOp(new[] { target }, new[] { hatched }));
        HatchFills++;
        Diagnostics.Log("Shading inside a closed shape: hatched it");
        return true;
    }

    /// <summary>A light stroke that snapped becomes a construction line: thin, dashed, left out of exports.</summary>
    private void MaybeConstruction(Stroke shape)
    {
        if (!_lightStroke || shape.Smart is not { } o) return;
        shape.Smart = o with { Style = o.Style with { Construction = true } };
        LightConstructions++;
        Diagnostics.Log($"Light stroke (peak {_rawPeak:0.00}, usual {UsualPressure:0.00}): construction line");
    }

    /// <summary>Upper button tapped while hovering: properties for a shape, convert for ink, else the tool wheel.</summary>
    private void UpperTapped(Point at)
    {
        var ctx = SelectedShape is not null ? UpperContext.Shape
            : SelectedInk.Any(s => !s.IsShape) ? UpperContext.Ink
            : UpperContext.None;
        Diagnostics.Log($"Upper button tap: {(ctx == UpperContext.None ? "tool wheel" : ctx == UpperContext.Shape ? "shape properties" : "convert ink")}");
        if (ctx == UpperContext.None) ToolWheelRequested?.Invoke(at);
        else UpperButtonTapped?.Invoke(at, ctx);
    }

    // ------------------------------------------------------------------ hover snap preview

    /// <summary>While hovering with the pen tool, the snap point under the tip is marked before you touch down.</summary>
    private void UpdateHoverSnap(Vector2 screen)
    {
        var before = _hoverSnap;
        _hoverSnap = null;
        if (HoverPreview && ShapeSnapping && _hoverEffectiveTool == InkTool.Pen)
        {
            var world = _view.ToWorld(screen);
            float tol = BindTolerance;
            var area = new RectF(world.X - tol, world.Y - tol, 2 * tol, 2 * tol);
            float bestD = tol;
            foreach (var p in ShapeBinder.SnapPoints(NearbyShapes(area)))
            {
                float d = Vector2.Distance(p.At, world);
                if (d <= bestD) { bestD = d; _hoverSnap = p; }
            }
        }
        if (before != _hoverSnap) Render();
    }

    private void DrawHoverSnap(CanvasDrawingSession ds)
    {
        if (_hoverSnap is not { } snap || _gesture != Gesture.None || _hoverScreen is null) return;
        var p = _view.ToScreen(snap.At);
        var c = Color.FromArgb(255, 0xD0, 0x5D, 0x28);
        switch (snap.Kind)
        {
            case BindKind.Center:
                ds.DrawCircle(p, 5, c, 1.5f);
                ds.DrawLine(p - new Vector2(3, 0), p + new Vector2(3, 0), c, 1);
                ds.DrawLine(p - new Vector2(0, 3), p + new Vector2(0, 3), c, 1);
                break;
            case BindKind.Midpoint:
                ds.DrawLine(p + new Vector2(0, -5), p + new Vector2(5, 4), c, 1.5f);
                ds.DrawLine(p + new Vector2(5, 4), p + new Vector2(-5, 4), c, 1.5f);
                ds.DrawLine(p + new Vector2(-5, 4), p + new Vector2(0, -5), c, 1.5f);
                break;
            default:
                ds.DrawRectangle(p.X - 4.5f, p.Y - 4.5f, 9, 9, c, 1.5f);
                break;
        }
    }
}
