using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Squagle.Controls;
using Squagle.Storage;

namespace Squagle;

/// <summary>
/// Organizing (v0.16): shelves of notebooks (real folders), moving notebooks between them, drag to reorder sections
/// and pages, pages that name themselves from their first written line, and titles you tap to rename.
/// </summary>
public sealed partial class MainWindow
{
    // ---------------------------------------------------------------- shelves

    private async Task NewShelfAsync()
    {
        if (_library is null) return;
        var name = await PromptAsync("New shelf", "", "For example Fall 2026, Archive");
        if (string.IsNullOrEmpty(name)) return;
        var color = NotebookColors[_library.Shelves().Count % NotebookColors.Length].Color;
        _library.CreateShelf(name, color);
        RebuildHome();
        RebuildLibrary();
    }

    private async Task RenameShelfAsync(ShelfInfo shelf)
    {
        if (_library is null) return;
        var name = await PromptAsync("Rename shelf", shelf.Name);
        if (string.IsNullOrEmpty(name) || name == shelf.Name) return;
        string folder = _library.ShelfPath(shelf.Name);
        await RelocateAsync(() => _library.RenameShelf(shelf.Name, name), path => InFolder(path, folder));
    }

    private async Task RemoveShelfAsync(ShelfInfo shelf)
    {
        if (_library is null) return;
        if (!await ConfirmAsync("Remove shelf", $"\"{shelf.Name}\" goes away; its notebooks move to Not on a shelf. Nothing is deleted.", "Remove")) return;
        string folder = _library.ShelfPath(shelf.Name);
        await RelocateAsync(() => _library.RemoveShelf(shelf.Name), path => InFolder(path, folder));
    }

