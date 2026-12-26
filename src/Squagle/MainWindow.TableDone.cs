using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Squagle.Table;

namespace Squagle;

/// <summary>
/// Build 10: what everyone at the table finished. "3 done" sits under a name and opens the names of the pages; no
/// totals, no order but the one people came in, and never an answer.
/// </summary>
public sealed partial class MainWindow
{
    private const string ShowDoneNote = "Friends see how many problems you boxed since you joined and the names of the shared pages they are on, never an answer or your working.";
    private readonly HashSet<string> _doneOpen = new();

    /// <summary>What is boxed on a page the first time it is open at this table was finished earlier.</summary>
    private void SeePageForTable()
    {
        if (_room is not null && _page is not null) _room.SeePage(_page.Id, Surface.Document.Strokes);
    }

    private void SetShowDone(bool on)
    {
        if (_settings.TableShowDone != on) ChangeSettings(x => x with { TableShowDone = on });
        if (_room is not null) _room.ShowDone = on;
    }

    private void AddMyDone(TableRoom room)
    {
        _tableBody.Children.Add(TableHead("What you finished"));
        if (room.MyDone.Count == 0) _tableBody.Children.Add(TableText("Box an answer on a page you share and it counts here.", muted: true));
        else
        {
            _tableBody.Children.Add(TableText(DoneList.Words(room.MyDone)));
            foreach (var page in room.MyDone) _tableBody.Children.Add(TableText(DoneList.Words(page), muted: true));
        }
        var show = new ToggleSwitch { Header = "Show what I finish", IsOn = room.ShowDone };
        AutomationProperties.SetName(show, "Show what I finish");
        AutomationProperties.SetHelpText(show, ShowDoneNote);
        show.Toggled += (_, _) => SetShowDone(show.IsOn);
        _tableBody.Children.Add(show);
    }

    /// <summary>A friend's tile with their "3 done" under it.</summary>
    private FrameworkElement WithDone(FrameworkElement tile, Member m)
    {
        if (m.Done.Count == 0) return tile;
        bool open = _doneOpen.Contains(m.Id);
        var all = new StackPanel { Spacing = 4 };
        all.Children.Add(tile);
        string words = DoneList.Words(m.Done);
        var count = TableAction(words, () =>
        {
            if (!_doneOpen.Remove(m.Id)) _doneOpen.Add(m.Id);
            RebuildTable();
        }, name: $"{m.Name}: {words}");
        AutomationProperties.SetItemStatus(count, open ? "Names shown" : "Names hidden");
        all.Children.Add(count);
        if (open)
            foreach (var page in m.Done)
            {
                var name = TableText(DoneList.Words(page), muted: true);
                name.Margin = new Thickness(12, 0, 0, 0);
                all.Children.Add(name);
            }
        return all;
    }
}
