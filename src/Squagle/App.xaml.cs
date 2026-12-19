using Microsoft.UI.Xaml;

namespace Squagle;

public partial class App : Application
{
    private Window? _window;

    /// <summary>Crashes are written here so a test run can report what went wrong.</summary>
    public static string CrashLogPath { get; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Squagle", "crash.log");

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            LogCrash("UI thread", e.Exception);
            // Notes are saved as they're written, so carrying on beats closing: without Handled, WinUI ends the
            // app with a fail-fast (0xc000027b) that no other handler sees.
            e.Handled = true;
            Recovered?.Invoke(e.Exception?.Message ?? "unknown error");
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => LogCrash("background", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            LogCrash("background task", e.Exception);
            e.SetObserved();
        };
    }

    protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        try
        {
            Platform.StartupTrace.Mark("XAML ready");
            _window = new MainWindow();
            _window.Activate();
            Platform.StartupTrace.Mark("activated");
        }
        catch (Exception ex)
        {
            LogCrash("startup", ex);
            throw;
        }
    }

    /// <summary>An error was caught and the app kept running; the window shows a quiet notice.</summary>
    public static event Action<string>? Recovered;

    public static void LogCrash(string where, Exception? ex)
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(CrashLogPath)!);
            // Keep the newest half when it passes 1 MB.
            var info = new FileInfo(CrashLogPath);
            if (info.Exists && info.Length > 1_000_000)
            {
                var text = File.ReadAllText(CrashLogPath);
                File.WriteAllText(CrashLogPath, text[(text.Length / 2)..]);
            }
            File.AppendAllText(CrashLogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {where}: {ex}\n\n");
            Platform.SessionMarker.Note("crash logged: " + where);
        }
        catch
        {
            // Never let logging hide the original problem.
        }
    }
}
