using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Squagle.Storage;

namespace Squagle;

/// <summary>
/// Home (v0.13 part 3): a Continue row of the six most recent pages above a grid of notebook covers, pinned
/// notebooks first. Opening a cover shows its pages as thumbnails, grouped by section. Ctrl+H or the house button
/// at the top of the tab rail; Squagle still opens to the last page.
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
            title.Children.Add(Text(open.NotebookTitle, 22, TextColor, true));
        }
        else
        {
            title.Children.Add(Text("Home", 22, TextColor, true));
            int day = _streak.Shown(DateOnly.FromDateTime(DateTime.Now));
            if (day > 0) title.Children.Add(Text($"Day {day}", 13, MutedColor));
        }
        header.Children.Add(title);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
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

        // Continue: the six pages changed most recently, in any notebook.
        var recent = notebooks
            .SelectMany(n => n.Pages().Select(p => (Notebook: n, Page: p)))
            .OrderByDescending(x => x.Page.Modified)
            .Take(6)
            .ToList();
        if (recent.Count > 0)
        {
            body.Children.Add(Text("Continue", 13, MutedColor, true));
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            foreach (var (n, p) in recent)
                row.Children.Add(PageCard(n, p, 200, 150, n.NotebookTitle));
            body.Children.Add(new ScrollViewer { Content = row, HorizontalScrollMode = ScrollMode.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollMode = ScrollMode.Disabled });
        }

        body.Children.Add(Text("Notebooks", 13, MutedColor, true));
        var covers = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemWidth = 156, ItemHeight = 212 };
        var pinned = _settings.FavoriteNotebooks;
        foreach (var n in notebooks.OrderBy(n => pinned.Contains(FileKey(n)) ? 0 : 1).ThenBy(n => n.NotebookTitle, StringComparer.CurrentCultureIgnoreCase))
            covers.Children.Add(Cover(n, pinned.Contains(FileKey(n))));
        body.Children.Add(covers);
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
            head.Children.Add(Text(section.Title, 14, TextColor, true));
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
