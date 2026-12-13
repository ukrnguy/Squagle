using Microsoft.UI.Xaml;
using Squagle.Diagnostics;

namespace Squagle;

// Test reports save themselves to Documents\Squagle\Test reports: every 2 minutes, on close, and on
// "Copy report". Claude reads them from that folder, so nothing needs pasting.
public sealed partial class MainWindow
{
    private readonly DateTime _sessionStart = DateTime.Now;
    private TestReports? _reports;
    private readonly DispatcherTimer _reportTimer = new() { Interval = TimeSpan.FromMinutes(2) };

    private void StartReports()
    {
        if (IsCiRun()) return;
        _reports = new TestReports(TestReports.DefaultFolder(), _sessionStart, AppVersion);
        _reportTimer.Tick += (_, _) => SaveReport();
        _reportTimer.Start();
        // A first report shortly after start captures the start-up timings.
        var once = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        once.Tick += (_, _) => { once.Stop(); SaveReport(); };
        once.Start();
    }

    private void SaveReport()
    {
        if (_reports is null) return;
        try { _reports.Write(ReportText()); }
        catch (Exception ex) { Surface.Diagnostics.Log("Report not saved: " + ex.Message); }
    }

    private static bool IsCiRun() =>
        Environment.GetEnvironmentVariable("CI") == "true" ||
        Environment.GetCommandLineArgs().Any(a => a is "--sample-blocks" or "--selftest-recognition" or "--export-pdf");
}