    private static bool InFolder(string path, string folder) =>
        string.Equals(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))?.TrimEnd('\\', '/'),
            System.IO.Path.GetFullPath(folder).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    /// <summary>"Move to shelf" for a notebook's menu: every shelf, Archive, a new shelf, or off the shelf.</summary>
    private MenuFlyoutSubItem ShelfMenu(NotebookStore n)
    {
        var sub = new MenuFlyoutSubItem { Text = "Move to shelf" };
        if (_library is null) return sub;
        string? current = _library.ShelfOf(n.FilePath);
        var shelves = _library.Shelves();
        foreach (var shelf in shelves)
        {
            var item = new MenuFlyoutItem { Text = shelf.Name, IsEnabled = !string.Equals(current, shelf.Name, StringComparison.OrdinalIgnoreCase), Icon = new FontIcon { Glyph = "●", Foreground = B(C(shelf.Color)) } };
            item.Click += (_, _) => _ = MoveNotebookToShelfAsync(n, shelf.Name);
            sub.Items.Add(item);
        }
        if (!shelves.Any(s => string.Equals(s.Name, "Archive", StringComparison.OrdinalIgnoreCase)))
        {
            var archive = new MenuFlyoutItem { Text = "Archive (new shelf)" };
            archive.Click += (_, _) =>
            {
                var name = _library.CreateShelf("Archive", 0xFF5C5853);
                var list = _library.Shelves();
                if (list.FirstOrDefault(s => s.Name == name) is { } a) _library.UpdateShelf(a with { Collapsed = true }, list.Count - 1);
                _ = MoveNotebookToShelfAsync(n, name);
            };
            sub.Items.Add(archive);
        }
        var newShelf = new MenuFlyoutItem { Text = "New shelf..." };
        newShelf.Click += async (_, _) =>
        {
            var name = await PromptAsync("New shelf", "", "For example Fall 2026");
            if (string.IsNullOrEmpty(name) || _library is null) return;
            var created = _library.CreateShelf(name, NotebookColors[_library.Shelves().Count % NotebookColors.Length].Color);
            await MoveNotebookToShelfAsync(n, created);
        };
        sub.Items.Add(new MenuFlyoutSeparator());
        sub.Items.Add(newShelf);
        var off = new MenuFlyoutItem { Text = "Take off the shelf", IsEnabled = current is not null };
        off.Click += (_, _) => _ = MoveNotebookToShelfAsync(n, null);
        sub.Items.Add(off);
        return sub;
    }

    private async Task MoveNotebookToShelfAsync(NotebookStore nb, string? shelf)
    {
        if (_library is null) return;
        if (string.Equals(_library.ShelfOf(nb.FilePath), shelf, StringComparison.OrdinalIgnoreCase)) return;
        string old = System.IO.Path.GetFullPath(nb.FilePath);
        await RelocateAsync(() =>
        {
            var moved = _library.MoveNotebook(nb, shelf);
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [old] = moved.FilePath };
        }, path => string.Equals(System.IO.Path.GetFullPath(path), old, StringComparison.OrdinalIgnoreCase));
        ShowNotice(shelf is null ? $"{nb.NotebookTitle}: off the shelf" : $"{nb.NotebookTitle} is on {shelf}");
    }

    /// <summary>
    /// Moves notebook files on disk. Their stores close, so the open page is left first if it is one of them, and
    /// every tab pointing at a moved notebook is pointed at the reopened one.
    /// </summary>
    private async Task RelocateAsync(Func<Dictionary<string, string>> move, Func<string, bool> affects)
    {
        if (_library is null || _switching) return;
        _switching = true;
        var wasActive = _active;
        bool leave = _store is not null && affects(_store.FilePath);
        try
        {
            if (leave) await LeavePageAsync();
            Dictionary<string, string> map;
            try
            {
                map = move();
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                App.LogCrash("move notebook", ex);
                ShowNotice("Couldn't move it: " + ex.Message);
                map = new();
            }
            Tab? newActive = wasActive;
            for (int i = 0; i < _tabs.Count; i++)
            {
                var t = _tabs[i];
                if (!map.TryGetValue(System.IO.Path.GetFullPath(t.Store.FilePath), out var np) || _library.Open(np) is not { } store) continue;
                var replaced = new Tab(store, t.PageId) { Title = t.Title, Thumb = t.Thumb };
                _tabs[i] = replaced;
                if (t == wasActive) newActive = replaced;
            }
            if (_homeNotebook is { } h && map.TryGetValue(System.IO.Path.GetFullPath(h.FilePath), out var hp)) _homeNotebook = _library.Open(hp);
            if (leave)
            {
                bool homeOpen = _home?.Visibility == Visibility.Visible;
                LoadPage(newActive is not null && _tabs.Contains(newActive) ? newActive : _tabs[0]);
                if (homeOpen && _home is not null) _home.Visibility = Visibility.Visible; // stay on Home after a move
            }
        }
        finally
        {
            _switching = false;
        }
        SaveSession();
        SyncClaude();
        RebuildRail();
        RebuildHome();
        RebuildLibrary();
    }

    private async Task NewNotebookAsync(string? shelf)
    {
        if (_library is null) return;
        var title = await PromptAsync(shelf is null ? "New notebook" : $"New notebook on {shelf}", "", "Course or subject, for example ECE 240");
        if (string.IsNullOrEmpty(title)) return;
        var nb = _library.CreateNotebook(title, shelf);
        nb.NotebookColor = NotebookColors[_library.NotebookFiles().Count % NotebookColors.Length].Color;
        var page = nb.OpenLastPage();
        nb.SaveSettings(page.Id, _settings.NewPage);
        nb.Flush();
        await ShowPageAsync(nb, page.Id, newTab: true);
        RebuildLibrary();
    }

    // ---------------------------------------------------------------- tap a title to rename

    /// <summary>A title that renames on tap (pen, finger or mouse), with a faint underline on hover.</summary>
    private FrameworkElement RenameableTitle(string text, double size, string tip, Action rename)
    {
        var label = Text(text.Length > 0 ? text : "Untitled", size, TextColor, true);
        var b = new Button { Content = label, Padding = new Thickness(4, 2, 4, 2), BorderThickness = new Thickness(0), MinHeight = 32 };
        Neutralize(b);
        ToolTipService.SetToolTip(b, tip);
        AutomationProperties.SetName(b, text + ". " + tip);
        b.Click += (_, _) => rename();
        return b;
    }

    /// <summary>
    /// The page name in the title bar renames on tap. The title bar is a drag area, so its rectangle is cut out as a
    /// pass-through region whenever the layout changes.
    /// </summary>
    private void InitTitleRename()
    {
        _pagePathRun.IsHitTestVisible = true;
        _pagePathRun.Tapped += (_, e) =>
        {
            e.Handled = true;
            if (_active is { } tab) _ = RenamePageAsync(tab);
        };
        ToolTipService.SetToolTip(_pagePathRun, "Tap to rename the page");
        _pagePathRun.LayoutUpdated += (_, _) => UpdateTitlePassthrough();
    }

    private Windows.Graphics.RectInt32 _lastPassthrough;

    private void UpdateTitlePassthrough()
    {
        try
        {
            if (_pagePathRun.XamlRoot is null || _pagePathRun.ActualWidth <= 0) return;
            double scale = _pagePathRun.XamlRoot.RasterizationScale;
            var at = _pagePathRun.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point(0, 0));
            var rect = new Windows.Graphics.RectInt32((int)(at.X * scale), (int)(at.Y * scale),
                (int)Math.Ceiling(_pagePathRun.ActualWidth * scale), (int)Math.Ceiling(_pagePathRun.ActualHeight * scale) + 4);
            if (rect.Equals(_lastPassthrough)) return;
            _lastPassthrough = rect;
            InputNonClientPointerSource.GetForWindowId(AppWindow.Id).SetRegionRects(NonClientRegionKind.Passthrough, [rect]);
        }
        catch (Exception ex)
        {
            Surface.Diagnostics.Log("Title rename area: " + ex.Message);
        }
    }

    // ---------------------------------------------------------------- pages name themselves

    private string? _autoTitleKey;

    /// <summary>
    /// Names an "Untitled page" from its first line: a typed text box's first line, or the handwriting in the top
    /// band read by the Windows recogniser. While writing, only once a second line has begun (so a half-written
    /// heading isn't used); when leaving the page, the date is the fallback.
    /// </summary>
    private async Task MaybeAutoTitleAsync(bool leaving)
    {
        if (_store is null || _page is null) return;
        var store = _store;
        string id = _page.Id;
        if (store.GetPageInfo(id) is not { } info || !PageTitles.IsDefault(info.Title)) return;
        var strokes = Surface.Document.Strokes.ToList();
        if (strokes.Count == 0) return;
        string? title = null;
        string key = id + ":" + strokes.Count;
        if (key != _autoTitleKey)
        {
            var (typed, ink) = PageTitles.FirstLine(strokes);
            bool lineDone = leaving || typed is not null
                || strokes.Any(s => !s.IsBlock && !s.IsShape && !ink.Contains(s) && ink.Count > 0 && s.Bounds.Y > ink.Max(i => i.Bounds.Bottom));
            if (!lineDone) return;
            _autoTitleKey = key;
            if (typed is not null) title = PageTitles.Clean(typed);
            else if (ink.Count > 0)
            {
                try { title = PageTitles.Clean(await InkSurface.RecognizeTextAsync(ink)); }
                catch (Exception ex) { Surface.Diagnostics.Log("Page name from handwriting failed: " + ex.Message); }
            }
        }
        if (title is null && leaving) title = PageTitles.DateTitle(DateTime.Now, DateTime.Now);
        if (title is null) return;
        if (store.GetPageInfo(id) is not { } now || !PageTitles.IsDefault(now.Title)) return;
        store.RenamePage(id, title);
        foreach (var t in _tabs.Where(t => t.Store == store && t.PageId == id)) t.Title = title;
        if (_store == store && _page?.Id == id) UpdatePath(title);
        Surface.Diagnostics.Log($"Page named itself \"{title}\"");
        RebuildRail();
        RebuildLibrary();
    }

    // ---------------------------------------------------------------- drag to reorder sections and pages (library panel)

    private const string PageDragPrefix = "squagle-page:", SectionDragPrefix = "squagle-section:";

    private static void MakeDraggable(UIElement element, string payload)
    {
        element.CanDrag = true;
        element.DragStarting += (_, e) =>
        {
            e.Data.SetText(payload);
            e.Data.RequestedOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation.Move;
        };
    }

    /// <summary>A page row: a dragged page lands after it; a dragged section moves to its section's place.</summary>
    private void AcceptReorderDrop(UIElement target, NotebookStore nb, string sectionId, string? pageId)
    {
        target.AllowDrop = true;
        target.DragOver += (_, e) =>
        {
            if (!e.DataView.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.Text)) return;
            e.AcceptedOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation.Move;
            e.DragUIOverride.Caption = pageId is null ? "Move here" : "Move below";
        };
        target.Drop += async (_, e) =>
        {
            try
            {
                if (!e.DataView.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.Text)) return;
                var text = await e.DataView.GetTextAsync();
                if (text.StartsWith(PageDragPrefix, StringComparison.Ordinal))
                {
                    var parts = text[PageDragPrefix.Length..].Split('|');
                    if (parts.Length != 2 || !string.Equals(parts[0], nb.FilePath, StringComparison.OrdinalIgnoreCase) || parts[1] == pageId) return;
                    nb.MovePage(parts[1], sectionId, pageId);
                    Surface.Diagnostics.Log("Moved a page by dragging");
                }
                else if (text.StartsWith(SectionDragPrefix, StringComparison.Ordinal))
                {
                    var parts = text[SectionDragPrefix.Length..].Split('|');
                    if (parts.Length != 2 || !string.Equals(parts[0], nb.FilePath, StringComparison.OrdinalIgnoreCase) || parts[1] == sectionId) return;
                    var order = nb.Sections().Select(s => s.Id).ToList();
                    int from = order.IndexOf(parts[1]), to = order.IndexOf(sectionId);
                    if (from < 0 || to < 0) return;
                    for (int i = 0; i < Math.Abs(to - from); i++) nb.MoveSection(parts[1], Math.Sign(to - from));
                    Surface.Diagnostics.Log("Moved a section by dragging");
                }
                else return;
                if (_store == nb) UpdatePath();
                RebuildLibrary();
            }
            catch (Exception ex)
            {
                App.LogCrash("drop in library", ex);
            }
        };
    }
}
