using Squagle.Code;

namespace Squagle;

/// <summary>The selection bar's Run button for Python code blocks.</summary>
public sealed partial class MainWindow
{
    private string[]? _python;
    private bool _running;

    private static string PythonWorkFolder => Path.Combine(Path.GetTempPath(), "Squagle", "python");

    private async Task RunSelectedPythonAsync()
    {
        if (_running || Surface.SelectedPythonBlock is not { } block || block.Block is not Ink.CodeContent code) return;
        _running = true;
        try
        {
            if (_python is null)
            {
                ShowNotice("Looking for Python…");
                _python = await PythonRunner.FindAsync();
                if (_python is null)
                {
                    ShowNotice("No Python found. Install it from python.org (tick \"Add to PATH\"), then: py -m pip install numpy matplotlib");
                    return;
                }
                Surface.Diagnostics.Log("Python: " + string.Join(' ', _python));
            }
            ShowNotice("Running…");
            var result = await PythonRunner.RunAsync(_python, code.Source, PythonWorkFolder, TimeSpan.FromSeconds(60));
            Surface.Diagnostics.Log($"Python run: exit {result.ExitCode} in {result.Elapsed.TotalMilliseconds:0} ms, {result.Figures.Count} figure(s)");
            string output = result.Output.Length > 0 ? result.Output : result.ExitCode == 0 ? "(no output)" : $"(exit code {result.ExitCode})";
            var updated = Surface.SetCodeOutput(block, output);
            if (result.Figures.Count > 0)
            {
                var pngs = new List<byte[]>();
                foreach (var f in result.Figures) pngs.Add(await File.ReadAllBytesAsync(f));
                await Surface.AddFiguresBelowAsync(updated, pngs);
            }
            ShowNotice(result.TimedOut ? "Stopped: it ran for more than a minute"
                : result.ExitCode == 0 ? $"Ran in {result.Elapsed.TotalSeconds:0.0} s" + (result.Figures.Count > 0 ? $", {result.Figures.Count} figure(s) added" : "")
                : "It stopped with an error: see under the code");
        }
        catch (Exception ex)
        {
            Surface.Diagnostics.Log("Python run failed: " + ex.Message);
            ShowNotice("Couldn't run Python: " + ex.Message);
        }
        finally
        {
            _running = false;
        }
    }
}
