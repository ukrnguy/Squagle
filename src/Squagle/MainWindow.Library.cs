using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Squagle.Ink;
using Squagle.Pages;
using Squagle.Pdf;
using Squagle.Rendering;
using Squagle.Storage;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.System;
using Windows.UI;

using Squagle.Search;

namespace Squagle;

/// <summary>
/// M4: every notebook in the library, page tabs on the left rail, the library panel (notebooks, sections,
/// pages), search across everything, and PDF import. Only one page is attached to the surface at a time;
/// switching tabs saves the view and a thumbnail of the page being left.
/// </summary>
public sealed partial class MainWindow
{
    private const double RailWide = 232, RailNarrow = 48, LibraryWidth = 340;

    /// <summary>Muted notebook colours: only ever used as the thin spine of a tab, so the page stays calm.</summary>
    private static readonly (string Name, uint Color)[] NotebookColors =
    [
        ("Clay", 0xFFB0704A), ("Ochre", 0xFFB39548), ("Sage", 0xFF6E9A78), ("Teal", 0xFF4E9A98),
        ("Slate", 0xFF5B7DB1), ("Plum", 0xFF8A6AA8), ("Rose", 0xFFA8606E), ("Graphite", 0xFF77757A),
    ];

    private sealed class Tab(NotebookStore store, string pageId)
    {
        public NotebookStore Store { get; } = store;
        public string PageId { get; } = pageId;
        public string Title = "";
        public byte[]? Thumb;
        public Ellipse? Dot;
    }

    private Library? _library;
    private readonly List<Tab> _tabs = new();
    private Tab? _active;
    private bool _railCollapsed;
    private bool _switching;
    private StackPanel _railHeader = null!;
    private StackPanel _tabList = null!;
    private Border? _libraryPanel;
    private StackPanel _libraryList = null!;
    private readonly HashSet<NotebookStore> _watched = new();
    private int _thumbSaves = -1, _thumbTicks;
    private bool _thumbBusy;

    private bool NarrowRail => _railCollapsed || _tablet;

    // ---------------------------------------------------------------- open and close

    private void InitLibrary()
    {
        _library = new Library(NotebookPaths.DefaultFolder());
        StartInkIndexing();
        StartChecking();
        _library.OpenFailed += (path, ex) =>
        {
            Surface.Diagnostics.Log($"Skipped notebook {System.IO.Path.GetFileName(path)}: {ex.Message}");
            App.LogCrash("open notebook " + path, ex);
        };
        BuildRail();
        SetupSearch();
        Surface.PdfDropped += file => _ = ImportPdfAsync(file);

        var session = SessionState.Load(NotebookPaths.SessionFile());
        _railCollapsed = session.RailCollapsed;
        foreach (var t in session.Tabs)
        {
            if (!System.IO.File.Exists(t.Notebook)) continue;
            if (_library.Open(t.Notebook) is { } store && store.GetPageInfo(t.Page) is { } info
                && !_tabs.Any(x => x.Store == store && x.PageId == info.Id))
                _tabs.Add(new Tab(store, info.Id) { Title = info.Title, Thumb = store.LoadThumbnail(info.Id) });
        }
        int active = Math.Clamp(session.Active, 0, Math.Max(0, _tabs.Count - 1));
        if (_tabs.Count == 0 && !OpenExampleOnFirstStart())
        {
            var notebooks = _library.Notebooks();
            var store = notebooks.FirstOrDefault(n => string.Equals(n.FilePath, System.IO.Path.GetFullPath(NotebookPaths.DefaultNotebook()), StringComparison.OrdinalIgnoreCase))
                ?? notebooks.FirstOrDefault() ?? throw new System.IO.IOException("No notebook could be opened.");
            var rec = store.OpenLastPage();
            _tabs.Add(new Tab(store, rec.Id) { Title = rec.Title, Thumb = store.LoadThumbnail(rec.Id) });
            active = 0;
        }
        LoadPage(_tabs[active]);
        SyncClaude();
        ApplyRailWidth();
        _hudTimer.Tick += (_, _) => OnLibraryTick();
    }

    private void ShutdownLibrary()
    {
        if (_library is null) return;
        if (_store is not null && _page is not null)
        {
            Surface.CommitEdit(); // a text box open at close is saved, not lost
            _store.SaveView(_page.Id, Surface.View);
        }
        SaveSession();
        _store?.Detach();
        _library.Dispose();
        _library = null;
    }

    private void SaveSession()
    {
        if (_library is null) return;
        try
        {
            new SessionState(_tabs.Select(t => new TabState(t.Store.FilePath, t.PageId)).ToList(),
                _active is null ? 0 : Math.Max(0, _tabs.IndexOf(_active)), _railCollapsed).Save(NotebookPaths.SessionFile());
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Surface.Diagnostics.Log("Couldn't save the open tabs: " + ex.Message);
        }
    }

    private void WatchStore(NotebookStore store)
    {
        if (!_watched.Add(store)) return;
        store.SaveFailed += ex => DispatcherQueue.TryEnqueue(() =>
        {
            _storeStatus = "save failed, retrying: " + ex.Message;
            Surface.Diagnostics.Log("Autosave failed, retrying: " + ex.Message);
            App.LogCrash("autosave", ex);
        });
    }

    // ---------------------------------------------------------------- switching pages

    /// <summary>Attaches a tab's page to the surface. The previous page must already be left.</summary>
    private void LoadPage(Tab tab)
    {
        CloseHome();
        var store = tab.Store;
        var rec = store.GetPage(tab.PageId) ?? store.OpenLastPage();
        WatchStore(store);
        var sw = Stopwatch.StartNew();
        _store = store;
        _page = rec;
        _active = tab;
        tab.Title = rec.Title;
        BlockRenderer.Assets = store;
        store.Attach(rec.Id, Surface.Document);
        Surface.PageLoaded(rec.Settings, rec.View);
        _thumbSaves = store.SavesCompleted;
        ChecksPageLoaded();
        TablePageLoaded();
        UpdatePath();
        UpdatePaperChecks();
        SaveSession();
        RebuildRail();
        if (_libraryPanel?.Visibility == Visibility.Visible) RebuildLibrary();
        Surface.Diagnostics.Log($"Opened \"{rec.Title}\": {Surface.Document.Strokes.Count} items in {sw.Elapsed.TotalMilliseconds:0} ms");
    }

