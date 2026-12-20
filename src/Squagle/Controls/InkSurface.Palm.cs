using System.Numerics;
using Squagle.Ink;

namespace Squagle.Controls;

/// <summary>
/// Palm rejection (v0.17 part C): touch stays off a moment after the pen leaves range, a touch that starts below and
/// right of the last stroke (where a right hand rests) is ignored for a few seconds, and the palm size is learned
/// from a one-minute calibration instead of a fixed 70 px.
/// </summary>
public sealed partial class InkSurface
{
    /// <summary>Learned palm size in px (0 = default 70).</summary>
    public float PalmSize { get; set; }
    public bool PalmZone { get; set; } = true;
    public int PalmGraceMs { get; set; } = PalmGuard.DefaultGraceMs;

    private long _penStrokeEndedAt;
    private Action<float?>? _palmCalibrate;
    private readonly List<float> _calPalms = new();
    private readonly List<float> _calFingers = new();
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _palmTimer;

    private bool InPalmZone(Vector2 touch) =>
        PalmZone && _penStrokeEndedAt != 0 && PalmGuard.InHandZone(touch, _lastPenScreen, MsSince(_penStrokeEndedAt));

    /// <summary>
    /// For <paramref name="seconds"/>: touches while the pen is near are palms, touches with the pen away are
    /// fingers. Then the palm size is learned between the two (null when they couldn't be told apart).
    /// </summary>
    public void StartPalmCalibration(Action<float?> done, int seconds = 60)
    {
        _calPalms.Clear();
        _calFingers.Clear();
        _palmCalibrate = done;
        _palmTimer ??= Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
        _palmTimer.IsRepeating = false;
        _palmTimer.Interval = TimeSpan.FromSeconds(seconds);
        _palmTimer.Tick -= OnPalmCalibrationEnd;
        _palmTimer.Tick += OnPalmCalibrationEnd;
        _palmTimer.Start();
        Diagnostics.Log($"Palm calibration started ({seconds} s)");
    }

    public bool PalmCalibrating => _palmCalibrate is not null;

    private void OnPalmCalibrationEnd(object? sender, object e)
    {
        _palmTimer?.Stop();
        if (_palmCalibrate is not { } done) return;
        _palmCalibrate = null;
        var size = PalmGuard.LearnPalmSize(_calPalms, _calFingers);
        Diagnostics.Log($"Palm calibration: {_calPalms.Count} palm and {_calFingers.Count} finger contacts, size {(size is { } s ? s.ToString("0") + " px" : "not learned")}");
        done(size);
    }

    private void PalmCalibrationSample(Windows.Foundation.Rect contact)
    {
        if (_palmCalibrate is null) return;
        float size = (float)Math.Max(contact.Width, contact.Height);
        if (size <= 0) return;
        (PenNear ? _calPalms : _calFingers).Add(size);
    }
}
