using System.Diagnostics;
using System.Text;

namespace Squagle.Code;

/// <summary>What running a Python cell produced: text output (stdout and errors) and saved figures.</summary>
public sealed record RunResult(string Output, IReadOnlyList<string> Figures, int ExitCode, bool TimedOut, TimeSpan Elapsed);

/// <summary>
/// Runs a Python code block with the Python installed on this PC, in its own folder, with a time limit.
/// matplotlib draws off-screen and every open figure is saved as a PNG so it can be added to the page.
/// </summary>
public static class PythonRunner
{
    public const int MaxOutputChars = 20000;

    // Runs the cell, then saves any matplotlib figures. The cell's own name is "__main__" like a script.
    private const string Wrapper = """
import os, sys, runpy
os.environ.setdefault("MPLBACKEND", "Agg")
_dir = os.path.dirname(os.path.abspath(__file__))
_cell = os.path.join(_dir, "cell.py")
try:
    runpy.run_path(_cell, run_name="__main__")
finally:
    _plt = sys.modules.get("matplotlib.pyplot")
    if _plt is not None:
        try:
            for _n in _plt.get_fignums():
                _plt.figure(_n).savefig(os.path.join(_dir, "figure%d.png" % _n), dpi=150, bbox_inches="tight")
        except Exception as _e:
            print("(Squagle couldn't save the figures: %s)" % _e, file=sys.stderr)
""";

    /// <summary>
    /// The first Python that really runs: <c>py -3</c> (the python.org launcher), then python and python3 on
    /// PATH. The Microsoft Store placeholder that only opens the Store fails the check and is skipped.
    /// </summary>
    public static async Task<string[]?> FindAsync(CancellationToken cancel = default)
    {
        string[][] candidates = OperatingSystem.IsWindows()
            ? [["py", "-3"], ["python"], ["python3"]]
            : [["python3"], ["python"]];
        foreach (var c in candidates)
        {
            try
            {
                var psi = Start(c, ["-c", "print(1)"], Path.GetTempPath());
                using var p = Process.Start(psi);
                if (p is null) continue;
                var outTask = p.StandardOutput.ReadToEndAsync(cancel);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                timeout.CancelAfter(TimeSpan.FromSeconds(8));
                try { await p.WaitForExitAsync(timeout.Token); }
                catch (OperationCanceledException) { TryKill(p); continue; }
                if (p.ExitCode == 0 && (await outTask).Trim() == "1") return c;
            }
            catch (System.ComponentModel.Win32Exception) { }
            catch (InvalidOperationException) { }
        }
        return null;
    }

    private static ProcessStartInfo Start(string[] python, string[] args, string workDir)
    {
        var psi = new ProcessStartInfo(python[0])
        {
            WorkingDirectory = workDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in python.Skip(1)) psi.ArgumentList.Add(a);
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        psi.Environment["PYTHONUNBUFFERED"] = "1";
        psi.Environment["MPLBACKEND"] = "Agg";
        return psi;
    }

    /// <summary>Runs <paramref name="code"/> in a fresh folder under <paramref name="workRoot"/>.</summary>
    public static async Task<RunResult> RunAsync(string[] python, string code, string workRoot, TimeSpan timeout, CancellationToken cancel = default)
    {
        var dir = Path.Combine(workRoot, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
        Directory.CreateDirectory(dir);
        await File.WriteAllTextAsync(Path.Combine(dir, "cell.py"), code, new UTF8Encoding(false), cancel);
        var wrapper = Path.Combine(dir, "run_cell.py");
        await File.WriteAllTextAsync(wrapper, Wrapper, new UTF8Encoding(false), cancel);

        var sw = Stopwatch.StartNew();
        var output = new StringBuilder();
        void Append(string? line)
        {
            if (line is null) return;
            lock (output)
                if (output.Length < MaxOutputChars) output.AppendLine(line);
        }
        using var p = new Process { StartInfo = Start(python, [wrapper], dir) };
        p.OutputDataReceived += (_, e) => Append(e.Data);
        p.ErrorDataReceived += (_, e) => Append(e.Data is null ? null : CleanTrace(e.Data, dir));
        p.Start();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        bool timedOut = false;
        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel))
        {
            limit.CancelAfter(timeout);
            try { await p.WaitForExitAsync(limit.Token); }
            catch (OperationCanceledException)
            {
                timedOut = !cancel.IsCancellationRequested;
                TryKill(p);
                await p.WaitForExitAsync(CancellationToken.None);
            }
        }
        p.WaitForExit(); // flush the output events
        string text;
        lock (output) text = output.ToString().TrimEnd();
        if (text.Length >= MaxOutputChars) text += "\n… (output cut short)";
        if (timedOut) text += (text.Length > 0 ? "\n" : "") + $"Stopped after {timeout.TotalSeconds:0} s.";
        var figures = Directory.GetFiles(dir, "figure*.png").OrderBy(f => f, StringComparer.Ordinal).ToList();
        return new RunResult(text, figures, timedOut ? -1 : p.ExitCode, timedOut, sw.Elapsed);
    }

    /// <summary>Tracebacks point at the hidden wrapper and temp folder; keep only the cell's own lines.</summary>
    private static string? CleanTrace(string line, string dir)
    {
        if (line.Contains("run_cell.py") || line.Contains("runpy.py") || line.Contains("<frozen runpy>")) return null;
        if (line.TrimStart().StartsWith("runpy.run_path(") || line.TrimStart().StartsWith("return _run_module_code(") ||
            line.TrimStart().StartsWith("_run_code(") || line.TrimStart().StartsWith("exec(code, run_globals)") ||
            line.TrimStart().StartsWith("^^^")) return null;
        return line.Replace(Path.Combine(dir, "cell.py"), "cell");
    }

    private static void TryKill(Process p)
    {
        try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
    }
}
