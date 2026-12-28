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
        // Checked and Unchecked only fire on a change, so the start state is set here too.
        _hud.Visibility = _settings.TestPanelAtStart ? Visibility.Visible : Visibility.Collapsed;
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
#if !STORE
            if (_settings.CheckForUpdates) _ = CheckForUpdatesAsync(quiet: true);
#endif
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

    /// <summary>
    /// File (v0.17): everything that brings things in or sends them out, in that order. Inserting blocks lives in
    /// Insert, settings behind their own gear, so each menu answers one question.
    /// </summary>
    private Border BuildFileButton()
    {
        var menu = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
        AddMenu(menu, "Import a PDF or slides...", () => _ = ImportPdfFromPickerAsync());
        AddMenu(menu, "Import a picture...", () => _ = InsertPictureFromFileAsync());
        AddMenu(menu, "Take a photo...", () => _ = InsertPhotoAsync());
        AddMenu(menu, "Paste (Ctrl+V)", () => _ = Surface.PasteAsync());
        AddMenu(menu, "Snip screen (Win+Shift+S)", () => _ = Windows.System.Launcher.LaunchUriAsync(new Uri("ms-screenclip:")));
        menu.Items.Add(new MenuFlyoutSeparator());
        AddMenu(menu, "Export page as PDF... (Ctrl+P)", () => _ = ExportPdfAsync());
        AddMenu(menu, "Export this sheet as PNG...", () => _ = ExportPngAsync());
        menu.Items.Add(new MenuFlyoutSeparator());
        AddMenu(menu, "Save this notebook as a .squagle file...", () => _ = ExportArchiveAsync(allNotebooks: false));
        AddMenu(menu, "Save all notebooks as a .squagle file...", () => _ = ExportArchiveAsync(allNotebooks: true));
        AddMenu(menu, "Open a .squagle file...", () => _ = ImportArchiveAsync());
        menu.Items.Add(new MenuFlyoutSeparator());
        AddMenu(menu, "Back up now", () => _ = RunBackupsAsync(force: true, quiet: false));
        AddMenu(menu, "Open the backups folder", () => OpenFolder(BackupPlan.Folder));

        var button = ChromeButton(Icon("export", TextColor));
        button.Flyout = menu;
        return Ring(button, "File: import, export, archives and backups");
    }

    private Border BuildSettingsButton()
    {
        var button = ChromeButton(Icon("settings", TextColor));
        button.Click += (_, _) => _ = OpenSettingsAsync();
        return Ring(button, "Settings (Ctrl+,)");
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
            return Enumerable.Range(0, PageGeometry.WrittenPageCount(s.Size, Surface.Document.ContentBottom)).Select(i => PageGeometry.PageRect(s.Size, i)).ToList();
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
    private async Task<CanvasRenderTarget> RenderSheetAsync(RectF area, float scale, bool print, bool pattern, bool withInk, bool construction = false)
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
                if (x.Block is TextContent or MathContent or CalcContent or PlotContent or SceneContent or Turnable3D or CodeContent or SymbolContent) BlockRenderer.Draw(ds, x);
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
                foreach (var x in strokes.Where(x => !x.IsBlock && (construction || !InkExport.IsConstruction(x))))
                {
                    var colour = (print ? InkExport.PrintColour(x.Color) : x.Color).ToColor();
                    if (InkExport.IsConstruction(x) && ShapeGeometry.Of(x) is { } guide)
                    {
                        using (ds.CreateLayer(InkExport.ConstructionOpacity))
                            InkRenderer.DrawShape(ds, guide, colour, InkExport.ConstructionWidth(x.Width),
                                x.Smart!.Style with { Dash = Squagle.Objects.DashStyle.Dashed, Fill = Squagle.Objects.FillStyle.None });
                    }
                    else if (ShapeGeometry.Of(x) is { } shape)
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
            ShowNotice($"Saved {file.Name}: {sheets} page{(sheets == 1 ? "" : "s")}");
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
        // v0.17: construction lines are helpers, left out unless this is ticked.
        var construction = new CheckBox { Content = "Include construction lines", IsChecked = _settings.ExportConstruction, VerticalAlignment = VerticalAlignment.Bottom };
        var switches = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 24, HorizontalAlignment = HorizontalAlignment.Center };
        switches.Children.Add(white);
        switches.Children.Add(pattern);
        switches.Children.Add(construction);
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
                using var sheet = await RenderSheetAsync(a, scale, white.IsOn, pattern.IsOn, withInk: true, construction.IsChecked == true);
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
        construction.Checked += (_, _) => _ = Redraw();
        construction.Unchecked += (_, _) => _ = Redraw();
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
        bool withConstruction = construction.IsChecked == true;
        if (white.IsOn != _settings.ExportPrintColours || pattern.IsOn != _settings.ExportPaperPattern || withConstruction != _settings.ExportConstruction)
            SaveSettings(_settings with { ExportPrintColours = white.IsOn, ExportPaperPattern = pattern.IsOn, ExportConstruction = withConstruction });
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
            inked += InkExport.WriteInk(page, Surface.Document.Strokes, area, print ? InkExport.PrintColour : null, _settings.ExportConstruction);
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
            using var sheet = await RenderSheetAsync(area, scale, _settings.ExportPrintColours, _settings.ExportPaperPattern, withInk: true, _settings.ExportConstruction);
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
            string study = Squagle.Study.StudyRecord.PathFor(_library.Folder);
            var now = DateTime.Now;
            var sw = Stopwatch.StartNew();
            var written = await Task.Run(() => plan.Run(notebooks, now, force, study));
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

    private void ApplyGestureSettings()
    {
        Surface.HoldMs = _settings.HoldMs;
        Surface.ScratchOutEnabled = _settings.ScratchOut;
        Surface.ScratchOutCap = _settings.ScratchOutCap;
        Surface.LoopSelectEnabled = _settings.LoopSelect;
        Surface.DragNumbers = _settings.DragNumbers;
        Surface.TurnGraphs = _settings.TurnGraphs;
        Surface.GuessFirst = _settings.GuessFirst;
        Surface.MotionOn = _settings.UiEffects;
        Surface.TickSound = _settings.TickSound;
        Surface.SuggestionRing = _settings.SuggestionRing;
        Surface.CrosshairMode = _settings.Crosshair;
        Surface.FirmPress = _settings.FirmPress;
        Surface.LightConstruction = _settings.LightConstruction;
        Surface.TiltShading = _settings.TiltShading;
        Surface.HoverPreview = _settings.HoverPreview;
        Surface.WritingGuard = _settings.WritingGuard;
        Surface.PalmSize = _settings.PalmSize;
        Surface.PalmZone = _settings.PalmZone;
        Surface.PalmGraceMs = _settings.PalmGraceMs;
        ApplyFormulaSettings();
    }

#if !STORE // the Store updates its own copy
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
            Surface.Diagnostics.Log($"Update {version} downloaded");
            if (quiet)
            {
                // Found on its own, maybe mid-sentence: never put a dialog in front of the pen.
                ShowNotice($"Squagle {version} is ready. It installs the next time you start Squagle.");
                return;
            }
            if (await ConfirmAsync("Update ready", $"Squagle {version} is downloaded. Restart now to use it? Your notes are saved first.", "Restart"))
            {
                ShutdownLibrary();
                Platform.SessionMarker.End();
                manager.ApplyUpdatesAndRestart(info.TargetFullRelease);
            }
            else
            {
                ShowNotice($"Squagle {version} installs the next time you start Squagle.");
            }
        }
        catch (Exception ex)
        {
            Surface.Diagnostics.Log("Update check failed: " + ex.Message);
            if (!quiet) ShowNotice("Couldn't check for updates. Check your internet and try again.");
        }
    }
#endif
}
