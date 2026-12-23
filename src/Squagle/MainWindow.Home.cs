using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Squagle.Storage;

namespace Squagle;

/// <summary>
/// Home (v0.13 part 3, shelves in v0.16): a search box, a Continue row of the six most recent pages, pinned
/// notebooks, then each shelf (a coloured, foldable group that is a real folder) and the notebooks on no shelf.
/// Drag a cover onto a shelf to move it. Opening a cover shows its pages as thumbnails, grouped by section; tap a
/// notebook or section title to rename it. Ctrl+H or the house button at the top of the tab rail.
/// </summary>
public sealed partial class MainWindow
{
    private Border? _home;
    private StackPanel? _homeBody;
    private NotebookStore? _homeNotebook;

    private void ToggleHome()
    {
        if (_library is null) return;
        if (_home is null)
        {
            _homeBody = new StackPanel { Spacing = 14, Padding = new Thickness(32, 24, 32, 40), MaxWidth = 1200, HorizontalAlignment = HorizontalAlignment.Left };
            _home = new Border
            {
                Background = B(BarColor),
                Child = new ScrollViewer { Content = _homeBody, HorizontalScrollMode = ScrollMode.Disabled },
                Visibility = Visibility.Collapsed,
            };
            Stage.Children.Insert(Stage.Children.IndexOf(WheelLayer), _home);
        }
        bool show = _home.Visibility != Visibility.Visible;
        _home.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        _homeNotebook = null;
        if (show) RebuildHome();
    }

    private void CloseHome()
    {
        if (_home is not null) _home.Visibility = Visibility.Collapsed;
    }

    private void RebuildHome()
    {
        if (_library is null || _homeBody is null) return;
        var body = _homeBody;
        body.Children.Clear();

        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        if (_homeNotebook is { } open)
        {
            var back = PanelButton("‹ Home", () => { _homeNotebook = null; RebuildHome(); });
            title.Children.Add(back);
            title.Children.Add(RenameableTitle(open.NotebookTitle, 22, "Tap to rename the notebook",
                () => _ = RenameNotebookAsync(open).ContinueWith(_ => DispatcherQueue.TryEnqueue(RebuildHome))));
        }
        else
        {
            title.Children.Add(Text("Home", 22, TextColor, true));
            int day = _streak.Shown(DateOnly.FromDateTime(DateTime.Now));
            if (day > 0) title.Children.Add(Text($"Day {day}", 13, MutedColor));
        }
        header.Children.Add(title);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        if (_homeNotebook is null) buttons.Children.Add(PanelButton("New shelf", () => _ = NewShelfAsync()));
        buttons.Children.Add(PanelButton("New notebook", () => _ = NewNotebookFromHomeAsync()));
        buttons.Children.Add(PanelButton("Close (Ctrl H)", CloseHome));
        Grid.SetColumn(buttons, 1);
        header.Children.Add(buttons);
        body.Children.Add(header);

        var notebooks = _library.Notebooks();
        if (_homeNotebook is { } nb)
        {
            BuildNotebookPages(body, nb);
            return;
        }

        // Search (v0.16): filters notebooks by name and finds pages by title, tags, typed text and PDF text.
        _homeSearch ??= NewHomeSearch();
        if (_homeSearch.Parent is Panel oldParent) oldParent.Children.Remove(_homeSearch);
        body.Children.Add(_homeSearch);
        _homeResults = new StackPanel { Spacing = 14 };
        body.Children.Add(_homeResults);
        FillHomeResults(notebooks);
    }

    private TextBox? _homeSearch;
    private StackPanel? _homeResults;
    private readonly DispatcherTimer _homeSearchTimer = new() { Interval = TimeSpan.FromMilliseconds(180) };

