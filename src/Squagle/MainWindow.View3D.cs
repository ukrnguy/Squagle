using Microsoft.UI.Xaml;

namespace Squagle;

/// <summary>Turning a 3D graph from the keyboard or the command box, and CI's check of how fast turning draws.</summary>
public sealed partial class MainWindow
{
    private void Turn3DGraph()
    {
        if (Surface.Turn3DByKeys() is { } message) ShowNotice(message);
    }

    private void StartGraph3DTest()
    {
        var args = Environment.GetCommandLineArgs();
        int at = Array.IndexOf(args, "--graph3d-test");
        if (at < 0 || at + 1 >= args.Length) return;
        var wait = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        wait.Tick += (_, _) =>
        {
            wait.Stop();
            string result;
            _diagToggle.IsChecked = false; // the test panel would cover the graphs
            try { result = Surface.RunGraph3DTest(); }
            catch (Exception ex) { result = "FAILED " + ex; }
            File.WriteAllText(args[at + 1], result);
        };
        wait.Start();
    }
}
