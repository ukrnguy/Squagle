using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Squagle.Rendering;
using Squagle.Study;
using Squagle.Table;
using Windows.System;

namespace Squagle;

/// <summary>
/// Build 14, the table's session goal: so many problems between everyone or each, one bar for all, and a card once it
/// is met. Problems the app checked and problems someone marked themselves are always shown apart.
/// </summary>
public sealed partial class MainWindow
{
    private bool _goalEditing, _goalEach, _goalReading;
    private string _goalNumber = "12", _goalTopic = "", _countingFor = "";
    private int _fixedBefore, _handBefore;
    private DateTime _goalReadAt;
    private (GoalInfo Goal, GoalProgress Progress)? _lastGoal, _endedGoal;
    private GoalCard? _goalCard;
    private Border? _goalMoment;

    private void SetUpGoal(TableRoom room)
    {
        (_goalEditing, _lastGoal, _endedGoal, _goalCard, _countingFor) = (false, null, null, null, "");
        room.GoalReached += () => GoalMet(room);
    }

    private void GoalTick(TableRoom room)
    {
        if (room.Goal is { } goal && room.Progress is { } progress)
        {
            if (_lastGoal?.Goal.Id != goal.Id) (_goalCard, _endedGoal) = (null, null);
            _lastGoal = (goal, progress);
            _ = CountStudyAsync(room, goal.Id);
        }
        else if (_lastGoal is { } last)
        {
            (_lastGoal, _endedGoal, _tableDirty) = (null, last.Progress.Reached ? null : last, true); // someone ended it
        }
    }

    /// <summary>Every few seconds: what my study record says I finished since the goal began. Read only, off the UI thread.</summary>
    private async Task CountStudyAsync(TableRoom room, string goal)
    {
        if (_goalReading || DateTime.UtcNow - _goalReadAt < TimeSpan.FromSeconds(5)) return;
        (_goalReading, _goalReadAt) = (true, DateTime.UtcNow);
        try
        {
            var (path, since) = (StudyRecordPath, room.GoalSince);
            var (app, self, mended) = await Task.Run(() => StudyRecord.Since(path, since));
            if (room != _room || room.Goal?.Id != goal) return;
            if (_countingFor != goal) (_countingFor, _fixedBefore, _handBefore) = (goal, mended, 0);
            room.SetChecked(app + Math.Max(0, mended - _fixedBefore));
            if (self != _handBefore) { room.AddByHand(self - _handBefore); _handBefore = self; }
        }
        catch (Exception ex) { Surface.Diagnostics.Log("Study record for the goal: " + ex.Message); }
        finally { _goalReading = false; }
    }

    /// <summary>What leaving says when the goal is still open and something got done.</summary>
    private static string GoalFarewell(TableRoom room) =>
        room.Progress is { Reached: false, Done: > 0 } p ? "The table got " + GoalWords.Missed(p) : "";

    // ------------------------------------------------------------------ in the panel

