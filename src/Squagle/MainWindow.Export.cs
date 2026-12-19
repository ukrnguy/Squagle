using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Squagle.Export;
using Squagle.Ink;
using Squagle.Precision;
using Squagle.Pages;
using Squagle.Rendering;
using Squagle.Storage;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Squagle;

/// <summary>
/// M5: export (PDF with vector ink, PNG), .squagle archives, daily and weekly backups, the settings screen
/// and updates. Exports use print colours by default: light paper and dark ink, hues kept.
/// </summary>
public sealed partial class MainWindow
{
    private AppSettings _settings = new();
    private readonly DispatcherTimer _backupTimer = new() { Interval = TimeSpan.FromHours(1) };
    private string _lastBackup = "not yet";
    private bool _backupRunning;

    private static string AppVersion =>
        typeof(MainWindow).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "?";

    private Backups BackupPlan => new(_settings.BackupFolder ?? Backups.DefaultFolder(), _settings.KeepDailyBackups, _settings.KeepWeeklyBackups);

    /// <summary>Loads settings.json and applies what belongs to the window. Called once at start.</summary>
    private void InitSettings()
    {
        _settings = AppSettings.Load(AppSettings.DefaultPath());
        ApplyEffects(_settings.UiEffects);
        _diagToggle.IsChecked = _settings.TestPanelAtStart;
        ApplyGestureSettings();
        RefreshPens();
        _backupTimer.Tick += (_, _) => _ = RunBackupsAsync(force: false, quiet: true);
        _backupTimer.Start();
        // First backup a little after start, so it never slows opening the last page.
        var once = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        once.Tick += (_, _) =>
        {
            once.Stop();
            _ = RunBackupsAsync(force: false, quiet: true);
            // The update check waits too: it never competes with opening the page.
            if (_settings.CheckForUpdates) _ = CheckForUpdatesAsync(quiet: true);
        };
        once.Start();
        var args = Environment.GetCommandLineArgs();
        int at = Array.IndexOf(args, "--export-pdf");
        if (at >= 0 && at + 1 < args.Length)
        {
            var path = args[at + 1];
            var wait = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
            wait.Tick += (_, _) => { wait.Stop(); _ = ExportPdfForTestAsync(path); };
            wait.Start();
        }
    }

    private void SaveSettings(AppSettings settings)
    {
        _settings = settings;
        try { settings.Save(AppSettings.DefaultPath()); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowNotice("Couldn't save settings: " + ex.Message);
        }
    }

    // ---------------------------------------------------------------- the export button

    private Border BuildExportButton()
    {
        var menu = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
        AddMenu(menu, "Export page as PDF... (Ctrl+P)", () => _ = ExportPdfAsync());
        AddMenu(menu, "Export this sheet as PNG...", () => _ = ExportPngAsync());
        menu.Items.Add(new MenuFlyoutSeparator());
        AddMenu(menu, "Save this notebook as a .squagle file...", () => _ = ExportArchiveAsync(allNotebooks: false));
        AddMenu(menu, "Save all notebooks as a .squagle file...", () => _ = ExportArchiveAsync(allNotebooks: true));
        AddMenu(menu, "Open a .squagle file...", () => _ = ImportArchiveAsync());
        menu.Items.Add(new MenuFlyoutSeparator());
        AddMenu(menu, "Back up now", () => _ = RunBackupsAsync(force: true, quiet: false));
        AddMenu(menu, "Open the backups folder", () => OpenFolder(BackupPlan.Folder));
        menu.Items.Add(new MenuFlyoutSeparator());
        AddMenu(menu, "Settings (Ctrl+,)", () => _ = OpenSettingsAsync());

        var button = ChromeButton(Icon("export", TextColor));
        button.Flyout = menu;
        return Ring(button, "Export, backups and settings");
    }

