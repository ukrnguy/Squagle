using Microsoft.UI.Xaml;

namespace Squagle;

/// <summary>Inserting and turning 3D pictures from the menus, keyboard or command box, and CI's checks of them.</summary>
public sealed partial class MainWindow
{
    private void Turn3DGraph()
    {
        if (Surface.Turn3DByKeys() is { } message) ShowNotice(message);
    }

    private void Insert3DVectors() => Surface.InsertPanelBlock(Ink.BlockKind.Scene3D, text: "F1 = 3i + 4j + 5k kN\nF2 = (2, -3, 1) kN\nsum");
    private void Insert3DSolid() => Surface.InsertPanelBlock(Ink.BlockKind.Scene3D, text: "cylinder r=1 h=3 m");

    private void StartGraph3DTest() => StartSurfaceTest("--graph3d-test", () => Surface.RunGraph3DTest());
    private void StartScene3DTest() => StartSurfaceTest("--scene3d-test", () => Surface.RunScene3DTest());

    private void StartSurfaceTest(string option, Func<string> run)
    {
        var args = Environment.GetCommandLineArgs();
        int at = Array.IndexOf(args, option);
        if (at < 0 || at + 1 >= args.Length) return;
        var wait = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        wait.Tick += (_, _) =>
        {
            wait.Stop();
            string result;
            _diagToggle.IsChecked = false; // the test panel would cover the pictures
            try { result = run(); }
            catch (Exception ex) { result = "FAILED " + ex; }
            File.WriteAllText(args[at + 1], result);
        };
        wait.Start();
    }
}
