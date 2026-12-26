using Microsoft.UI.Xaml.Controls;
using Squagle.Storage;

namespace Squagle;

/// <summary>
/// When something can't be saved or opened, the student hears about it in plain words, and the page on screen always
/// stays one that is being saved.
/// </summary>
public sealed partial class MainWindow
{
    private const long SaveNoticeEveryMs = 60_000;

    private NotebookStore? _saveFailing;
    private int _savesWhenFailed;
    private long _saveToldAt = -SaveNoticeEveryMs;
    private readonly HashSet<string> _skippedNotebooks = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A batch didn't reach the disk. The notebook tries again every second; this only tells the student.</summary>
    private void OnSaveFailed(NotebookStore store, Exception ex)
    {
        if (store.Pending == 0) return; // saved in the meantime
        _storeStatus = "save failed, retrying: " + ex.Message;
        (_saveFailing, _savesWhenFailed) = (store, store.SavesCompleted);
        _syncDot.Fill = B(RedColor);
        ToolTipService.SetToolTip(_syncDot, "Not saved yet");
        if (Environment.TickCount64 - _saveToldAt < SaveNoticeEveryMs) return;
        _saveToldAt = Environment.TickCount64;
        Surface.Diagnostics.Log("Autosave failed, retrying: " + ex.Message);
        App.LogCrash("autosave", ex);
        ShowNotice("Your newest notes aren't saved yet. Check that your disk isn't full and leave Squagle open: it keeps trying.");
    }

    /// <summary>Called with the save dot: says so once saving works again.</summary>
    private void CheckSaveHealth()
    {
        if (_saveFailing is not { } store || store.Pending > 0 && store.SavesCompleted == _savesWhenFailed) return;
        _saveFailing = null;
        _syncPending = null;
        _saveToldAt = -SaveNoticeEveryMs;
        ShowNotice("Your notes are saved again.");
    }

    private void OnChangeSkipped(Exception ex)
    {
        Surface.Diagnostics.Log("A change couldn't be saved and was left out: " + ex.Message);
        App.LogCrash("a change left out of the notebook", ex);
        ShowNotice("One change couldn't be saved. Everything else is. To tell us, open Settings, Help and about, Send report.");
    }

    /// <summary>A notebook that can't be opened is left alone; it is named once instead of just missing from Home.</summary>
    private void TellNotebookSkipped(string path, Exception ex)
    {
        if (!_skippedNotebooks.Add(path)) return;
        Surface.Diagnostics.Log($"Skipped notebook {Path.GetFileName(path)}: {ex.Message}");
        App.LogCrash("open notebook " + path, ex);
        string message = $"Couldn't open {Path.GetFileNameWithoutExtension(path)}. " + (ex is InvalidDataException
            ? ex.Message
            : "The file is still there. For an older copy, open Settings, Backups and updates.");
        if (double.IsNaN(_startupMs)) _startNotice ??= message; // still starting: shown with the first page
        else ShowNotice(message);
    }

    /// <summary>After a page couldn't be opened: back to the one before, so nothing is ever written on a page that isn't saved.</summary>
    private void StayOn(Tab? before)
    {
        if (before is null || _store?.AttachedPage is not null) return;
        try
        {
            LoadPage(before);
        }
        catch (Exception ex)
        {
            App.LogCrash("back to the page before", ex);
            _store = null;
            _page = null;
            _storeStatus = "NOT SAVING: " + ex.Message;
            SetPathText("", "", "Not saving. Restart Squagle");
        }
    }
}
