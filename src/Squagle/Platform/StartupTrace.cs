using System.Diagnostics;

namespace Squagle.Platform;

/// <summary>Where start-up time goes: milliseconds since the process started at each step, for the test report.</summary>
public static class StartupTrace
{
    private static readonly DateTime Started = Process.GetCurrentProcess().StartTime;
    private static readonly List<(string Step, double Ms)> Steps = new();

    public static void Mark(string step)
    {
        lock (Steps) Steps.Add((step, (DateTime.Now - Started).TotalMilliseconds));
        SessionMarker.Note("step: " + step);
    }

    public static string Summary()
    {
        lock (Steps)
        {
            if (Steps.Count == 0) return "not measured";
            var parts = new List<string>();
            double last = 0;
            foreach (var (step, ms) in Steps)
            {
                parts.Add($"{step} +{ms - last:0}");
                last = ms;
            }
            return string.Join(", ", parts) + $" (total {last:0} ms)";
        }
    }

    /// <summary>Appends this start's steps to %LOCALAPPDATA%\Squagle\startup.log (last 50 starts kept), so CI and reports can read it.</summary>
    public static void Save()
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Squagle");
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, "startup.log");
            var lines = File.Exists(file) ? File.ReadAllLines(file).TakeLast(49).ToList() : new List<string>();
            lines.Add($"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {Summary()}");
            File.WriteAllLines(file, lines);
        }
        catch { }
    }
}