    /// <summary>Saves where the current page was left and its thumbnail, then detaches it.</summary>
    private async Task LeavePageAsync()
    {
        if (_store is null || _page is null) return;
        ChecksPageLeaving();
        TablePageLeaving();
        var store = _store;
        var pageId = _page.Id;
        var tab = _active;
        Surface.CommitEdit();
        store.SaveView(pageId, Surface.View);
        try { await MaybeAutoTitleAsync(leaving: true); }
        catch (Exception ex) { Surface.Diagnostics.Log("Page name failed: " + ex.Message); }
        try
        {
            if (await Surface.RenderThumbnailAsync() is { } png)
            {
                store.SaveThumbnail(pageId, png);
                if (tab is not null) tab.Thumb = png;
            }
        }
        catch (Exception ex)
        {
            Surface.Diagnostics.Log("Thumbnail failed: " + ex.Message);
        }
        store.Detach();
        _store = null;
        _page = null;
    }

    private async Task ActivateTabAsync(Tab tab)
    {
        if (tab == _active || _switching) return;
        _switching = true;
        try
        {
            await LeavePageAsync();
            LoadPage(tab);
        }
        catch (Exception ex)
        {
            App.LogCrash("switch page", ex);
            ShowNotice("Couldn't open that page: " + ex.Message);
        }
        finally
        {
            _switching = false;
        }
    }

    /// <summary>Shows a page: its tab if open, else in a new tab, or in place of the current one.</summary>
    private async Task ShowPageAsync(NotebookStore store, string pageId, bool newTab)
    {
        if (_tabs.FirstOrDefault(t => t.Store == store && t.PageId == pageId) is { } open)
        {
            await ActivateTabAsync(open);
            return;
        }
        var info = store.GetPageInfo(pageId);
        var tab = new Tab(store, pageId) { Title = info?.Title ?? "", Thumb = store.LoadThumbnail(pageId) };
        var old = _active;
        _tabs.Insert(old is null ? _tabs.Count : _tabs.IndexOf(old) + 1, tab);
        await ActivateTabAsync(tab);
        if (!newTab && old is not null && _active == tab) _tabs.Remove(old);
        if (_active != tab) _tabs.Remove(tab);
        RebuildRail();
        SaveSession();
    }

    private async Task NewPageAsync()
    {
        if (_store is null || _page is null) return;
        var store = _store;
        string section = store.SectionOf(_page.Id) ?? store.Sections().First().Id;
        var rec = store.CreatePage(section, "Untitled page", Surface.Settings, _page.Id);
        await ShowPageAsync(store, rec.Id, newTab: true);
    }

    private async Task CloseTabAsync(Tab tab)
    {
        if (_tabs.Count <= 1)
        {
            ShowNotice("The last tab stays open.");
            return;
        }
        if (tab == _active)
        {
            int i = _tabs.IndexOf(tab);
            await ActivateTabAsync(_tabs[i + 1 < _tabs.Count ? i + 1 : i - 1]);
            if (_active == tab) return;
        }
        _tabs.Remove(tab);
        RebuildRail();
        SaveSession();
    }

    private async Task CycleTabAsync(int direction)
    {
        if (_active is null || _tabs.Count < 2) return;
        int i = (_tabs.IndexOf(_active) + direction + _tabs.Count) % _tabs.Count;
        await ActivateTabAsync(_tabs[i]);
    }

    /// <summary>Keeps the active tab's save dot and thumbnail current.</summary>
    private void OnLibraryTick()
    {
        if (_active?.Dot is { } dot)
            dot.Visibility = _store is { Pending: > 0 } ? Visibility.Visible : Visibility.Collapsed;
        if (++_thumbTicks < 25 || _thumbBusy || _store is null || _page is null || _switching) return;
        _thumbTicks = 0;
        if (_store.SavesCompleted == _thumbSaves) return;
        _thumbSaves = _store.SavesCompleted;
        _ = RefreshThumbAsync();
    }

    private async Task RefreshThumbAsync()
    {
        _thumbBusy = true;
        try
        {
            await MaybeAutoTitleAsync(leaving: false);
            var store = _store; var page = _page; var tab = _active;
            if (await Surface.RenderThumbnailAsync() is { } png && store == _store && page == _page && tab is not null)
            {
                store!.SaveThumbnail(page!.Id, png);
                tab.Thumb = png;
                RebuildRail();
            }
        }
        catch (Exception ex)
        {
            Surface.Diagnostics.Log("Thumbnail failed: " + ex.Message);
        }
        finally
        {
            _thumbBusy = false;
        }
    }

    // ---------------------------------------------------------------- tab rail

