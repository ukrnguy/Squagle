using Microsoft.UI.Xaml;

namespace Squagle;

/// <summary>Changing a number from the keyboard or the command box, and CI's check of how fast dragging draws.</summary>
public sealed partial class MainWindow
{
    private void ChangeNumber()
    {
        if (Surface.ChangeNumberByKeys() is { } message) ShowNotice(message);
    }

    private void StartDragTest()
    {
        var args = Environment.GetCommandLineArgs();
        int at = Array.IndexOf(args, "--drag-test");
        if (at < 0 || at + 1 >= args.Length) return;
        var wait = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        wait.Tick += (_, _) =>
        {
            wait.Stop();
            string result;
            try { result = Surface.RunDragTest(); }
            catch (Exception ex) { result = "FAILED " + ex; }
            File.WriteAllText(args[at + 1], result);
        };
        wait.Start();
    }
}
