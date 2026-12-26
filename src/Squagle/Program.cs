using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
#if !STORE
using Velopack;
#endif

namespace Squagle;

/// <summary>
/// Our own entry point (instead of the one XAML generates) so the installer's hooks run first: Velopack
/// handles install, update and uninstall events here and exits before any window is made.
/// </summary>
public static class Program
{
    [DllImport("Microsoft.ui.xaml.dll")]
    private static extern void XamlCheckProcessRequirements();

    [STAThread]
    public static int Main(string[] args)
    {
        Platform.StartupTrace.Mark("runtime");
#if !STORE
        try
        {
            VelopackApp.Build().Run();
        }
        catch (Exception ex)
        {
            App.LogCrash("installer hooks", ex);
        }
#endif

        // Opened twice, the two would write over each other's undo history: show the one that is running instead.
        if (!Platform.SingleInstance.Claim()) return 0;

        Platform.SessionMarker.Begin(typeof(Program).Assembly.GetName().Version?.ToString() ?? "?");
        Platform.StartupTrace.Mark("installer check");
        XamlCheckProcessRequirements();
        WinRT.ComWrappersSupport.InitializeComWrappers();
        // Before there is any UI: opening the font lets window messages in (see SheetFont).
        Rendering.SheetFont.Open();
        Platform.StartupTrace.Mark("sheet font");
        Application.Start(p =>
        {
            var context = new Platform.QuietWaitContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            _ = new App();
        });
        return 0;
    }
}