    private void AddGoal(TableRoom room)
    {
        _tableBody.Children.Add(TableHead("Session goal"));
        if (_goalEditing) { AddGoalEditor(room); return; }
        if (room.Goal is not { } goal || room.Progress is not { } p)
        {
            if (_endedGoal is { } ended)
            {
                _tableBody.Children.Add(TableText(GoalWords.Missed(ended.Progress)));
                _tableBody.Children.Add(TableAction($"Set {GoalWords.Problems(ended.Progress.NextTime)}", () =>
                {
                    // An "each" goal's total is everyone's together, so the smaller one is a shared total too.
                    room.SetGoal(ended.Progress.NextTime, each: false, ended.Goal.Topic);
                    RebuildTable();
                }));
            }
            else _tableBody.Children.Add(TableText("Pick how many problems to finish, together or each.", muted: true));
            _tableBody.Children.Add(TableAction("Set a goal", () => EditGoal(null)));
            return;
        }

        _tableBody.Children.Add(new TextBlock { Text = GoalWords.Title(goal), FontSize = 16, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = B(TextColor), TextWrapping = TextWrapping.Wrap });
        if (goal.Topic.Length > 0) _tableBody.Children.Add(TableText(goal.Topic, muted: true));
        _tableBody.Children.Add(GoalBar(p));
        var done = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        done.Children.Add(new TextBlock { Text = $"{p.Done} of {p.Target}", FontSize = 14, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = B(TextColor) });
        done.Children.Add(Key(full: true, $"{p.Checked} checked"));
        done.Children.Add(Key(full: false, $"{p.ByHand} by hand"));
        _tableBody.Children.Add(done);
        _tableBody.Children.Add(TableText(GoalWords.Added(p), muted: true));

        if (_goalCard is { } card) _tableBody.Children.Add(TableAction("Save as a card", () => _ = SaveGoalCardAsync(card)));
        var hand = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        hand.Children.Add(TableAction("I finished one", () => { room.AddByHand(1); RebuildTable(); }, name: "I finished one problem"));
        if (room.MyPart.H > 0) hand.Children.Add(TableAction("Take one back", () => { room.AddByHand(-1); RebuildTable(); }));
        _tableBody.Children.Add(hand);
        var show = new ToggleSwitch { Header = "Show my own count to the table", IsOn = room.ShowMyCount };
        AutomationProperties.SetName(show, "Show my own count to the table");
        show.Toggled += (_, _) => room.ShowMyCount = show.IsOn;
        _tableBody.Children.Add(show);
        var change = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        change.Children.Add(TableAction("Change", () => EditGoal(goal), name: "Change the goal"));
        change.Children.Add(TableAction("End", () => { room.EndGoal(); GoalTick(room); RebuildTable(); }, name: "End the goal for everyone"));
        _tableBody.Children.Add(change);

        StackPanel Key(bool full, string words)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(GoalCell(full, 10));
            row.Children.Add(TableText(words, size: 12));
            return row;
        }
    }

    /// <summary>One cell a problem, or two stretches when there are too many: full green is checked, outlined is by hand.</summary>
    private static FrameworkElement GoalBar(GoalProgress p)
    {
        var bar = new Grid { Height = 28, ColumnSpacing = p.Target <= 24 ? 2 : 0 };
        int byApp = Math.Min(p.Checked, p.Target), byHand = Math.Min(p.ByHand, p.Target - byApp);
        void Cell(int parts, Border cell)
        {
            if (parts == 0) return;
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(parts, GridUnitType.Star) });
            Grid.SetColumn(cell, bar.ColumnDefinitions.Count - 1);
            bar.Children.Add(cell);
        }
        static Border Empty() => new() { Background = B(InsetColor) };
        if (p.Target <= 24)
            for (int i = 0; i < p.Target; i++) Cell(1, i < byApp ? GoalCell(true) : i < byApp + byHand ? GoalCell(false) : Empty());
        else
        {
            Cell(byApp, GoalCell(true));
            Cell(byHand, GoalCell(false));
            Cell(p.Target - byApp - byHand, Empty());
        }
        // A labelled text element, because a plain grid has no name for Narrator.
        var said = new TextBlock { Text = "", IsHitTestVisible = false };
        AutomationProperties.SetName(said, $"{p.Done} of {p.Target} done, {p.Checked} checked, {p.ByHand} marked by hand");
        AutomationProperties.SetLiveSetting(said, AutomationLiveSetting.Polite);
        var both = new Grid();
        both.Children.Add(bar);
        both.Children.Add(said);
        return both;
    }

    private static Border GoalCell(bool full, double size = double.NaN) => new()
    {
        Width = size, Height = size, Background = B(full ? GreenColor : C(0xFF1E2B21)), BorderBrush = B(GreenColor), BorderThickness = new Thickness(1),
    };

    private void EditGoal(GoalInfo? goal)
    {
        if (goal is not null) (_goalNumber, _goalEach, _goalTopic) = (goal.Target.ToString(), goal.Each, goal.Topic);
        _goalEditing = true;
        RebuildTable();
    }

    private void AddGoalEditor(TableRoom room)
    {
        var number = new TextBox { Header = "How many problems", Text = _goalNumber, MaxLength = 3 };
        AutomationProperties.SetName(number, "How many problems");
        number.TextChanged += (_, _) => _goalNumber = number.Text;
        var each = new RadioButtons { MaxColumns = 2 };
        each.Items.Add("Between us");
        each.Items.Add("Each");
        each.SelectedIndex = _goalEach ? 1 : 0;
        AutomationProperties.SetName(each, "Between us, or each");
        each.SelectionChanged += (_, _) => _goalEach = each.SelectedIndex == 1;
        var topic = new TextBox { Header = "What you picked (optional)", Text = _goalTopic, MaxLength = 60, PlaceholderText = "4.12, 4.31, 4.35" };
        AutomationProperties.SetName(topic, "What you picked, optional");
        topic.TextChanged += (_, _) => _goalTopic = topic.Text;
        void Set()
        {
            if (!int.TryParse(_goalNumber, out int n) || n is < 1 or > 200) { ShowNotice("Pick a number from 1 to 200"); number.Focus(FocusState.Programmatic); return; }
            _goalEditing = false;
            room.SetGoal(n, _goalEach, _goalTopic);
            RebuildTable();
        }
        void Enter(object _, KeyRoutedEventArgs e) { if (e.Key == VirtualKey.Enter) { e.Handled = true; Set(); } }
        number.KeyDown += Enter;
        topic.KeyDown += Enter;
        _tableBody.Children.Add(number);
        _tableBody.Children.Add(each);
        _tableBody.Children.Add(topic);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(TableAction("Set the goal", Set, main: true));
        row.Children.Add(TableAction("Cancel", () => { _goalEditing = false; RebuildTable(); }));
        _tableBody.Children.Add(row);
    }

    // ------------------------------------------------------------------ the moment it is met

    private void GoalMet(TableRoom room)
    {
        if (room.Goal is not { } goal || room.Progress is not { } p) return;
        _goalCard = new GoalCard(GoalWords.Met(goal, p.People), goal.Topic, DateTime.Now.ToString("dddd, d MMMM yyyy"), room.Members.Select(m => m.Name).ToList());
        _tableDirty = true;
        HideGoalMoment();
        var card = _goalCard;
        var words = new TextBlock { Text = card.Title, FontSize = 14, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = B(TextColor), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetLiveSetting(words, AutomationLiveSetting.Polite);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        row.Children.Add(new Border { Child = GoalCell(true, 14), VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(words);
        row.Children.Add(TableAction("Save as a card", () => { HideGoalMoment(); _ = SaveGoalCardAsync(card); }));
        row.Children.Add(TableAction("Close", HideGoalMoment));
        _goalMoment = RaisedPanel(row, new Thickness(14, 8, 8, 8));
        _goalMoment.HorizontalAlignment = HorizontalAlignment.Center;
        _goalMoment.VerticalAlignment = VerticalAlignment.Top;
        _goalMoment.Margin = new Thickness(0, 48, _tablePanel?.Visibility == Visibility.Visible ? TablePanelWidth : 0, 0); // beside the panel, not over it
        Stage.Children.Insert(Stage.Children.IndexOf(WheelLayer), _goalMoment);
        AnimateIn(_goalMoment, 6);
        // Short, and it never needs an answer: the card stays in the panel.
        var shown = _goalMoment;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
        timer.Tick += (_, _) => { timer.Stop(); if (_goalMoment == shown) HideGoalMoment(); };
        timer.Start();
    }

    private void HideGoalMoment()
    {
        if (_goalMoment is not null) Stage.Children.Remove(_goalMoment);
        _goalMoment = null;
    }

    private async Task SaveGoalCardAsync(GoalCard card)
    {
        try
        {
            if (await PickSaveFileAsync("Study table " + DateTime.Now.ToString("yyyy-MM-dd"), "Picture", ".png") is not { } file) return;
            await Windows.Storage.FileIO.WriteBytesAsync(file, await CardImage.DrawAsync(card));
            ShowNotice("Card saved. Nobody gets it unless you send it");
        }
        catch (Exception ex)
        {
            App.LogCrash("goal card", ex);
            ShowNotice("Couldn't save the card there. Try another folder");
        }
    }
}