    private TextBox NewHomeSearch()
    {
        var box = new TextBox
        {
            PlaceholderText = "Search notebooks and pages",
            MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 360,
            FontSize = 14, Padding = new Thickness(10, 7, 10, 7),
        };
        _homeSearchTimer.Tick += (_, _) =>
        {
            _homeSearchTimer.Stop();
            if (_library is not null && _homeNotebook is null) FillHomeResults(_library.Notebooks());
        };
        box.TextChanged += (_, _) => { _homeSearchTimer.Stop(); _homeSearchTimer.Start(); };
        box.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Escape) box.Text = ""; };
        return box;
    }

    /// <summary>Everything under the search box: results while searching, else Continue, pinned, shelves, the rest.</summary>
    private void FillHomeResults(List<NotebookStore> notebooks)
    {
        if (_homeResults is null || _library is null) return;
        var results = _homeResults;
        results.Children.Clear();
        var pinned = _settings.FavoriteNotebooks;
        bool IsPinned(NotebookStore n) => pinned.Contains(FileKey(n));
        string query = _homeSearch?.Text.Trim() ?? "";

        if (query.Length > 0)
        {
            var named = notebooks.Where(n => n.NotebookTitle.Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToList();
            if (named.Count > 0)
            {
                results.Children.Add(Text("Notebooks", 13, MutedColor, true));
                results.Children.Add(CoverGrid(named.OrderBy(n => n.NotebookTitle, StringComparer.CurrentCultureIgnoreCase), IsPinned, null));
            }
            var hits = new List<(NotebookStore Notebook, PageInfo Page)>();
            try
            {
                foreach (var (n, hit) in _library.Search(query, 60))
                    if (n.GetPageInfo(hit.PageId) is { } info && !hits.Any(h => h.Notebook == n && h.Page.Id == info.Id)) hits.Add((n, info));
            }
            catch (Exception ex) { Surface.Diagnostics.Log("Home search: " + ex.Message); }
            results.Children.Add(Text(hits.Count == 0 ? "No pages found" : $"Pages ({hits.Count})", 13, MutedColor, true));
            var grid = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemWidth = 216, ItemHeight = 186 };
            foreach (var (n, p) in hits.Take(36)) grid.Children.Add(PageCard(n, p, 200, 130, n.NotebookTitle));
            results.Children.Add(grid);
            return;
        }

        // Continue: the six pages changed most recently, in any notebook.
        var recent = notebooks
            .SelectMany(n => n.Pages().Select(p => (Notebook: n, Page: p)))
            .OrderByDescending(x => x.Page.Modified)
            .Take(6)
            .ToList();
        if (recent.Count > 0)
        {
            results.Children.Add(Text("Continue", 13, MutedColor, true));
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            foreach (var (n, p) in recent)
                row.Children.Add(PageCard(n, p, 200, 150, n.NotebookTitle));
            results.Children.Add(new ScrollViewer { Content = row, HorizontalScrollMode = ScrollMode.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollMode = ScrollMode.Disabled });
        }

        var byTitle = notebooks.OrderBy(n => n.NotebookTitle, StringComparer.CurrentCultureIgnoreCase).ToList();
        var top = byTitle.Where(IsPinned).ToList();
        if (top.Count > 0)
        {
            results.Children.Add(Text("Pinned", 13, MutedColor, true));
            results.Children.Add(CoverGrid(top, IsPinned, null));
        }
        foreach (var shelf in _library.Shelves())
        {
            var on = byTitle.Where(n => !IsPinned(n) && string.Equals(_library.ShelfOf(n.FilePath), shelf.Name, StringComparison.OrdinalIgnoreCase)).ToList();
            int count = byTitle.Count(n => string.Equals(_library.ShelfOf(n.FilePath), shelf.Name, StringComparison.OrdinalIgnoreCase));
            results.Children.Add(ShelfHeader(shelf, count));
            if (!shelf.Collapsed) results.Children.Add(CoverGrid(on, IsPinned, shelf.Name, empty: count == 0 ? "Drag notebooks here, or use a notebook's menu > Move to shelf" : null));
        }
        var loose = byTitle.Where(n => !IsPinned(n) && _library.ShelfOf(n.FilePath) is null).ToList();
        var looseHead = Text(_library.Shelves().Count > 0 ? "Not on a shelf" : "Notebooks", 13, MutedColor, true);
        AcceptNotebookDrop(looseHead, null);
        results.Children.Add(looseHead);
        results.Children.Add(CoverGrid(loose, IsPinned, null, dropTarget: true));
    }

    private VariableSizedWrapGrid CoverGrid(IEnumerable<NotebookStore> notebooks, Func<NotebookStore, bool> pinned, string? shelf, string? empty = null, bool dropTarget = false)
    {
        var covers = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemWidth = 156, ItemHeight = 212, MinHeight = 48, Background = B(C(0x00000000)) };
        foreach (var n in notebooks) covers.Children.Add(Cover(n, pinned(n)));
        if (empty is not null && covers.Children.Count == 0)
        {
            var hint = Text(empty, 12, MutedColor);
            hint.Margin = new Thickness(4, 12, 0, 0);
            VariableSizedWrapGrid.SetColumnSpan(hint, 4);
            covers.Children.Add(hint);
            covers.ItemHeight = 48;
        }
        if (shelf is not null || dropTarget) AcceptNotebookDrop(covers, shelf);
        return covers;
    }

    /// <summary>A shelf's heading: colour bar, name and count, then collapse and a menu. Notebooks can be dropped on it.</summary>
    private FrameworkElement ShelfHeader(ShelfInfo shelf, int count)
    {
        var row = new Grid { Padding = new Thickness(0, 6, 0, 2), Background = B(C(0x00000000)) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var toggle = new Button { Padding = new Thickness(6, 4, 10, 4), BorderThickness = new Thickness(0), MinHeight = 36 };
        Neutralize(toggle);
        var inner = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        inner.Children.Add(Text(shelf.Collapsed ? "▸" : "▾", 13, MutedColor));
        inner.Children.Add(new Border { Width = 4, Height = 18, CornerRadius = new CornerRadius(2), Background = B(C(shelf.Color)) });
        inner.Children.Add(Text(shelf.Name, 15, TextColor, true));
        inner.Children.Add(Text(count == 1 ? "1 notebook" : $"{count} notebooks", 12, MutedColor));
        toggle.Content = inner;
        AutomationProperties.SetName(toggle, shelf.Name + (shelf.Collapsed ? ", collapsed" : ""));
        ToolTipService.SetToolTip(toggle, shelf.Collapsed ? "Show this shelf" : "Fold this shelf away");
        toggle.Click += (_, _) => { _library?.UpdateShelf(shelf with { Collapsed = !shelf.Collapsed }); RebuildHome(); };
        row.Children.Add(toggle);

        var menu = new MenuFlyout();
        AddMenu(menu, "Rename shelf", () => _ = RenameShelfAsync(shelf));
        var colours = new MenuFlyoutSubItem { Text = "Colour" };
        foreach (var (name, color) in NotebookColors)
        {
            var item = new MenuFlyoutItem { Text = name, Icon = new FontIcon { Glyph = "●", Foreground = B(C(color)) } };
            item.Click += (_, _) => { _library?.UpdateShelf(shelf with { Color = color }); RebuildHome(); };
            colours.Items.Add(item);
        }
        menu.Items.Add(colours);
        var shelves = _library?.Shelves() ?? new();
        int index = shelves.FindIndex(x => x.Name == shelf.Name);
        AddMenu(menu, "Move up", () => { _library?.UpdateShelf(shelf, index - 1); RebuildHome(); }, index > 0);
        AddMenu(menu, "Move down", () => { _library?.UpdateShelf(shelf, index + 1); RebuildHome(); }, index < shelves.Count - 1);
        AddMenu(menu, "New notebook on this shelf", () => _ = NewNotebookAsync(shelf.Name).ContinueWith(_ => DispatcherQueue.TryEnqueue(RebuildHome)));
        AddMenu(menu, "Open the folder", () => OpenFolder(_library!.ShelfPath(shelf.Name)));
        menu.Items.Add(new MenuFlyoutSeparator());
        AddMenu(menu, "Remove shelf (keeps its notebooks)", () => _ = RemoveShelfAsync(shelf));
        var more = ChromeButton(new Viewbox { Width = 14, Height = 14, Child = Icon("more", MutedColor) });
        more.Width = 34; more.Height = 34;
        more.Flyout = menu;
        ToolTipService.SetToolTip(more, "Shelf options");
        more.HorizontalAlignment = HorizontalAlignment.Left;
        Grid.SetColumn(more, 1);
        row.Children.Add(more);
        row.ContextFlyout = menu;
        AcceptNotebookDrop(row, shelf.Name);
        return row;
    }

    // ---------------------------------------------------------------- drag and drop

    private const string NotebookDragPrefix = "squagle-notebook:";

    private void MakeNotebookDraggable(UIElement element, NotebookStore n)
    {
        element.CanDrag = true;
        element.DragStarting += (_, e) =>
        {
            e.Data.SetText(NotebookDragPrefix + n.FilePath);
            e.Data.RequestedOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation.Move;
        };
    }

    private void AcceptNotebookDrop(UIElement target, string? shelf)
    {
        target.AllowDrop = true;
        target.DragOver += (_, e) =>
        {
            if (!e.DataView.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.Text)) return;
            e.AcceptedOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation.Move;
            e.DragUIOverride.Caption = shelf is null ? "Take off the shelf" : "Put on " + shelf;
        };
        target.Drop += async (_, e) =>
        {
            try
            {
                if (!e.DataView.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.Text)) return;
                var text = await e.DataView.GetTextAsync();
                if (!text.StartsWith(NotebookDragPrefix, StringComparison.Ordinal) || _library is null) return;
                var path = text[NotebookDragPrefix.Length..];
                if (_library.Notebooks().FirstOrDefault(n => string.Equals(n.FilePath, path, StringComparison.OrdinalIgnoreCase)) is { } nb)
                    await MoveNotebookToShelfAsync(nb, shelf);
            }
            catch (Exception ex)
            {
                App.LogCrash("drop notebook", ex);
            }
        };
    }

    private static string FileKey(NotebookStore n) => System.IO.Path.GetFileName(n.FilePath);

    private static TextBlock Text(string text, double size, Windows.UI.Color color, bool strong = false) => new()
    {
        Text = text, FontSize = size, Foreground = B(color), VerticalAlignment = VerticalAlignment.Center,
        FontWeight = strong ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    /// <summary>A notebook cover: its colour, title and page count. Right-click to pin it first.</summary>
    private Button Cover(NotebookStore n, bool pinned)
    {
        var spine = NotebookSpine(n);
        var face = new Grid { Width = 140, Height = 180 };
        face.Children.Add(new Border { Background = B(Windows.UI.Color.FromArgb(0x33, spine.R, spine.G, spine.B)), CornerRadius = new CornerRadius(4, 10, 10, 4), BorderBrush = B(spine), BorderThickness = new Thickness(6, 1, 1, 1) });
        var label = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(16, 0, 10, 12), Spacing = 2 };
        label.Children.Add(new TextBlock { Text = n.NotebookTitle, FontSize = 14, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = B(TextColor), TextWrapping = TextWrapping.Wrap, MaxLines = 3 });
        label.Children.Add(Text($"{n.Pages().Count} pages{(pinned ? " · pinned" : "")}", 11, MutedColor));
        face.Children.Add(label);
        var b = new Button { Content = face, Padding = new Thickness(0), BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(10) };
        Neutralize(b);
        AutomationProperties.SetName(b, n.NotebookTitle);
        b.Click += (_, _) => { _homeNotebook = n; RebuildHome(); };
        MakeNotebookDraggable(b, n);
        var menu = new MenuFlyout();
        AddMenu(menu, pinned ? "Unpin" : "Pin to the top", () =>
        {
            var key = FileKey(n);
            var list = _settings.FavoriteNotebooks.ToList();
            if (!list.Remove(key)) list.Add(key);
            SaveSettings(_settings with { FavoriteNotebooks = list });
            RebuildHome();
        });
        AddMenu(menu, "Rename notebook", () => _ = RenameNotebookAsync(n).ContinueWith(_ => DispatcherQueue.TryEnqueue(RebuildHome)));
        menu.Items.Add(ShelfMenu(n));
        AddDeleteExample(menu, n);
        b.ContextFlyout = menu;
        return b;
    }

    /// <summary>A page thumbnail (loaded after the card shows) with its title; tap opens it.</summary>
    private Button PageCard(NotebookStore n, PageInfo p, double w, double h, string? detail)
    {
        var image = new Image { Stretch = Stretch.UniformToFill, Width = w, Height = h };
        var frame = new Border
        {
            Width = w, Height = h, Background = B(C(0xFF0E0D0C)), BorderBrush = B(LineColor), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6), Child = image,
        };
        var stack = new StackPanel { Spacing = 4, Width = w };
        stack.Children.Add(frame);
        stack.Children.Add(Text(string.IsNullOrWhiteSpace(p.Title) ? "Untitled" : p.Title, 12, TextColor));
        if (detail is not null) stack.Children.Add(Text(detail, 11, MutedColor));
        var b = new Button { Content = stack, Padding = new Thickness(4), BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(8) };
        Neutralize(b);
        AutomationProperties.SetName(b, p.Title);
        b.Click += (_, _) => { CloseHome(); _ = ShowPageAsync(n, p.Id, newTab: false); };
        var menu = new MenuFlyout();
        AddMenu(menu, "Open in new tab", () => { CloseHome(); _ = ShowPageAsync(n, p.Id, newTab: true); });
        AddMenu(menu, "Rename", () => _ = RenamePageAsync(n, p.Id, p.Title).ContinueWith(_ => DispatcherQueue.TryEnqueue(RebuildHome)));
        b.ContextFlyout = menu;
        // Thumbnails load after layout, so Home opens at once even with many pages.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (n.LoadThumbnail(p.Id) is { } png) _ = SetImageAsync(image, png);
        });
        return b;
    }

    private void BuildNotebookPages(StackPanel body, NotebookStore nb)
    {
        foreach (var section in nb.Sections())
        {
            var pages = nb.Pages(section.Id);
            var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            head.Children.Add(RenameableTitle(section.Title, 14, "Tap to rename the section",
                () => _ = RenameSectionAsync(nb, section).ContinueWith(_ => DispatcherQueue.TryEnqueue(RebuildHome))));
            head.Children.Add(PanelButton("New page", () => { CloseHome(); _ = NewPageInAsync(nb, section.Id); }));
            body.Children.Add(head);
            var grid = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemWidth = 180, ItemHeight = 170 };
            foreach (var p in pages) grid.Children.Add(PageCard(nb, p, 160, 120, null));
            body.Children.Add(grid);
        }
    }

    private async Task NewNotebookFromHomeAsync()
    {
        await NewNotebookAsync();
        RebuildHome();
    }
}
