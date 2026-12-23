using Microsoft.UI.Xaml.Controls;
using Squagle.Rendering;
using Squagle.Storage;
using Squagle.Study;

namespace Squagle;

/// <summary>
/// The first start: a student with no notebooks lands on the Example page, with their own empty notebook in the next
/// tab. The example can be deleted (to the Recycle Bin) and never comes back.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>Opens the example and an empty notebook as tabs, or returns false when this isn't a first start.</summary>
    private bool OpenExampleOnFirstStart()
    {
        // CI's first launch fills the default notebook with its own blocks.
        if (_library is null || Environment.GetCommandLineArgs().Contains("--sample-blocks")) return false;
        string path = AppSettings.DefaultPath();
        var settings = AppSettings.Load(path);
        if (settings.ExampleNotebook is not null) return false;
        if (!ExampleNotebook.ShouldMake(settings, _library.Folder, NotebookPaths.SessionFile()))
        {
            (settings with { ExampleNotebook = "" }).Save(path);
            return false;
        }
        try
        {
            var example = ExampleNotebook.Create(_library, new ExampleMeasure(BlockRenderer.MeasureText, (source, size) => BlockRenderer.CalcSize(source, size)));
            (settings with { ExampleNotebook = FileKey(example) }).Save(path);
            var page = example.OpenLastPage();
            _tabs.Add(new Tab(example, page.Id) { Title = page.Title });
            if (_library.Open(NotebookPaths.DefaultNotebook()) is { } own)
            {
                var first = own.OpenLastPage();
                _tabs.Add(new Tab(own, first.Id) { Title = first.Title });
            }
            return true;
        }
        catch (Exception ex)
        {
            App.LogCrash("example notebook", ex); // the usual empty notebook opens instead
            return _tabs.Count > 0;
        }
    }

    private bool IsExample(NotebookStore nb) =>
        _settings.ExampleNotebook is { Length: > 0 } file && string.Equals(file, FileKey(nb), StringComparison.OrdinalIgnoreCase);

    private void AddDeleteExample(MenuFlyout menu, NotebookStore nb)
    {
        if (!IsExample(nb)) return;
        menu.Items.Add(new MenuFlyoutSeparator());
        AddMenu(menu, "Delete the example...", () => _ = DeleteExampleAsync(nb));
    }

    private async Task DeleteExampleAsync(NotebookStore nb)
    {
        if (_library is null || !IsExample(nb)) return;
        if (!await ConfirmAsync("Delete the example?", "It goes to the Recycle Bin, with anything you wrote in it, and won't come back.", "Delete")) return;
        // The page on screen moves to another notebook first; make one if the example is all there is.
        if (!_tabs.Any(t => t.Store != nb) && _library.Notebooks().FirstOrDefault(n => n != nb) is var other)
        {
            other ??= _library.CreateNotebook(NotebookPaths.DefaultNotebookName);
            var page = other.OpenLastPage();
            _tabs.Add(new Tab(other, page.Id) { Title = page.Title, Thumb = other.LoadThumbnail(page.Id) });
        }
        if (!await ReleasePagesAsync(nb, nb.Pages().Select(p => p.Id).ToList())) return;
        if (_homeNotebook == nb) _homeNotebook = null;
        try
        {
            string path = _library.Release(nb);
            var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
            await file.DeleteAsync(Windows.Storage.StorageDeleteOption.Default);
            SaveSettings(_settings with { ExampleNotebook = "" });
            ShowNotice("The example is in the Recycle Bin");
        }
        catch (Exception ex)
        {
            App.LogCrash("delete example", ex);
            ShowNotice("Couldn't delete the example: " + ex.Message);
        }
        if (_home?.Visibility == Microsoft.UI.Xaml.Visibility.Visible) RebuildHome();
        if (_libraryPanel?.Visibility == Microsoft.UI.Xaml.Visibility.Visible) RebuildLibrary();
    }
}
