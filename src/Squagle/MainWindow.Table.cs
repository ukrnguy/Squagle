using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Squagle.Controls;
using Squagle.Diagnostics;
using Squagle.Search;
using Squagle.Table;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Streams;
using Windows.System;
using Windows.UI;

namespace Squagle;

/// <summary>
/// Build 13, the study table: up to five people see each other's shared page live. A panel on the right starts or joins
/// a table and shows who is there; a friend's page opens over the canvas, view only. Nothing connects until Start or
/// Join is pressed, and nothing of a page is sent until Share is on and someone looks.
/// </summary>
public sealed partial class MainWindow
{
    private const string TableCategory = "Study table";
    private const double TablePanelWidth = 280;

    /// <summary>The table's five colours, one a person: quiet, and none of them the app's orange or yellow.</summary>
    private static readonly Color[] TableColours = TableRoom.Colours.Select(C).ToArray();

    /// <summary>CI's table test puts a relay inside the program here.</summary>
    private Func<ITableChannel>? _testRelay;
    private static bool TableReady => TableConfig.Ready || Environment.GetCommandLineArgs().Contains("--table-test");
    private bool TableOffered => TableReady && _settings.StudyTable;

    private TableRoom? _room;
    private Border? _tableButton, _tablePanel, _shareEdge, _shareTab, _shareAsk;
    private StackPanel _tableBody = null!;
    private TextBlock _shareWords = null!;
    private Grid? _watchPane;
    private TablePageView? _watchView;
    private TextBlock _watchTitle = null!;
    private Microsoft.UI.Xaml.Shapes.Rectangle _watchChip = null!;
    private Canvas? _coverButtons;
    private readonly DispatcherTimer _tableTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private bool _tableDirty, _shareNext, _tableTicking;
    private string _tableNote = "", _joinText = "";
    private readonly Dictionary<byte[], BitmapImage> _tableThumbs = new(ReferenceEqualityComparer.Instance as IEqualityComparer<byte[]>);

    private bool AtTable => _room is { AtTable: true };

    // ------------------------------------------------------------------ ways in

    private Border BuildTableButton()
    {
        _tableButton = ActionButton("table", "Study table: work beside friends (Ctrl Shift T)", ToggleTable);
        ShowTableButton();
        return _tableButton;
    }

    private void ShowTableButton()
    {
        if (_tableButton is not null) _tableButton.Visibility = TableOffered || _room is not null ? Visibility.Visible : Visibility.Collapsed;
    }

    private IEnumerable<Command> TableCommands() => !TableReady ? [] :
    [
        new(CommandGroup.View, "Study table", "Ctrl Shift T", ToggleTable, "friends group share watch together join start live"),
        new(CommandGroup.View, "Share this page with the table, or stop", "", ToggleSharing, "study table friends live"),
        new(CommandGroup.View, "Keep friends' marks on this page", "", KeepAllMarks, "study table marker laser ink"),
        new(CommandGroup.View, "Leave the study table", "", LeaveTable, "friends group stop"),
    ];

