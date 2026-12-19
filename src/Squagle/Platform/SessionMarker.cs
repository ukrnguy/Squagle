using System.Diagnostics;

namespace Squagle.Platform;

/// <summary>
/// Leaves a trail for crashes that skip every managed handler (XAML fail-fast, code 0xc000027b): a
/// session.run file holds the start-up steps and the first-chance exceptions of the first minute, and is
/// deleted on a clean close. If it is still there at the next start, its contents go to crash.log, so a
/// crash on a real PC names what was happening.
/// </summary>
public static class SessionMarker
{
    private static readonly string Dir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Squagle");
    private static readonly string FilePath = Path.Combine(Dir, "session.run");
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static readonly object Gate = new();
    private static int _exceptions;
    private static bool _closed;

    /// <summary>Call first thing at start: reports an unclean previous run, then opens this run's trail.</summary>
    public static void Begin(string version)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            if (File.Exists(FilePath))
            {
                var previous = File.ReadAllText(FilePath);
                App.LogCrash("previous run ended without closing (crash, kill or power off). Its trail", new TrailException(previous));
            }
            File.WriteAllText(FilePath, $"started {DateTime.Now:yyyy-MM-dd HH:mm:ss} v{version} pid {Environment.ProcessId}\n");
            AppDomain.CurrentDomain.FirstChanceException += (_, e) =>
            {
                // Only the first minute and the first 40: enough to name a start-up crash, cheap afterwards.
                if (Clock.Elapsed.TotalSeconds > 60 || Interlocked.Increment(ref _exceptions) > 40) return;
                Note($"first-chance {e.Exception.GetType().Name}: {e.Exception.Message}");
            };
        }
        catch { }
    }

    /// <summary>One line in the trail, with the milliseconds since start.</summary>
    public static void Note(string line)
    {
        if (_closed) return;
        try
        {
            lock (Gate) File.AppendAllText(FilePath, $"+{Clock.ElapsedMilliseconds} ms  {line}\n");
        }
        catch { }
    }

    /// <summary>A clean close: no trail is left.</summary>
    public static void End()
    {
        _closed = true;
        try { lock (Gate) File.Delete(FilePath); } catch { }
    }

    private sealed class TrailException(string trail) : Exception(trail)
    {
        public override string ToString() => "\n" + Message.TrimEnd();
    }
}