    private static void OpenFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            App.LogCrash("open folder", ex);
        }
    }

    private async Task<StorageFile?> PickSaveFileAsync(string suggestedName, string label, string extension)
    {
        var picker = new Windows.Storage.Pickers.FileSavePicker
        {
            SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary,
            SuggestedFileName = SafeFileName(suggestedName),
        };
        picker.FileTypeChoices.Add(label, new List<string> { extension });
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        return await picker.PickSaveFileAsync();
    }

    private static string SafeFileName(string name)
    {
        var bad = System.IO.Path.GetInvalidFileNameChars().Concat("<>:\"/\\|?*").ToHashSet();
        string s = new string(name.Select(c => c < ' ' || bad.Contains(c) ? '-' : c).ToArray()).Trim().TrimEnd('.');
        return s.Length > 0 ? s : "Squagle page";
    }

    // ---------------------------------------------------------------- PDF and PNG

    /// <summary>
    /// What one exported sheet covers. Pages: every sheet. Infinite canvas: each imported PDF page (so an
    /// annotated PDF comes back out page for page), or else everything on the canvas as one sheet.
    /// </summary>
    private List<RectF> ExportAreas()
    {
        var s = Surface.Settings;
        if (s.Layout == PageLayout.Pages)
            return Enumerable.Range(0, Math.Max(1, Surface.PageCount)).Select(i => PageGeometry.PageRect(s.Size, i)).ToList();
        var pdfPages = Surface.Document.Strokes.Where(x => x.Block is PdfPageContent).Select(x => x.Bounds).OrderBy(r => r.Y).ThenBy(r => r.X).ToList();
        if (pdfPages.Count > 0) return pdfPages;
        var all = RectF.Empty;
        foreach (var x in Surface.Document.Strokes) all = all.Union(x.Bounds);
        if (all.IsEmpty) return new() { PageGeometry.PageRect(s.Size, 0) };
        return new() { all.Inflate(48) };
    }

    /// <summary>The sheet in the middle of the view (pages), the PDF page in view, or the whole canvas.</summary>
    private RectF CurrentArea()
    {
        var areas = ExportAreas();
        if (areas.Count == 1) return areas[0];
        var centre = Surface.View.ToWorld(new Vector2((float)Surface.ActualWidth / 2, (float)Surface.ActualHeight / 2));
        return areas.OrderBy(a => a.Contains(centre) ? 0 : 1)
            .ThenBy(a => Vector2.DistanceSquared(centre, new Vector2(a.X + a.Width / 2, a.Y + a.Height / 2))).First();
    }

    /// <summary>
    /// Paper, pattern and blocks for one sheet, at <paramref name="scale"/> pixels per DIP. With print colours
    /// the paper, pattern, text and formulas are flipped light-for-dark (hues kept); pictures and PDF pages
    /// are drawn as they are. Ink is drawn too when <paramref name="withInk"/> (PNG); the PDF adds it as vectors.
    /// </summary>
    private async Task<CanvasRenderTarget> RenderSheetAsync(RectF area, float scale, bool print, bool pattern, bool withInk)
    {
        var device = CanvasDevice.GetSharedDevice();
        var strokes = Surface.Document.Strokes.Where(x => x.Bounds.Intersects(area)).ToList();
        var pictures = new Dictionary<Stroke, CanvasBitmap>();
        foreach (var x in strokes)
            if (await BlockRenderer.LoadForExportAsync(device, x.Block) is { } bitmap) pictures[x] = bitmap;

        var toArea = Matrix3x2.CreateTranslation(-area.X, -area.Y);
        using var paper = new CanvasCommandList(device);
        using (var ds = paper.CreateDrawingSession())
        {
            ds.Transform = toArea;
            ds.FillRectangle(area.X, area.Y, area.Width, area.Height, PaperRenderer.Paper);
            PaperRenderer.Draw(ds, Surface.Settings, Surface.PageCount, area, scale, pattern);
            foreach (var x in strokes)
                if (x.Block is TextContent or MathContent or CalcContent or PlotContent or CodeContent or SymbolContent) BlockRenderer.Draw(ds, x);
        }

        var target = new CanvasRenderTarget(device, area.Width, area.Height, 96 * scale);
        using (var ds = target.CreateDrawingSession())
        {
            if (print) ds.DrawImage(new ColorMatrixEffect { Source = paper, ColorMatrix = PrintMatrix() });
            else ds.DrawImage(paper);
            ds.Transform = toArea;
            foreach (var (x, bitmap) in pictures)
            {
                var old = ds.Transform;
                ds.Transform = x.BlockToWorld * old;
                ds.DrawImage(bitmap, new Windows.Foundation.Rect(0, 0, x.Block!.Width, x.Block.Height), bitmap.Bounds, 1, CanvasImageInterpolation.HighQualityCubic);
                ds.Transform = old;
            }
            if (withInk)
            {
                foreach (var x in strokes.Where(x => !x.IsBlock))
                {
                    var colour = (print ? InkExport.PrintColour(x.Color) : x.Color).ToColor();
                    if (ShapeGeometry.Of(x) is { } shape)
                    {
                        if (x.IsHighlighter)
                            using (ds.CreateLayer(InkRenderer.HighlighterOpacity))
                                InkRenderer.DrawShape(ds, shape, colour, x.Width, x.Smart?.Style);
                        else
                            InkRenderer.DrawShape(ds, shape, colour, x.Width, x.Smart?.Style);
                    }
                    else if (x.IsHighlighter)
                        using (ds.CreateLayer(InkRenderer.HighlighterOpacity))
                            InkRenderer.DrawPoints(ds, x.Points, colour, x.Width, true, null);
                    else
                        InkRenderer.DrawPoints(ds, x.Points, colour, x.Width, x.IsShape, null);
                }
            }
        }
        foreach (var x in pictures.Keys.Where(x => x.Block is PdfPageContent)) pictures[x].Dispose();
        return target;
    }

    /// <summary>Invert, then rotate hues 180°: the same as <see cref="InkExport.PrintColour"/>, as a colour matrix.</summary>
    private static Matrix5x4 PrintMatrix()
    {
        var h = InkExport.HueRotate180; // out = 1 - H * in
        return new Matrix5x4
        {
            M11 = -h[0], M21 = -h[1], M31 = -h[2],
            M12 = -h[3], M22 = -h[4], M32 = -h[5],
            M13 = -h[6], M23 = -h[7], M33 = -h[8],
            M44 = 1,
            M51 = 1, M52 = 1, M53 = 1,
        };
    }

    private async Task ExportPdfAsync()
    {
        if (_page is null) return;
        Surface.CommitEdit();
        try
        {
            if (!await PreviewExportAsync()) return;
            var file = await PickSaveFileAsync(_page.Title, "PDF", ".pdf");
            if (file is null) return;
            var (bytes, sheets) = await BuildPdfAsync();
            await FileIO.WriteBytesAsync(file, bytes);
            ShowNotice($"Saved {file.Name}: {sheets} page(s)");
        }
        catch (Exception ex)
        {
            App.LogCrash("export pdf", ex);
            ShowNotice("Export failed: " + ex.Message);
        }
    }

    /// <summary>
    /// Before a PDF is saved: the sheet in view as it will print, with white paper and paper pattern switches that
    /// redraw it at once (and are remembered). Returns true to go on and pick a file.
    /// </summary>
    private async Task<bool> PreviewExportAsync()
    {
        var areas = ExportAreas();
        var area = CurrentArea();
        int index = Math.Max(0, areas.FindIndex(a => a.Equals(area)));
        var image = new Image { Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform, MaxHeight = 460, MaxWidth = 520 };
        var frame = new Border
        {
            Child = image, BorderBrush = B(LineColor), BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center, MinHeight = 120,
        };
        var info = new TextBlock { FontSize = 12, Foreground = B(MutedColor), HorizontalAlignment = HorizontalAlignment.Center };
        var white = new ToggleSwitch { Header = "White paper (print colours)", IsOn = _settings.ExportPrintColours };
        var pattern = new ToggleSwitch { Header = "Paper pattern", IsOn = _settings.ExportPaperPattern };
        var switches = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 24, HorizontalAlignment = HorizontalAlignment.Center };
        switches.Children.Add(white);
        switches.Children.Add(pattern);
        var prev = new Button { Content = "‹ Sheet", IsEnabled = areas.Count > 1 };
        var next = new Button { Content = "Sheet ›", IsEnabled = areas.Count > 1 };
        var nav = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center };
        nav.Children.Add(prev);
        nav.Children.Add(info);
        nav.Children.Add(next);
        info.VerticalAlignment = VerticalAlignment.Center;
        var panel = new StackPanel { Spacing = 10, MinWidth = 420 };
        panel.Children.Add(frame);
        panel.Children.Add(nav);
        panel.Children.Add(switches);

        int version = 0;
        async Task Redraw()
        {
            int mine = ++version;
            var a = areas[index];
            info.Text = $"Sheet {index + 1} of {areas.Count}";
            try
            {
                float scale = MathF.Min(1f, 900f / MathF.Max(a.Width, a.Height));
                using var sheet = await RenderSheetAsync(a, scale, white.IsOn, pattern.IsOn, withInk: true);
                if (mine != version) return;
                var px = sheet.SizeInPixels;
                var source = new Microsoft.Graphics.Canvas.UI.Xaml.CanvasImageSource(CanvasDevice.GetSharedDevice(), (float)px.Width, (float)px.Height, 96);
                using (var ds = source.CreateDrawingSession(Microsoft.UI.Colors.Transparent)) ds.DrawImage(sheet);
                image.Source = source;
            }
            catch (Exception ex)
            {
                App.LogCrash("export preview", ex);
                info.Text = "Preview failed; the export still works";
            }
        }
        white.Toggled += (_, _) => _ = Redraw();
        pattern.Toggled += (_, _) => _ = Redraw();
        prev.Click += (_, _) => { index = (index + areas.Count - 1) % areas.Count; _ = Redraw(); };
        next.Click += (_, _) => { index = (index + 1) % areas.Count; _ = Redraw(); };
        await Redraw();

        var dialog = new ContentDialog
        {
            Title = "Export PDF",
            Content = panel,
            PrimaryButtonText = "Save PDF...",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = Root.XamlRoot,
            RequestedTheme = ElementTheme.Dark,
        };
        ContentDialogResult result;
        try { result = await dialog.ShowAsync(); }
        catch (Exception) { return true; } // another dialog is open: export without the preview
        if (white.IsOn != _settings.ExportPrintColours || pattern.IsOn != _settings.ExportPaperPattern)
            SaveSettings(_settings with { ExportPrintColours = white.IsOn, ExportPaperPattern = pattern.IsOn });
        return result == ContentDialogResult.Primary;
    }

    /// <summary>The page as a PDF: each sheet's paper and blocks as a picture, the ink on top as vectors.</summary>
    private async Task<(byte[] Bytes, int Sheets)> BuildPdfAsync()
    {
        var sw = Stopwatch.StartNew();
        bool print = _settings.ExportPrintColours;
        var pdf = new PdfWriter();
        var areas = ExportAreas();
        int inked = 0;
        foreach (var area in areas)
        {
            // Twice the screen's detail for paper and blocks, less for very large canvases (16 M pixels at most).
            float scale = MathF.Min(2f, MathF.Sqrt(16_000_000f / MathF.Max(1, area.Width * area.Height)));
            using var sheet = await RenderSheetAsync(area, scale, print, _settings.ExportPaperPattern, withInk: false);
            var page = pdf.AddPage(area.Width, area.Height);
            var px = sheet.SizeInPixels;
            page.Image(PdfImage.FromBgra(sheet.GetPixelBytes(), (int)px.Width, (int)px.Height), 0, 0, area.Width, area.Height);
            inked += InkExport.WriteInk(page, Surface.Document.Strokes, area, print ? InkExport.PrintColour : null);
        }
        var bytes = await Task.Run(pdf.ToBytes);
        Surface.Diagnostics.Log($"PDF export: {areas.Count} sheet(s), {inked} stroke(s), {bytes.Length / 1024} KB in {sw.ElapsedMilliseconds} ms");
        return (bytes, areas.Count);
    }

    /// <summary>CI: <c>--export-pdf path</c> writes the page as a PDF without asking, to prove export works.</summary>
    private async Task ExportPdfForTestAsync(string path)
    {
        try
        {
            var (bytes, sheets) = await BuildPdfAsync();
            await File.WriteAllBytesAsync(path, bytes);
        }
        catch (Exception ex)
        {
            App.LogCrash("export pdf (test)", ex);
        }
    }

    private async Task ExportPngAsync()
    {
        if (_page is null) return;
        Surface.CommitEdit();
        try
        {
            var area = CurrentArea();
            var file = await PickSaveFileAsync(_page.Title, "PNG picture", ".png");
            if (file is null) return;
            float scale = MathF.Min(2f, MathF.Sqrt(16_000_000f / MathF.Max(1, area.Width * area.Height)));
            using var sheet = await RenderSheetAsync(area, scale, _settings.ExportPrintColours, _settings.ExportPaperPattern, withInk: true);
            using (var stream = await file.OpenAsync(FileAccessMode.ReadWrite))
            {
                stream.Size = 0;
                await sheet.SaveAsync(stream, CanvasBitmapFileFormat.Png);
            }
            ShowNotice($"Saved {file.Name}");
        }
        catch (Exception ex)
        {
            App.LogCrash("export png", ex);
            ShowNotice("Export failed: " + ex.Message);
        }
    }

    // ---------------------------------------------------------------- archives

    private async Task ExportArchiveAsync(bool allNotebooks)
    {
        if (_library is null || _store is null) return;
        Surface.CommitEdit();
        var notebooks = allNotebooks ? _library.Notebooks() : new List<NotebookStore> { _store };
        string name = allNotebooks ? $"Squagle notebooks {DateTime.Now:yyyy-MM-dd}" : _store.NotebookTitle;
        try
        {
            var file = await PickSaveFileAsync(name, "Squagle notebooks", Archive.Extension);
            if (file is null) return;
            string path = file.Path;
            await Task.Run(() => Archive.Export(notebooks, path, AppVersion));
            ShowNotice($"Saved {file.Name} ({notebooks.Count} notebook{(notebooks.Count == 1 ? "" : "s")})");
        }
        catch (Exception ex)
        {
            App.LogCrash("export archive", ex);
            ShowNotice("Couldn't save the archive: " + ex.Message);
        }
    }

    private async Task ImportArchiveAsync()
    {
        if (_library is null) return;
        try
        {
            var picker = new Windows.Storage.Pickers.FileOpenPicker { SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary };
            picker.FileTypeFilter.Add(Archive.Extension);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            if (await picker.PickSingleFileAsync() is not { } file) return;
            string path = file.Path, folder = _library.Folder;
            var added = await Task.Run(() => Archive.Import(path, folder));
            ShowNotice(added.Count == 0 ? "That file has no notebooks." : $"Added {added.Count} notebook(s) to the library");
            if (added.Count > 0 && _library.Open(added[0]) is { } nb)
                await ShowPageAsync(nb, nb.OpenLastPage().Id, newTab: true);
            if (_libraryPanel?.Visibility != Visibility.Visible) ToggleLibrary(); else RebuildLibrary();
        }
        catch (Exception ex)
        {
            App.LogCrash("import archive", ex);
            ShowNotice("Couldn't open that file: " + ex.Message);
        }
    }

    // ---------------------------------------------------------------- backups

    private async Task RunBackupsAsync(bool force, bool quiet)
    {
        if (_library is null || _backupRunning) return;
        _backupRunning = true;
        try
        {
            var notebooks = _library.Notebooks();
            var plan = BackupPlan;
            var now = DateTime.Now;
            var sw = Stopwatch.StartNew();
            var written = await Task.Run(() => plan.Run(notebooks, now, force));
            _lastBackup = $"{now:HH:mm}, {written.Count} file(s) in {sw.ElapsedMilliseconds} ms";
            if (written.Count > 0) Surface.Diagnostics.Log($"Backup: {_lastBackup} to {plan.Folder}");
            if (!quiet) ShowNotice($"Backed up {notebooks.Count} notebook(s)");
        }
        catch (Exception ex)
        {
            App.LogCrash("backup", ex);
            Surface.Diagnostics.Log("Backup failed: " + ex.Message);
            if (!quiet) ShowNotice("Backup failed: " + ex.Message);
        }
        finally
        {
            _backupRunning = false;
        }
    }

    // ---------------------------------------------------------------- settings screen

    private async Task OpenSettingsAsync()
    {
        ContentDialog? dialogRef = null;
        var s = _settings;
        var panel = new StackPanel { Spacing = 10, Width = 440 };
        TextBlock Heading(string text) => new()
        {
            Text = text, FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = B(TextColor), Margin = new Thickness(0, 10, 0, 0),
        };
        TextBlock Note(string text) => new() { Text = text, FontSize = 12, Foreground = B(MutedColor), TextWrapping = TextWrapping.Wrap };
        ComboBox Combo<T>(string header, (string Name, T Value)[] items, T current) where T : struct, Enum
        {
            var box = new ComboBox { Header = header, HorizontalAlignment = HorizontalAlignment.Stretch };
            foreach (var (name, _) in items) box.Items.Add(name);
            box.SelectedIndex = Math.Max(0, Array.FindIndex(items, i => i.Value.Equals(current)));
            return box;
        }
        CheckBox Check(string text, bool on) => new() { Content = text, IsChecked = on };

        panel.Children.Add(Heading("New notebooks and sections"));
        var layouts = new[] { ("Pages", PageLayout.Pages), ("Infinite canvas", PageLayout.Infinite) };
        var patterns = new[]
        {
            ("Engineering grid, 5 mm", PaperPattern.EngineeringGrid), ("Square grid, 5 mm", PaperPattern.Grid5mm),
            ("Square grid, 1/4 inch", PaperPattern.GridQuarterInch), ("Graph paper with axes", PaperPattern.GraphAxes),
            ("Lined, college rule", PaperPattern.Lined), ("Lined, wide rule", PaperPattern.LinedWide), ("Dots, 5 mm", PaperPattern.Dots),
            ("Isometric", PaperPattern.Isometric), ("Semi-log", PaperPattern.SemiLog), ("Log-log", PaperPattern.LogLog),
            ("Polar", PaperPattern.Polar), ("Blank", PaperPattern.Blank),
        };
        var sizes = new[] { ("Letter (8.5 x 11 in)", PaperSize.Letter), ("A4", PaperSize.A4) };
        var templates = new[]
        {
            ("None", PageTemplate.None), ("Cornell notes", PageTemplate.Cornell), ("Problem set", PageTemplate.ProblemSet),
            ("Lab report", PageTemplate.LabReport), ("Lecture notes", PageTemplate.LectureNotes), ("Weekly planner", PageTemplate.WeeklyPlanner),
            ("Drawing frame", PageTemplate.DrawingFrame),
        };
        var layoutBox = Combo("Layout", layouts, s.NewPageLayout);
        var patternBox = Combo("Paper", patterns, s.NewPagePattern);
        var sizeBox = Combo("Size", sizes, s.NewPageSize);
        var templateBox = Combo("Page layout", templates, s.NewPageTemplate);
        foreach (var c in new[] { layoutBox, patternBox, sizeBox, templateBox }) panel.Children.Add(c);
        panel.Children.Add(Note("New pages made with Ctrl+T copy the page you're on instead."));

        panel.Children.Add(Heading("Export"));
        var printBox = Check("Print colours: light paper, dark ink (for printing and handing in)", s.ExportPrintColours);
        var patternExport = Check("Include the paper pattern", s.ExportPaperPattern);
        panel.Children.Add(printBox);
        panel.Children.Add(patternExport);

        panel.Children.Add(Heading("Backups"));
        var plan = BackupPlan;
        panel.Children.Add(Note($"Every notebook is copied once a day and once a week to {plan.Folder}. Last run: {_lastBackup}."));
        var daily = new NumberBox { Header = "Days to keep", Value = s.KeepDailyBackups, Minimum = 1, Maximum = 365, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline };
        var weekly = new NumberBox { Header = "Weeks to keep", Value = s.KeepWeeklyBackups, Minimum = 0, Maximum = 520, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline };
        var keep = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        keep.Children.Add(daily);
        keep.Children.Add(weekly);
        panel.Children.Add(keep);
        string? backupFolder = s.BackupFolder;
        var backupButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        backupButtons.Children.Add(PanelButton("Back up now", () => _ = RunBackupsAsync(force: true, quiet: false)));
        backupButtons.Children.Add(PanelButton("Open folder", () => OpenFolder(plan.Folder)));
        backupButtons.Children.Add(PanelButton("Choose folder...", async () =>
        {
            var picker = new Windows.Storage.Pickers.FolderPicker();
            picker.FileTypeFilter.Add("*");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            if (await picker.PickSingleFolderAsync() is { } f) backupFolder = f.Path;
        }));
        panel.Children.Add(backupButtons);

        // File safety (v0.14): the copy made before each update, with a restore that runs at the next start.
        var copies = plan.UpdateCopies();
        panel.Children.Add(Note(copies.Count == 0
            ? "Before each update, Squagle copies all notebooks to Backups\\Before updates. No copy yet."
            : $"Copy before the latest update: {copies[0].Name}. Restoring replaces your notebooks with it when Squagle restarts; the current files are kept in Backups\\Replaced."));
        if (copies.Count > 0)
        {
            var restoreButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var status = Note(plan.PendingRestore is { } p0 ? $"A restore from {System.IO.Path.GetFileName(p0)} runs at the next start." : "");
            bool armed = false;
            Button? restore = null;
            restore = PanelButton("Restore this copy...", () =>
            {
                if (!armed) { armed = true; restore!.Content = "Tap again to confirm"; return; }
                plan.ScheduleRestore(copies[0].Path);
                restore!.Content = "Restore scheduled";
                status.Text = $"Restores {copies[0].Name} when you restart Squagle.";
            });
            restoreButtons.Children.Add(restore);
            restoreButtons.Children.Add(PanelButton("Cancel restore", () => { plan.CancelRestore(); armed = false; restore!.Content = "Restore this copy..."; status.Text = "No restore scheduled."; }));
            restoreButtons.Children.Add(PanelButton("Open folder", () => OpenFolder(plan.UpdatesFolder)));
            panel.Children.Add(restoreButtons);
            panel.Children.Add(status);
        }
        panel.Children.Add(Note("To restore: open the backups folder, pick a day, and use File Explorer to copy the notebook into the Notebooks folder while Squagle is closed."));

        panel.Children.Add(Heading("Updates"));
        var updatesBox = Check("Check for updates when Squagle starts", s.CheckForUpdates);
        panel.Children.Add(updatesBox);
        var token = new PasswordBox
        {
            Header = "GitHub access token (only while the repository is private)",
            PlaceholderText = s.UpdateToken is null ? "Paste a read-only token" : "Saved (paste a new one to replace it)",
        };
        panel.Children.Add(token);
        panel.Children.Add(Note("Updates come from the repository's Releases. Installed copies (Setup.exe) update themselves; the zip build only tells you."));
        var updateButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        updateButtons.Children.Add(PanelButton("Check now", () => _ = CheckForUpdatesAsync(quiet: false)));
        panel.Children.Add(updateButtons);

        panel.Children.Add(Heading("Pen gestures"));
        var holdBox = new NumberBox { Header = "Hold time (ms)", Value = s.HoldMs, Minimum = 250, Maximum = 700, SmallChange = 50, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline };
        var scratchBox = Check("Scribble over ink to erase it", s.ScratchOut);
        var capBox = new NumberBox { Header = "Ask before erasing more than (strokes)", Value = s.ScratchOutCap, Minimum = 1, Maximum = 1000, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline };
        var loopBox = Check("Draw a loop around ink to offer selecting it", s.LoopSelect);
        var ringBox = Check("Offer likely shapes when a hold finds none", s.SuggestionRing);
        panel.Children.Add(holdBox);
        panel.Children.Add(scratchBox);
        panel.Children.Add(capBox);
        panel.Children.Add(loopBox);
        panel.Children.Add(ringBox);
        var crossModes = new (string, CrosshairMode)[]
        {
            ("Precision only: when the pen is held still, MEAS is on or a ruler is out", CrosshairMode.PrecisionOnly),
            ("Always while the pen hovers (never mid-word)", CrosshairMode.Always),
            ("Off", CrosshairMode.Off),
        };
        var crossBox = Combo("Crosshair", crossModes, s.Crosshair);
        panel.Children.Add(crossBox);

        panel.Children.Add(Heading("Window"));
        var effectsBox = Check("Motion: panels slide and chips fade", s.UiEffects);
        var testBox = Check("Show the test panel at start (F12)", s.TestPanelAtStart);
        panel.Children.Add(effectsBox);
        panel.Children.Add(testBox);
        panel.Children.Add(Note("Test reports save themselves to Documents\\Squagle\\Test reports every 2 minutes and when Squagle closes. Nothing to copy or paste."));

        panel.Children.Add(Heading("Help"));
        panel.Children.Add(PanelButton("Show the tour", () => { dialogRef?.Hide(); ShowTour(); }));

        panel.Children.Add(Heading("About"));
        panel.Children.Add(Note($"Squagle {AppVersion}. Notebooks: {_library?.Folder ?? NotebookPaths.DefaultFolder()}. Settings: {AppSettings.DefaultPath()}."));

        var dialog = new ContentDialog
        {
            Title = "Settings",
            Content = new ScrollViewer { Content = panel, MaxHeight = 560, Padding = new Thickness(0, 0, 16, 0) },
            PrimaryButtonText = "Save",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = Root.XamlRoot,
            RequestedTheme = ElementTheme.Dark,
        };
        dialogRef = dialog;
        ContentDialogResult result;
        try { result = await dialog.ShowAsync(); }
        catch (Exception) { return; }
        if (result != ContentDialogResult.Primary) return;

        string? newToken = token.Password.Trim().Length > 0 ? Protect(token.Password.Trim()) : s.UpdateToken;
        var updated = s with
        {
            NewPageLayout = layouts[Math.Max(0, layoutBox.SelectedIndex)].Item2,
            NewPagePattern = patterns[Math.Max(0, patternBox.SelectedIndex)].Item2,
            NewPageSize = sizes[Math.Max(0, sizeBox.SelectedIndex)].Item2,
            NewPageTemplate = templates[Math.Max(0, templateBox.SelectedIndex)].Item2,
            ExportPrintColours = printBox.IsChecked == true,
            ExportPaperPattern = patternExport.IsChecked == true,
            KeepDailyBackups = double.IsNaN(daily.Value) ? s.KeepDailyBackups : (int)daily.Value,
            KeepWeeklyBackups = double.IsNaN(weekly.Value) ? s.KeepWeeklyBackups : (int)weekly.Value,
            BackupFolder = backupFolder,
            CheckForUpdates = updatesBox.IsChecked == true,
            UpdateToken = newToken,
            UiEffects = effectsBox.IsChecked == true,
            TestPanelAtStart = testBox.IsChecked == true,
            HoldMs = double.IsNaN(holdBox.Value) ? s.HoldMs : Math.Clamp((int)holdBox.Value, 250, 700),
            ScratchOut = scratchBox.IsChecked == true,
            ScratchOutCap = double.IsNaN(capBox.Value) ? s.ScratchOutCap : Math.Max(1, (int)capBox.Value),
            LoopSelect = loopBox.IsChecked == true,
            SuggestionRing = ringBox.IsChecked == true,
            Crosshair = crossModes[Math.Max(0, crossBox.SelectedIndex)].Item2,
        };
        SaveSettings(updated);
        ApplyGestureSettings();
        if (updated.UiEffects != _effectsOn) ApplyEffects(updated.UiEffects);
        ShowNotice("Settings saved");
    }

    private void ApplyGestureSettings()
    {
        Surface.HoldMs = _settings.HoldMs;
        Surface.ScratchOutEnabled = _settings.ScratchOut;
        Surface.ScratchOutCap = _settings.ScratchOutCap;
        Surface.LoopSelectEnabled = _settings.LoopSelect;
        Surface.SuggestionRing = _settings.SuggestionRing;
        Surface.CrosshairMode = _settings.Crosshair;
    }

    // ---------------------------------------------------------------- updates

    /// <summary>The token is stored encrypted for this Windows user (DPAPI), never in plain text.</summary>
    private static string Protect(string secret) =>
        Convert.ToBase64String(System.Security.Cryptography.ProtectedData.Protect(
            System.Text.Encoding.UTF8.GetBytes(secret), null, System.Security.Cryptography.DataProtectionScope.CurrentUser));

    private static string? Unprotect(string? stored)
    {
        if (string.IsNullOrEmpty(stored)) return null;
        try
        {
            return System.Text.Encoding.UTF8.GetString(System.Security.Cryptography.ProtectedData.Unprotect(
                Convert.FromBase64String(stored), null, System.Security.Cryptography.DataProtectionScope.CurrentUser));
        }
        catch (Exception)
        {
            return null;
        }
    }

    private const string UpdateRepo = "https://github.com/ukrnguy/Squagle";
    private Velopack.UpdateInfo? _pendingUpdate;

    private async Task CheckForUpdatesAsync(bool quiet)
    {
        try
        {
            var manager = new Velopack.UpdateManager(new Velopack.Sources.GithubSource(UpdateRepo, Unprotect(_settings.UpdateToken), false));
            if (!manager.IsInstalled)
            {
                if (!quiet) ShowNotice("This copy runs from a zip. Install Squagle with Setup.exe to get updates.");
                return;
            }
            var info = await manager.CheckForUpdatesAsync();
            if (info is null)
            {
                if (!quiet) ShowNotice($"Squagle {AppVersion} is the newest version.");
                return;
            }
            string version = info.TargetFullRelease.Version.ToString();
            await manager.DownloadUpdatesAsync(info);
            _pendingUpdate = info;
            Surface.Diagnostics.Log($"Update {version} downloaded");
            if (await ConfirmAsync("Update ready", $"Squagle {version} is downloaded. Restart now to use it? Your notes are saved first.", "Restart"))
            {
                ShutdownLibrary();
                Platform.SessionMarker.End();
                manager.ApplyUpdatesAndRestart(info.TargetFullRelease);
            }
            else
            {
                ShowNotice($"Squagle {version} installs the next time you close it.");
            }
        }
        catch (Exception ex)
        {
            Surface.Diagnostics.Log("Update check failed: " + ex.Message);
            if (!quiet) ShowNotice("Couldn't check for updates. If the repository is private, add a token in Settings.");
        }
    }
}
