using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Squagle.Controls;
using Squagle.Pages;
using Squagle.Precision;
using Squagle.Search;
using Windows.UI;

namespace Squagle;

/// <summary>
/// v0.14 CAD-style shell: the title-bar path, the command field and palette, the status bar with its precision
/// keys, raised surfaces, and the first-run tour. Every command has a pen route: the command field, the tool
/// wheel's centre, or a status bar key.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>Numbers: JetBrains Mono, bundled so digits align the same on every PC; falls back to Cascadia Mono.</summary>
    private static readonly FontFamily MonoFont = new("ms-appx:///Assets/Fonts/JetBrainsMono-Regular.ttf#JetBrains Mono, Cascadia Mono, Consolas");

    private static readonly Color InsetColor = C(0xFF0E0D0C);
    private static readonly Color GreenColor = C(0xFF3E9A57);

    /// <summary>
    /// A floating surface: Raised fill, 1 px hairline border, 6 px corners and a 1 px top highlight at 6% white,
    /// like a machined edge catching light. No blur, glow or gradient.
    /// </summary>
    private static Border RaisedPanel(UIElement child, Thickness padding, Visibility visibility = Visibility.Visible)
    {
        var inner = new Grid();
        inner.Children.Add(new Border { Child = child, Padding = padding });
        inner.Children.Add(new Rectangle
        {
            Height = 1, Fill = B(C(0x0FFFFFFF)), VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(5, 0, 5, 0), IsHitTestVisible = false,
        });
        return new Border
        {
            Child = inner,
            Background = B(RaisedColor),
            BorderBrush = B(LineColor),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Visibility = visibility,
        };
    }

    // ---------------------------------------------------------------- title bar path

    private TextBlock _pathLead = null!;
    private TextBlock _pagePathRun = null!;
    private Ellipse _syncDot = null!;

    private FrameworkElement BuildPathLabel()
    {
        _pathLead = new TextBlock { FontSize = 12, Foreground = B(MutedColor), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 420 };
        _pagePathRun = new TextBlock { FontSize = 12, Foreground = B(TextColor), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 360 };
        _syncDot = new Ellipse { Width = 6, Height = 6, Fill = B(GreenColor), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 1, 0, 0) };
        ToolTipService.SetToolTip(_syncDot, "Saved");
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 0, VerticalAlignment = VerticalAlignment.Center };
        panel.Children.Add(_pathLead);
        panel.Children.Add(_pagePathRun);
        panel.Children.Add(_syncDot);
        return panel;
    }

    private void SetPathText(string notebook, string section, string page)
    {
        var lead = string.Join(" / ", new[] { notebook, section }.Where(p => p.Length > 0));
        _pathLead.Text = lead.Length > 0 ? lead + " /" : "";
        _pathLead.Margin = new Thickness(0, 0, lead.Length > 0 ? 4 : 0, 0); // a space at the end of a text block isn't drawn
        _pagePathRun.Text = page;
    }

    /// <summary>Notebook / Section / Page for the open page; the last part is bright.</summary>
    private void UpdatePath(string? pageTitle = null)
    {
        if (_store is null || _page is null) return;
        string section = "";
        try
        {
            var id = _store.SectionOf(_page.Id);
            section = _store.Sections().FirstOrDefault(s => s.Id == id)?.Title ?? "";
        }
        catch (Exception ex) { Surface.Diagnostics.Log("Path: " + ex.Message); }
        SetPathText(_store.NotebookTitle, section, pageTitle ?? _page.Title);
    }

    private bool? _syncPending;

    /// <summary>Green when everything is on disk, yellow while a save is pending.</summary>
    private void UpdateSyncDot()
    {
        if (_syncDot is null) return;
        CheckSaveHealth();
        bool pending = _store is { Pending: > 0 };
        if (_saveFailing is not null) return; // red until something is saved again (MainWindow.SaveHealth.cs)
        if (pending == _syncPending) return;
        _syncPending = pending;
        _syncDot.Fill = B(pending ? YellowColor : GreenColor);
        ToolTipService.SetToolTip(_syncDot, pending ? "Saving" : "Saved");
    }

    // ---------------------------------------------------------------- command field

    private FrameworkElement BuildCommandField()
    {
        _commandLabel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        _commandLabel.Children.Add(new Viewbox { Width = 14, Height = 14, Child = Icon("search", MutedColor) });
        _commandLabel.Children.Add(new TextBlock { Text = "Search or run a command", Foreground = B(MutedColor), FontSize = 12, Width = 176, VerticalAlignment = VerticalAlignment.Center });
        _commandLabel.Children.Add(Keycap("Ctrl K"));
        _commandField = new Border
        {
            Width = 280,
            Height = 30,
            Padding = new Thickness(10, 0, 6, 0),
            CornerRadius = new CornerRadius(4),
            Background = B(InsetColor),
            BorderBrush = B(LineColor),
            BorderThickness = new Thickness(1),
            Child = _commandLabel,
        };
        ToolTipService.SetToolTip(_commandField, "Search or run a command (Ctrl K): tools, settings, symbols and pages");
        AutomationProperties.SetName(_commandField, "Search or run a command");
        _commandField.PointerEntered += (_, _) => _commandField.BorderBrush = B(C(0xFF3A3733));
        _commandField.PointerExited += (_, _) => _commandField.BorderBrush = B(LineColor);
        return _commandField;
    }

    /// <summary>A key cap: monospace text in a 1 px hairline box.</summary>
    private static Border Keycap(string keys) => new()
    {
        Child = new TextBlock { Text = keys, FontFamily = MonoFont, FontSize = 10.5, Foreground = B(MutedColor) },
        BorderBrush = B(LineColor),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(3),
        Padding = new Thickness(5, 1, 5, 2),
        VerticalAlignment = VerticalAlignment.Center,
    };

    // ---------------------------------------------------------------- command palette

    private sealed record Command(CommandGroup Group, string Name, string Keys, Action Run, string Words = "");

    private List<Command>? _commands;

    /// <summary>
    /// Everything the palette can run, in the five groups the ribbons and menus use: File, Insert, Draw, Precision
    /// and View. Each shows its shortcut, so the palette also teaches them.
    /// </summary>
    private List<Command> Commands() => _commands ??=
    [
        // File: bring things in, send them out, pages and notebooks.
        new(CommandGroup.File, "New page", "Ctrl T", () => _ = NewPageAsync(), "add sheet"),
        new(CommandGroup.File, "Rename page", "", () => _ = RenamePageAsync(_active), "title"),
        new(CommandGroup.File, "Close page tab", "Ctrl W", () => { if (_active is not null) _ = CloseTabAsync(_active); }),
        new(CommandGroup.File, "Import a PDF or slides", "", () => _ = ImportPdfFromPickerAsync(), "insert open"),
        new(CommandGroup.File, "Import a picture from a file", "", () => _ = InsertPictureFromFileAsync(), "image photo insert"),
        new(CommandGroup.File, "Paste", "Ctrl V", () => _ = Surface.PasteAsync(), "picture screenshot clipboard image"),
        new(CommandGroup.File, "Snip screen", "Win Shift S", () => _ = Windows.System.Launcher.LaunchUriAsync(new Uri("ms-screenclip:")), "screenshot capture picture"),
        new(CommandGroup.File, "Export page as PDF", "Ctrl P", () => _ = ExportPdfAsync(), "print save"),
        new(CommandGroup.File, "Export sheet as PNG", "", () => _ = ExportPngAsync(), "picture image save"),
        new(CommandGroup.File, "Save this notebook as a .squagle file", "", () => _ = ExportArchiveAsync(allNotebooks: false), "archive share"),
        new(CommandGroup.File, "Open a .squagle file", "", () => _ = ImportArchiveAsync(), "archive import"),
        new(CommandGroup.File, "Back up now", "", () => _ = RunBackupsAsync(force: true, quiet: false), "backup copy"),
        new(CommandGroup.File, "Undo", "Ctrl Z", () => Surface.Undo()),
        new(CommandGroup.File, "Redo", "Ctrl Y", () => Surface.Redo()),
        new(CommandGroup.File, "History: steps and page snapshots", "Ctrl Shift H", () => OpenHistory(), "undo back earlier versions restore"),
        // Insert: blocks that go on the page.
        new(CommandGroup.Insert, "Text", "T", () => SelectTool("text"), "type typing"),
        new(CommandGroup.Insert, "LaTeX formula", "M", () => SelectTool("latex"), "math equation"),
        new(CommandGroup.Insert, "Graph: plot y = f(x)", "", () => Surface.InsertPanelBlock(Ink.BlockKind.Plot), "plot function axes"),
        new(CommandGroup.Insert, "3D graph: surface z = f(x, y)", "", () => Surface.InsertPanelBlock(Ink.BlockKind.Graph3D), "plot function surface saddle spin"),
        new(CommandGroup.Insert, "3D vectors: forces, moments and their sum", "", Insert3DVectors, "force moment cross product resultant statics arrow"),
        new(CommandGroup.Insert, "3D solid: box, cylinder, cone, sphere or tube", "", Insert3DSolid, "volume surface area centroid shape pipe"),
        new(CommandGroup.Insert, "Turn a 3D picture", "3", Turn3DGraph, "graph vectors solid surface spin rotate view front top side"),
        new(CommandGroup.Insert, "Moving scene: beam on two supports", "", () => InsertScene(Calc.SceneKind.Beam), "statics load bend deflection live"),
        new(CommandGroup.Insert, "Moving scene: cantilever", "", () => InsertScene(Calc.SceneKind.Cantilever), "statics beam load bend deflection live"),
        new(CommandGroup.Insert, "Moving scene: mass on a spring", "", () => InsertScene(Calc.SceneKind.Spring), "physics period stretch live"),
        new(CommandGroup.Insert, "Calculation block", "", () => Surface.InsertPanelBlock(Ink.BlockKind.Calc), "calculator units"),
        new(CommandGroup.Insert, "Code block (Python, MATLAB, C)", "", () => Surface.InsertPanelBlock(Ink.BlockKind.Code), "python run"),
        new(CommandGroup.Insert, "Periodic table", "Ctrl E", TogglePeriodicTable, "chemistry elements molar mass atomic electron configuration electronegativity"),
        new(CommandGroup.Insert, "Shapes and engineering symbols", "", () => OpenShapeMenu(_commandField, null), "library beam support spring circuit statics physics"),
        // Draw: what the pen does.
        new(CommandGroup.Draw, "Pen 1", "P", () => SelectTool("pen-0"), "write ink"),
        new(CommandGroup.Draw, "Pen 2", "", () => SelectTool("pen-1"), "write ink"),
        new(CommandGroup.Draw, "Pen 3", "", () => SelectTool("pen-2"), "write ink"),
        new(CommandGroup.Draw, "Highlighter", "H", () => SelectTool("highlighter"), "marker"),
        new(CommandGroup.Draw, "Eraser", "E", () => SelectTool("eraser"), "rubber delete"),
        new(CommandGroup.Draw, "Lasso select", "V", () => SelectTool("lasso"), "selection"),
        // Precision: instruments and drawing aids.
        new(CommandGroup.Precision, "Ruler", "R", () => SetRuler(Surface.Ruler == RulerKind.Ruler ? RulerKind.None : RulerKind.Ruler), "instrument straight edge"),
        new(CommandGroup.Precision, "Protractor", "", () => SetRuler(Surface.Ruler == RulerKind.Protractor ? RulerKind.None : RulerKind.Protractor), "instrument angle"),
        new(CommandGroup.Precision, "Grid on or off", "G", () => _gridToggle.IsChecked = _gridToggle.IsChecked != true, "paper squares"),
        new(CommandGroup.Precision, "Snap to grid on or off", "S", () => _snapToggle.IsChecked = _snapToggle.IsChecked != true, "snapping"),
        new(CommandGroup.Precision, "Ortho: rotate in 15° steps", "F8", () => _orthoToggle.IsChecked = _orthoToggle.IsChecked != true, "angle rotation"),
        new(CommandGroup.Precision, "Measurements on or off", "D", () => _measureToggle.IsChecked = _measureToggle.IsChecked != true, "dimensions sizes length"),
        new(CommandGroup.Precision, "Change a number", "N", ChangeNumber, "drag slide live answers what if"),
        // View: where you are and how the window looks.
        new(CommandGroup.View, "Home", "Ctrl H", ToggleHome, "recent notebooks"),
        new(CommandGroup.View, "Library: notebooks, sections, pages", "Ctrl L", ToggleLibrary, "notebook section"),
        new(CommandGroup.View, "Reset view", "Ctrl 0", () => Surface.ResetView(), "zoom 100 fit"),
        new(CommandGroup.View, "Full screen", "F11", ToggleFullScreen),
        .. CheckCommands(),
        .. TableCommands(),
        new(CommandGroup.View, "Settings", "Ctrl ,", () => _ = OpenSettingsAsync(), "preferences options"),
        new(CommandGroup.View, "Test panel", "F12", () => _diagToggle.IsChecked = _diagToggle.IsChecked != true, "diagnostics report"),
        new(CommandGroup.View, "Send report", "", () => _ = SendReportAsync(), "problem bug crash help support"),
        new(CommandGroup.View, "Show the tour (Help)", "", () => ShowTour(), "help gestures tutorial"),
    ];

    /// <summary>Commands whose name, words, keys or group contain every typed word; names that start with the query come first.</summary>
    private List<Command> MatchCommands(string q, int max) =>
        Commands()
            .Where(c => WordMatch.All(q, c.Name, c.Words, c.Keys, c.Group.ToString()))
            .OrderBy(c => c.Name.StartsWith(q, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .Take(max)
            .ToList();

    private FrameworkElement CommandRow(Command c)
    {
        var grid = new Grid { ColumnSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(new TextBlock { Text = c.Name, FontSize = 13, Foreground = B(TextColor), VerticalAlignment = VerticalAlignment.Center });
        if (c.Keys.Length > 0)
        {
            var cap = Keycap(c.Keys);
            Grid.SetColumn(cap, 1);
            grid.Children.Add(cap);
        }
        var button = new Button
        {
            Content = grid,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(10, 7, 10, 8),
            MinHeight = _tablet ? 44 : 36,
            CornerRadius = new CornerRadius(4),
            BorderThickness = new Thickness(0),
        };
        Neutralize(button);
        button.Click += (_, _) => RunCommand(c);
        return button;
    }

    private void RunCommand(Command c)
    {
        _searchFlyout?.Hide();
        Surface.Diagnostics.Log("Command: " + c.Name);
        // Let the palette close first, so commands that open their own flyout can anchor.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => c.Run());
    }

    private static TextBlock SmallCaps(string text) => new()
    {
        Text = text.ToUpperInvariant(),
        FontSize = 10.5,
        CharacterSpacing = 60,
        Foreground = B(MutedColor),
        Margin = new Thickness(10, 8, 0, 4),
    };

    // ---------------------------------------------------------------- status bar

    private ToggleButton _orthoToggle = null!;
    private TextBlock _scaleText = null!, _readoutText = null!, _zoomPercent = null!, _xText = null!, _yText = null!;

    private static Border Well(string label, double width, out TextBlock value)
    {
        value = new TextBlock { FontFamily = MonoFont, FontSize = 11.5, Foreground = B(TextColor), VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right, HorizontalAlignment = HorizontalAlignment.Right };
        var row = new Grid { Width = width };
        row.Children.Add(new TextBlock { Text = label, FontSize = 9.5, Foreground = B(DisabledColor), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 0) });
        row.Children.Add(value);
        return new Border
        {
            Background = B(InsetColor),
            BorderBrush = B(LineColor),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(2),
            Padding = new Thickness(6, 1, 6, 1),
            Height = 20,
            Child = row,
        };
    }
    private readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromMilliseconds(80) };

    /// <summary>
    /// Bottom, 28 px, AutoCAD's convention for state. Left: scale and units. Centre: X and Y under the pen, and
    /// L and the angle while drawing. Right: GRID SNAP ORTHO MEAS as text keys, lit yellow when on, then zoom.
    /// </summary>
    private Border BuildStatusBar()
    {
        var grid = new Grid { Padding = new Thickness(10, 0, 4, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _scaleText = new TextBlock { FontFamily = MonoFont, FontSize = 11.5, Foreground = B(MutedColor), VerticalAlignment = VerticalAlignment.Center };
        ToolTipService.SetToolTip(_scaleText, "Page scale and units");
        grid.Children.Add(_scaleText);

        // v2: readouts sit in inset wells with small labels, like a digital caliper.
        var wells = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        wells.Children.Add(Well("X", 64, out _xText));
        wells.Children.Add(Well("Y", 64, out _yText));
        wells.Children.Add(Well("L", 150, out _readoutText));
        Grid.SetColumn(wells, 1);
        grid.Children.Add(wells);

        var keys = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 2 };
        keys.Children.Add(StatusKey("GRID", "Grid (G)", true, SetGrid, out _gridToggle));
        keys.Children.Add(StatusKey("SNAP", "Snap shapes to the grid (S)", true, on => Surface.SnapToGrid = on, out _snapToggle));
        keys.Children.Add(StatusKey("ORTHO", "Ortho: rotating a selection lands on 15° steps (F8)", false, on => Surface.Ortho = on, out _orthoToggle));
        keys.Children.Add(StatusKey("MEAS", "Measurements: sizes in grid squares while drawing shapes (D)", false, on => Surface.Measure = on, out _measureToggle));
        keys.Children.Add(new Border { Width = 1, Height = 14, Background = B(LineColor), Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
        _zoomPercent = new TextBlock { FontFamily = MonoFont, FontSize = 11.5, Foreground = B(MutedColor), VerticalAlignment = VerticalAlignment.Center, MinWidth = 44, TextAlignment = TextAlignment.Right };
        var zoom = ChromeButton(_zoomPercent);
        zoom.Padding = new Thickness(6, 0, 6, 0);
        zoom.Click += (_, _) => Surface.ResetView();
        ToolTipService.SetToolTip(zoom, "Zoom. Tap to reset the view (Ctrl 0)");
        keys.Children.Add(zoom);
        Grid.SetColumn(keys, 2);
        grid.Children.Add(keys);
        FitWells(grid, wells, keys);

        _statusTimer.Tick += (_, _) => RefreshStatus();
        _statusTimer.Start();
        return new Border
        {
            Height = 28,
            Background = B(BarColor),
            BorderBrush = B(LineColor),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Child = grid,
        };
    }

    private Border StatusKey(string text, string tip, bool initial, Action<bool> changed, out ToggleButton toggle)
    {
        var label = new TextBlock { Text = text, FontFamily = MonoFont, FontSize = 11, CharacterSpacing = 40, VerticalAlignment = VerticalAlignment.Center };
        var t = new ToggleButton
        {
            IsChecked = initial,
            Padding = new Thickness(7, 0, 7, 0),
            MinWidth = 0,
            Height = 20,
            CornerRadius = new CornerRadius(2),
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        // Lit keys: the checked state is a yellow fill (set once; a ResourceDictionary refuses to overwrite a key).
        Neutralize(t, checkedFill: YellowColor);
        // v2: a lit key is a yellow fill with black text and a dark LED dot, like a panel toggle.
        var led = new Microsoft.UI.Xaml.Shapes.Ellipse { Width = 5, Height = 5, VerticalAlignment = VerticalAlignment.Center };
        var face = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        face.Children.Add(led);
        face.Children.Add(label);
        t.Content = face;
        void Paint(bool on)
        {
            bool lit = on && t.IsEnabled;
            label.Foreground = B(!t.IsEnabled ? DisabledColor : lit ? OnAccentColor : MutedColor);
            led.Fill = B(lit ? OnAccentColor : C(0xFF3A3733));
        }
        Paint(initial);
        t.Checked += (_, _) => { Paint(true); changed(true); };
        t.Unchecked += (_, _) => { Paint(false); changed(false); };
        t.IsEnabledChanged += (_, _) => Paint(t.IsChecked == true);
        ToolTipService.SetToolTip(t, tip);
        AutomationProperties.SetName(t, tip);
        toggle = t;
        return new Border { Child = t };
    }

    private string _lastReadout = "", _lastScale = "", _lastZoom = "";

    private void RefreshStatus()
    {
        var pattern = Surface.Settings.Pattern;
        string scale = Measurement.HasSquares(pattern) ? "1 sq = 5 mm" : "1:1  mm";
        if (scale != _lastScale) _scaleText.Text = _lastScale = scale;

        string x = "", y = "", readout = "";
        if (Surface.PointerPage is { } p)
        {
            x = NumberFormat.Sig3(p.X / PageGeometry.DipsPerMm);
            y = NumberFormat.Sig3(p.Y / PageGeometry.DipsPerMm);
            readout = Surface.LiveShapeLabel ?? "";
        }
        if (x != _xText.Text) _xText.Text = x;
        if (y != _yText.Text) _yText.Text = y;
        if (readout != _lastReadout) _readoutText.Text = _lastReadout = readout;

        string zoom = (Surface.Zoom * 100).ToString("0", CultureInfo.InvariantCulture) + "%";
        if (zoom != _lastZoom) _zoomPercent.Text = _lastZoom = zoom;
        UpdateSyncDot();
    }

    // ---------------------------------------------------------------- first-run tour

    private const string TourVersion = "0.15";
    private Grid? _tour;
    private int _tourStep;

    private static readonly (string Title, string Body, VerticalAlignment Where)[] TourSteps =
    [
        ("Hold to snap", "Draw a rough shape and keep the pen still for a moment: it snaps clean. Keep holding and move to size it. Hold on empty paper for a ring of likely shapes. Normal writing is never changed.", VerticalAlignment.Center),
        ("Status bar keys", "GRID, SNAP, ORTHO and MEAS at the bottom edge light yellow when on: tap one with the pen. X and Y show where the pen is, and L with the angle shows while you draw.", VerticalAlignment.Bottom),
        ("Command palette", "Tap the search field at the top, press Ctrl K, or tap the centre of the tool wheel (upper pen button) to find any tool, setting or page by name.", VerticalAlignment.Top),
    ];

    /// <summary>After each major update: a 30-second overlay, skippable, replayable from the palette and Settings.</summary>
    private void MaybeShowTour()
    {
        var args = Environment.GetCommandLineArgs();
        if (args.Any(a => a.StartsWith("--sample-blocks", StringComparison.Ordinal) || a.StartsWith("--selftest", StringComparison.Ordinal) || a == "--export-pdf")) return;
        if (_settings.TourSeen == TourVersion) return;
        if (Environment.GetEnvironmentVariable("CI") == "true") return; // CI's smoke test and screenshots
        ShowTour();
    }

    private void ShowTour()
    {
        _tourStep = 0;
        if (_tour is null)
        {
            _tour = new Grid { Background = B(C(0x8C0B0A09)) };
            Stage.Children.Add(_tour);
        }
        _tour.Visibility = Visibility.Visible;
        RenderTourStep();
    }

    private void EndTour()
    {
        if (_tour is not null) _tour.Visibility = Visibility.Collapsed;
        if (_settings.TourSeen != TourVersion) SaveSettings(_settings with { TourSeen = TourVersion });
    }

    private void RenderTourStep()
    {
        if (_tour is null) return;
        _tour.Children.Clear();
        var (title, text, where) = TourSteps[_tourStep];
        var body = new StackPanel { Spacing = 8, Width = 340 };
        var head = new Grid();
        head.Children.Add(new TextBlock { Text = title, FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = B(TextColor) });
        head.Children.Add(new TextBlock
        {
            Text = $"{_tourStep + 1:00} / {TourSteps.Length:00}", FontFamily = MonoFont, FontSize = 11, Foreground = B(MutedColor),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
        });
        body.Children.Add(head);
        body.Children.Add(new TextBlock { Text = text, FontSize = 12, Foreground = B(C(0xFFC4C0B9)), TextWrapping = TextWrapping.Wrap, LineHeight = 18 });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 6, Margin = new Thickness(0, 4, 0, 0) };
        Button TourButton(string label, bool primary, Action click)
        {
            var b = new Button
            {
                Content = new TextBlock { Text = label, FontSize = 12, Foreground = B(primary ? OrangeColor : TextColor) },
                Padding = new Thickness(12, 6, 12, 7), MinHeight = _tablet ? 44 : 32, CornerRadius = new CornerRadius(4),
                BorderThickness = new Thickness(1), BorderBrush = B(primary ? OrangeColor : LineColor),
            };
            Neutralize(b);
            b.BorderBrush = B(primary ? OrangeColor : LineColor);
            b.Click += (_, _) => click();
            return b;
        }
        buttons.Children.Add(TourButton("Skip", false, EndTour));
        bool last = _tourStep == TourSteps.Length - 1;
        buttons.Children.Add(TourButton(last ? "Done" : "Next", true, () =>
        {
            if (last) { EndTour(); return; }
            _tourStep++;
            RenderTourStep();
        }));
        body.Children.Add(buttons);
        var card = RaisedPanel(body, new Thickness(16, 14, 16, 12));
        card.HorizontalAlignment = HorizontalAlignment.Center;
        card.VerticalAlignment = where;
        card.Margin = new Thickness(0, 24, 0, 24);
        _tour.Children.Add(card);
        AnimateIn(card, 6);
    }
}
