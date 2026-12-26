using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Squagle.Ink;
using Squagle.Storage;

namespace Squagle;

/// <summary>
/// Undo you can trust (v0.14): the History panel (long-press Undo, or "History" in the command palette) lists
/// each step by name, newest first, and tapping one returns the page to just after it. Above the steps, page
/// snapshots from the last hour (one every 5 minutes) go back to how the page looked then, even after a restart.
/// Also: the copy of the library made before each update, and a scheduled restore from it.
/// </summary>
public sealed partial class MainWindow
{
    private readonly DispatcherTimer _snapshotTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    private List<PageHistory.Snapshot> _snapshots = new();
    private string? _snapshotsFor;

    private static string SnapshotPath(string pageId) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Squagle", "snapshots", pageId + ".json");

    private Border BuildUndoButton()
    {
        var ring = ActionButton("undo", "Undo (Ctrl Z, or tap with two fingers). Hold for History", () => Surface.Undo());
        if (ring.Child is Button button)
        {
            button.Holding += (_, e) => { if (e.HoldingState == Microsoft.UI.Input.HoldingState.Started) OpenHistory(button); };
            button.RightTapped += (_, e) => { e.Handled = true; OpenHistory(button); };
        }
        _snapshotTimer.Tick += (_, _) => TickSnapshots();
        _snapshotTimer.Start();
        return ring;
    }

    /// <summary>Keeps the open page's snapshots: loads them when the page changes, adds one every 5 minutes.</summary>
    private void TickSnapshots()
    {
        if (_page is null) return;
        if (_snapshotsFor != _page.Id)
        {
            _snapshotsFor = _page.Id;
            _snapshots = PageHistory.Load(SnapshotPath(_page.Id));
        }
        var next = PageHistory.Tick(_snapshots, Surface.Document.LastOp?.Id ?? 0, DateTime.Now);
        if (ReferenceEquals(next, _snapshots)) return;
        _snapshots = next;
        PageHistory.Save(SnapshotPath(_page.Id), _snapshots);
    }

