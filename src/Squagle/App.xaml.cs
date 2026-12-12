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
        UnhandledException += (_, e) => LogCrash("UI thread", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => LogCrash("background", e.ExceptionObject as Exception);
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

    public static void LogCrash(string where, Exception? ex)
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(CrashLogPath)!);
            File.AppendAllText(CrashLogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {where}: {ex}\n\n");
        }
        catch
        {
            // Never let logging hide the original problem.
        }
    }
}
