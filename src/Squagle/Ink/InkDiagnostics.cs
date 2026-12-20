using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Squagle.Ink;

/// <summary>
/// Live numbers for the test run: what the pen reports, how fast ink reaches the screen,
/// and how many palm contacts were ignored. Latency samples are bucketed by
/// laptop/tablet mode and UI effects on/off so one session covers the whole test matrix.
/// </summary>
public sealed class InkDiagnostics
{
    private const int MaxSamplesPerBucket = 50_000;
    private readonly Dictionary<string, List<double>> _latency = new();
    private readonly Queue<string> _events = new();
    private int _pointsThisSecond, _presentsThisSecond;
    private long _secondStart = Stopwatch.GetTimestamp();

    // Last pen report
    public string Device { get; set; } = "-";
    public float Pressure { get; set; }
    public float TiltX { get; set; }
    public float TiltY { get; set; }
    public bool InContact { get; set; }
    public bool InRange { get; set; }
    public bool Barrel { get; set; }
    public bool Eraser { get; set; }
    public bool Inverted { get; set; }
    public string Gesture { get; set; } = "-";

    public int ActiveTouches { get; set; }
    public int PalmsRejected { get; set; }
    public Dictionary<Squagle.Ink.PalmReason, int> PalmReasons { get; } = new();
    public int PointsPerSecond { get; private set; }
    public int PresentsPerSecond { get; private set; }
    public double LastLatencyMs { get; private set; } = double.NaN;
    public bool ClockMismatch { get; private set; }
    public string CurrentBucket { get; set; } = "laptop, effects on";

    public void CountPoints(int n) { _pointsThisSecond += n; Roll(); }

    /// <summary>Microseconds on the same clock as PointerPoint.Timestamp (QPC based).</summary>
    public static ulong NowMicroseconds() =>
        (ulong)(Stopwatch.GetTimestamp() * (1_000_000.0 / Stopwatch.Frequency));

    /// <summary>Called right after Present with the timestamp of the newest pen point drawn.</summary>
    public void RecordPresent(ulong newestInputTimestampUs, bool inking)
    {
        _presentsThisSecond++;
        Roll();
        if (!inking || newestInputTimestampUs == 0) return;

        double ms = ((double)NowMicroseconds() - newestInputTimestampUs) / 1000.0;
        if (ms < 0 || ms > 1000)
        {
            // The pointer clock doesn't match ours on this machine; don't report garbage.
            ClockMismatch = true;
            return;
        }
        ClockMismatch = false;
        LastLatencyMs = ms;
        if (!_latency.TryGetValue(CurrentBucket, out var list))
            _latency[CurrentBucket] = list = new List<double>();
        if (list.Count < MaxSamplesPerBucket) list.Add(ms);
    }

    // Pan, zoom and rotate: how long each frame took to build and present.
    private readonly List<double> _panFrames = new();

    public void RecordPanFrame(double ms)
    {
        if (_panFrames.Count < MaxSamplesPerBucket) _panFrames.Add(ms);
    }

    public (double median, double p95, int n) PanStats()
    {
        if (_panFrames.Count == 0) return (double.NaN, double.NaN, 0);
        var sorted = _panFrames.OrderBy(x => x).ToArray();
        return (sorted[sorted.Length / 2], sorted[(int)(sorted.Length * 0.95)], sorted.Length);
    }

    public void ResetPanStats() => _panFrames.Clear();

    public int TilesDrawn { get; set; }
    public int TilesInMemory { get; set; }
    /// <summary>Tile zoom and DPI against the view's: "exact" means ink is drawn 1:1, never stretched.</summary>
    public string Sharpness { get; set; } = "";

    public void Log(string message)
    {
        _events.Enqueue($"{DateTime.Now:HH:mm:ss}  {message}");
        while (_events.Count > 6) _events.Dequeue();
    }

    public IEnumerable<string> RecentEvents => _events;

    public (double median, double p95, int n) Stats(string bucket)
    {
        if (!_latency.TryGetValue(bucket, out var list) || list.Count == 0) return (double.NaN, double.NaN, 0);
        var sorted = list.OrderBy(x => x).ToArray();
        return (sorted[sorted.Length / 2], sorted[(int)(sorted.Length * 0.95)], sorted.Length);
    }

    public string BuildReport(string extra)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Squagle test report");
        sb.AppendLine($"Date: {DateTime.Now:yyyy-MM-dd HH:mm}");
        sb.AppendLine($"Windows: {Environment.OSVersion.VersionString}, {RuntimeInformation.ProcessArchitecture}");
        sb.AppendLine(extra);
        sb.AppendLine();
        sb.AppendLine("Squagle draw time (ms): from Windows handing over a pen point to presenting it, while inking:");
        if (_latency.Count == 0) sb.AppendLine("  no samples yet" + (ClockMismatch ? " (pointer clock mismatch)" : ""));
        foreach (var bucket in _latency.Keys.OrderBy(k => k))
        {
            var (median, p95, n) = Stats(bucket);
            sb.AppendLine($"  {bucket}: median {median:0.0}, 95th percentile {p95:0.0}, samples {n}");
        }
        var (pm, pp, pn) = PanStats();
        sb.AppendLine(pn > 0
            ? $"Pan and zoom frame time (ms): median {pm:0.0}, 95th percentile {pp:0.0}, frames {pn} (under 16.7 = 60 fps)"
            : "Pan and zoom frame time: no samples yet");
        sb.AppendLine($"Palm contacts ignored: {PalmsRejected}" + (PalmReasons.Count > 0
            ? " (" + string.Join(", ", PalmReasons.OrderBy(r => r.Key).Select(r => r.Key switch
            {
                Squagle.Ink.PalmReason.PenInRange => "pen in range",
                Squagle.Ink.PalmReason.AfterPen => "just after the pen left",
                Squagle.Ink.PalmReason.PalmSize => "palm-sized",
                _ => "below-right of the pen",
            } + $" {r.Value}")) + ")" : ""));
        sb.AppendLine($"Pen report rate seen: {PointsPerSecond} points/s, presents: {PresentsPerSecond}/s");
        sb.AppendLine();
        sb.AppendLine("Recent events:");
        foreach (var e in _events) sb.AppendLine("  " + e);
        return sb.ToString();
    }

    /// <summary>Called by the panel's timer so the per-second rates drop to 0 when idle.</summary>
    public void Tick() => Roll();

    private void Roll()
    {
        long now = Stopwatch.GetTimestamp();
        if (now - _secondStart < Stopwatch.Frequency) return;
        PointsPerSecond = _pointsThisSecond;
        PresentsPerSecond = _presentsThisSecond;
        _pointsThisSecond = _presentsThisSecond = 0;
        _secondStart = now;
    }
}
