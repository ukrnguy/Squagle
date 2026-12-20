using Squagle.Storage;

namespace Squagle;

/// <summary>
/// Handwriting search (v0.17 part F), app side: a quiet background pass reads one page at a time with Windows'
/// English handwriting recogniser and adds its words (with alternates) to search. The open notebook goes first.
/// A search result in handwriting opens the page and highlights the words.
/// </summary>
public sealed partial class MainWindow
{
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _inkIndexTimer;
    private bool _inkIndexing;
    private int _inkPagesIndexed;
    private readonly InkReadGuard _inkGuard = new(InkReadGuard.DefaultPath());
    private InkReadGuard.Reading? _inkLeftover;

    private void StartInkIndexing()
    {
        if (_inkIndexTimer is not null) return;
        _inkLeftover = _inkGuard.TakeLeftover();
        if (_inkLeftover is not null)
        {
            App.LogCrash("handwriting search", new InvalidOperationException(
                $"Squagle closed while Windows was reading the handwriting on page {_inkLeftover.PageId} of " +
                $"{System.IO.Path.GetFileName(_inkLeftover.Notebook)}. That page is skipped from now on ({_inkGuard.Crashes} such closes)."));
            if (_inkGuard.Crashes >= 2 && _settings.HandwritingSearch)
            {
                SaveSettings(_settings with { HandwritingSearch = false });
                DispatcherQueue.TryEnqueue(() => ShowNotice("Handwriting search is off: Windows' handwriting reader closed Squagle twice. You can turn it back on in Settings"));
            }
        }
        _inkIndexTimer = DispatcherQueue.CreateTimer();
        _inkIndexTimer.Interval = TimeSpan.FromSeconds(15);
        _inkIndexTimer.IsRepeating = true;
        _inkIndexTimer.Tick += (_, _) => _ = IndexNextInkPageAsync();
        _inkIndexTimer.Start();
    }

    /// <summary>Reads one page whose handwriting changed. Skipped while the pen is busy or search is off.</summary>
    private async Task IndexNextInkPageAsync()
    {
        if (_inkIndexing || !_settings.HandwritingSearch || _library is null || Surface.PenBusy) return;
        _inkIndexing = true;
        try
        {
            var stores = new List<NotebookStore>();
            if (_store is not null) stores.Add(_store);
            stores.AddRange(_library.Notebooks().Where(n => !ReferenceEquals(n, _store)));
            if (_inkLeftover is { } left)
            {
                // The page the last run died on: mark it read with no words, so it is never read again.
                var owner = stores.FirstOrDefault(s => string.Equals(s.FilePath, left.Notebook, StringComparison.OrdinalIgnoreCase));
                if (owner is not null)
                {
                    owner.IndexInk(left.PageId, [], left.Signature);
                    _inkLeftover = null;
                    return;
                }
            }
            foreach (var store in stores)
            {
                var page = store.PagesNeedingInkIndex(1).FirstOrDefault();
                if (page is null) continue;
                string signature = store.InkSignature(page);
                var strokes = store.HandwritingOf(page);
                var started = DateTime.Now;
                Platform.SessionMarker.Note($"handwriting search: reading page {page} ({strokes.Count} strokes)");
                _inkGuard.Begin(store.FilePath, page, signature);
                List<InkWord> words;
                try
                {
                    words = strokes.Count == 0 ? [] : await Controls.InkSurface.RecognizeWordsAsync(strokes);
                }
                finally
                {
                    _inkGuard.End();
                }
                store.IndexInk(page, words, signature);
                _inkPagesIndexed++;
                Surface.Diagnostics.Log($"Handwriting search: read {strokes.Count} strokes into {words.Count} words in {(DateTime.Now - started).TotalMilliseconds:0} ms ({_inkPagesIndexed} pages this session)");
                return; // one page per tick keeps it quiet
            }
        }
        catch (Exception ex)
        {
            Surface.Diagnostics.Log("Handwriting search indexing failed: " + ex.Message);
        }
        finally
        {
            _inkIndexing = false;
        }
    }

    /// <summary>A handwriting hit: highlight the words that matched (or the whole line).</summary>
    private void RevealInkHit(SearchHit hit, string query)
    {
        var words = InkLines.Matching(hit.ElementId, query);
        if (words.Count == 0) words = InkLines.Decode(hit.ElementId);
        Surface.RevealWords(words.Select(w => w.Box).ToList());
    }
}
