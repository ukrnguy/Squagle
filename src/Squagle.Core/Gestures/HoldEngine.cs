using System.Numerics;

namespace Squagle.Gestures;

/// <summary>
/// The pen's one smart habit: hold still. The pen counts as still while it stays within <see cref="Slop"/> screen
/// pixels of an anchor; after <see cref="FeedbackMs"/> a ring starts filling, and at <see cref="HoldMs"/> the hold
/// fires once. Moving further restarts it from the new spot. Pure: the caller passes times and positions.
/// </summary>
public sealed class HoldEngine
{
    public const float Slop = 4;
    public const double FeedbackMs = 150;
    public const int DefaultHoldMs = 400, MinHoldMs = 250, MaxHoldMs = 700;

    private Vector2 _anchor;
    private double _since;
    private bool _armed, _fired;

    public int HoldMs { get; set; } = DefaultHoldMs;

    /// <summary>True between <see cref="Start"/> and <see cref="Stop"/>, while a hold can still fire.</summary>
    public bool Armed => _armed && !_fired;

    public Vector2 Anchor => _anchor;

    /// <summary>The pen came down (or a new stroke began) at <paramref name="screen"/>.</summary>
    public void Start(Vector2 screen, double nowMs)
    {
        _anchor = screen;
        _since = nowMs;
        _armed = true;
        _fired = false;
    }

    public void Stop() => _armed = false;

    /// <summary>The pen moved. Leaving the slop circle restarts the hold from here. Returns true when it restarted.</summary>
    public bool Move(Vector2 screen, double nowMs)
    {
        if (!Armed) return false;
        if (Vector2.Distance(screen, _anchor) < Slop) return false;
        _anchor = screen;
        _since = nowMs;
        return true;
    }

    /// <summary>How full the hold ring is: 0 until <see cref="FeedbackMs"/>, then up to 1 at <see cref="HoldMs"/>.</summary>
    public float Progress(double nowMs)
    {
        if (!Armed) return 0;
        double held = nowMs - _since;
        if (held <= FeedbackMs) return 0;
        return (float)Math.Clamp((held - FeedbackMs) / Math.Max(1, HoldMs - FeedbackMs), 0, 1);
    }

    /// <summary>True exactly once, when the pen has been still for <see cref="HoldMs"/>.</summary>
    public bool Poll(double nowMs)
    {
        if (!Armed || nowMs - _since < HoldMs) return false;
        _fired = true;
        return true;
    }
}
