using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Squagle.Ink;
using Squagle.Study;

namespace Squagle;

/// <summary>
/// App icon, the daily writing streak in the title strip, and the small show/hide animations for the notice
/// and the selection bar. Animations only run when UI effects are on; the ink layer never animates.
/// </summary>
public sealed partial class MainWindow
{
    private static string StreakPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Squagle", "streak.json");

    private Streak _streak = new();
    private TextBlock _streakText = null!;
    private DateOnly _streakShownFor;
    private readonly DispatcherTimer _streakTimer = new() { Interval = TimeSpan.FromMinutes(5) };

    private static readonly TimeSpan ShowDuration = TimeSpan.FromMilliseconds(180);

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

    /// <summary>The streak label beside the logo. Built with the title strip.</summary>
    private TextBlock BuildStreakLabel()
    {
        _streakText = new TextBlock
        {
            FontSize = 12,
            Foreground = B(MutedColor),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 0, 0),
        };
        return _streakText;
    }

    private void InitPolish()
    {
        try
        {
            var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "Squagle.ico");
            if (File.Exists(icon)) AppWindow.SetIcon(icon);
        }
        catch (Exception ex)
        {
            Surface.Diagnostics.Log("Icon: " + ex.Message);
        }

        _streak = Streak.Load(StreakPath);
        Surface.Document.HistoryChanged += change =>
        {
            if (change.Kind == HistoryChangeKind.Committed && change.Op is AddOp or ReplaceOp) MarkStreak();
        };
        _streakTimer.Tick += (_, _) => { if (_streakShownFor != Today) UpdateStreakLabel(); };
        _streakTimer.Start();
        UpdateStreakLabel();
    }

    /// <summary>Counts today once something is written or added.</summary>
    private void MarkStreak()
    {
        var today = Today;
        if (_streak.CountsToday(today)) return;
        int? milestone = _streak.MarkActive(today);
        try { _streak.Save(StreakPath); }
        catch (Exception ex) { Surface.Diagnostics.Log("Streak save: " + ex.Message); }
        UpdateStreakLabel();
        if (milestone is { } days) ShowNotice($"{days} days of notes in a row.");
    }

    private void UpdateStreakLabel()
    {
        var today = Today;
        _streakShownFor = today;
        int days = _streak.Shown(today);
        bool counted = _streak.CountsToday(today);
        if (days == 0)
        {
            _streakText.Text = "";
            return;
        }
        // Orange once today counts; muted while today still needs a note. Best only when it's higher.
        _streakText.Text = _streak.Best > days ? $"Day {days}  ·  best {_streak.Best}" : $"Day {days}";
        _streakText.Foreground = B(counted ? OrangeColor : MutedColor);
    }

    // ---------------------------------------------------------------- show/hide motion

    /// <summary>Fades and lifts an element in. Without effects it just appears.</summary>
    private void AnimateIn(UIElement element, float rise = 8)
    {
        element.Visibility = Visibility.Visible;
        if (!_effectsOn)
        {
            element.OpacityTransition = null;
            element.TranslationTransition = null;
            element.Opacity = 1;
            element.Translation = Vector3.Zero;
            return;
        }
        // Jump to the start without animating, then animate to rest on the next tick.
        element.OpacityTransition = null;
        element.TranslationTransition = null;
        element.Opacity = 0;
        element.Translation = new Vector3(0, rise, 0);
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            element.OpacityTransition = new ScalarTransition { Duration = ShowDuration };
            element.TranslationTransition = new Vector3Transition { Duration = ShowDuration };
            element.Opacity = 1;
            element.Translation = Vector3.Zero;
        });
    }

    /// <summary>Fades an element out, then collapses it. Without effects it collapses at once.</summary>
    private void AnimateOut(UIElement element, float drop = 8)
    {
        if (!_effectsOn || element.Visibility != Visibility.Visible)
        {
            element.Visibility = Visibility.Collapsed;
            return;
        }
        if (element.Opacity == 0) return; // already fading out
        element.OpacityTransition = new ScalarTransition { Duration = ShowDuration };
        element.TranslationTransition = new Vector3Transition { Duration = ShowDuration };
        element.Opacity = 0;
        element.Translation = new Vector3(0, drop, 0);
        var timer = new DispatcherTimer { Interval = ShowDuration };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (element.Opacity == 0) element.Visibility = Visibility.Collapsed;
        };
        timer.Start();
    }
}
