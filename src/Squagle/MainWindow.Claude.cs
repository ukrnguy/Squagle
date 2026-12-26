using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Squagle.Connector;
using Squagle.Storage;
using Squagle.Study;

namespace Squagle;

/// <summary>
/// Build 9, Settings > Claude: which notebooks Claude may read. The app only writes the list (connector.json); the
/// connector inside Claude reads it for every question, so turning it off or unticking a notebook counts at once.
/// </summary>
public sealed partial class MainWindow
{
    private const string ClaudeBundle = "Squagle for Claude.mcpb";

    private static string StudyRecordPath => StudyRecord.PathFor(NotebookPaths.DefaultFolder());

    /// <summary>
    /// Writes the list from the settings. Called at start and after a notebook is renamed or moved. If the new list
    /// can't be written, the old one is removed, so a notebook that was unticked is never left shared.
    /// </summary>
    private bool SyncClaude()
    {
        string path = ConnectorList.DefaultPath();
        try
        {
            var open = _settings.ClaudeConnector && _library is not null ? _library.Notebooks() : [];
            ConnectorList.For(_settings, open, StudyRecordPath).Save(path);
            return true;
        }
        catch (Exception ex)
        {
            App.LogCrash("claude list", ex);
            try { System.IO.File.Delete(path); }
            catch (Exception ex2) when (ex2 is System.IO.IOException or UnauthorizedAccessException)
            {
                ShowNotice("Couldn't change what Claude can read. Remove Squagle in Claude: Settings, Extensions.");
                return false;
            }
            ShowNotice("Couldn't save the list for Claude, so nothing is shared now.");
            return false;
        }
    }

    private void ChangeClaude(Func<AppSettings, AppSettings> change)
    {
        ChangeSettings(change);
        SyncClaude();
    }

    private IEnumerable<SettingRow> ClaudeRows(AppSettings s)
    {
        const string Cat = "Claude";
        yield return new(Cat, "Let Claude read my notes", "claude connector ai share on off mcp", () =>
        {
            var t = new ToggleSwitch { Header = "Let Claude read the notebooks I tick", IsOn = s.ClaudeConnector };
            AutomationProperties.SetName(t, "Let Claude read the notebooks I tick");
            t.Toggled += (_, _) => ChangeClaude(x => x with { ClaudeConnector = t.IsOn });
            return WithNote(t, "Off: Claude can read nothing. On: it can search and read the ticked notebooks, never change them. " +
                "Pages it reads go to Anthropic with your chat. Pictures are not sent.");
        });
        yield return new(Cat, "Notebooks Claude can read", "claude share notebook tick list", ClaudeNotebookList);
        // Nothing to share until the step checker has written a record.
        if (System.IO.File.Exists(StudyRecordPath))
            yield return new(Cat, "Study record", "claude share study record mistakes quiz", () =>
            {
                var box = new CheckBox { Content = "Also my study record", IsChecked = s.ClaudeStudyRecord };
                box.Click += (_, _) => ChangeClaude(x => x with { ClaudeStudyRecord = box.IsChecked == true });
                return WithNote(box, "Problems you finished and steps worth another look, from the notebooks you ticked. In Claude, pick \"Quiz me on my mistakes\".");
            });
        yield return new(Cat, "Install in Claude", "claude install connector extension bundle desktop", () => SettingButtons(
            "Needs the Claude app for Windows. Claude opens and asks before it installs. After a Squagle update, press it again to get the newest one.",
            ("Install in Claude", () => _ = InstallInClaudeAsync()),
            ("Get Claude", () => _ = Windows.System.Launcher.LaunchUriAsync(new Uri("https://claude.com/download")))));
    }

    private FrameworkElement ClaudeNotebookList()
    {
        var panel = new StackPanel { Spacing = 2, Margin = new Thickness(0, 6, 0, 0) };
        panel.Children.Add(SettingsHeading("Notebooks Claude can read"));
        foreach (var n in _library?.Notebooks() ?? [])
        {
            if (n.NotebookId is not { } id) continue;
            string name = _library!.ShelfOf(n.FilePath) is { } shelf ? $"{n.NotebookTitle} ({shelf})" : n.NotebookTitle;
            var box = new CheckBox { Content = name, IsChecked = _settings.ClaudeNotebooks.Contains(id) };
            AutomationProperties.SetName(box, $"Claude can read {name}");
            box.Click += (_, _) => ChangeClaude(x => x with
            {
                ClaudeNotebooks = box.IsChecked == true ? [.. x.ClaudeNotebooks.Where(i => i != id), id] : [.. x.ClaudeNotebooks.Where(i => i != id)],
            });
            panel.Children.Add(box);
        }
        panel.Children.Add(SettingsNote("New notebooks start unticked."));
        return panel;
    }

    /// <summary>Copies the bundle out of the app's folder (Claude can't read a Store app's) and opens it, which starts Claude's own install window.</summary>
    private async Task InstallInClaudeAsync()
    {
        string from = System.IO.Path.Combine(AppContext.BaseDirectory, "Claude", ClaudeBundle);
        string to = System.IO.Path.Combine(ConnectorList.HomeFolder(), ClaudeBundle);
        if (!System.IO.File.Exists(from))
        {
            ShowNotice("This copy of Squagle has no Claude connector inside. Install Squagle with Setup.exe.");
            return;
        }
        try
        {
            await Task.Run(() =>
            {
                System.IO.Directory.CreateDirectory(ConnectorList.HomeFolder());
                System.IO.File.Copy(from, to, overwrite: true);
            });
            Process.Start(new ProcessStartInfo(to) { UseShellExecute = true });
            if (!_settings.ClaudeConnector || _settings.ClaudeNotebooks.Count == 0)
                ShowNotice("Claude is opening. Then turn sharing on here and tick a notebook.");
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // No app opens .mcpb files: Claude isn't installed, or it is too old.
            ShowNotice("Claude didn't open. Get the Claude app first, then press Install again.");
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            App.LogCrash("claude bundle", ex);
            ShowNotice("Couldn't copy the connector: " + ex.Message);
        }
    }
}
