using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Squagle.Table;

namespace Squagle;

/// <summary>
/// Build 14, markers at the study table: I draw on a friend's page and it fades after 30 seconds; what friends draw on
/// mine gets a small ruled cell that turns it into ink. Each person's marker can be hidden, or everyone's.
/// </summary>
public sealed partial class MainWindow
{
    private Canvas? _keepButtons;
    private readonly Dictionary<string, Button> _keeps = new();
    private Button? _markerButton;
    private bool _marksMoving;

    private void SetUpMarkers(TableRoom room)
    {
        room.MarkersOff = !_settings.TableMarkers;
        Surface.TableMarks = () => _room is { Mine: not null, WatchingId: null } r ? r.Marks : [];
        if (_keepButtons is not null) return;
        _keepButtons = new Canvas();
        Stage.Children.Insert(1, _keepButtons);
        Surface.ViewChanged += _ => PlaceKeepButtons();
    }

    /// <summary>In the header over a friend's page: lets the mouse and a finger draw too. The pen always does.</summary>
    private Button BuildMarkerButton()
    {
        _markerButton = TableAction("Marker", () =>
        {
            _watchView!.MarkWithAny = !_watchView.MarkWithAny;
            ShowMarkerButton();
            _watchView.Focus(FocusState.Programmatic);
        });
        ShowMarkerButton();
        return _markerButton;
    }

    private void ShowMarkerButton()
    {
        bool on = _watchView!.MarkWithAny;
        _markerButton!.BorderBrush = B(on ? OrangeColor : LineColor);
        AutomationProperties.SetName(_markerButton, on ? "Marker for mouse and finger, on" : "Marker for mouse and finger, off");
        ToolTipService.SetToolTip(_markerButton, "Draw with the mouse or a finger. The pen always draws, and M puts a ring in the middle");
    }

    private void SetUpWatchMarker()
    {
        _watchView!.Marks = () => _room?.Marks ?? [];
        _watchView.Marked += points => _room?.Mark(points);
    }

    /// <summary>Four times a second: fading marks, and the cells beside the ones on my page.</summary>
    private void MarkerTick(TableRoom room)
    {
        bool any = room.Marks.Count > 0;
        if (any || _marksMoving)
        {
            if (room.WatchingId is null) Surface.RefreshTableMarks(); else _watchView?.Refresh();
        }
        _marksMoving = any;
        PlaceKeepButtons();
    }

    /// <summary>Beside each friend's marks on my page: one ruled cell that keeps them.</summary>
    private void PlaceKeepButtons()
    {
        if (_keepButtons is not { } layer) return;
        var people = Surface.TableMarks?.Invoke().GroupBy(m => m.From).ToDictionary(g => g.Key, g => g.Select(m => m.Line.Bounds).Aggregate((a, b) => a.Union(b))) ?? [];
        foreach (var gone in _keeps.Keys.Where(k => !people.ContainsKey(k)).ToList())
        {
            layer.Children.Remove(_keeps[gone]);
            _keeps.Remove(gone);
        }
        foreach (var (id, area) in people)
        {
            if (!_keeps.TryGetValue(id, out var button))
            {
                string name = _room?.Members.FirstOrDefault(m => m.Id == id)?.Name ?? "a friend";
                button = SheetCell($"Keep {name}'s marks", $"Keep {name}'s marks as ink on your page. They fade by themselves if you don't");
                button.Click += (_, _) => KeepMarks(id);
                _keeps[id] = button;
                layer.Children.Add(button);
            }
            var at = Surface.View.ToScreen(new System.Numerics.Vector2(area.Right + 10, area.Bottom + 4));
            Canvas.SetLeft(button, Math.Clamp(at.X, 0, Math.Max(0, Surface.ActualWidth - 180)));
            Canvas.SetTop(button, Math.Clamp(at.Y, 0, Math.Max(0, Surface.ActualHeight - 40)));
        }
    }

    /// <summary>A small ruled cell with square corners, so it reads as part of the sheet.</summary>
    private Button SheetCell(string words, string name)
    {
        var button = new Button
        {
            Content = new TextBlock { Text = words, FontSize = 11, Foreground = B(TextColor) },
            Padding = new Thickness(8, 3, 8, 4), CornerRadius = new CornerRadius(0),
        };
        Neutralize(button);
        button.Background = B(HeaderColor);
        button.BorderBrush = B(C(0xFF5A5750));
        button.BorderThickness = new Thickness(1);
        AutomationProperties.SetName(button, name);
        return button;
    }

    private void KeepMarks(string id)
    {
        if (_room is not { Mine: not null } room) return;
        Surface.KeepTableMarks(room.KeepMarks(id));
        PlaceKeepButtons();
        Surface.Focus(FocusState.Programmatic);
    }

    /// <summary>From the command list: everyone's marks on my page, by keyboard.</summary>
    private void KeepAllMarks()
    {
        var people = Surface.TableMarks?.Invoke().Select(m => m.From).Distinct().ToList() ?? [];
        if (people.Count == 0) { ShowNotice("There are no marks on your page right now"); return; }
        Surface.KeepTableMarks(people.SelectMany(id => _room!.KeepMarks(id)).ToList());
        PlaceKeepButtons();
    }

    private void SetMarkers(bool on)
    {
        ChangeSettings(x => x with { TableMarkers = on });
        if (_room is { } room) room.MarkersOff = !on;
        _tableDirty = true;
    }
}