    private void BuildRail()
    {
        _railHeader = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 4, 2, 4) };
        var toggle = ChromeButton(Icon("collapse", TextColor));
        toggle.Click += (_, _) =>
        {
            _railCollapsed = !_railCollapsed;
            ApplyRailWidth();
            SaveSession();
        };
        _railToggle = toggle;
        _railHeader.Children.Add(Ring(toggle, "Narrow tabs"));
        var library = ChromeButton(Icon("library", TextColor));
        library.Click += (_, _) => ToggleLibrary();
        _railHeader.Children.Add(Ring(library, "Library: notebooks, sections, pages (Ctrl L)"));
        var add = ChromeButton(Icon("plus", TextColor));
        add.Click += (_, _) => _ = NewPageAsync();
        _railHeader.Children.Add(Ring(add, "New page after this one (Ctrl T)"));

        _tabList = new StackPanel { Spacing = 0, Margin = new Thickness(0, 2, 0, 12) };
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(_railHeader);
        var scroll = new ScrollViewer { Content = _tabList, HorizontalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetRow(scroll, 1);
        grid.Children.Add(scroll);

        Rail.Background = B(BarColor);
        Rail.BorderBrush = B(LineColor);
        Rail.BorderThickness = new Thickness(0, 0, 1, 0);
        Rail.Child = grid;
    }

    private Button? _railToggle;
    private bool _railBuiltNarrow;

    private void ApplyRailWidth()
    {
        if (Rail is null || _railToggle is null) return;
        bool narrow = NarrowRail;
        Rail.Width = narrow ? RailNarrow : RailWide;
        _railHeader.Orientation = narrow ? Orientation.Vertical : Orientation.Horizontal;
        _railToggle.Content = Icon(_railCollapsed ? "expand" : "collapse", _tablet ? DisabledColor : TextColor);
        _railToggle.IsEnabled = !_tablet;
        ToolTipService.SetToolTip(_railToggle, _tablet ? "Tabs stay narrow in tablet mode" : _railCollapsed ? "Wide tabs" : "Narrow tabs");
        if (narrow != _railBuiltNarrow) RebuildRail();
    }

    private static Color NotebookSpine(NotebookStore store)
    {
        uint c = store.NotebookColor;
        if (c != 0) return C(c);
        int h = 0;
        foreach (char ch in System.IO.Path.GetFileName(store.FilePath).ToLowerInvariant()) h = h * 31 + ch;
        return C(NotebookColors[(int)((uint)h % NotebookColors.Length)].Color);
    }

    /// <summary>
    /// Open pages as sheets of a drawing set, grouped under their notebook: a 2 px tick in the notebook's colour,
    /// a monospace sheet number (01, 02...), and when the rail is open the title and a small thumbnail.
    /// </summary>
    private void RebuildRail()
    {
        if (_tabList is null) return;
        bool narrow = NarrowRail;
        _railBuiltNarrow = narrow;
        _tabList.Children.Clear();
        int sheet = 0;
        foreach (var group in _tabs.GroupBy(t => t.Store))
        {
            var spine = NotebookSpine(group.Key);
            if (!narrow)
                _tabList.Children.Add(new TextBlock
                {
                    Text = group.Key.NotebookTitle.ToUpperInvariant(),
                    FontSize = 10.5,
                    CharacterSpacing = 60,
                    Foreground = B(MutedColor),
                    Margin = new Thickness(12, 10, 8, 4),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                });
            else if (_tabList.Children.Count > 0)
                _tabList.Children.Add(new Border { Height = 1, Background = B(LineColor), Margin = new Thickness(10, 4, 10, 4) });
            foreach (var tab in group) _tabList.Children.Add(TabElement(tab, spine, narrow, ++sheet));
        }
    }

    private FrameworkElement TabElement(Tab tab, Color spine, bool narrow, int sheet)
    {
        bool active = tab == _active;
        var grid = new Grid { Height = narrow ? 40 : 48 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = narrow ? new GridLength(1, GridUnitType.Star) : new GridLength(48) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        grid.Children.Add(new Border { Background = B(spine), Margin = new Thickness(0, 8, 0, 8), Opacity = active ? 1 : 0.55 });

        // v2: drawing-set numbering (S-01), and the current sheet is an orange tile like the active tool.
        var number = new Border
        {
            Background = B(active ? OrangeColor : C(0x00000000)),
            CornerRadius = new CornerRadius(2),
            Padding = new Thickness(4, 2, 4, 2),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = narrow ? HorizontalAlignment.Center : HorizontalAlignment.Right,
            Margin = narrow ? new Thickness(0) : new Thickness(0, 0, 8, 0),
            Child = new TextBlock
            {
                Text = "S-" + sheet.ToString("00", System.Globalization.CultureInfo.InvariantCulture),
                FontFamily = MonoFont,
                FontSize = 11,
                Foreground = B(active ? OnAccentColor : MutedColor),
            },
        };
        Grid.SetColumn(number, 1);
        grid.Children.Add(number);

        var dot = new Ellipse { Width = 6, Height = 6, Fill = B(YellowColor), Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        ToolTipService.SetToolTip(dot, "Saving");
        if (active) tab.Dot = dot;

        Button? close = null;
        if (!narrow)
        {
            var thumb = new Border
            {
                Width = 26,
                Height = 34,
                Margin = new Thickness(0, 0, 8, 0),
                Background = B(PaperRenderer.Paper),
                BorderBrush = B(active ? C(0xFF3A3733) : LineColor),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(2),
                VerticalAlignment = VerticalAlignment.Center,
            };
            if (tab.Thumb is { } png)
            {
                var image = new Image { Stretch = Stretch.Uniform };
                _ = SetImageAsync(image, png);
                thumb.Child = image;
            }
            Grid.SetColumn(thumb, 2);
            grid.Children.Add(thumb);

            var text = new TextBlock
            {
                Text = tab.Title.Length > 0 ? tab.Title : "Untitled page",
                FontSize = 12,
                Foreground = B(active ? TextColor : C(0xFFC4C0B9)),
                FontWeight = active ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(text, 3);
            grid.Children.Add(text);

            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            right.Children.Add(dot);
            close = ChromeButton(new Viewbox { Width = 12, Height = 12, Child = Icon("close", MutedColor) });
            close.Width = 28;
            close.Height = 28;
            close.Margin = new Thickness(0, 0, 4, 0);
            close.Opacity = 0;
            close.Click += (_, _) => _ = CloseTabAsync(tab);
            ToolTipService.SetToolTip(close, "Close tab (Ctrl W)");
            right.Children.Add(close);
            Grid.SetColumn(right, 4);
            grid.Children.Add(right);
        }
        else
        {
            dot.HorizontalAlignment = HorizontalAlignment.Right;
            dot.VerticalAlignment = VerticalAlignment.Top;
            dot.Margin = new Thickness(0, 6, 4, 0);
            Grid.SetColumn(dot, 1);
            grid.Children.Add(dot);
            ToolTipService.SetToolTip(grid, tab.Title);
        }

        // The active sheet is raised; separation is by tone, not by a rounded tab shape.
        var element = new Border
        {
            Child = grid,
            Background = B(active ? RaisedColor : C(0x00000000)),
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(element, $"Sheet {sheet}: {tab.Title}");
        element.PointerEntered += (_, _) =>
        {
            if (close is not null) close.Opacity = 1;
            if (!active) element.Background = B(C(0xFF1E1D1A));
        };
        element.PointerExited += (_, _) =>
        {
            if (close is not null) close.Opacity = 0;
            if (!active) element.Background = B(C(0x00000000));
        };
        element.Tapped += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && IsInside(d, close)) return;
            _ = ActivateTabAsync(tab);
        };

        var menu = new MenuFlyout();
        AddMenu(menu, "Rename page", () => _ = RenamePageAsync(tab));
        AddMenu(menu, "Close tab", () => _ = CloseTabAsync(tab));
        AddMenu(menu, "Close other tabs", () => _ = CloseOthersAsync(tab));
        element.ContextFlyout = menu;
        return element;
    }

    private static bool IsInside(DependencyObject d, DependencyObject? ancestor)
    {
        for (var x = d; x is not null && ancestor is not null; x = VisualTreeHelper.GetParent(x))
            if (x == ancestor) return true;
        return false;
    }

    private async Task CloseOthersAsync(Tab keep)
    {
        await ActivateTabAsync(keep);
        if (_active != keep) return;
        _tabs.RemoveAll(t => t != keep);
        RebuildRail();
        SaveSession();
    }

    private static async Task SetImageAsync(Image image, byte[] png)
    {
        try
        {
            var bitmap = new BitmapImage();
            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(png.AsBuffer());
            stream.Seek(0);
            await bitmap.SetSourceAsync(stream);
            image.Source = bitmap;
        }
        catch (Exception)
        {
            // A damaged thumbnail just leaves the blank paper tile.
        }
    }

    private static MenuFlyoutItem AddMenu(MenuFlyout menu, string text, Action onClick, bool enabled = true)
    {
        var item = new MenuFlyoutItem { Text = text, IsEnabled = enabled };
        item.Click += (_, _) => onClick();
        menu.Items.Add(item);
        return item;
    }

    // ---------------------------------------------------------------- dialogs

    private async Task<string?> PromptAsync(string title, string initial, string placeholder = "")
    {
        var box = new TextBox { Text = initial, PlaceholderText = placeholder, MinWidth = 320 };
        var dialog = new ContentDialog
        {
            Title = title,
            Content = box,
            PrimaryButtonText = "Save",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = Root.XamlRoot,
            RequestedTheme = ElementTheme.Dark,
        };
        dialog.Opened += (_, _) => { box.Focus(FocusState.Programmatic); box.SelectAll(); };
        try
        {
            return await dialog.ShowAsync() == ContentDialogResult.Primary ? box.Text.Trim() : null;
        }
        catch (Exception)
        {
            return null; // another dialog is already open
        }
    }

    private async Task<bool> ConfirmAsync(string title, string body, string action)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = new TextBlock { Text = body, TextWrapping = TextWrapping.Wrap, MaxWidth = 360 },
            PrimaryButtonText = action,
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = Root.XamlRoot,
            RequestedTheme = ElementTheme.Dark,
        };
        try
        {
            return await dialog.ShowAsync() == ContentDialogResult.Primary;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private async Task RenamePageAsync(Tab? tab)
    {
        if (tab is null) return;
        await RenamePageAsync(tab.Store, tab.PageId, tab.Title);
    }

    private async Task RenamePageAsync(NotebookStore store, string pageId, string current)
    {
        var title = await PromptAsync("Rename page", current);
        if (string.IsNullOrEmpty(title)) return;
        store.RenamePage(pageId, title);
        foreach (var t in _tabs.Where(t => t.Store == store && t.PageId == pageId)) t.Title = title;
        if (_store == store && _page?.Id == pageId) UpdatePath(title);
        RebuildRail();
        RebuildLibrary();
    }

    // ---------------------------------------------------------------- library panel

    private void ToggleLibrary()
    {
        if (_library is null) return;
        if (_libraryPanel is null)
        {
            _libraryList = new StackPanel { Padding = new Thickness(0, 0, 0, 16) };
            var header = new Grid { Padding = new Thickness(16, 12, 8, 8) };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.Children.Add(new TextBlock { Text = "Library", FontSize = 15, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = B(TextColor), VerticalAlignment = VerticalAlignment.Center });
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            buttons.Children.Add(PanelButton("New notebook", () => _ = NewNotebookAsync()));
            var close = ChromeButton(new Viewbox { Width = 12, Height = 12, Child = Icon("close", MutedColor) });
            close.Width = 32; close.Height = 32;
            close.Click += (_, _) => ToggleLibrary();
            ToolTipService.SetToolTip(close, "Close (Ctrl L)");
            buttons.Children.Add(close);
            Grid.SetColumn(buttons, 1);
            header.Children.Add(buttons);
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.Children.Add(header);
            var scroll = new ScrollViewer { Content = _libraryList, HorizontalScrollMode = ScrollMode.Disabled };
            Grid.SetRow(scroll, 1);
            grid.Children.Add(scroll);
            _libraryPanel = new Border
            {
                Width = LibraryWidth,
                HorizontalAlignment = HorizontalAlignment.Left,
                Background = B(BarColor),
                BorderBrush = B(LineColor),
                BorderThickness = new Thickness(0, 0, 1, 0),
                Child = grid,
                Visibility = Visibility.Collapsed,
            };
            Stage.Children.Insert(Stage.Children.IndexOf(WheelLayer), _libraryPanel);
        }
        bool show = _libraryPanel.Visibility != Visibility.Visible;
        _libraryPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show) RebuildLibrary();
    }

    private void RebuildLibrary()
    {
        if (_library is null || _libraryPanel?.Visibility != Visibility.Visible) return;
        _libraryList.Children.Clear();
        string? lastShelf = null;
        foreach (var nb in _library.Notebooks())
        {
            // Shelves (v0.16) show as small headings; notebooks off every shelf come first.
            var shelfName = _library.ShelfOf(nb.FilePath);
            if (shelfName is not null && shelfName != lastShelf)
                _libraryList.Children.Add(new TextBlock
                {
                    Text = shelfName.ToUpperInvariant(), FontSize = 11, CharacterSpacing = 60, Foreground = B(MutedColor),
                    Margin = new Thickness(18, 16, 0, 0), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                });
            lastShelf = shelfName;
            var spine = NotebookSpine(nb);
            var nbMenu = new MenuFlyout();
            AddMenu(nbMenu, "New section", () => _ = NewSectionAsync(nb));
            AddMenu(nbMenu, "Rename notebook", () => _ = RenameNotebookAsync(nb));
            AddMenu(nbMenu, "Make a formula sheet", () => _ = MakeFormulaSheetAsync(nb));
            AddMenu(nbMenu, "Study flashcards", () => _ = StudyAsync(nb));
            var colours = new MenuFlyoutSubItem { Text = "Colour" };
            foreach (var (name, color) in NotebookColors)
            {
                var item = new MenuFlyoutItem { Text = name, Icon = new FontIcon { Glyph = "●", Foreground = B(C(color)) } };
                item.Click += (_, _) => { nb.NotebookColor = color; RebuildRail(); RebuildLibrary(); };
                colours.Items.Add(item);
            }
            nbMenu.Items.Add(colours);
            nbMenu.Items.Add(ShelfMenu(nb));
            AddDeleteExample(nbMenu, nb);
            _libraryList.Children.Add(LibraryRow(nb.NotebookTitle, null, 0, spine, true, false, null, nbMenu));

            var sections = nb.Sections();
            for (int si = 0; si < sections.Count; si++)
            {
                var section = sections[si];
                var secMenu = new MenuFlyout();
                AddMenu(secMenu, "New page", () => _ = NewPageInAsync(nb, section.Id));
                AddMenu(secMenu, "Rename section", () => _ = RenameSectionAsync(nb, section));
                AddMenu(secMenu, "Move up", () => { nb.MoveSection(section.Id, -1); RebuildLibrary(); }, si > 0);
                AddMenu(secMenu, "Move down", () => { nb.MoveSection(section.Id, 1); RebuildLibrary(); }, si < sections.Count - 1);
                secMenu.Items.Add(new MenuFlyoutSeparator());
                AddMenu(secMenu, "Delete section...", () => _ = DeleteSectionAsync(nb, section), sections.Count > 1);
                var secRow = LibraryRow(section.Title, null, 1, spine, false, false, () => _ = NewPageInAsync(nb, section.Id), secMenu);
                // Drag a section onto another to take its place; drop a page on a section to put it first there.
                MakeDraggable(secRow, SectionDragPrefix + nb.FilePath + "|" + section.Id);
                AcceptReorderDrop(secRow, nb, section.Id, null);
                _libraryList.Children.Add(secRow);

                var pages = nb.Pages(section.Id);
                for (int pi = 0; pi < pages.Count; pi++)
                {
                    var page = pages[pi];
                    string? before2 = pi >= 2 ? pages[pi - 2].Id : null;
                    string? next = pi + 1 < pages.Count ? pages[pi + 1].Id : null;
                    var pageMenu = new MenuFlyout();
                    AddMenu(pageMenu, "Open in new tab", () => _ = ShowPageAsync(nb, page.Id, newTab: true));
                    AddMenu(pageMenu, "Rename", () => _ = RenamePageAsync(nb, page.Id, page.Title));
                    AddMenu(pageMenu, "Tags...", () => _ = SetTagsAsync(nb, page));
                    AddMenu(pageMenu, "Move up", () => { nb.MovePage(page.Id, section.Id, before2); RebuildLibrary(); }, pi > 0);
                    AddMenu(pageMenu, "Move down", () => { nb.MovePage(page.Id, section.Id, next); RebuildLibrary(); }, next is not null);
                    var move = new MenuFlyoutSubItem { Text = "Move to section", IsEnabled = sections.Count > 1 };
                    foreach (var target in sections.Where(s => s.Id != section.Id))
                    {
                        var item = new MenuFlyoutItem { Text = target.Title };
                        item.Click += (_, _) => { nb.MovePage(page.Id, target.Id, nb.Pages(target.Id).LastOrDefault()?.Id); RebuildLibrary(); };
                        move.Items.Add(item);
                    }
                    pageMenu.Items.Add(move);
                    pageMenu.Items.Add(new MenuFlyoutSeparator());
                    AddMenu(pageMenu, "Delete page...", () => _ = DeletePageAsync(nb, page), nb.Pages().Count > 1);
                    bool current = _store == nb && _page?.Id == page.Id;
                    var row = LibraryRow(page.Title, page.Tags.Length > 0 ? "#" + page.Tags.Replace(" ", "  #") : null, 2, spine, current, true, null, pageMenu);
                    row.Tapped += (_, e) =>
                    {
                        if (e.OriginalSource is DependencyObject d && row.Tag is DependencyObject more && IsInside(d, more)) return;
                        bool ctrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
                        _ = ShowPageAsync(nb, page.Id, newTab: ctrl);
                    };
                    MakeDraggable(row, PageDragPrefix + nb.FilePath + "|" + page.Id);
                    AcceptReorderDrop(row, nb, section.Id, page.Id);
                    _libraryList.Children.Add(row);
                }
            }
        }
    }

    /// <summary>One line of the library: notebook (level 0), section (1) or page (2), with a "more" menu.</summary>
    private Border LibraryRow(string title, string? detail, int level, Color spine, bool strong, bool clickable, Action? onAdd, MenuFlyout menu)
    {
        var grid = new Grid { MinHeight = level == 2 ? 36 : 34 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16 + level * 14, 4, 4, 4) };
        text.Children.Add(new TextBlock
        {
            Text = title.Length > 0 ? title : "Untitled",
            FontSize = level == 0 ? 13 : level == 1 ? 12 : 13,
            Foreground = B(level == 1 ? MutedColor : strong ? TextColor : C(0xFFC4C0B9)),
            FontWeight = strong ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
            CharacterSpacing = level == 1 ? 40 : 0,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        if (detail is not null)
            text.Children.Add(new TextBlock { Text = detail, FontSize = 11, Foreground = B(MutedColor), TextTrimming = TextTrimming.CharacterEllipsis });
        grid.Children.Add(text);
        if (level == 0)
            grid.Children.Add(new Border { Width = 3, HorizontalAlignment = HorizontalAlignment.Left, Background = B(spine), Margin = new Thickness(8, 8, 0, 8), CornerRadius = new CornerRadius(2) });

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 6, 0) };
        if (onAdd is not null)
        {
            var add = ChromeButton(new Viewbox { Width = 14, Height = 14, Child = Icon("plus", MutedColor) });
            add.Width = 30; add.Height = 30;
            add.Click += (_, _) => onAdd();
            ToolTipService.SetToolTip(add, "New page in this section");
            buttons.Children.Add(add);
        }
        var more = ChromeButton(new Viewbox { Width = 14, Height = 14, Child = Icon("more", MutedColor) });
        more.Width = 30; more.Height = 30;
        more.Flyout = menu;
        ToolTipService.SetToolTip(more, "More");
        buttons.Children.Add(more);
        Grid.SetColumn(buttons, 1);
        grid.Children.Add(buttons);

        var row = new Border
        {
            Child = grid,
            Margin = new Thickness(6, level == 0 ? 10 : 0, 6, 0),
            CornerRadius = new CornerRadius(5),
            Background = B(strong && level == 2 ? C(0xFF211F1D) : C(0x00000000)),
            Tag = more,
        };
        row.ContextFlyout = menu;
        if (clickable)
        {
            var normal = row.Background;
            row.PointerEntered += (_, _) => row.Background = B(C(0xFF211F1D));
            row.PointerExited += (_, _) => row.Background = normal;
        }
        return row;
    }

    private Task NewNotebookAsync() => NewNotebookAsync(shelf: null);

    private async Task RenameNotebookAsync(NotebookStore nb)
    {
        var title = await PromptAsync("Rename notebook", nb.NotebookTitle);
        if (string.IsNullOrEmpty(title)) return;
        nb.RenameNotebook(title);
        SyncClaude();
        if (_store == nb) UpdatePath();
        RebuildRail();
        RebuildLibrary();
    }

    private async Task NewSectionAsync(NotebookStore nb)
    {
        var title = await PromptAsync("New section", "", "For example Lectures, Labs, Assignments");
        if (string.IsNullOrEmpty(title)) return;
        var section = nb.CreateSection(title);
        var page = nb.CreatePage(section.Id, "Untitled page", _settings.NewPage);
        await ShowPageAsync(nb, page.Id, newTab: true);
        RebuildLibrary();
    }

    private async Task RenameSectionAsync(NotebookStore nb, SectionRecord section)
    {
        var title = await PromptAsync("Rename section", section.Title);
        if (string.IsNullOrEmpty(title)) return;
        nb.RenameSection(section.Id, title);
        if (_store == nb) UpdatePath();
        RebuildLibrary();
    }

    private async Task NewPageInAsync(NotebookStore nb, string sectionId)
    {
        var settings = _page is not null ? Surface.Settings : _settings.NewPage;
        var page = nb.CreatePage(sectionId, "Untitled page", settings);
        await ShowPageAsync(nb, page.Id, newTab: true);
        RebuildLibrary();
    }

    private async Task SetTagsAsync(NotebookStore nb, PageInfo page)
    {
        var tags = await PromptAsync("Tags for \"" + page.Title + "\"", page.Tags, "Words separated by spaces, for example midterm ece240");
        if (tags is null) return;
        nb.SetTags(page.Id, tags);
        RebuildLibrary();
    }

    private async Task<bool> ReleasePagesAsync(NotebookStore nb, IReadOnlyCollection<string> pageIds)
    {
        // Close their tabs; if the page on screen is one of them, move to another tab first.
        if (_store == nb && _page is not null && pageIds.Contains(_page.Id))
        {
            var other = _tabs.FirstOrDefault(t => !(t.Store == nb && pageIds.Contains(t.PageId)));
            if (other is null)
            {
                ShowNotice("Open another page first: this one is on screen.");
                return false;
            }
            await ActivateTabAsync(other);
            if (_store == nb && _page is not null && pageIds.Contains(_page.Id)) return false;
        }
        _tabs.RemoveAll(t => t.Store == nb && pageIds.Contains(t.PageId));
        RebuildRail();
        SaveSession();
        return true;
    }

    private async Task DeletePageAsync(NotebookStore nb, PageInfo page)
    {
        if (!await ConfirmAsync("Delete page?", $"\"{page.Title}\" and everything on it will be deleted. Daily backups keep older copies.", "Delete")) return;
        if (!await ReleasePagesAsync(nb, new[] { page.Id })) return;
        nb.DeletePage(page.Id);
        RebuildLibrary();
        ShowNotice($"Deleted \"{page.Title}\"");
    }

    private async Task DeleteSectionAsync(NotebookStore nb, SectionRecord section)
    {
        var pages = nb.Pages(section.Id).Select(p => p.Id).ToList();
        if (!await ConfirmAsync("Delete section?", $"\"{section.Title}\" and its {pages.Count} page(s) will be deleted. Daily backups keep older copies.", "Delete")) return;
        if (!await ReleasePagesAsync(nb, pages)) return;
        nb.DeleteSection(section.Id);
        RebuildLibrary();
        ShowNotice($"Deleted section \"{section.Title}\"");
    }

    // ---------------------------------------------------------------- search

    private Flyout? _searchFlyout;
    private TextBox _searchInput = null!;
    private StackPanel _searchResults = null!;
    private TextBlock _searchStatus = null!;
    private readonly DispatcherTimer _searchTimer = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private List<(NotebookStore Notebook, SearchHit Hit)> _hits = new();

    private void SetupSearch()
    {
        _commandField.Tapped += (_, _) => OpenSearch();
        _searchTimer.Tick += (_, _) => { _searchTimer.Stop(); RunSearch(); };
    }

    /// <summary>The command palette (Ctrl K, the command field, or the tool wheel's centre): commands, then pages.</summary>
    private void OpenSearch()
    {
        if (_searchFlyout is null)
        {
            _searchInput = new TextBox { PlaceholderText = "Search or run a command", FontSize = 14 };
            _searchInput.TextChanged += (_, _) => { _searchTimer.Stop(); _searchTimer.Start(); };
            _searchInput.KeyDown += (_, e) =>
            {
                if (e.Key != VirtualKey.Enter) return;
                if (_shownCommands.Count > 0) { e.Handled = true; RunCommand(_shownCommands[0]); }
                else if (_hits.Count > 0) { e.Handled = true; _ = OpenHitAsync(_hits[0]); }
            };
            _searchStatus = new TextBlock { FontSize = 11, Foreground = B(MutedColor), Margin = new Thickness(2, 6, 0, 4) };
            _searchResults = new StackPanel { Spacing = 2 };
            var panel = new StackPanel { Width = 480 };
            panel.Children.Add(_searchInput);
            panel.Children.Add(_searchStatus);
            panel.Children.Add(new ScrollViewer { Content = _searchResults, MaxHeight = 440 });
            _searchFlyout = new Flyout { Content = panel, Placement = FlyoutPlacementMode.Bottom };
            var presenter = new Style(typeof(FlyoutPresenter));
            presenter.Setters.Add(new Setter(Control.BackgroundProperty, B(RaisedColor)));
            presenter.Setters.Add(new Setter(Control.BorderBrushProperty, B(LineColor)));
            presenter.Setters.Add(new Setter(FrameworkElement.MaxWidthProperty, 560.0));
            _searchFlyout.FlyoutPresenterStyle = presenter;
            _searchFlyout.Opened += (_, _) => { _searchInput.Focus(FocusState.Programmatic); _searchInput.SelectAll(); RunSearch(); };
        }
        _searchFlyout.ShowAt(_commandField);
    }

    private List<Command> _shownCommands = new();

    private void RunSearch()
    {
        if (_searchResults is null) return;
        string q = _searchInput.Text.Trim();
        _searchResults.Children.Clear();
        _hits = new();
        _shownCommands = q.Length == 0 ? Commands() : MatchCommands(q, 8);
        // Commands under their group's name (File, Insert, Draw, Precision, View), the same groups as the ribbons.
        foreach (var group in _shownCommands.GroupBy(c => c.Group))
        {
            _searchResults.Children.Add(SmallCaps(group.Key.ToString()));
            foreach (var c in group) _searchResults.Children.Add(CommandRow(c));
        }
        if (q.Length == 0)
        {
            _searchStatus.Text = "Type a tool, setting or word. Page titles, #tags, typed text, handwriting, LaTeX and PDF text are searched too.";
            return;
        }
        // Settings that match open the settings page with the same search.
        var settings = SettingRows().Where(r => WordMatch.All(q, r.Label, r.Words, r.Category)).Take(4).ToList();
        if (settings.Count > 0)
        {
            _searchResults.Children.Add(SmallCaps("Settings"));
            foreach (var r in settings)
            {
                string query = q;
                _searchResults.Children.Add(CommandRow(new Command(CommandGroup.View, $"{r.Category}: {r.Label}", "",
                    () => _ = OpenSettingsAsync(r.Category, query))));
            }
        }
        if (_library is null) return;
        var sw = Stopwatch.StartNew();
        try
        {
            _hits = _library.Search(q, 60);
        }
        catch (Exception ex)
        {
            _searchStatus.Text = "Search failed: " + ex.Message;
            return;
        }
        double ms = sw.Elapsed.TotalMilliseconds;
        _searchStatus.Text = _hits.Count + _shownCommands.Count == 0 ? $"Nothing found ({ms:0} ms)"
            : $"{_shownCommands.Count} command(s), {_hits.Count}{(_hits.Count == 60 ? "+" : "")} page result(s) in {ms:0} ms. Enter runs the first.";
        Surface.Diagnostics.Log($"Search \"{q}\": {_hits.Count} hits in {ms:0.0} ms");
        if (_hits.Count > 0) _searchResults.Children.Add(SmallCaps("Pages"));
        foreach (var hit in _hits) _searchResults.Children.Add(HitElement(hit));
    }

    private FrameworkElement HitElement((NotebookStore Notebook, SearchHit Hit) item)
    {
        var (nb, hit) = item;
        var panel = new StackPanel { Spacing = 2 };
        string kind = hit.Kind switch { "math" => "  ·  formula", "pdf" => "  ·  PDF", "ink" => "  ·  handwriting", "text" => "  ·  text", _ => "" };
        var where = new TextBlock { FontSize = 11, Foreground = B(MutedColor), TextTrimming = TextTrimming.CharacterEllipsis };
        where.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = $"{nb.NotebookTitle} / {hit.SectionTitle}{kind}" });
        panel.Children.Add(new TextBlock { Text = hit.PageTitle, FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = B(TextColor), TextTrimming = TextTrimming.CharacterEllipsis });
        panel.Children.Add(where);
        if (hit.Kind != "page" || hit.Snippet.Contains('\n'))
        {
            var snippet = new TextBlock { FontSize = 12, Foreground = B(C(0xFFC4C0B9)), TextWrapping = TextWrapping.Wrap, MaxLines = 2 };
            var parts = hit.Snippet.Replace('\n', ' ').Split(NotebookStore.HitStart);
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i];
                if (i > 0 && part.IndexOf(NotebookStore.HitEnd, StringComparison.Ordinal) is int end and >= 0)
                {
                    snippet.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = part[..end], Foreground = B(OrangeColor), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
                    part = part[(end + 1)..];
                }
                snippet.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = part });
            }
            panel.Children.Add(snippet);
        }
        var button = new Button
        {
            Content = panel,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(10, 7, 10, 8),
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(0),
        };
        Neutralize(button);
        button.Click += (_, _) => _ = OpenHitAsync(item);
        return button;
    }

    private async Task OpenHitAsync((NotebookStore Notebook, SearchHit Hit) item)
    {
        _searchFlyout?.Hide();
        await ShowPageAsync(item.Notebook, item.Hit.PageId, newTab: false);
        string query = _searchInput.Text.Trim();
        if (item.Hit.Kind == "ink" && _page?.Id == item.Hit.PageId)
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => RevealInkHit(item.Hit, query));
        else if (item.Hit.ElementId is { } id && Guid.TryParse(id, out var guid) && _page?.Id == item.Hit.PageId)
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => Surface.Reveal(guid));
    }

    // ---------------------------------------------------------------- PDF and slides

    private async Task ImportPdfFromPickerAsync()
    {
        try
        {
            var picker = new Windows.Storage.Pickers.FileOpenPicker
            {
                SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary,
                ViewMode = Windows.Storage.Pickers.PickerViewMode.List,
            };
            picker.FileTypeFilter.Add(".pdf");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            if (await picker.PickSingleFileAsync() is { } file) await ImportPdfAsync(file);
        }
        catch (Exception ex)
        {
            App.LogCrash("pdf picker", ex);
            ShowNotice("Couldn't open the file picker.");
        }
    }

    /// <summary>
    /// A PDF (or slides saved as PDF) becomes a new infinite page right after this one: one block per PDF page,
    /// stacked with a small gap, ready to write on. Pages render lazily as they come into view; the text
    /// is extracted in the background for search.
    /// </summary>
    private async Task ImportPdfAsync(StorageFile file)
    {
        if (_store is null || _page is null || _switching) return;
        var sw = Stopwatch.StartNew();
        var store = _store;
        try
        {
            var buffer = await FileIO.ReadBufferAsync(file);
            var bytes = buffer.ToArray();
            var pdf = await Windows.Data.Pdf.PdfDocument.LoadFromStreamAsync(await file.OpenReadAsync());
            if (pdf.IsPasswordProtected) { ShowNotice("That PDF is password protected."); return; }
            int count = (int)pdf.PageCount;
            var sizes = new List<(float W, float H)>(count);
            for (int i = 0; i < count; i++)
            {
                using var p = pdf.GetPage((uint)i);
                sizes.Add(((float)p.Size.Width, (float)p.Size.Height)); // DIPs
            }
            if (count == 0) { ShowNotice("That PDF has no pages."); return; }

            string title = System.IO.Path.GetFileNameWithoutExtension(file.Name);
            string section = store.SectionOf(_page.Id) ?? store.Sections().First().Id;
            var rec = store.CreatePage(section, title, new PageSettings(PageLayout.Infinite, PaperPattern.Blank, Surface.Settings.Size), _page.Id);
            string asset = store.Put(bytes, "application/pdf");
            await ShowPageAsync(store, rec.Id, newTab: true);
            if (_store != store || _page?.Id != rec.Id) return;

            const float Gap = 24;
            float y = 0;
            var blocks = new List<Stroke>(count);
            for (int i = 0; i < count; i++)
            {
                blocks.Add(Stroke.CreateBlock(new PdfPageContent(asset, i, sizes[i].W, sizes[i].H), new Vector2(0, y), 0xFFFFFFFF));
                y += sizes[i].H + Gap;
            }
            Surface.AddBlocks(blocks);
            Surface.ResetView();
            double ms = sw.Elapsed.TotalMilliseconds;
            Surface.Diagnostics.Log($"PDF import \"{file.Name}\": {count} pages in {ms:0} ms");
            ShowNotice($"Imported {count} page(s) in {ms / 1000:0.0} s");

            var ids = blocks.Select(b => b.Id).ToList();
            string pageId = rec.Id;
            _ = Task.Run(() =>
            {
                try
                {
                    var tsw = Stopwatch.StartNew();
                    var texts = PdfText.PagesText(bytes).Take(ids.Count).ToList();
                    var rows = ids.Zip(texts, (id, t) => (id, t)).ToList();
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        try
                        {
                            store.IndexPdfText(pageId, rows);
                            Surface.Diagnostics.Log($"PDF text for search: {rows.Count(r => r.t.Length > 0)} pages in {tsw.Elapsed.TotalMilliseconds:0} ms");
                        }
                        catch (Exception ex) { Surface.Diagnostics.Log("PDF text index failed: " + ex.Message); }
                    });
                }
                catch (Exception ex)
                {
                    DispatcherQueue.TryEnqueue(() => Surface.Diagnostics.Log("PDF text failed (the pages still show): " + ex.Message));
                }
            });
        }
        catch (Exception ex)
        {
            App.LogCrash("pdf import", ex);
            ShowNotice("Couldn't import that PDF: " + ex.Message);
        }
    }
}
