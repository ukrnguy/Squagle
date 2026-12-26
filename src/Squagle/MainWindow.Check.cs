using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;
using Squagle.Ink;
using Squagle.Recognition;
using Squagle.Rendering;
using Squagle.Search;
using Squagle.Storage;
using Squagle.Study;

namespace Squagle;

/// <summary>
/// Checkmarks (build 8), app side. Lines are read one at a time, only while the pen is away, and each is read once: what
/// it says is kept in the notebook under how the ink looks. Then the step checker says which lines follow. Nothing
/// leaves this PC, and nothing is read until Check is pressed or a page is set to check by itself.
/// </summary>
public sealed partial class MainWindow
{
    private const double CheckAfterStillMs = 2000;
    private const string CheckPromise = "Checked with math on your PC. It never shows the answer and nothing is sent.";

    private readonly InkReadGuard _checkGuard = new(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(InkReadGuard.DefaultPath())!, "check-reading.json"));
    private InkReadGuard.Reading? _checkLeftover;
    private DispatcherTimer? _checkTimer;
    private PageChecks _checks = new();
    private readonly Dictionary<string, LineRead> _lineReads = [];
    private readonly HashSet<string> _notRead = []; // asked the notebook already, so it isn't asked every tick
    private readonly HashSet<string> _checkedKeys = [];
    private List<WorkingProblem> _working = [];
    private int _workingVersion = -1;
    private bool _checkPressed, _checking, _noReader;
    private long _checkPressedAt;
    private CancellationTokenSource? _checkCancel;
    private Border? _checkButton, _checkPanel;
    private StackPanel _checkBody = null!;
    private string _checkStatus = "";
    private TextBlock? _checkStatusText;

    private void StartChecking()
    {
        if (_checkTimer is not null) return;
        _checkLeftover = _checkGuard.TakeLeftover();
        if (_checkLeftover is not null)
        {
            App.LogCrash("checking steps", new InvalidOperationException($"Squagle closed while a line was being read ({_checkGuard.Crashes} such closes). That line is skipped from now on."));
            if (_checkGuard.Crashes >= 2 && _settings.CheckSteps)
            {
                SaveSettings(_settings with { CheckSteps = false });
                DispatcherQueue.TryEnqueue(() => ShowNotice("Check my math is off: Squagle closed twice while reading. You can turn it back on in Settings"));
            }
        }
        Surface.InitChecks();
        Surface.PressedOnPage += () => _checkCancel?.Cancel();
        Surface.MisreadPicked += line => _ = AnswerAsync(() => FixReadingAsync(line));
        Surface.NotAMistakePicked += line => _ = AnswerAsync(() => DismissAsync(line));
        Closed += (_, _) => { _checkTimer?.Stop(); _checkCancel?.Cancel(); if (_checking) _checkGuard.End(); };
        _checkTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _checkTimer.Tick += (_, _) => _ = CheckTickAsync();
        _checkTimer.Start();
    }

    // ------------------------------------------------------------------ pages

    private void ChecksPageLoaded()
    {
        Surface.ForgetChecks();
        _checkedKeys.Clear();
        _lineReads.Clear();
        _notRead.Clear();
        (_checkPressed, _checkStatus) = (false, "");
        _checks = _store!.ChecksOf(_page!.Id);
        if (_checkLeftover is { } left && string.Equals(_store.FilePath, left.Notebook, StringComparison.OrdinalIgnoreCase))
        {
            // The line the last run died on is never read again.
            _store.SaveLineRead(left.Signature, _lineReads[left.Signature] = LineRead.Unreadable);
            _checkLeftover = null;
        }
        RebuildCheckPanel();
    }

    private void ChecksPageLeaving()
    {
        _checkCancel?.Cancel();
        _checkPressed = false;
        Surface.ForgetChecks();
    }

    // ------------------------------------------------------------------ the button

    private Border BuildCheckButton()
    {
        _checkButton = ActionButton("steps", "Check my math (F7)", CheckNow);
        ShowCheckButton();
        return _checkButton;
    }

    private void ShowCheckButton()
    {
        if (_checkButton is not null) _checkButton.Visibility = _settings.CheckSteps ? Visibility.Visible : Visibility.Collapsed;
    }

    private IEnumerable<Command> CheckCommands() =>
    [
        new(CommandGroup.Precision, "Check my math", "F7", CheckNow, "checkmarks tick working solution mistakes problem"),
        new(CommandGroup.Precision, "Go to the next mark", "Shift F7", NextMark, "checkmarks flag worth another look"),
    ];

    private void CheckNow()
    {
        if (!_settings.CheckSteps) { ShowNotice("Check my math is off. Turn it on in Settings, Check my math"); return; }
        if (_store is null || _page is null) return;
        Surface.CommitEdit();
        (_checkPressed, _noReader, _checkPressedAt) = (true, false, Environment.TickCount64);
        _checkedKeys.Clear();
        ShowCheckPanel();
        SetCheckStatus("Looking for your working…");
        _ = CheckTickAsync();
    }

    private void NextMark()
    {
        if (Surface.NextMarkByKeys() is { } none) ShowNotice(none);
    }

    // ------------------------------------------------------------------ reading and checking

    /// <summary>Whether the page can be read now. After Check it starts at once, and waits only if the pen comes back.</summary>
    private bool PenIsAway => Surface.QuietMs >= (_checkPressed ? Math.Min(CheckAfterStillMs, Environment.TickCount64 - _checkPressedAt) : CheckAfterStillMs);

    private async Task CheckTickAsync()
    {
        if (_checking || _switching || _comparingModels || _store is null || _page is null || !_settings.CheckSteps || Surface.QuietMs < 500) return;
        if (!_checkPressed && _checks.When == CheckWhen.Button && Surface.Checked.Count == 0) return;
        _checking = true;
        try
        {
            RefreshWorking();
            if (!_checkPressed && _checks.When == CheckWhen.Button) return;
            while (PenIsAway && !_switching && await CheckOneThingAsync()) RefreshWorking();
        }
        catch (OperationCanceledException) { } // the pen is back; the next tick goes on
        catch (Exception ex)
        {
            _checkPressed = false;
            App.LogCrash("checking steps", ex);
            SetCheckStatus("Couldn't check this page. Your notes are fine.");
        }
        finally { _checking = false; }
    }

    /// <summary>Finds the page's working again after a change, and moves the marks that are still true along with it.</summary>
    private void RefreshWorking()
    {
        if (_workingVersion == Surface.PageVersion) return;
        _working = Surface.FindWorking();
        _workingVersion = Surface.PageVersion;
        Surface.ShowChecks(_working.Select(StillChecked).OfType<CheckedProblem>().ToList());
    }

    private CheckedProblem? StillChecked(WorkingProblem p) => Surface.Checked.Select(c => c.StillTrueFor(p)).OfType<CheckedProblem>().MaxBy(c => c.Lines.Count);

    /// <summary>The problems to check now, the ones on screen first.</summary>
    private List<WorkingProblem> ProblemsToCheck()
    {
        IEnumerable<WorkingProblem> found = _working;
        if (!_checkPressed && _checks.When == CheckWhen.AtEnd) found = found.Where(p => p.Boxed);
        if (!_checkPressed && _checks.When == CheckWhen.EachLine)
        {
            // The line being written has no mark until the next one is started, or it is boxed.
            var newest = Surface.Document.Strokes.Where(s => !s.IsBlock).MaxBy(s => s.Seq);
            found = found.Select(p => !p.Boxed && newest is not null && p.Lines[^1].Ink.Contains(newest) ? new WorkingProblem(p.Lines.Take(p.Lines.Count - 1).ToList()) : p);
        }
        var middle = Surface.View.ToWorld(new System.Numerics.Vector2((float)Surface.ActualWidth / 2, (float)Surface.ActualHeight / 2));
        return found.Where(p => p.Lines.Count > 1 && !_checkedKeys.Contains(p.Key)).OrderBy(p => System.Numerics.Vector2.Distance(p.Area.Center, middle)).ToList();
    }

    /// <summary>Reads one line, or checks one problem whose lines were all read. False when there is nothing left.</summary>
    private async Task<bool> CheckOneThingAsync()
    {
        var (store, page) = (_store!, _page!.Id);
        var todo = ProblemsToCheck();
        foreach (var p in todo)
        {
            if (p.Lines.FirstOrDefault(l => ReadOf(l) is null) is not { } unread)
            {
                await CheckProblemAsync(p, store, page);
                return true;
            }
            if (_noReader || await ReaderAsync() is not { } reader) { _noReader = true; continue; } // typed problems don't need it
            if (_store != store || _page?.Id != page) return false;
            var lines = todo.SelectMany(x => x.Lines).ToList();
            SetCheckStatus($"Reading line {lines.Count(l => ReadOf(l) is not null) + 1} of {lines.Count}…");
            await ReadLineAsync(reader, unread, store, page);
            return true;
        }
        if (_checkPressed) FinishPressed(); else if (_checkStatus.EndsWith('…')) SetCheckStatus(MarksSummary());
        return false;
    }

    private LineRead? ReadOf(WorkingLine line)
    {
        if (line.Typed is { } typed) return LineRead.Typed(typed);
        if (_lineReads.TryGetValue(line.Signature, out var read)) return read;
        if (_notRead.Contains(line.Signature)) return null;
        if (_store!.LineReadOf(line.Signature) is not { } saved) { _notRead.Add(line.Signature); return null; }
        return _lineReads[line.Signature] = saved;
    }

    /// <summary>The formula reader. It is only fetched from the internet after the student pressed Check and said yes.</summary>
    private async Task<FormulaRecognizer?> ReaderAsync()
    {
        if (_formula is not null) return _formula;
        var (_, dir) = FormulaModel.Locate(_settings.FormulaModel, AppContext.BaseDirectory);
        return _checkPressed || FormulaModel.IsInstalled(dir) ? await GetFormulaRecognizerAsync(ask: true) : null;
    }

    private async Task ReadLineAsync(FormulaRecognizer reader, WorkingLine line, NotebookStore store, string page)
    {
        var (gray, w, h) = Surface.DrawLineToRead(line);
        using var cancel = _checkCancel = new CancellationTokenSource();
        long started = Environment.TickCount64;
        List<FormulaGuess> guesses;
        _checkGuard.Begin(store.FilePath, page, line.Signature);
        try { guesses = await Task.Run(() => reader.Guesses(gray, w, h, FormulaRecognizer.Beams, cancel.Token)); }
        finally
        {
            _checkGuard.End();
            _checkCancel = null;
        }
        var read = LineRead.From(guesses, Surface.FormulaFixes);
        Surface.Diagnostics.Log($"Checkmarks: read a line in {(Environment.TickCount64 - started) / 1000.0:0.0} s, {(read.Sure ? "sure" : "not sure")}");
        store.SaveLineRead(line.Signature, read);
        if (_store == store) _lineReads[line.Signature] = read;
    }

    private async Task CheckProblemAsync(WorkingProblem p, NotebookStore store, string page)
    {
        var reads = p.Lines.Select(l => ReadOf(l)!).ToList();
        var fine = _checks.Steps.Where(s => s.State == MistakeState.Dismissed).Select(s => (s.Before, s.After)).ToHashSet();
        var result = await Task.Run(() => WorkingCheck.Check(p, reads, (a, b) => fine.Contains((a, b))));
        if (_store != store || _page?.Id != page) return;
        _checkedKeys.Add(p.Key);
        bool pressed = _checkPressed;
        if (_checks.Take(result)) store.SaveChecks(page, _checks);

        // Written on since? Then only the part that still looks the same gets marks.
        if (_workingVersion != Surface.PageVersion) { _working = Surface.FindWorking(); _workingVersion = Surface.PageVersion; }
        Surface.ShowChecks(_working.Select(now =>
            now.Lines[0].Signature == p.Lines[0].Signature && result.StillTrueFor(now) is { } fresh ? fresh : StillChecked(now)).OfType<CheckedProblem>().ToList());
        if (result.HasMarks && (p.Boxed || pressed)) _ = KeepInRecordAsync(result, store, page);
        if (!_settings.CheckNoteSeen && result.Lines.Any(l => l.Mark == LineMark.Follows))
        {
            SaveSettings(_settings with { CheckNoteSeen = true });
            ShowNotice("A tick means: follows from the line above. Squagle can't check your setup");
        }
        if (!pressed) SetCheckStatus(MarksSummary());
    }

    private void FinishPressed()
    {
        _checkPressed = false;
        bool unread = _noReader && _working.Any(p => p.Lines.Count > 1 && p.Lines.Any(l => ReadOf(l) is null));
        SetCheckStatus(unread ? "Handwriting needs the formula reader. Press Check to get it." : MarksSummary());
        if (!unread && Surface.Checked.Any(c => c.HasMarks)) ShowNotice(MarksSummary());
    }

    private string MarksSummary()
    {
        var marks = Surface.Checked.SelectMany(c => c.Lines).Select(l => l.Mark).ToList();
        int follow = marks.Count(m => m == LineMark.Follows), look = marks.Count(m => m == LineMark.LookAgain), dots = marks.Count(m => m == LineMark.CantTell);
        if (follow + look + dots == 0) return "Nothing to mark yet. Write each step on its own line, at least two under each other.";
        var parts = new List<string>();
        if (follow > 0) parts.Add(follow == 1 ? "1 line follows" : $"{follow} lines follow");
        if (look > 0) parts.Add($"{look} worth another look");
        if (dots > 0) parts.Add($"{dots} can't tell");
        return string.Join(", ", parts);
    }

    // ------------------------------------------------------------------ the study record

    private async Task KeepInRecordAsync(CheckedProblem result, NotebookStore store, string page)
    {
        if (!_settings.KeepStudyRecord) return;
        try
        {
            string section = store.SectionOf(page) is { } id ? store.Sections().FirstOrDefault(s => s.Id == id)?.Title ?? "" : "";
            string notebook = store.NotebookId ?? "";
            var steps = new PageChecks { Steps = _checks.Steps.ToList() };
            await Task.Run(() =>
            {
                using var record = new StudyRecord(StudyRecordPath);
                steps.Record(record, result, notebook, page, section, DateTime.Now);
            });
        }
        catch (Exception ex) { Surface.Diagnostics.Log("Study record: " + ex.Message); }
    }

    private async Task EraseStudyRecordAsync()
    {
        var dialog = new ContentDialog
        {
            Title = "Erase your study record?", Content = "Checked problems, slips and focus time are removed. Your notes stay as they are.",
            PrimaryButtonText = "Erase", CloseButtonText = "Keep it", DefaultButton = ContentDialogButton.Close, XamlRoot = Root.XamlRoot, RequestedTheme = ElementTheme.Dark,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        try
        {
            if (System.IO.File.Exists(StudyRecordPath)) await Task.Run(() => { using var record = new StudyRecord(StudyRecordPath); record.EraseAll(); });
            ShowNotice("Study record erased. Copies in your backups go when those backups do");
        }
        catch (Exception ex)
        {
            Surface.Diagnostics.Log("Erasing the study record: " + ex.Message);
            ShowNotice("Couldn't erase it now. Try again in a moment");
        }
    }

    // ------------------------------------------------------------------ answers to a mark

    private async Task AnswerAsync(Func<Task> run)
    {
        try { await run(); }
        catch (Exception ex)
        {
            Surface.Diagnostics.Log("Checkmarks: " + ex.Message);
            ShowNotice("That didn't work. Try again in a moment");
        }
    }

    private async Task DismissAsync(CheckedLine line)
    {
        _checks.Dismiss(line);
        _store?.SaveChecks(_page!.Id, _checks);
        // The record too, even for a problem that isn't boxed: Claude reads it from there.
        await ChangeRecordAsync(_store?.NotebookId, _page!.Id, (record, notebook, page) => record.DismissSlip(notebook, page, line.Before, line.Read.Latex));
        await CheckAgainAsync(line);
        ShowNotice("OK, not a mistake");
    }

    /// <summary>Changes what the study record says about one page, if there is a record.</summary>
    private async Task ChangeRecordAsync(string? notebook, string page, Action<StudyRecord, string, string> change)
    {
        if (notebook is null || !System.IO.File.Exists(StudyRecordPath)) return;
        try { await Task.Run(() => { using var record = new StudyRecord(StudyRecordPath); change(record, notebook, page); }); }
        catch (Exception ex) { Surface.Diagnostics.Log("Study record: " + ex.Message); }
    }

    /// <summary>"Misread": pick what the line says, or type it. The same misreading is learned like any formula fix.</summary>
    private async Task FixReadingAsync(CheckedLine line)
    {
        if (_store is not { } store || _page?.Id is not { } page) return;
        var box = new TextBox { Text = line.Read.Latex, FontFamily = MonoFont, IsSpellCheckEnabled = false, AcceptsReturn = false };
        AutomationProperties.SetName(box, "What the line says, as LaTeX");
        var preview = new Border { MinHeight = 56, Padding = new Thickness(12, 8, 12, 8), Background = B(InsetColor), BorderBrush = B(LineColor), BorderThickness = new Thickness(1) };
        void Show() => preview.Child = box.Text.Trim().Length == 0 ? null : FormulaPicture(box.Text.Trim());
        box.TextChanged += (_, _) => Show();
        Show();
        var body = new StackPanel { Spacing = 10, MinWidth = 380 };
        var others = line.Read.Others.Where(o => o != line.Read.Latex).Take(4).ToList();
        if (others.Count > 0)
        {
            body.Children.Add(TableText("Did you write one of these?", muted: true));
            foreach (var other in others)
            {
                var pick = new Button { Content = FormulaPicture(other), Padding = new Thickness(12, 6, 12, 6), MinHeight = 44, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left };
                AutomationProperties.SetName(pick, "Use " + other);
                pick.Click += (_, _) => box.Text = other;
                body.Children.Add(pick);
            }
        }
        body.Children.Add(TableText("Or correct it here:", muted: true));
        body.Children.Add(box);
        body.Children.Add(preview);
        var dialog = new ContentDialog
        {
            Title = "What does this line say?", Content = new ScrollViewer { Content = body }, PrimaryButtonText = "Use this", CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary, XamlRoot = Root.XamlRoot, RequestedTheme = ElementTheme.Dark,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary || box.Text.Trim() is not { Length: > 0 } said || _store != store || _page?.Id != page) return;

        var read = line.Read.Corrected(said);
        store.SaveLineRead(line.Line.Signature, _lineReads[line.Line.Signature] = read);
        if (Surface.FormulaFixes is { } fixes && line.Read.Raw.Length > 0 && line.Read.Raw != said)
        {
            fixes.Learn(line.Read.Raw, said);
            try { fixes.Save(Surface.FormulaFixesPath); }
            catch (Exception ex) { Surface.Diagnostics.Log("Couldn't save formula fixes: " + ex.Message); }
        }
        // A slip that was only a misreading never happened. That goes for the step after this line too.
        var gone = _checks.Steps.Where(s => s.State == MistakeState.Open && (s.After == line.Read.Latex && s.Before == line.Before || s.Before == line.Read.Latex)).ToList();
        _checks.Forget(line);
        store.SaveChecks(page, _checks);
        if (gone.Count > 0)
            await ChangeRecordAsync(store.NotebookId, page, (record, notebook, id) => { foreach (var s in gone) record.RemoveSlip(notebook, id, s.Before, s.After); });
        await CheckAgainAsync(line);
    }

    /// <summary>Checks the problem of one line again. Its lines were read already, so this takes no time.</summary>
    private async Task CheckAgainAsync(CheckedLine line)
    {
        if (_store is not { } store || _page?.Id is not { } page) return;
        RefreshWorking();
        foreach (var p in _working.Where(p => p.Lines.Any(l => l.Signature == line.Line.Signature)))
        {
            // As many lines as had marks: one may still be being written.
            int shown = Surface.Checked.FirstOrDefault(c => c.Problem.Key == p.Key)?.Lines.Count ?? 0;
            var part = shown < 2 || shown == p.Lines.Count ? p : new WorkingProblem(p.Lines.Take(shown).ToList());
            if (part.Lines.All(l => ReadOf(l) is not null)) await CheckProblemAsync(part, store, page);
        }
        SetCheckStatus(MarksSummary());
        Surface.Focus(FocusState.Programmatic);
    }

    private FrameworkElement FormulaPicture(string latex)
    {
        float size = 22;
        var (w, h) = BlockRenderer.MathSize(latex, size);
        if (w > 340) { size *= 340 / w; (w, h) = BlockRenderer.MathSize(latex, size); }
        w = MathF.Max(1, MathF.Ceiling(w));
        h = MathF.Max(1, MathF.Ceiling(h));
        var source = new CanvasImageSource(CanvasDevice.GetSharedDevice(), w, h, (float)(96 * Root.XamlRoot.RasterizationScale));
        using (var ds = source.CreateDrawingSession(C(0x00000000)))
            BlockRenderer.Draw(ds, Stroke.CreateBlock(new MathContent(latex, size, w, h), default, 0xFFE8E6E1));
        return new Image { Source = source, Width = w, Height = h, HorizontalAlignment = HorizontalAlignment.Left };
    }

    // ------------------------------------------------------------------ the panel

    private void ShowCheckPanel()
    {
        if (_tablePanel?.Visibility == Visibility.Visible) ToggleTable(); // one panel on this side at a time
        if (_checkPanel is null)
        {
            _checkBody = new StackPanel { Spacing = 10 };
            _checkPanel = new Border
            {
                Width = TablePanelWidth, HorizontalAlignment = HorizontalAlignment.Right,
                Child = new ScrollViewer { Content = _checkBody, HorizontalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
                Background = B(BarColor), BorderBrush = B(LineColor), BorderThickness = new Thickness(1, 0, 0, 0),
                Padding = new Thickness(14, 10, 14, 12), Visibility = Visibility.Collapsed,
            };
            AutomationProperties.SetName(_checkPanel, "Check this page");
            Stage.Children.Insert(Stage.Children.IndexOf(WheelLayer), _checkPanel);
        }
        if (_checkPanel.Visibility == Visibility.Visible) return;
        _checkPanel.Visibility = Visibility.Visible;
        Surface.CoveredRight = TablePanelWidth;
        RebuildCheckPanel();
        AnimateIn(_checkPanel, 6);
    }

    private void HideCheckPanel()
    {
        if (_checkPanel?.Visibility != Visibility.Visible) return;
        _checkPanel.Visibility = Visibility.Collapsed;
        Surface.CoveredRight = 0;
        Surface.Focus(FocusState.Programmatic);
    }

    private void RebuildCheckPanel()
    {
        if (_checkPanel?.Visibility != Visibility.Visible) return;
        _checkBody.Children.Clear();
        var head = new Grid();
        head.Children.Add(TableHead("Check my math"));
        var close = ChromeButton(Icon("close", MutedColor));
        close.HorizontalAlignment = HorizontalAlignment.Right;
        AutomationProperties.SetName(close, "Close the check panel");
        close.Click += (_, _) => HideCheckPanel();
        head.Children.Add(close);
        _checkBody.Children.Add(head);

        _checkStatusText = TableText(_checkStatus.Length > 0 ? _checkStatus : MarksSummary());
        AutomationProperties.SetLiveSetting(_checkStatusText, AutomationLiveSetting.Polite);
        _checkBody.Children.Add(_checkStatusText);
        _checkBody.Children.Add(TableAction("Check", CheckNow, main: true, name: "Check this page"));

        _checkBody.Children.Add(TableText(CheckPromise, muted: true));

        _checkBody.Children.Add(TableHead("When marks show"));
        var when = new RadioButtons();
        foreach (var words in new[] { "When I press Check", "After each line", "When I box the answer" }) when.Items.Add(words);
        when.SelectedIndex = (int)_checks.When;
        AutomationProperties.SetName(when, "When marks show on this page");
        when.SelectionChanged += (_, _) => { if (when.SelectedIndex >= 0) _ = SetCheckWhenAsync((CheckWhen)when.SelectedIndex); };
        _checkBody.Children.Add(when);

        _checkBody.Children.Add(TableHead("On this page"));
        AddKey(LineMark.Follows, "Follows from the line above. Squagle can't check your setup.");
        AddKey(LineMark.LookAgain, "Worth another look. Tap it for the reason.");
        AddKey(LineMark.CantTell, "Can't tell, or couldn't read the line well enough.");
        _checkBody.Children.Add(TableHead("Boxed answers"));
        _checkBody.Children.Add(TableText("Boxing an answer ends the problem. The box turns green when every line above it holds.", muted: true));
    }

    private void AddKey(LineMark mark, string words)
    {
        var row = new Grid { ColumnSpacing = 10 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        Shape picture = mark switch
        {
            LineMark.Follows => new Polyline { Points = [new(1, 9), new(6, 14), new(16, 3)], Stroke = B(GreenColor), StrokeThickness = 2.6 },
            LineMark.LookAgain => new Polygon { Points = [new(3, 0), new(16, 0), new(12, 5), new(16, 10), new(4.8, 10), new(4.8, 18), new(3, 18)], Fill = B(YellowColor) },
            _ => new Ellipse { Width = 10, Height = 10, Stroke = B(MutedColor), StrokeThickness = 2, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(4, 4, 0, 0) },
        };
        row.Children.Add(picture);
        var text = TableText(words, muted: true);
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        _checkBody.Children.Add(row);
    }

    private void SetCheckStatus(string words)
    {
        if (_checkStatus == words) return;
        _checkStatus = words;
        if (_checkStatusText is not { } text) return;
        text.Text = words;
        if (!words.StartsWith("Reading")) FrameworkElementAutomationPeer.CreatePeerForElement(text)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private async Task SetCheckWhenAsync(CheckWhen when)
    {
        if (when == _checks.When || _store is null || _page is null) return;
        _checks.When = when;
        _store.SaveChecks(_page.Id, _checks);
        _checkedKeys.Clear();
        _noReader = false;
        if (when == CheckWhen.Button) return;
        // Reading by itself never downloads anything, so ask for the reader now.
        if (_formula is null && await GetFormulaRecognizerAsync(ask: true) is null) SetCheckStatus("Handwriting needs the formula reader. Press Check to get it.");
    }

    // ------------------------------------------------------------------ settings

    private void SetCheckSteps(bool on)
    {
        ChangeSettings(x => x with { CheckSteps = on });
        ShowCheckButton();
        if (on) return;
        _checkCancel?.Cancel();
        _checkPressed = false;
        HideCheckPanel();
        Surface.ShowChecks([]);
        _checkedKeys.Clear();
    }

    private IEnumerable<SettingRow> CheckRows(AppSettings s)
    {
        const string Cat = "Check my math";
        yield return new(Cat, "Check my math", "checkmarks tick flag check steps working solution on off", () =>
        {
            var t = new ToggleSwitch { Header = "Check my math", IsOn = s.CheckSteps };
            t.Toggled += (_, _) => SetCheckSteps(t.IsOn);
            return WithNote(t, "Press Check (F7) and marks appear beside each line of working. Each page can also check by itself, after each line or when you box the answer. " +
                "Lines are read only while the pen is away. " + CheckPromise);
        });
        yield return new(Cat, "Keep a study record", "study record history problems slips mistakes remember", () => SettingToggle("Keep a study record",
            "Problems you checked and steps worth another look, for reviews later. It stays on this PC, beside your notebooks and in their backups.", s.KeepStudyRecord, (x, v) => x with { KeepStudyRecord = v }));
        yield return new(Cat, "Erase the study record", "erase delete study record history", () => SettingButtons(null, ("Erase the study record…", () => _ = EraseStudyRecordAsync())));
    }

    // ------------------------------------------------------------------ CI

    /// <summary>CI (--check-test): typed working on a new page, checked with F7's own steps, with the flagged line's note open.</summary>
    private void StartCheckTest()
    {
        var args = Environment.GetCommandLineArgs();
        int at = Array.IndexOf(args, "--check-test");
        if (at < 0 || at + 1 >= args.Length) return;
        var wait = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        wait.Tick += async (_, _) =>
        {
            wait.Stop();
            string result;
            _diagToggle.IsChecked = false;
            try
            {
                await NewPageAsync();
                Surface.AddCheckSample();
                CheckNow();
                for (int i = 0; i < 60 && _checkPressed; i++) await Task.Delay(250);
                string marks = Surface.MarksInWords();
                NextMark();
                result = (marks.Contains("None, Follows, Follows, LookAgain") && marks.Contains("(holds)") ? "OK " : "FAILED ") + marks;
            }
            catch (Exception ex) { result = "FAILED " + ex; }
            System.IO.File.WriteAllText(args[at + 1], result);
        };
        wait.Start();
    }

    /// <summary>CI: a printed problem read line by line with the model and marked. Should be a tick, a tick and a flag.</summary>
    private string CheckPrintedProblem(FormulaRecognizer reader)
    {
        string[] printed = ["2x+1=5", "2x=4", "x=2", "x=3"];
        var problem = new WorkingProblem(printed.Select(l => new WorkingLine(default, [], null, l)).ToList());
        var reads = printed.Select(l =>
        {
            var (gray, w, h) = Surface.RenderSampleFormula(l);
            return LineRead.From(reader.Guesses(gray, w, h));
        }).ToList();
        var marks = WorkingCheck.Check(problem, reads).Lines.Select(l => l.Mark).ToList();
        return $"checkmarks: {(marks.SequenceEqual([LineMark.None, LineMark.Follows, LineMark.Follows, LineMark.LookAgain]) ? "OK" : "FAILED")} {string.Join(", ", marks)}; read "
            + string.Join("  |  ", reads.Select(r => $"{r.Latex} ({(r.Sure ? "sure" : "unsure")}; {string.Join(" or ", r.Others)})"));
    }
}