    private IEnumerable<SettingRow> TableRows(Storage.AppSettings s)
    {
        if (!TableReady) yield break;
        yield return new(TableCategory, "Study table", "table friends group share watch live on off", () =>
        {
            var t = new ToggleSwitch { Header = "Show the study table", IsOn = s.StudyTable };
            AutomationProperties.SetName(t, "Show the study table");
            t.Toggled += (_, _) =>
            {
                ChangeSettings(x => x with { StudyTable = t.IsOn });
                if (!t.IsOn) { LeaveTable(); if (_tablePanel is not null) _tablePanel.Visibility = Visibility.Collapsed; }
                ShowTableButton();
            };
            return WithNote(t, "Off: the button is gone and nothing connects. On: still nothing connects until you start or join a table.");
        });
        yield return new(TableCategory, "Your name at the table", "name nickname friends table", () =>
        {
            var box = new TextBox { Header = "Your name at the table", Text = s.TableName, MaxLength = TableRoom.MaxName, Width = 260, HorizontalAlignment = HorizontalAlignment.Left };
            box.LostFocus += (_, _) => ChangeSettings(x => x with { TableName = box.Text.Trim() });
            return WithNote(box, "Only people at your table see it. Used from the next table on.");
        });
        yield return new(TableCategory, "Friends' markers on your page", "marker laser draw friends table mute hide", () =>
        {
            var t = new ToggleSwitch { Header = "Show friends' markers on your page", IsOn = s.TableMarkers };
            AutomationProperties.SetName(t, "Show friends' markers on your page");
            t.Toggled += (_, _) => SetMarkers(t.IsOn);
            return WithNote(t, "They fade after 30 seconds and never change your page. Keep turns them into ink you can undo.");
        });
        yield return new(TableCategory, "Show what I finish", "done finished problems boxed count friends table show hide", () =>
        {
            var t = new ToggleSwitch { Header = "Show what I finish", IsOn = s.TableShowDone };
            AutomationProperties.SetName(t, "Show what I finish");
            t.Toggled += (_, _) => SetShowDone(t.IsOn);
            return WithNote(t, ShowDoneNote);
        });
        yield return new(TableCategory, "What is sent", "privacy relay sent stored encrypted", () => SettingsNote(
            "The page you share, only while someone looks at it, your marks on friends' pages, and, unless you turn it off, how many problems you boxed and the names of the shared pages they are on. It is sealed on your PC with the table's second code, " +
            "so the relay that passes it on can't read it. Nothing is stored."));
    }

