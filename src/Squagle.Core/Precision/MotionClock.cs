namespace Squagle.Precision;

/// <summary>
/// The one clock behind the page's small motions (build 4): 120 ms, fast then slow, and over at once when the pen
/// touches the page. A motion that is off, stopped or finished reads 1, so callers draw the end state.
/// </summary>
/// <param name="now">Milliseconds.</param>
public sealed class MotionClock(Func<double> now)
{
    public const double Duration = 120;

    /// <summary>One motion. The default value is one that is already over.</summary>
    public readonly record struct Run(long Id, double Start);

    private long _last, _stopped;
    private Run _latest;

    public bool Enabled { get; set; } = true;

    public Run Start() => _latest = Enabled ? new Run(++_last, now()) : default;

    /// <summary>How far a motion is, 0 to 1, eased out.</summary>
    public float At(Run run)
    {
        if (!Enabled || run.Id <= _stopped) return 1;
        double t = Math.Clamp((now() - run.Start) / Duration, 0, 1);
        return (float)(1 - Math.Pow(1 - t, 3));
    }

    /// <summary>Whether another frame is needed.</summary>
    public bool Moving => At(_latest) < 1;

    /// <summary>Everything jumps to its end.</summary>
    public void Stop() => _stopped = _last;
}
