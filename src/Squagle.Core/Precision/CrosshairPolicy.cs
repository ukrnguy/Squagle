using System.Numerics;

namespace Squagle.Precision;

/// <summary>Settings choice for the CAD crosshair on the canvas.</summary>
public enum CrosshairMode
{
    /// <summary>Never drawn.</summary>
    Off,
    /// <summary>Only for precise work: MEAS on, a ruler or protractor out, a box tool, or the pen held still (default).</summary>
    PrecisionOnly,
    /// <summary>Whenever the pen hovers, as before v0.16 (but still never while writing a word).</summary>
    Always,
}

/// <summary>
/// Decides when the hover crosshair shows. It used to show on every hover, so it flashed in the gaps between
/// letters. Now writing never shows it: it waits until the pen has hovered still for <see cref="StillMs"/>, and
/// never within <see cref="AfterLiftMs"/> of lifting the pen from a stroke, unless a precision mode is on.
/// </summary>
public sealed class CrosshairPolicy
{
    public const double StillMs = 300;
    public const double AfterLiftMs = 800;
    /// <summary>Hover jitter allowed while "still", in screen DIPs.</summary>
    public const float StillRadius = 4;

    private Vector2 _stillAt;
    private double _stillSince = double.NegativeInfinity;
    private double _liftedAt = double.NegativeInfinity;

    public CrosshairMode Mode { get; set; } = CrosshairMode.PrecisionOnly;

    /// <summary>The pen left the page after a stroke (or any pen-down gesture).</summary>
    public void Lifted(double nowMs) { _liftedAt = nowMs; _stillSince = double.NegativeInfinity; }

    /// <summary>The pen hovers at <paramref name="screen"/>.</summary>
    public void Hover(Vector2 screen, double nowMs)
    {
        if (double.IsNegativeInfinity(_stillSince) || Vector2.Distance(screen, _stillAt) > StillRadius)
        {
            _stillAt = screen;
            _stillSince = nowMs;
        }
    }

    /// <summary>The pen went out of range.</summary>
    public void Away() => _stillSince = double.NegativeInfinity;

    /// <summary>Whether to draw it now. <paramref name="precision"/>: MEAS, a ruler, or a box tool is on.</summary>
    public bool Visible(bool precision, double nowMs)
    {
        if (Mode == CrosshairMode.Off || double.IsNegativeInfinity(_stillSince)) return false;
        bool recentLift = nowMs - _liftedAt < AfterLiftMs;
        if (precision) return true;
        if (recentLift) return false;
        if (Mode == CrosshairMode.Always) return true;
        return nowMs - _stillSince >= StillMs;
    }

    /// <summary>Milliseconds until <see cref="Visible"/> may turn true with no further input, or null if never.</summary>
    public double? WaitMs(bool precision, double nowMs)
    {
        if (Mode == CrosshairMode.Off || double.IsNegativeInfinity(_stillSince) || Visible(precision, nowMs)) return null;
        double wait = Math.Max(0, _liftedAt + AfterLiftMs - nowMs);
        if (Mode == CrosshairMode.PrecisionOnly) wait = Math.Max(wait, _stillSince + StillMs - nowMs);
        return Math.Max(wait, 1);
    }
}
