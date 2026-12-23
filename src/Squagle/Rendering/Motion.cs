using System.Diagnostics;
using System.Runtime.InteropServices;
using Squagle.Precision;
using Windows.UI.ViewManagement;

namespace Squagle.Rendering;

/// <summary>
/// The page's one motion helper (build 4): 120 ms, over at once on pen down, and off with Squagle's Motion setting or
/// Windows' own animation setting. Ink never goes through it. Also plays the quiet tick.
/// </summary>
internal sealed class Motion
{
    private readonly MotionClock _clock = new(() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency);
    private readonly UISettings _windows = new();
    private byte[]? _tick;

    /// <summary>Squagle's Motion setting.</summary>
    public bool On { get; set; } = true;
    /// <summary>The quiet tick's setting.</summary>
    public bool Sound { get; set; }

    public bool Moving => _clock.Moving;
    public float At(MotionClock.Run run) => _clock.At(run);
    public void Stop() => _clock.Stop();

    public MotionClock.Run Start()
    {
        _clock.Enabled = On && _windows.AnimationsEnabled;
        return _clock.Start();
    }

    /// <summary>Plays the tick on another thread, so the pen never waits for the sound device.</summary>
    public void Tick()
    {
        if (!Sound) return;
        var wav = _tick ??= TickSound.Wav();
        _ = Task.Run(() => PlaySound(wav, IntPtr.Zero, SND_MEMORY | SND_NODEFAULT));
    }

    private const uint SND_NODEFAULT = 0x2, SND_MEMORY = 0x4;

    [DllImport("winmm.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PlaySound(byte[] sound, IntPtr module, uint flags);
}