    private void OpenHistory(FrameworkElement? anchor = null)
    {
        TickSnapshots();
        var doc = Surface.Document;
        var list = new StackPanel { Spacing = 0 };
        var flyout = new Flyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
        var presenter = new Style(typeof(FlyoutPresenter));
        presenter.Setters.Add(new Setter(Control.BackgroundProperty, B(RaisedColor)));
        presenter.Setters.Add(new Setter(Control.BorderBrushProperty, B(LineColor)));
        presenter.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(6)));
        flyout.FlyoutPresenterStyle = presenter;

        Button Row(string name, string detail, bool current, bool future, Action go)
        {
            var grid = new Grid { ColumnSpacing = 8 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(new TextBlock
            {
                Text = name, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center,
                Foreground = B(future ? DisabledColor : current ? OrangeColor : TextColor),
            });
            var d = new TextBlock { Text = detail, FontFamily = MonoFont, FontSize = 11, Foreground = B(MutedColor), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(d, 1);
            grid.Children.Add(d);
            var b = new Button
            {
                Content = grid, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(10, 6, 10, 7), MinHeight = _tablet ? 44 : 34, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(0),
            };
            Neutralize(b);
            b.Click += (_, _) => { flyout.Hide(); go(); };
            return b;
        }

        // Snapshots, newest first.
        var snaps = _snapshots.Where(s => s.OpId != doc.LastOp?.Id).Reverse().ToList();
        if (snaps.Count > 0)
        {
            list.Children.Add(SmallCaps("Page as it was"));
            foreach (var s in snaps)
            {
                int undos = PageHistory.UndosTo(doc, s.OpId);
                if (undos <= 0) continue;
                int minutes = Math.Max(1, (int)Math.Round((DateTime.Now - s.Time).TotalMinutes));
                list.Children.Add(Row($"{minutes} min ago", s.Time.ToString("HH:mm"), false, false, () => StepBack(undos)));
            }
        }

        // Steps: redo steps greyed at the top (they come back when tapped), then undo steps newest first.
        var redo = doc.RedoSteps.ToList();
        var undo = doc.UndoSteps.Reverse().Take(60).ToList();
        list.Children.Add(SmallCaps("Steps"));
        for (int i = Math.Min(redo.Count, 20) - 1; i >= 0; i--)
        {
            int count = i + 1;
            list.Children.Add(Row(PageHistory.Describe(redo[i]), "redo", false, true, () => { for (int k = 0; k < count; k++) Surface.Redo(); }));
        }
        for (int i = 0; i < undo.Count; i++)
        {
            int count = i;
            list.Children.Add(Row(PageHistory.Describe(undo[i]), i == 0 ? "now" : $"-{i}", i == 0, false, () => StepBack(count)));
        }
        if (undo.Count == 0 && redo.Count == 0)
            list.Children.Add(new TextBlock { Text = "Nothing to undo on this page yet.", FontSize = 12, Foreground = B(MutedColor), Margin = new Thickness(10, 4, 10, 8) });
        list.Children.Add(new TextBlock
        {
            Text = "Tap a step to return the page to just after it. Redo (Ctrl Y) brings steps back.",
            FontSize = 11, Foreground = B(MutedColor), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10, 6, 10, 2),
        });
        flyout.Content = new ScrollViewer { Content = list, Width = 300, MaxHeight = 480, HorizontalScrollMode = ScrollMode.Disabled };
        flyout.ShowAt(anchor ?? (FrameworkElement)_commandField);
    }

    private void StepBack(int undos)
    {
        for (int k = 0; k < undos; k++) Surface.Undo();
        if (undos > 0) ShowNotice($"Went back {undos} step{(undos == 1 ? "" : "s")}. Redo (Ctrl Y) brings them back.");
    }

    // ---------------------------------------------------------------- file safety

    /// <summary>
    /// Runs before any notebook opens: a restore scheduled from Settings, then, on the first start of a new
    /// version, a copy of the whole library into Backups\Before updates.
    /// </summary>
    private void FileSafetyAtStart()
    {
        try
        {
            var settings = AppSettings.Load(AppSettings.DefaultPath());
            var plan = new Backups(settings.BackupFolder ?? Backups.DefaultFolder(), settings.KeepDailyBackups, settings.KeepWeeklyBackups);
            string library = NotebookPaths.DefaultFolder();
            int restored = RestoreIfAsked(plan, library);
            if (restored > 0)
            {
                Surface.Diagnostics.Log($"Restored {restored} notebook(s) from a backup; the replaced files are in Backups\\Replaced");
                _startNotice = $"Restored {restored} notebook{(restored == 1 ? "" : "s")}. The files it replaced are kept in Backups\\Replaced.";
            }
            bool copied = false;
            if (settings.LastRunVersion != AppVersion)
            {
                // Also when no version was recorded yet (the first start of v0.14, which began recording it).
                var copy = plan.CopyBeforeUpdate(library, AppVersion, DateTime.Now);
                copied = copy is not null;
                if (copied) Surface.Diagnostics.Log($"Copied the library before this update to {copy}");
                (settings with { LastRunVersion = AppVersion }).Save(AppSettings.DefaultPath());
            }
            MoveNotebooksHome(plan, copied);
        }
        catch (Exception ex)
        {
            Surface.Diagnostics.Log("Backup before update failed: " + ex.Message);
            App.LogCrash("backup before update", ex);
        }
    }

    private int RestoreIfAsked(Backups plan, string library)
    {
        try { return plan.ApplyPendingRestore(library, DateTime.Now); }
        catch (Exception ex)
        {
            App.LogCrash("restore", ex);
            _startNotice = "Couldn't restore that backup, so your notebooks are as they were. You can try again in Settings.";
            return 0;
        }
    }

    /// <summary>Once, when Documents is in OneDrive: live notebooks move out of AppData, which a Store uninstall deletes.</summary>
    private void MoveNotebooksHome(Backups plan, bool copied)
    {
        var folders = UserFolders.Current();
        var move = new NotebookMove(folders, AppSettings.DefaultPath(), NotebookPaths.SessionFile(), AppVersion);
        var result = move.Run(old =>
        {
            if (!copied) plan.CopyBeforeUpdate(old, AppVersion, DateTime.Now);
        });
        NotebookPaths.Refresh();
        if (result != MoveResult.NotNeeded) Surface.Diagnostics.Log($"Notebook move to {folders.ProfileHome}: {result}");
        if (move.Error is { } error) App.LogCrash("notebook move", error);
        if (result == MoveResult.Moved)
            _startNotice = $"Your notebooks now live in {folders.ProfileHome}. The old folder is kept as Notebooks-moved.";
        else if (result == MoveResult.Failed)
            _startNotice = "Squagle couldn't move your notebooks to a safer folder, so they stay where they were. It tries again after the next update.";
    }

    private string? _startNotice;
}
