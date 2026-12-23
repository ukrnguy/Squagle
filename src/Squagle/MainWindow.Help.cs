using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Squagle.Diagnostics;
using Windows.ApplicationModel.DataTransfer;

namespace Squagle;

/// <summary>Settings, Help and about: the privacy page, the licences, and Send report.</summary>
public sealed partial class MainWindow
{
    private IEnumerable<SettingRow> HelpRows()
    {
        const string Cat = "Help and about";
        yield return new(Cat, "Send report", "problem bug crash error support email contact", () => SettingButtons(
            "Shows what went wrong in Squagle, without anything from your pages. You read it first; nothing is sent on its own.",
            ("Send report...", () => _ = SendReportAsync())));
        yield return new(Cat, "Privacy", "privacy data internet network offline sent", () => SettingButtons(
            "What stays on your PC, and the few things that can leave it.",
            ("Read privacy page", () => _ = ShowDocAsync("Privacy", AppDocs.Privacy()))));
        yield return new(Cat, "Licences", "licence license open source fonts packages credits", () => SettingButtons(
            "The packages, fonts, model and data Squagle is built with.",
            ("Read licences", () => _ = ShowDocAsync("Licences", AppDocs.Licences(), AppDocs.LicenceTexts()))));
    }

    private async Task ShowDocAsync(string title, IReadOnlyList<DocLine> lines, string? smallPrint = null)
    {
        var body = new StackPanel { Spacing = 8, MaxWidth = 560, Padding = new Thickness(0, 0, 16, 0) };
        foreach (var line in lines)
        {
            if (line.Kind == DocLineKind.Title) continue; // the dialog's own title
            bool heading = line.Kind == DocLineKind.Heading;
            var text = new TextBlock
            {
                Text = line.Kind == DocLineKind.Bullet ? "•  " + line.Text : line.Text,
                FontSize = heading ? 14 : 13,
                FontWeight = heading ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
                Foreground = B(TextColor), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true,
                Margin = new Thickness(0, heading ? 8 : 0, 0, 0),
            };
            if (heading) AutomationProperties.SetHeadingLevel(text, AutomationHeadingLevel.Level2);
            body.Children.Add(text);
        }
        if (smallPrint is not null)
            body.Children.Add(new TextBlock { Text = smallPrint, FontSize = 11, Foreground = B(MutedColor), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 16, 0, 0) });
        var scroll = new ScrollViewer { Content = body, MaxHeight = 520, HorizontalScrollMode = ScrollMode.Disabled, IsTabStop = true };
        AutomationProperties.SetName(scroll, title);
        await ShowHelpDialogAsync(new ContentDialog { Title = title, Content = scroll, CloseButtonText = "Close" });
    }

    /// <summary>The exact text first, then Copy or the student's own email app. Squagle itself sends nothing.</summary>
    private async Task SendReportAsync()
    {
        string log = "";
        try { if (File.Exists(App.CrashLogPath)) log = await File.ReadAllTextAsync(App.CrashLogPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Surface.Diagnostics.Log("Report: " + ex.Message); }
        string report = ProblemReport.Build(AppVersion, Environment.OSVersion.Version.ToString(), RuntimeInformation.OSArchitecture.ToString(), log);

        bool email = ProblemReport.SupportAddress.Length > 0;
        var panel = new StackPanel { Spacing = 10, Width = 480 };
        panel.Children.Add(new TextBlock
        {
            Text = "This is the whole report. It has nothing from your pages, no file names and not your name." +
                (email ? " Open email copies it and starts a message in your email app; paste it there with Ctrl+V." : ""),
            FontSize = 13, Foreground = B(TextColor), TextWrapping = TextWrapping.Wrap,
        });
        var box = new TextBox
        {
            Text = report.Replace("\n", "\r"), IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap,
            FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 11, Height = 300,
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(box, ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollBarVisibility(box, ScrollBarVisibility.Auto);
        AutomationProperties.SetName(box, "Report text");
        panel.Children.Add(box);

        var dialog = new ContentDialog { Title = "Send report", Content = panel, PrimaryButtonText = "Copy", CloseButtonText = "Close", DefaultButton = ContentDialogButton.Primary };
        if (email) dialog.SecondaryButtonText = "Open email";
        var choice = await ShowHelpDialogAsync(dialog);
        if (choice == ContentDialogResult.None || !CopyReportText(report)) return;
        if (choice == ContentDialogResult.Primary) { ShowNotice("Report copied"); return; }
        var uri = new Uri($"mailto:{ProblemReport.SupportAddress}?subject={Uri.EscapeDataString("Squagle " + AppVersion + " report")}" +
            $"&body={Uri.EscapeDataString("What happened:\r\n\r\n\r\nReport (paste it here with Ctrl+V):\r\n")}");
        if (!await Windows.System.Launcher.LaunchUriAsync(uri)) ShowNotice("No email app opened. The report is copied, so you can paste it anywhere.");
    }

    private bool CopyReportText(string text)
    {
        try
        {
            var package = new DataPackage();
            package.SetText(text);
            Clipboard.SetContent(package);
            return true;
        }
        catch (Exception ex)
        {
            Surface.Diagnostics.Log("Copy failed: " + ex.Message);
            ShowNotice("Couldn't copy the report. Try again.");
            return false;
        }
    }

    private async Task<ContentDialogResult> ShowHelpDialogAsync(ContentDialog dialog)
    {
        dialog.XamlRoot = Root.XamlRoot;
        dialog.RequestedTheme = ElementTheme.Dark;
        try { return await dialog.ShowAsync(); }
        catch (Exception ex) { Surface.Diagnostics.Log("Dialog: " + ex.Message); return ContentDialogResult.None; } // another dialog is open
    }
}
