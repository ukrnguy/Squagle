using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Squagle.Pages;
using Squagle.Precision;
using Squagle.Search;
using Squagle.Storage;

namespace Squagle;

/// <summary>
/// v0.17 part 0: Settings is a full page over the window, not a long dialog. A category list and a search box sit
/// on the left; the right side shows one category, or every matching setting while searching. Changes apply and
/// save at once, so there is no Save button to forget; Done or Esc returns to the page.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>One setting: the category it lives in, the words search finds it by, and how to build its control.</summary>
    private sealed record SettingRow(string Category, string Label, string Words, Func<FrameworkElement> Build);

    private static readonly string[] SettingCategories =
    [
        "Pen and gestures", "Palm rejection", "Recognition", "Check my math", "Notebooks and paper", "Export", "Backups and updates", "Claude", "Study table", "Window", "Help and about",
    ];

    private Grid? _settingsPage;
    private StackPanel _settingsBody = null!;
    private TextBox _settingsSearch = null!;
    private readonly List<(Button Button, string Category)> _settingsTabs = new();
    private string _settingsCategory = SettingCategories[0];

    private bool SettingsOpen => _settingsPage?.Visibility == Visibility.Visible;

    /// <summary>Opens the settings page, on <paramref name="category"/> if given (the palette's setting commands use it).</summary>
    private Task OpenSettingsAsync(string? category = null, string query = "")
    {
        Surface.CommitEdit();
        if (_settingsPage is null) BuildSettingsPage();
        if (category is not null) _settingsCategory = category;
        _settingsSearch.Text = query;
        _settingsPage!.Visibility = Visibility.Visible;
        ShowSettingsCategory();
        AnimateIn(_settingsPage, 6);
        Surface.Diagnostics.Log("Settings opened: " + _settingsCategory);
        return Task.CompletedTask;
    }

    private void CloseSettings()
    {
        if (_settingsPage is null) return;
        _settingsPage.Visibility = Visibility.Collapsed;
        Surface.Focus(FocusState.Programmatic);
    }

    private void BuildSettingsPage()
    {
        var page = new Grid { Background = B(WindowColor) };
        page.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });
        page.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(page, 1);
        Grid.SetRowSpan(page, 3);

        // Left: title, search, categories. Left is the free hand's side, like the page rail.
        var left = new StackPanel { Spacing = 2, Padding = new Thickness(16, 18, 12, 16) };
        left.Children.Add(new TextBlock { Text = "Settings", FontSize = 20, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = B(TextColor), Margin = new Thickness(4, 0, 0, 12) });
        _settingsSearch = new TextBox { PlaceholderText = "Search settings", FontSize = 13, Margin = new Thickness(0, 0, 0, 12) };
        _settingsSearch.TextChanged += (_, _) => ShowSettingsCategory();
        left.Children.Add(_settingsSearch);
        foreach (var category in SettingCategories)
        {
            if (category == TableCategory && !TableReady) continue;
            var b = new Button
            {
                Content = new TextBlock { Text = category, FontSize = 13 },
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(12, 8, 12, 9),
                MinHeight = _tablet ? 44 : 36,
                CornerRadius = new CornerRadius(4),
                BorderThickness = new Thickness(0),
            };
            Neutralize(b);
            string c = category;
            b.Click += (_, _) => { _settingsCategory = c; _settingsSearch.Text = ""; ShowSettingsCategory(); };
            _settingsTabs.Add((b, category));
            left.Children.Add(b);
        }
        page.Children.Add(new Border { Child = left, Background = B(BarColor), BorderBrush = B(LineColor), BorderThickness = new Thickness(0, 0, 1, 0) });

        // Right: the chosen category, and Done in the pen hand's corner.
        var right = new Grid();
        right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var done = PanelButton("Done (Esc)", CloseSettings);
        done.HorizontalAlignment = HorizontalAlignment.Right;
        done.Margin = new Thickness(0, 14, 18, 0);
        done.MinHeight = _tablet ? 44 : 32;
        right.Children.Add(done);
        _settingsBody = new StackPanel { Spacing = 10, MaxWidth = 620, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(32, 0, 32, 32) };
        var scroll = new ScrollViewer { Content = _settingsBody };
        Grid.SetRow(scroll, 1);
        right.Children.Add(scroll);
        Grid.SetColumn(right, 1);
        page.Children.Add(right);

        page.KeyDown += (_, e) =>
        {
            if (e.Key != Windows.System.VirtualKey.Escape) return;
            e.Handled = true;
            if (_settingsSearch.Text.Length > 0) _settingsSearch.Text = "";
            else CloseSettings();
        };
        page.Visibility = Visibility.Collapsed;
        _settingsPage = page;
        Root.Children.Add(page);
    }

    private void ShowSettingsCategory()
    {
        if (_settingsPage is null) return;
        string q = _settingsSearch.Text.Trim();
        bool searching = q.Length > 0;
        foreach (var (button, category) in _settingsTabs)
        {
            bool on = !searching && category == _settingsCategory;
            button.Background = B(on ? RaisedColor : C(0x00000000));
            if (button.Content is TextBlock t) t.Foreground = B(on ? OrangeColor : TextColor);
        }

        _settingsBody.Children.Clear();
        var rows = SettingRows();
        if (!searching)
        {
            _settingsBody.Children.Add(SettingsHeading(_settingsCategory, top: true));
            foreach (var row in rows.Where(r => r.Category == _settingsCategory)) _settingsBody.Children.Add(row.Build());
            return;
        }
        var hits = rows.Where(r => WordMatch.All(q, r.Label, r.Words, r.Category)).ToList();
        _settingsBody.Children.Add(SettingsHeading(hits.Count == 0 ? $"Nothing matches \"{q}\"" : $"{hits.Count} setting(s) match \"{q}\"", top: true));
        foreach (var group in hits.GroupBy(r => r.Category))
        {
            _settingsBody.Children.Add(SmallCaps(group.Key));
            foreach (var row in group) _settingsBody.Children.Add(row.Build());
        }
    }

    private static TextBlock SettingsHeading(string text, bool top = false) => new()
    {
        Text = text,
        FontSize = top ? 18 : 13,
        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
        Foreground = B(TextColor),
        Margin = new Thickness(0, top ? 18 : 12, 0, top ? 6 : 0),
    };

    private static TextBlock SettingsNote(string text) => new()
    {
        Text = text, FontSize = 12, Foreground = B(MutedColor), TextWrapping = TextWrapping.Wrap,
    };

    /// <summary>Saves a change at once and applies whatever it touches.</summary>
    private void ChangeSettings(Func<AppSettings, AppSettings> change)
    {
        var before = _settings;
        var after = change(before);
        if (after == before) return;
        SaveSettings(after);
        ApplyGestureSettings();
        if (after.UiEffects != _effectsOn) ApplyEffects(after.UiEffects);
    }

    private FrameworkElement SettingToggle(string label, string? note, bool on, Func<AppSettings, bool, AppSettings> set)
    {
        var t = new ToggleSwitch { Header = label, IsOn = on };
        t.Toggled += (_, _) => ChangeSettings(s => set(s, t.IsOn));
        return WithNote(t, note);
    }

    private FrameworkElement SettingNumber(string label, string? note, double value, double min, double max, double step, Func<AppSettings, int, AppSettings> set)
    {
        var box = new NumberBox
        {
            Header = label, Value = value, Minimum = min, Maximum = max, SmallChange = step, Width = 220,
            HorizontalAlignment = HorizontalAlignment.Left, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline,
        };
        box.ValueChanged += (_, e) =>
        {
            if (double.IsNaN(e.NewValue)) return;
            ChangeSettings(s => set(s, (int)Math.Clamp(e.NewValue, min, max)));
        };
        return WithNote(box, note);
    }

    private FrameworkElement SettingChoice<T>(string label, string? note, (string Name, T Value)[] items, T current, Func<AppSettings, T, AppSettings> set)
    {
        var box = new ComboBox { Header = label, MinWidth = 320 };
        foreach (var (name, _) in items) box.Items.Add(name);
        box.SelectedIndex = Math.Max(0, Array.FindIndex(items, i => EqualityComparer<T>.Default.Equals(i.Value, current)));
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedIndex >= 0) ChangeSettings(s => set(s, items[box.SelectedIndex].Value));
        };
        return WithNote(box, note);
    }

    private static FrameworkElement SettingButtons(string? note, params (string Label, Action Click)[] buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var (label, click) in buttons) row.Children.Add(PanelButton(label, click));
        return WithNote(row, note);
    }

    private static FrameworkElement WithNote(FrameworkElement control, string? note)
    {
        var panel = new StackPanel { Spacing = 4, Margin = new Thickness(0, 6, 0, 0) };
        panel.Children.Add(control);
        if (note is { Length: > 0 }) panel.Children.Add(SettingsNote(note));
        return panel;
    }

    private static readonly (string, PageLayout)[] LayoutChoices = [("Pages", PageLayout.Pages), ("Infinite canvas", PageLayout.Infinite)];
    private static readonly (string, PaperPattern)[] PatternChoices =
    [
        ("Engineering grid, 5 mm", PaperPattern.EngineeringGrid), ("Square grid, 5 mm", PaperPattern.Grid5mm),
        ("Square grid, 1/4 inch", PaperPattern.GridQuarterInch), ("Graph paper with axes", PaperPattern.GraphAxes),
        ("Lined, college rule", PaperPattern.Lined), ("Lined, wide rule", PaperPattern.LinedWide), ("Dots, 5 mm", PaperPattern.Dots),
        ("Isometric", PaperPattern.Isometric), ("Semi-log", PaperPattern.SemiLog), ("Log-log", PaperPattern.LogLog),
        ("Polar", PaperPattern.Polar), ("Blank", PaperPattern.Blank),
    ];
    private static readonly (string, PaperSize)[] SizeChoices = [("Letter (8.5 x 11 in)", PaperSize.Letter), ("A4", PaperSize.A4)];
    private static readonly (string, PageTemplate)[] TemplateChoices =
    [
        ("None", PageTemplate.None), ("Cornell notes", PageTemplate.Cornell), ("Problem set", PageTemplate.ProblemSet),
        ("Lab report", PageTemplate.LabReport), ("Lecture notes", PageTemplate.LectureNotes), ("Weekly planner", PageTemplate.WeeklyPlanner),
        ("Drawing frame", PageTemplate.DrawingFrame),
    ];
    private static readonly (string, CrosshairMode)[] CrosshairChoices =
    [
        ("Precision only: pen held still, MEAS on or a ruler out", CrosshairMode.PrecisionOnly),
        ("Always while the pen hovers (never mid-word)", CrosshairMode.Always),
        ("Off", CrosshairMode.Off),
    ];

    /// <summary>
    /// Every setting, in category order. Later parts add their rows here, so a new setting is searchable and
    /// lands in the right category by construction. Rows are rebuilt each time, so they show current values.
    /// </summary>
    private List<SettingRow> SettingRows()
    {
        var s = _settings;
        var rows = new List<SettingRow>
        {
            // ---------------------------------------------------------------- Pen and gestures
            new("Pen and gestures", "Hold time", "snap hold delay ms still shape", () => SettingNumber("Hold time (ms)",
                "How long the pen stays still before a rough shape snaps clean.", s.HoldMs, 250, 700, 50, (x, v) => x with { HoldMs = v })),
            new("Pen and gestures", "Crosshair", "cursor cross precision hover", () => SettingChoice("Crosshair", null, CrosshairChoices, s.Crosshair, (x, v) => x with { Crosshair = v })),
            new("Pen and gestures", "Scribble to erase", "scratch out scribble erase delete", () => SettingToggle("Scribble over ink to erase it", null, s.ScratchOut, (x, v) => x with { ScratchOut = v })),
            new("Pen and gestures", "Ask before erasing more than", "scratch out cap limit", () => SettingNumber("Ask before erasing more than (strokes)",
                null, s.ScratchOutCap, 1, 1000, 5, (x, v) => x with { ScratchOutCap = v })),
            new("Pen and gestures", "Loop to select", "lasso loop select circle", () => SettingToggle("Draw a loop around ink to offer selecting it", null, s.LoopSelect, (x, v) => x with { LoopSelect = v })),
            new("Pen and gestures", "Drag a number", "hold number slide change live answers what if", () => SettingToggle("Hold a number and slide to change it", "Works in calculations and formulas. Answers and plots below follow. Keyboard: N.", s.DragNumbers, (x, v) => x with { DragNumbers = v })),
            new("Pen and gestures", "Turn 3D pictures", "3d graph vectors solid surface spin rotate tap view", () => SettingToggle("Tap a 3D picture to turn it", "Graphs, vectors and solids. Tap outside it when you are done. Keyboard: 3.", s.TurnGraphs, (x, v) => x with { TurnGraphs = v })),
            new("Pen and gestures", "Guess first", "guess predict hide answers number drag", () => SettingToggle("Guess first: hide the new answers until you lift the pen", null, s.GuessFirst, (x, v) => x with { GuessFirst = v })),
            new("Pen and gestures", "Shape suggestions", "ring suggestion likely shapes hold", () => SettingToggle("Offer likely shapes when a hold finds none", null, s.SuggestionRing, (x, v) => x with { SuggestionRing = v })),
            new("Pen and gestures", "Firm press to snap", "firm press pressure snap calibrate hard", () => SettingButtons(
                s.FirmPress > 0
                    ? $"Pressing firmly snaps a shape at once, without waiting for the hold. Threshold: {s.FirmPress:0.00} of full pressure."
                    : "Off until calibrated. Press firmly three times and a firm press will snap a shape at once; holding still keeps working.",
                ("Calibrate...", () => { CloseSettings(); StartFirmCalibration(); }),
                ("Turn off", () => ChangeSettings(x => x with { FirmPress = 0 })))),
            new("Pen and gestures", "Light strokes become construction lines", "light construction faint guide pressure", () => SettingToggle(
                "Very light strokes that snap become construction lines", "Thin and dashed on the page, left out of exports unless you include them.",
                s.LightConstruction, (x, v) => x with { LightConstruction = v })),
            new("Pen and gestures", "Tilt to shade", "tilt shade shading hatch flat pencil", () => SettingToggle(
                "Tilt the pen flat to shade", "Shading inside a closed shape fills it with hatching.", s.TiltShading, (x, v) => x with { TiltShading = v })),
            new("Pen and gestures", "Hover snap preview", "hover preview snap point vertex midpoint centre", () => SettingToggle(
                "Show the snap point under the pen while hovering", null, s.HoverPreview, (x, v) => x with { HoverPreview = v })),
            new("Pen and gestures", "Don't snap handwriting", "writing guard handwriting pause snap", () => SettingToggle(
                "Don't snap while writing", "A pause in the middle of a word stays ink.", s.WritingGuard, (x, v) => x with { WritingGuard = v })),
            new("Pen and gestures", "Pen buttons", "barrel button eraser lasso wheel", () => SettingsNote(
                "Lower pen button: eraser, everywhere. Upper button held: lasso. Upper button tapped while hovering: shape properties when a shape is selected, convert when ink is selected, otherwise the tool wheel.")),

            // ---------------------------------------------------------------- Palm rejection
            new("Palm rejection", "Palm rejection", "palm touch hand reject", () => SettingsNote(
                "Touch is ignored while the pen is in range and for a moment after it leaves. A palm that nudged the page is moved back. The test report counts every ignored touch and why.")),
            new("Palm rejection", "Palm size", "palm size calibrate contact learn", () => SettingButtons(
                s.PalmSize > 0
                    ? $"Contacts wider than {s.PalmSize:0} px are treated as a palm (learned from your hand)."
                    : "Contacts wider than 70 px are treated as a palm. Calibrate to learn your own hand: one minute of writing as usual with your hand resting on the screen, plus a few finger taps with the pen away.",
                ("Calibrate (1 minute)...", () => { CloseSettings(); StartPalmCalibration(); }),
                ("Use 70 px", () => ChangeSettings(x => x with { PalmSize = 0 })))),
            new("Palm rejection", "Ignore touches near the writing hand", "right hand zone below right palm", () => SettingToggle(
                "Ignore touches that start below and right of the pen", "For 3 seconds after each stroke, where a right hand rests.", s.PalmZone, (x, v) => x with { PalmZone = v })),
            new("Palm rejection", "Touch off after the pen leaves", "grace delay after pen leaves range touch", () => SettingNumber(
                "Touch off after the pen leaves (ms)", "Longer stops a palm that lands as you lift; shorter lets fingers pan sooner.",
                s.PalmGraceMs, 200, 1500, 100, (x, v) => x with { PalmGraceMs = v })),

            // ---------------------------------------------------------------- Recognition
            new("Recognition", "Math model", "latex formula math recognition model pix2text compare mfr", () => SettingButtons(
                $"Handwritten math becomes LaTeX on this PC with {Squagle.Recognition.FormulaModel.Locate(s.FormulaModel, AppContext.BaseDirectory).Model.Title}. It keeps five guesses and takes the most likely one that renders cleanly; several lines are read one at a time. Nothing is sent anywhere. " +
                "Compare reads your recorded math samples with the other model (about 120 MB download) and keeps whichever is clearly better, deleting the other.",
                ("Compare formula models", () => { CloseSettings(); _ = CompareFormulaModelsAsync(); }))),
            new("Recognition", "Handwriting search", "handwriting search index find written words ink", () => SettingToggle(
                "Find handwriting in search", "Windows' English handwriting recogniser reads your pages in the background, one page every few seconds, and search finds those words (and likely misreadings of them). Nothing leaves this PC.",
                s.HandwritingSearch, (x, v) => x with { HandwritingSearch = v })),
            new("Recognition", "Remember my fixes", "formula fix correction remember learn latex", () => SettingButtons(null,
                ("Forget remembered fixes", ForgetFormulaFixes))),
            new("Recognition", "Remember fixes toggle", "formula fix correction remember learn latex", () => SettingToggle(
                "Remember fixes to recognised formulas", "When you correct the same misreading twice, it is fixed for you next time.",
                s.RememberFormulaFixes, (x, v) => x with { RememberFormulaFixes = v })),
            new("Recognition", "Record samples", "samples record test shapes handwriting accuracy", () => SettingButtons(
                "Draw what each card asks (shapes and a few cursive words) on a fresh page. Each stroke is saved with what Squagle recognised to Documents\\Squagle\\Test reports\\Samples, so future changes are scored on your own handwriting. Nothing leaves this PC.",
                ("Record shape samples", () => _ = StartSamplesAsync(Squagle.Diagnostics.SamplePrompts.Shapes())),
                ("Record math samples", () => _ = StartSamplesAsync(Squagle.Diagnostics.SamplePrompts.Math())),
                ("Record working samples", () => _ = StartSamplesAsync(Squagle.Diagnostics.SamplePrompts.Steps())),
                ("Open samples folder", () => OpenFolder(Squagle.Diagnostics.SampleFiles.DefaultFolder())))),

            // ---------------------------------------------------------------- Notebooks and paper
            new("Notebooks and paper", "Layout", "new page layout infinite canvas pages", () => SettingChoice("Layout for new notebooks and sections",
                null, LayoutChoices, s.NewPageLayout, (x, v) => x with { NewPageLayout = v })),
            new("Notebooks and paper", "Paper", "paper pattern grid lined dots isometric", () => SettingChoice("Paper", null, PatternChoices, s.NewPagePattern, (x, v) => x with { NewPagePattern = v })),
            new("Notebooks and paper", "Size", "paper size letter a4", () => SettingChoice("Size", null, SizeChoices, s.NewPageSize, (x, v) => x with { NewPageSize = v })),
            new("Notebooks and paper", "Page layout", "template cornell problem set lab report planner frame", () => SettingChoice("Page layout",
                "New pages made with Ctrl+T copy the page you're on instead.", TemplateChoices, s.NewPageTemplate, (x, v) => x with { NewPageTemplate = v })),

            // ---------------------------------------------------------------- Export
            new("Export", "Print colours", "white paper print colours export pdf png", () => SettingToggle("White paper (print colours)",
                "Light paper and dark ink, hues kept, for printing and handing in. The Export PDF dialog has the same switch.", s.ExportPrintColours, (x, v) => x with { ExportPrintColours = v })),
            new("Export", "Paper pattern", "grid pattern export pdf png", () => SettingToggle("Paper pattern", null, s.ExportPaperPattern, (x, v) => x with { ExportPaperPattern = v })),
            new("Export", "Construction lines", "construction helper guide lines export", () => SettingToggle("Include construction lines",
                "Construction lines are the faint dashed helpers a light stroke makes. They are left out of exports unless this is on.", s.ExportConstruction, (x, v) => x with { ExportConstruction = v })),
            new("Export", "Export now", "export pdf png", () => SettingButtons(null, ("Export page as PDF...", () => { CloseSettings(); _ = ExportPdfAsync(); }),
                ("Export sheet as PNG...", () => { CloseSettings(); _ = ExportPngAsync(); }))),
        };
        rows.AddRange(CheckRows(s));
        rows.AddRange(BackupRows(s));
        rows.AddRange(ClaudeRows(s));
        rows.AddRange(new SettingRow[]
        {
            // ---------------------------------------------------------------- Window
            new("Window", "Motion", "animation effects slide fade", () => SettingToggle("Motion: panels slide, shapes settle, answers count up", null, s.UiEffects, (x, v) => x with { UiEffects = v })),
            new("Window", "Quiet tick", "sound tick click snap answer audio", () => SettingToggle("Quiet tick when a shape snaps or a final answer appears", null, s.TickSound, (x, v) => x with { TickSound = v })),
            new("Window", "Test panel", "diagnostics test panel f12 report", () => SettingToggle("Show the test panel at start (F12)",
                "Test reports save themselves to Documents\\Squagle\\Test reports every 2 minutes and when Squagle closes.", s.TestPanelAtStart, (x, v) => x with { TestPanelAtStart = v })),

            // ---------------------------------------------------------------- Help and about
            new("Help and about", "Tour", "help tour tutorial gestures", () => SettingButtons(null, ("Show the tour", () => { CloseSettings(); ShowTour(); }))),
            new("Help and about", "About", "version about folder", () => SettingsNote(
                $"Squagle {AppVersion}. Notebooks: {_library?.Folder ?? NotebookPaths.DefaultFolder()}. Settings: {AppSettings.DefaultPath()}.")),
            new("Help and about", "Folders", "open folder reports crash", () => SettingButtons(null,
                ("Open test reports", () => OpenFolder(Squagle.Diagnostics.TestReports.DefaultFolder())),
                ("Open notebooks folder", () => OpenFolder(_library?.Folder ?? NotebookPaths.DefaultFolder())))),
        });
        rows.AddRange(TableRows(s));
        rows.AddRange(HelpRows());
        return rows;
    }

    private IEnumerable<SettingRow> BackupRows(AppSettings s)
    {
        const string Cat = "Backups and updates";
        var plan = BackupPlan;
        yield return new(Cat, "Backups", "backup daily weekly copy", () => SettingsNote(
            $"Every notebook is copied once a day and once a week to {plan.Folder}. Last run: {_lastBackup}."));
        yield return new(Cat, "Days to keep", "backup daily keep", () => SettingNumber("Days to keep", null, s.KeepDailyBackups, 1, 365, 1, (x, v) => x with { KeepDailyBackups = v }));
        yield return new(Cat, "Weeks to keep", "backup weekly keep", () => SettingNumber("Weeks to keep", null, s.KeepWeeklyBackups, 0, 520, 1, (x, v) => x with { KeepWeeklyBackups = v }));
        yield return new(Cat, "Backup folder", "backup folder location now", () => SettingButtons(null,
            ("Back up now", () => _ = RunBackupsAsync(force: true, quiet: false)),
            ("Open folder", () => OpenFolder(BackupPlan.Folder)),
            ("Choose folder...", async () =>
            {
                var picker = new Windows.Storage.Pickers.FolderPicker();
                picker.FileTypeFilter.Add("*");
                WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
                if (await picker.PickSingleFolderAsync() is { } f)
                {
                    ChangeSettings(x => x with { BackupFolder = f.Path });
                    ShowSettingsCategory();
                }
            })));
        yield return new(Cat, "Copy before updates", "restore update copy safety", () => UpdateCopyRow(plan));
#if !STORE
        yield return new(Cat, "Check for updates", "update automatic start", () => SettingToggle("Check for updates when Squagle starts",
            "Updates come from the repository's Releases. Installed copies (Setup.exe) update themselves; the zip build only tells you.", s.CheckForUpdates, (x, v) => x with { CheckForUpdates = v }));
        yield return new(Cat, "GitHub access token", "token private repository update github", () =>
        {
            var token = new PasswordBox
            {
                Header = "GitHub access token (only while the repository is private)", Width = 360, HorizontalAlignment = HorizontalAlignment.Left,
                PlaceholderText = s.UpdateToken is null ? "Paste a read-only token" : "Saved (paste a new one to replace it)",
            };
            var panel = new StackPanel { Spacing = 8 };
            panel.Children.Add(token);
            panel.Children.Add(SettingButtons("Stored encrypted for your Windows account.",
                ("Save token", () =>
                {
                    if (token.Password.Trim().Length == 0) return;
                    ChangeSettings(x => x with { UpdateToken = Protect(token.Password.Trim()) });
                    token.Password = "";
                    ShowNotice("Token saved");
                }),
                ("Check now", () => _ = CheckForUpdatesAsync(quiet: false))));
            return WithNote(panel, null);
        });
#endif
    }

    private FrameworkElement UpdateCopyRow(Backups plan)
    {
        var copies = plan.UpdateCopies();
        var panel = new StackPanel { Spacing = 6, Margin = new Thickness(0, 6, 0, 0) };
        panel.Children.Add(SettingsNote(copies.Count == 0
            ? "Before each update, Squagle copies all notebooks to Backups\\Before updates. No copy yet."
            : $"Copy before the latest update: {copies[0].Name}. Restoring replaces your notebooks with it when Squagle restarts; the current files are kept in Backups\\Replaced."));
        if (copies.Count == 0) return panel;
        var status = SettingsNote(plan.PendingRestore is { } p0 ? $"A restore from {System.IO.Path.GetFileName(p0)} runs at the next start." : "");
        bool armed = false;
        Button? restore = null;
        restore = PanelButton("Restore this copy...", () =>
        {
            if (!armed) { armed = true; restore!.Content = "Tap again to confirm"; return; }
            plan.ScheduleRestore(copies[0].Path);
            restore!.Content = "Restore scheduled";
            status.Text = $"Restores {copies[0].Name} when you restart Squagle.";
        });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(restore);
        buttons.Children.Add(PanelButton("Cancel restore", () => { plan.CancelRestore(); armed = false; restore!.Content = "Restore this copy..."; status.Text = "No restore scheduled."; }));
        buttons.Children.Add(PanelButton("Open folder", () => OpenFolder(plan.UpdatesFolder)));
        panel.Children.Add(buttons);
        panel.Children.Add(status);
        return panel;
    }
}