    private void ToggleTable()
    {
        if (!TableOffered && _room is null) { if (TableReady) ShowNotice("The study table is off. Turn it on in Settings, Study table."); return; }
        BuildTablePanel();
        bool show = _tablePanel!.Visibility != Visibility.Visible;
        if (!show) StopWatching(); else HideCheckPanel();
        _tablePanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show) { Surface.Focus(FocusState.Programmatic); return; }
        RebuildTable();
        AnimateIn(_tablePanel, 6);
    }

    // ------------------------------------------------------------------ joining and leaving

    private void OpenTable(TableCode code, bool starting)
    {
        LeaveTable();
        ITableChannel line = _testRelay?.Invoke() ?? new SupabaseChannel(TableConfig.ProjectUrl, TableConfig.PublicKey);
        (_tableNote, _tableDirty) = ("", true);
        _room = new TableRoom(line, code, _settings.TableName, starting)
        {
            Draw = (page, sheet) => Surface.DrawForTableAsync(page, sheet),
            Busy = () => Surface.PenDown,
            ShowDone = _settings.TableShowDone,
        };
        _room.Changed += () => _tableDirty = true;
        SetUpMarkers(_room);
        _doneOpen.Clear();
        SeePageForTable();
        if (!_tableTicking)
        {
            _tableTicking = true;
            _tableTimer.Tick += (_, _) => TableTick();
            Rendering.BlockRenderer.PictureLoaded += _ => _room?.Mine?.PicturesChanged();
        }
        _tableTimer.Start();
        Surface.Diagnostics.Log(starting ? "Study table started" : "Study table: joining");
        RebuildTable();
    }

    private void LeaveTable()
    {
        _shareNext = false;
        if (_room is not { } room) return;
        StopWatching();
        room.Dispose();
        EndTable("");
    }

    private void EndTable(string note)
    {
        _tableTimer.Stop();
        _room = null;
        _tableThumbs.Clear();
        (_tableNote, _shareNext) = (note, false);
        HideShareAsk();
        PlaceKeepButtons();
        CloseWatchPane();
        ShowSharing();
        RebuildTable();
        ShowTableButton();
        if (note.Length > 0) ShowNotice(note);
    }

    private void TableTick()
    {
        if (_room is not { } room) return;
        try
        {
            if (room.Mine is { } mine)
            {
                mine.Settings = Surface.Settings;
                if (_active?.Title is { Length: > 0 } title) mine.Title = title;
            }
            room.Tick();
            string? end = room.State switch
            {
                TableState.Full => "That table is full. Five people fit.",
                TableState.NotFound => "No table with that code is open right now.",
                TableState.WrongCode => "The first code fits a table, the second one doesn't. Check it and try again.",
                TableState.Removed => "The person who started the table took you off it.",
                _ => null,
            };
            if (end is not null) { room.Dispose(); EndTable(end); return; }
            if (_watchPane?.Visibility == Visibility.Visible) ShowWatched();
            MarkerTick(room);
            if (_tableDirty) { _tableDirty = false; RebuildTable(); }
            ShowSharing();
        }
        catch (Exception ex)
        {
            App.LogCrash("study table", ex);
            room.Dispose();
            EndTable("The study table stopped. Your notes are fine. You can join again.");
        }
    }

    // ------------------------------------------------------------------ sharing my page

    private void ToggleSharing()
    {
        if (!AtTable) { ShowNotice("Start or join a study table first"); return; }
        if (_room!.Mine is not null) { _room.StopSharing(); ShowSharing(); RebuildTable(); return; }
        if (_store is null || _page is null) return;
        HideShareAsk();
        Surface.CommitEdit();
        _room.Share(new SharedPage(Surface.Document, Surface.Settings, _active?.Title ?? _page.Title, _page.Id));
        ShowSharing();
        RebuildTable();
    }

    /// <summary>The page is about to change: sharing ends before the next page is in the document.</summary>
    private void TablePageLeaving()
    {
        _shareNext |= _room?.Mine is not null;
        _room?.StopSharing();
        ShowSharing();
    }

    private void TablePageLoaded()
    {
        HideShareAsk();
        SeePageForTable();
        if (!_shareNext || !AtTable) return;
        _shareNext = false;
        var words = new TextBlock { Text = "Share this one too?", FontSize = 13, Foreground = B(TextColor), VerticalAlignment = VerticalAlignment.Center };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        row.Children.Add(words);
        row.Children.Add(TableAction("Share", ToggleSharing, main: true));
        row.Children.Add(TableAction("Not now", HideShareAsk));
        _shareAsk = RaisedPanel(row, new Thickness(12, 6, 8, 6));
        _shareAsk.HorizontalAlignment = HorizontalAlignment.Center;
        _shareAsk.VerticalAlignment = VerticalAlignment.Top;
        _shareAsk.Margin = new Thickness(0, 10, 0, 0);
        AutomationProperties.SetLiveSetting(words, AutomationLiveSetting.Polite);
        Stage.Children.Insert(Stage.Children.IndexOf(WheelLayer), _shareAsk);
    }

    private void HideShareAsk()
    {
        if (_shareAsk is not null) Stage.Children.Remove(_shareAsk);
        _shareAsk = null;
    }

    private static string Looking(IReadOnlyList<Member> people) => people.Count switch
    {
        0 => "Nobody is looking yet.",
        1 => $"{people[0].Name} is looking.",
        _ => $"{string.Join(", ", people.Take(people.Count - 1).Select(p => p.Name))} and {people[^1].Name} are looking.",
    };

    /// <summary>The orange edge round the page and the tab that says who is looking, for as long as sharing is on.</summary>
    private void ShowSharing()
    {
        bool on = _room?.Mine is not null;
        if (_shareEdge is null)
        {
            if (!on) return;
            _shareEdge = new Border { BorderBrush = B(OrangeColor), BorderThickness = new Thickness(2), IsHitTestVisible = false };
            _shareWords = new TextBlock { FontSize = 12, Foreground = B(OnAccentColor), VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetLiveSetting(_shareWords, AutomationLiveSetting.Polite);
            var stop = new Button { Content = new TextBlock { Text = "Stop", FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = B(OnAccentColor) }, Padding = new Thickness(8, 2, 8, 3), MinHeight = 24, BorderThickness = new Thickness(0) };
            Neutralize(stop);
            AutomationProperties.SetName(stop, "Stop sharing this page");
            stop.Click += (_, _) => { if (_room?.Mine is not null) ToggleSharing(); };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            row.Children.Add(_shareWords);
            row.Children.Add(stop);
            _shareTab = new Border { Child = row, Background = B(OrangeColor), Padding = new Thickness(12, 1, 4, 1), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
            _coverButtons = new Canvas();
            Stage.Children.Insert(1, _shareEdge);
            Stage.Children.Insert(2, _shareTab);
            Stage.Children.Insert(1, _coverButtons);
            Surface.ViewChanged += _ => PlaceCoverButtons();
        }
        _shareEdge.Visibility = _shareTab!.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (on)
        {
            string words = _room!.State == TableState.Paused ? "Table is paused. Your notes keep working." : "Sharing this page. " + Looking(_room.Watchers);
            if (_shareWords.Text != words) _shareWords.Text = words;
        }
        PlaceCoverButtons();
    }

    private readonly Dictionary<Guid, Button> _covers = new();

    /// <summary>Beside each boxed answer watchers can't see: a small ruled cell, part of the sheet, that shows it to them.</summary>
    private void PlaceCoverButtons()
    {
        if (_coverButtons is not { } layer) return;
        var boxes = _room is { Mine: { } mine, Watchers.Count: > 0 } ? mine.Covered : [];
        foreach (var gone in _covers.Keys.Where(k => boxes.All(b => b.Box.Id != k)).ToList())
        {
            layer.Children.Remove(_covers[gone]);
            _covers.Remove(gone);
        }
        foreach (var b in boxes)
        {
            if (!_covers.TryGetValue(b.Box.Id, out var button))
            {
                button = SheetCell("Covered. Show it", "This answer is covered for people looking. Show it");
                var id = b.Box.Id;
                button.Click += (_, _) => { _room?.Mine?.Show(id); PlaceCoverButtons(); _tableDirty = true; };
                _covers[id] = button;
                layer.Children.Add(button);
            }
            var at = Surface.View.ToScreen(new System.Numerics.Vector2(b.Area.Right + 8, b.Area.Y));
            Canvas.SetLeft(button, at.X);
            Canvas.SetTop(button, at.Y);
        }
    }

    // ------------------------------------------------------------------ looking at a friend's page

    private void WatchFriend(string id)
    {
        if (_room is not { } room || room.Members.FirstOrDefault(m => m.Id == id) is not { } who) return;
        if (who.PageTitle is null) { ShowNotice($"{who.Name} isn't sharing a page right now"); return; }
        Surface.CommitEdit();
        Surface.ClearSelection();
        room.Watch(id);
        if (_watchPane is null) BuildWatchPane();
        _watchPane!.Visibility = Visibility.Visible;
        ShowWatched();
        _watchView!.Focus(FocusState.Programmatic);
        RebuildTable();
    }

    private void BuildWatchPane()
    {
        _watchView = new TablePageView();
        _watchChip = new Microsoft.UI.Xaml.Shapes.Rectangle { Width = 10, Height = 10, VerticalAlignment = VerticalAlignment.Center };
        _watchTitle = new TextBlock { FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = B(TextColor), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(12, 0, 0, 0) };
        left.Children.Add(_watchChip);
        left.Children.Add(_watchTitle);
        left.Children.Add(new TextBlock { Text = "live, draw with the pen to point", FontSize = 12, Foreground = B(MutedColor), VerticalAlignment = VerticalAlignment.Center });
        var back = TableAction("Back to my page (Esc)", () => StopWatching(), main: true);
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        tools.Children.Add(BuildMarkerButton());
        tools.Children.Add(back);
        SetUpWatchMarker();
        var head = new Grid { Height = _tablet ? 52 : 40, Background = B(BarColor), BorderBrush = B(LineColor), BorderThickness = new Thickness(0, 0, 0, 1) };
        head.Children.Add(left);
        head.Children.Add(tools);
        _watchPane = new Grid { Background = B(WindowColor), Margin = new Thickness(0, 0, TablePanelWidth, 0) };
        _watchPane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _watchPane.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _watchPane.Children.Add(head);
        Grid.SetRow(_watchView, 1);
        _watchPane.Children.Add(_watchView);
        Stage.Children.Insert(Stage.Children.IndexOf(_tablePanel), _watchPane);
    }

    private void ShowWatched()
    {
        if (_room is not { WatchingId: { } id } room || room.Members.FirstOrDefault(m => m.Id == id) is not { } who) { StopWatching(); return; }
        _watchTitle.Text = who.PageTitle is { Length: > 0 } title ? $"{who.Name}'s page: {title}" : $"{who.Name}'s page";
        _watchChip.Fill = B(TableColours[who.Colour]);
        _watchView!.MarkColour = TableRoom.Colours[room.Members.FirstOrDefault(m => m.Id == room.MyId)?.Colour ?? 0];
        _watchView.Show(room.Watching, who.Name);
    }

    /// <summary>Back to my own page. False when I was there already.</summary>
    private bool StopWatching()
    {
        if (_watchPane?.Visibility != Visibility.Visible) return false;
        _room?.Watch(null);
        CloseWatchPane();
        return true;
    }

    private void CloseWatchPane()
    {
        if (_watchPane?.Visibility != Visibility.Visible) return;
        _watchPane.Visibility = Visibility.Collapsed;
        _watchView!.Show(null, "");
        Surface.Focus(FocusState.Programmatic);
        _tableDirty = true;
    }

    /// <summary>While a friend's page covers mine, keys that would change my page without showing it do nothing. M marks.</summary>
    private bool HiddenByTable(VirtualKey key)
    {
        if (_watchPane?.Visibility != Visibility.Visible) return false;
        if (key == VirtualKey.M) { _watchView!.MarkMiddle(); return true; }
        return key is VirtualKey.Z or VirtualKey.Y or VirtualKey.X or VirtualKey.V or VirtualKey.D or VirtualKey.G or VirtualKey.A or VirtualKey.N or VirtualKey.Number3 or VirtualKey.Delete;
    }

    // ------------------------------------------------------------------ the panel

    private void BuildTablePanel()
    {
        if (_tablePanel is not null) return;
        _tableBody = new StackPanel { Spacing = 10 };
        _tablePanel = new Border
        {
            Width = TablePanelWidth,
            HorizontalAlignment = HorizontalAlignment.Right,
            Child = new ScrollViewer { Content = _tableBody, HorizontalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            Background = B(BarColor), BorderBrush = B(LineColor), BorderThickness = new Thickness(1, 0, 0, 0),
            Padding = new Thickness(14, 10, 14, 12),
            Visibility = Visibility.Collapsed,
        };
        AutomationProperties.SetName(_tablePanel, "Study table");
        Stage.Children.Insert(Stage.Children.IndexOf(WheelLayer), _tablePanel);
    }

    private Button TableAction(string label, Action click, bool main = false, string? name = null)
    {
        var b = new Button
        {
            Content = new TextBlock { Text = label, FontSize = 12, Foreground = B(main ? OnAccentColor : TextColor), TextWrapping = TextWrapping.Wrap },
            Padding = new Thickness(12, 6, 12, 7), MinHeight = _tablet ? 44 : 32, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1),
        };
        if (!main) Neutralize(b);
        b.Background = B(main ? TextColor : RaisedColor);
        b.BorderBrush = B(LineColor);
        if (main)
            foreach (var state in new[] { "ButtonBackgroundPointerOver", "ButtonBackgroundPressed" }) b.Resources[state] = B(C(0xFFC4C0B9));
        AutomationProperties.SetName(b, name ?? label);
        b.Click += (_, _) => click();
        return b;
    }

    private static TextBlock TableText(string text, bool muted = false, double size = 12.5) =>
        new() { Text = text, FontSize = size, Foreground = B(muted ? MutedColor : TextColor), TextWrapping = TextWrapping.Wrap };

    private static TextBlock TableHead(string text)
    {
        var t = new TextBlock { Text = text, FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = B(TextColor), Margin = new Thickness(0, 6, 0, 0) };
        AutomationProperties.SetHeadingLevel(t, AutomationHeadingLevel.Level2);
        return t;
    }

    /// <summary>Draws the panel again. Keyboard focus stays on the same button.</summary>
    private void RebuildTable()
    {
        if (_tablePanel?.Visibility != Visibility.Visible) return;
        var focused = Root.XamlRoot is null ? null : FocusManager.GetFocusedElement(Root.XamlRoot) as Control;
        if (focused is TextBox && _room is null && _tableNote.Length == 0 && _tableBody.Children.Count > 0) return; // someone is typing a code
        string? name = focused is not null ? AutomationProperties.GetName(focused) : null;
        bool inside = focused is not null && Descendants(_tableBody).Contains(focused);

        _tableBody.Children.Clear();
        if (!_settings.TableRulesSeen) AddRules(first: true);
        else if (_room is null) AddDoor();
        else if (_room.State == TableState.Joining) AddWaiting();
        else AddSeats(_room);

        if (inside && Descendants(_tableBody).OfType<Control>().FirstOrDefault(c => c.IsTabStop && AutomationProperties.GetName(c) == name) is { } again)
            DispatcherQueue.TryEnqueue(() => again.Focus(FocusState.Programmatic));
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        // The logical children: the visual tree of a fresh panel doesn't exist until it is measured.
        IEnumerable<DependencyObject> children = root switch
        {
            Panel p => p.Children,
            Border { Child: { } c } => [c],
            Button { Content: DependencyObject c } => [c],
            _ => [],
        };
        foreach (var c in children)
        {
            yield return c;
            foreach (var d in Descendants(c)) yield return d;
        }
    }

    private static readonly string[] Rules =
    [
        "Point to where, don't hand over the answer.",
        "Check what your assignment allows before you share it.",
        "Nobody can change your page. Marks fade after 30 seconds, and you choose which to keep. Boxed answers stay covered until you show them.",
        "Anyone can mute, report or leave, no reason needed.",
    ];

    private void AddRules(bool first)
    {
        _tableBody.Children.Add(TableHead("At the table"));
        foreach (var rule in Rules) _tableBody.Children.Add(TableText("•  " + rule, muted: !first));
        if (first) _tableBody.Children.Add(TableAction("Got it", () => { SaveSettings(_settings with { TableRulesSeen = true }); RebuildTable(); }, main: true));
    }

    private void AddDoor()
    {
        _tableBody.Children.Add(TableHead("Study table"));
        _tableBody.Children.Add(TableText("Up to five people see each other's shared page, live.", muted: true));
        if (_tableNote.Length > 0)
        {
            var note = TableText(_tableNote);
            AutomationProperties.SetLiveSetting(note, AutomationLiveSetting.Assertive);
            _tableBody.Children.Add(note);
        }
        var name = new TextBox { Header = "Your name", Text = _settings.TableName, MaxLength = TableRoom.MaxName, PlaceholderText = "What friends call you" };
        AutomationProperties.SetName(name, "Your name at the table");
        _tableBody.Children.Add(name);
        bool Named()
        {
            if (name.Text.Trim().Length == 0) { ShowNotice("Type your name first"); name.Focus(FocusState.Programmatic); return false; }
            if (name.Text.Trim() != _settings.TableName) SaveSettings(_settings with { TableName = name.Text.Trim() });
            return true;
        }
        _tableBody.Children.Add(TableAction("Start a table", () => { if (Named()) OpenTable(TableCode.New(), starting: true); }, main: true));

        _tableBody.Children.Add(TableHead("Join a table"));
        var code = new TextBox { Header = "Link, or both codes", Text = _joinText, PlaceholderText = "ABC234 ABCD-EFGH-JKMN" };
        AutomationProperties.SetName(code, "Table link, or both codes");
        code.TextChanged += (_, _) => _joinText = code.Text;
        void Join()
        {
            if (!Named()) return;
            if (TableCode.Parse(code.Text) is { } c) { _joinText = ""; OpenTable(c, starting: false); }
            else ShowNotice("Paste the whole link, or type both codes: 6 letters, then 12");
        }
        code.KeyDown += (_, e) => { if (e.Key == VirtualKey.Enter) { e.Handled = true; Join(); } };
        _tableBody.Children.Add(code);
        _tableBody.Children.Add(TableAction("Join", Join));
        _tableBody.Children.Add(TableText("Only the page you share is sent, sealed so just your table can read it. Nothing is stored.", muted: true, size: 11.5));
    }

    private void AddWaiting()
    {
        _tableBody.Children.Add(TableHead("Study table"));
        _tableBody.Children.Add(TableText(_room!.Channel.Online ? "Looking for your table" : "Connecting"));
        if (!_room.Channel.Online) _tableBody.Children.Add(TableText("This needs internet. Your notes keep working without it.", muted: true));
        _tableBody.Children.Add(TableAction("Cancel", LeaveTable));
    }

    private void AddSeats(TableRoom room)
    {
        bool paused = room.State == TableState.Paused;
        if (paused)
        {
            var words = TableText("Table is paused. Your notes keep working, and it comes back by itself.");
            AutomationProperties.SetLiveSetting(words, AutomationLiveSetting.Polite);
            _tableBody.Children.Add(words);
        }

        _tableBody.Children.Add(TableHead("Your page"));
        bool sharing = room.Mine is not null;
        var share = TableAction(sharing ? "Stop sharing" : "Share this page", ToggleSharing, main: !sharing);
        share.HorizontalAlignment = HorizontalAlignment.Stretch;
        _tableBody.Children.Add(share);
        if (sharing)
        {
            _tableBody.Children.Add(TableText(Looking(room.Watchers), muted: true));
            int covered = room.Mine!.Covered.Count;
            if (covered > 0)
            {
                _tableBody.Children.Add(TableText(covered == 1 ? "1 boxed answer is covered." : $"{covered} boxed answers are covered.", muted: true));
                _tableBody.Children.Add(TableAction(covered == 1 ? "Show it" : "Show all of them", () => { room.Mine?.ShowAll(); _tableDirty = true; }, name: "Show covered answers to the table"));
            }
        }

        var others = room.Members.Where(m => m.Id != room.MyId).ToList();
        _tableBody.Children.Add(TableHead(others.Count == 0 ? "Nobody else is here yet" : "At this table"));
        foreach (var m in others) _tableBody.Children.Add(FriendTile(room, m));

        AddMyDone(room);

        if (room.Members.Count < TableRoom.MaxPeople)
        {
            _tableBody.Children.Add(TableHead("Ask someone over"));
            var codes = TableText($"{room.Code.Room}\n{room.Code.SecretInGroups}", size: 15);
            codes.FontFamily = MonoFont;
            codes.IsTextSelectionEnabled = true;
            AutomationProperties.SetName(codes, "Table codes " + string.Join(' ', (room.Code.Room + room.Code.Secret).AsEnumerable()));
            _tableBody.Children.Add(codes);
            _tableBody.Children.Add(TableAction("Copy link", () =>
            {
                var package = new DataPackage();
                package.SetText(room.Code.Link(TableConfig.WebPage));
                try { Clipboard.SetContent(package); ShowNotice("Link copied. Anyone with it can join, so send it only to your friends"); }
                catch (Exception ex) { Surface.Diagnostics.Log("Copy failed: " + ex.Message); ShowNotice("Couldn't copy. Read the two codes out instead"); }
            }, name: "Copy the table's link"));
        }
        AddRules(first: false);
        var leave = TableAction("Leave table", LeaveTable);
        leave.Margin = new Thickness(0, 8, 0, 0);
        _tableBody.Children.Add(leave);
    }

    private FrameworkElement FriendTile(TableRoom room, Member m)
    {
        bool muted = room.IsMuted(m.Id), watching = room.WatchingId == m.Id;
        var face = new StackPanel { Spacing = 6 };
        if (m.Thumb is { } thumb && !muted && m.PageTitle is not null)
            face.Children.Add(new Border { Height = 160, Background = B(InsetColor), Child = new Image { Source = TableThumb(thumb), Stretch = Stretch.Uniform } });
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        line.Children.Add(new Microsoft.UI.Xaml.Shapes.Rectangle { Width = 10, Height = 10, Fill = B(TableColours[m.Colour]), VerticalAlignment = VerticalAlignment.Center });
        line.Children.Add(new TextBlock { Text = m.Name, FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = B(TextColor) });
        face.Children.Add(line);
        string state = muted ? "Muted" : m.PageTitle is { } title ? title.Length > 0 ? title : "Sharing a page" : "Not sharing";
        face.Children.Add(new TextBlock { Text = state, FontSize = 12, Foreground = B(MutedColor), TextTrimming = TextTrimming.CharacterEllipsis });

        var tile = new Button
        {
            Content = face, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(8), CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), IsEnabled = !muted && m.PageTitle is not null,
        };
        Neutralize(tile);
        tile.Background = B(RaisedColor);
        tile.BorderBrush = B(watching ? OrangeColor : LineColor);
        AutomationProperties.SetName(tile, m.PageTitle is null || muted ? $"{m.Name}: {state}" : $"Look at {m.Name}'s page: {state}");
        tile.Click += (_, _) => WatchFriend(m.Id);

        var menu = new MenuFlyout();
        AddMenu(menu, muted ? "Unmute" : "Mute, only for you", () => { if (!muted && room.WatchingId == m.Id) StopWatching(); room.Mute(m.Id, !muted); });
        if (!muted) AddMenu(menu, room.IsMarkerMuted(m.Id) ? $"Show {m.Name}'s marker" : $"Hide {m.Name}'s marker", () => room.MuteMarker(m.Id, !room.IsMarkerMuted(m.Id)));
        AddMenu(menu, "Report", () => _ = ReportTableAsync());
        if (room.CanRemove) AddMenu(menu, "Take off the table", () => _ = RemoveFriendAsync(room, m));
        var more = ChromeButton(Icon("more", MutedColor));
        (more.Width, more.Height) = _tablet ? (44, 44) : (32, 32);
        more.HorizontalAlignment = HorizontalAlignment.Right;
        more.VerticalAlignment = VerticalAlignment.Bottom;
        more.Flyout = menu;
        AutomationProperties.SetName(more, $"Mute or report {m.Name}");
        var both = new Grid();
        both.Children.Add(tile);
        both.Children.Add(more);
        return muted ? both : WithDone(both, m);
    }

    private BitmapImage TableThumb(TablePicture picture)
    {
        if (_tableThumbs.TryGetValue(picture.Data, out var have)) return have;
        if (_tableThumbs.Count > 12) _tableThumbs.Clear();
        var image = new BitmapImage();
        _tableThumbs[picture.Data] = image;
        _ = LoadAsync();
        return image;

        async Task LoadAsync()
        {
            try
            {
                using var stream = new InMemoryRandomAccessStream();
                await stream.WriteAsync(picture.Data.AsBuffer());
                stream.Seek(0);
                await image.SetSourceAsync(stream);
            }
            catch (Exception ex) { Surface.Diagnostics.Log("Table tile: " + ex.Message); }
        }
    }

    private async Task RemoveFriendAsync(TableRoom room, Member m)
    {
        if (!await ConfirmAsync($"Take {m.Name} off the table?", "They still know the codes. To be sure they stay out, start a new table.", "Take off")) return;
        if (room.WatchingId == m.Id) StopWatching();
        room.Remove(m.Id);
    }

    /// <summary>Opens the person's own email app. Only the time is filled in: no names and nothing from a page.</summary>
    private async Task ReportTableAsync()
    {
        var uri = new Uri($"mailto:{ProblemReport.SupportAddress}?subject={Uri.EscapeDataString("Squagle study table report")}" +
            $"&body={Uri.EscapeDataString($"Table time: {DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC\r\nSquagle {AppVersion}\r\n\r\nWhat happened:\r\n")}");
        if (!await Launcher.LaunchUriAsync(uri)) ShowNotice($"No email app opened. You can write to {ProblemReport.SupportAddress}");
    }
}
