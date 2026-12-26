using System.Numerics;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Squagle.Controls;
using Squagle.Ink;
using Squagle.Pages;
using Squagle.Storage;
using Squagle.Platform;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.System;
using Windows.UI;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace Squagle;

/// <summary>
/// Main window: the slim top bar from the design, the writing surface, the pen tool wheel,
/// and a test panel for device runs. Opens the notebook file and returns to the last page and position.
/// </summary>
public sealed partial class MainWindow : Window
{
    // ---------------------------------------------------------------- design tokens
    private static Color C(uint argb) =>
        Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    private static readonly Color WindowColor = C(0xFF111010);
    private static readonly Color BarColor = C(0xFF161513);
    private static readonly Color RaisedColor = C(0xFF211F1D);
    private static readonly Color LineColor = C(0xFF2C2A27);
    private static readonly Color TextColor = C(0xFFE8E6E1);
    private static readonly Color MutedColor = C(0xFF9C9890);
    private static readonly Color DisabledColor = C(0xFF5C5853);
    private static readonly Color OrangeColor = C(0xFFD05D28);
    private static readonly Color YellowColor = C(0xFFE0A82E);
    /// <summary>Only for notes that aren't saved.</summary>
    private static readonly Color RedColor = C(0xFFD9534F);
    /// <summary>Icons and text on an orange tile or a lit yellow key (v2): near-black.</summary>
    private static readonly Color OnAccentColor = C(0xFF111010);
    /// <summary>Panel section headers (v2), one step above the chrome.</summary>
    private static readonly Color HeaderColor = C(0xFF1E1C1A);

    private static SolidColorBrush B(Color c) => new(c);

    // Stroke icons, 20x20, drawn from the approved mockup. A leading '~' means dashed.
    private static readonly Dictionary<string, string[]> Icons = new()
    {
        ["undo"] = ["M8,5 L4,9 L8,13 M4,9 H12.5 A4.5,4.5 0 0 1 12.5,18 H10"],
        ["redo"] = ["M12,5 L16,9 L12,13 M16,9 H7.5 A4.5,4.5 0 0 0 7.5,18 H10"],
        ["paper"] = ["M5.5,2.5 H14.5 A1.5,1.5 0 0 1 16,4 V16 A1.5,1.5 0 0 1 14.5,17.5 H5.5 A1.5,1.5 0 0 1 4,16 V4 A1.5,1.5 0 0 1 5.5,2.5 Z M7,7 H13 M7,10 H13 M7,13 H11"],
        ["grid"] = ["M3,3 H17 V17 H3 Z M3,7.7 H17 M3,12.3 H17 M7.7,3 V17 M12.3,3 V17"],
        ["snap"] = ["M5,3.5 V10 A5,5 0 0 0 15,10 V3.5 M5,7 H8 M12,7 H15"],
        ["measure"] = ["M3,7 V13 M17,7 V13 M3,10 H17 M3,10 L6,8 M3,10 L6,12 M17,10 L14,8 M17,10 L14,12"],
        ["ruler"] = ["M2.5,13.5 L13.5,2.5 L17.5,6.5 L6.5,17.5 Z M6,10 L7.5,11.5 M8.5,7.5 L10,9 M11,5 L12.5,6.5"],
        ["image"] = ["M3,4 H17 V16 H3 Z M8.8,8.5 A1.3,1.3 0 1 1 6.2,8.5 A1.3,1.3 0 1 1 8.8,8.5 Z M4,15 L8,11 L11,14 L13,12 L16,15"],
        ["plot"] = ["M3,3 V17 H17 M5,14 C7.5,7 10.5,6 16,10"],
        ["group"] = ["M4,4 H9 V9 H4 Z M11,11 H16 V16 H11 Z", "~M1.5,1.5 H18.5 V18.5 H1.5 Z"],
        ["ungroup"] = ["M3,3 H8 V8 H3 Z M12,12 H17 V17 H12 Z M10,3 L17,10 M17,3 L10,10"],
        ["merge"] = ["M3,6 H11 V9 H14 V17 H6 V14 H3 Z"],
        ["mirror"] = ["M8,4 L3,16 H8 Z M12,4 L17,16 H12 Z", "~M10,2 V18"],
        ["tangent"] = ["M3,15 C7,15 11,11 17,4 M3,10.5 L14.5,6.5 M8.9,8.5 A1.1,1.1 0 1 1 8.9,8.49"],
        ["area"] = ["M3,3 V17 H17 M5,13 C8,7 11,6 16,8 M7,17 V10.5 M10,17 V8.2 M13,17 V7.2"],
        ["calc"] = ["M6.5,2.5 H13.5 A2,2 0 0 1 15.5,4.5 V15.5 A2,2 0 0 1 13.5,17.5 H6.5 A2,2 0 0 1 4.5,15.5 V4.5 A2,2 0 0 1 6.5,2.5 Z M7.5,6 H12.5 M7.5,10 H8.5 M11.5,10 H12.5 M7.5,13.5 H8.5 M11.5,13.5 H12.5"],
        ["latex"] = ["M15,4 H5.5 L11,10 L5.5,16 H15"],
        ["text"] = ["M4.5,5 H15.5 M10,5 V16 M8,16 H12"],
        ["library"] = ["M3.5,3.5 H6.5 V16.5 H3.5 Z M8,3.5 H11 V16.5 H8 Z M12.5,4.5 L15.4,3.8 L17.8,15.5 L14.9,16.2 Z"],
        ["plus"] = ["M10,4 V16 M4,10 H16"],
        ["home"] = ["M3,9.5 L10,3.5 L17,9.5 M5,8 V16.5 H15 V8 M8.5,16.5 V12 H11.5 V16.5"],
        ["export"] = ["M10,3 V12 M6.5,6.5 L10,3 L13.5,6.5", "M4,10.5 V16.5 H16 V10.5"],
        ["collapse"] = ["M12,5 L7,10 L12,15 M16,5 V15"],
        ["expand"] = ["M8,5 L13,10 L8,15 M4,5 V15"],
        ["more"] = ["M5,10 H5.2 M10,10 H10.2 M15,10 H15.2"],
        ["shapes"] = ["M2.5,9 H10.5 V17 H2.5 Z M17.5,7 A4,4 0 1 1 9.5,7 A4,4 0 1 1 17.5,7 Z"],
        ["lasso"] = ["~M17,8 A7,4.5 0 1 1 3,8 A7,4.5 0 1 1 17,8 Z", "M6.5,12 C5,14 6.5,16.5 9,16"],
        ["eraser"] = ["M3.5,13 L10.5,5.5 L16.5,11.5 L11.5,17 H7.5 Z M7.5,9.5 L13,15 M10.5,17.5 H16.5"],
        ["highlighter"] = ["M6,12.5 L13,5 L16,8 L8.5,15 H6 Z M4,18 H13"],
        ["search"] = ["M14,9 A5,5 0 1 1 4,9 A5,5 0 1 1 14,9 Z M12.8,12.8 L17,17"],
        ["pulse"] = ["M2,10 H6 L8,5 L12,15 L14,10 H18"],
        ["fullscreen"] = ["M3,7 V3 H7 M13,3 H17 V7 M17,13 V17 H13 M7,17 H3 V13"],
        ["close"] = ["M6,6 L14,14 M14,6 L6,14"],
        ["edit"] = ["M4,16 L4.6,12.8 L13,4.4 L15.6,7 L7.2,15.4 Z M11.4,6 L14,8.6"],
        ["run"] = ["M6,4 L16,10 L6,16 Z"],
        ["duplicate"] = ["M7,7 H16 V16 H7 Z M4,13 V4 H13"],
        ["colour"] = ["M15,10 A5,5 0 1 1 5,10 A5,5 0 1 1 15,10 Z M12,10 A2,2 0 1 1 8,10 A2,2 0 1 1 12,10 Z"],
        ["thickness"] = ["M4,5 H16 M4,10 H16 M4,15 H16", "M4,10 H16"],
        ["convert"] = ["M3,15 L6,5 L9,15 M4,12 H8 M12,8 H17 M14.5,8 V15"],
        ["delete"] = ["M4,6 H16 M8,6 V4 H12 V6 M6,6 L7,16 H13 L14,6 M9,9 V13 M11,9 V13"],
        ["steps"] = ["M8.5,5 H17 M8.5,10.5 H17 M8.5,16 H13", "M2.5,5.2 L4,6.7 L6.8,3.4 M2.5,10.7 L4,12.2 L6.8,8.9"],
        ["check"] = ["M4,10.5 L8,14.5 L16,6"],
        ["dash"] = ["M3,10 H6 M8.5,10 H11.5 M14,10 H17"],
        ["fill"] = ["M4,4 H16 V16 H4 Z M4,12 L12,4 M8,16 L16,8 M4,8 L8,4 M12,16 L16,12"],
        ["arrow"] = ["M3,10 H15 M11,6 L16,10 L11,14"],
        ["eyedropper"] = ["M13,3 L17,7 L14,10 L10,6 Z M11,7 L4,14 V16 H6 L13,9"],
        ["lock"] = ["M5,9 H15 V17 H5 Z M7,9 V6.5 A3,3 0 0 1 13,6.5 V9"],
        ["unlock"] = ["M5,9 H15 V17 H5 Z M7,9 V6.5 A3,3 0 0 1 13,5.5"],
        ["history"] = ["M4,10 A6,6 0 1 0 6,5.5 M4,3 V6 H7 M10,7 V10 L12.5,11.5"],
        ["settings"] = ["M12.5,10 A2.5,2.5 0 1 1 7.5,10 A2.5,2.5 0 1 1 12.5,10 Z M10,2.5 V4.5 M10,15.5 V17.5 M2.5,10 H4.5 M15.5,10 H17.5 M4.7,4.7 L6.1,6.1 M13.9,13.9 L15.3,15.3 M4.7,15.3 L6.1,13.9 M13.9,6.1 L15.3,4.7 M15,10 A5,5 0 1 1 5,10 A5,5 0 1 1 15,10 Z"],
        ["table"] = ["M4,9 H16 M6,9 V16 M14,9 V16", "M8.2,4.8 A1.8,1.8 0 1 1 4.6,4.8 A1.8,1.8 0 1 1 8.2,4.8 Z M15.4,4.8 A1.8,1.8 0 1 1 11.8,4.8 A1.8,1.8 0 1 1 15.4,4.8 Z"],
        ["help"] = ["M16,10 A6,6 0 1 1 4,10 A6,6 0 1 1 16,10 Z M8,8 A2,2 0 1 1 11,9.7 C10.2,10.2 10,10.6 10,11.5 M10,13.8 V14"],
    };

    /// <summary>
    /// One tool in the writing ribbon and tool wheel, in ribbon order from the corner inward. Pens point at a
    /// favourite preset (0 to 2) by <see cref="PenIndex"/>; other tools have -1.
    /// </summary>
    private sealed record ToolDef(string Key, string Label, string Shortcut, int PenIndex, InkTool? Tool, string? IconKey)
    {
        public bool IsPen => PenIndex >= 0;
    }

    private static readonly ToolDef[] WritingTools =
    [
        new("pen-0", "Pen 1", "P", 0, InkTool.Pen, null),
        new("pen-1", "Pen 2", "", 1, InkTool.Pen, null),
        new("pen-2", "Pen 3", "", 2, InkTool.Pen, null),
        new("highlighter", "Highlighter", "H", -1, InkTool.Highlighter, "highlighter"),
        new("eraser", "Eraser", "E", -1, InkTool.Eraser, "eraser"),
        new("lasso", "Lasso", "V", -1, InkTool.Lasso, "lasso"),
        new("shapes", "Shapes and engineering symbols", "", -1, null, "shapes"),
        new("text", "Text: tap to type, drag to set the width", "T", -1, InkTool.Text, "text"),
        new("latex", "LaTeX formula", "M", -1, InkTool.Math, "latex"),
    ];

    private const double WheelSize = 316;

    private readonly InkSurface Surface;
    private NotebookStore? _store;
    private PageRecord? _page;
    private string _storeStatus = "not opened";
    private double _startupMs = double.NaN;
    private Grid TitleStrip = null!;
    private Viewbox LogoBox = null!;
    private Border TopBar = null!;
    private Grid TopBarGrid = null!;
    private Grid Stage = null!;
    private Border Rail = null!;
    private Canvas WheelLayer = null!;
    private readonly List<(Border Ring, string Key)> _toolRings = new();
    private readonly List<Border> _sizedRings = new();
    private readonly List<(Button Button, string Key)> _wheelButtons = new();
    private string _activeTool = "pen-0";
    private bool _effectsOn = true;
    private bool _tablet;
    private bool _feedbackDisabled;

    private ToggleButton _gridToggle = null!;
    private ToggleButton _diagToggle = null!;
    private Grid? _wheel;
    private Ellipse? _wheelDisc;
    private Border _hud = null!;
    private TextBlock _hudText = null!;
    private Button _copyButton = null!;
    private Border _zoomBadge = null!;
    private TextBlock _zoomText = null!;
    private readonly DispatcherTimer _hudTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly DispatcherTimer _postureTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _zoomHideTimer = new() { Interval = TimeSpan.FromMilliseconds(1200) };

    public MainWindow()
    {
        InitializeComponent();
        Platform.StartupTrace.Mark("window XAML");
        Surface = new InkSurface();
        Platform.StartupTrace.Mark("ink surface");
        BuildLayout();
        InitTitleRename();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleStrip);
        var titleBar = AppWindow.TitleBar;
        titleBar.ButtonBackgroundColor = C(0x00000000);
        titleBar.ButtonInactiveBackgroundColor = C(0x00000000);
        titleBar.ButtonForegroundColor = TextColor;
        titleBar.ButtonInactiveForegroundColor = MutedColor;
        titleBar.ButtonHoverBackgroundColor = C(0xFF262421);
        titleBar.ButtonHoverForegroundColor = TextColor;
        titleBar.ButtonPressedBackgroundColor = C(0xFF2C2A27);
        if (AppWindow.Presenter is OverlappedPresenter presenter) presenter.Maximize();

        Platform.StartupTrace.Mark("layout");
        LogoBox.Child = BuildLogo();
        BuildTopBar();
        BuildHud();
        BuildZoomBadge();
        AddKeyboardShortcuts();

        Surface.Pen = _settings.Pens[0];
        Surface.ToolWheelRequested += OpenWheel;
        Surface.UpperButtonTapped += OnUpperButtonTapped;
        Surface.ToolWheelDismissRequested += CloseWheel;
        Surface.MoreShapesRequested += at => OpenShapeMenu(Surface, at);
        Surface.ViewChanged += OnViewChanged;
        Surface.SelectionChanged += PlaceSelectionBar;
        Surface.Notice += ShowNotice;
        Surface.FirstCompleteFrame += () =>
        {
            _startupMs = (DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalMilliseconds;
            Platform.StartupTrace.Mark("first frame");
            Platform.StartupTrace.Save();
            Surface.Diagnostics.Log($"Start to last page: {_startupMs:0} ms");
        };
        Platform.StartupTrace.Mark("window");
        FileSafetyAtStart();
        OpenNotebook();
        Platform.StartupTrace.Mark("notebook");
        Closed += (_, _) => { LeaveTable(); SaveReport(); CloseNotebook(); Platform.SessionMarker.End(); };
        App.Recovered += message => DispatcherQueue.TryEnqueue(() => ShowNotice("Something went wrong and was skipped. Your notes are saved. To tell us, open Settings, Help and about, Send report."));
        StartReports();
        // CI's first launch adds text, a formula and a picture; the screenshot and the relaunch check them.
        if (Environment.GetCommandLineArgs().Contains("--sample-blocks") && !Surface.Document.Strokes.Any(s => s.IsBlock))
            Surface.FirstCompleteFrame += () => _ = Surface.AddSampleBlocksAsync();
        if (Environment.GetCommandLineArgs().Contains("--selftest-recognition"))
            Surface.FirstCompleteFrame += () => _ = RunRecognitionSelfTestAsync();

        StartDragTest();
        StartSceneTest();
        StartGraph3DTest();
        StartScene3DTest();
        StartCheckTest();
        StartTableTest();

        _hudTimer.Tick += (_, _) => RefreshHud();
        _hudTimer.Start();
        _postureTimer.Tick += (_, _) => CheckPosture();
        _postureTimer.Start();
        _zoomHideTimer.Tick += (_, _) => { _zoomHideTimer.Stop(); _zoomBadge.Opacity = 0; };

        Activated += OnActivated;

        _tablet = NativeMethods.IsTabletPosture();
        ApplyPosture();
        ApplyEffects(true);
        UpdateToolVisuals();
        InitSettings();
        Platform.StartupTrace.Mark("settings");
        InitPolish();
        InitPasteChip();
        MaybeShowTour();
        if (_startNotice is { } notice) Surface.FirstCompleteFrame += () => ShowNotice(notice);
    }

    private void BuildLayout()
    {
        // Five fixed regions (v0.14 CAD shell): title bar 32, tool bar 44, rail + canvas, status bar 28.
        Root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Root.Background = B(WindowColor);

        // Title bar: logo mark, then Notebook / Section / Page with the last part bright, then the save dot.
        // Windows draws the caption buttons on the right, so nothing the pen taps sits next to Close.
        LogoBox = new Viewbox { Width = 16, Height = 16 };
        var titleContent = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0),
            Spacing = 10,
        };
        titleContent.Children.Add(LogoBox);
        titleContent.Children.Add(BuildPathLabel());
        TitleStrip = new Grid { Height = 32, Background = B(WindowColor) };
        TitleStrip.Children.Add(titleContent);
        var streak = BuildStreakLabel();
        streak.HorizontalAlignment = HorizontalAlignment.Right;
        streak.VerticalAlignment = VerticalAlignment.Center;
        streak.Margin = new Thickness(0, 0, 150, 0); // clear of the caption buttons
        TitleStrip.Children.Add(streak);
        Root.Children.Add(TitleStrip);

        // Tool bar: document actions on the left (free hand), command field in the centre, tools on the right (pen hand).
        TopBarGrid = new Grid { Padding = new Thickness(4, 0, 4, 0) };
        TopBarGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        TopBarGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        TopBarGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        TopBar = new Border
        {
            Height = 44,
            Background = B(BarColor),
            BorderBrush = B(LineColor),
            BorderThickness = new Thickness(0, 1, 0, 1),
            Child = TopBarGrid,
        };
        Grid.SetRow(TopBar, 1);
        Root.Children.Add(TopBar);

        // Page rail on the left (the free hand switches pages), then the canvas with its overlays and the Inspector.
        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(body, 2);
        Rail = new Border();
        body.Children.Add(Rail);
        Stage = new Grid();
        Grid.SetColumn(Stage, 1);
        Stage.Children.Add(Surface);
        WheelLayer = new Canvas();
        Stage.Children.Add(WheelLayer);
        body.Children.Add(Stage);
        Root.Children.Add(body);

        var status = BuildStatusBar();
        Grid.SetRow(status, 3);
        Root.Children.Add(status);
    }

    private void OnActivated(object sender, WindowActivatedEventArgs args)
    {
        if (_feedbackDisabled) return;
        _feedbackDisabled = true;
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        NativeMethods.DisablePenFeedback(hwnd);
        // WinUI creates its input child window lazily; apply once more after it exists.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => NativeMethods.DisablePenFeedback(hwnd));
    }

    // ---------------------------------------------------------------- icons

    private static Geometry? ParseGeometry(string data)
    {
        try { return (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), data); }
        catch { return null; }
    }

    private static Grid Icon(string key, Color color)
    {
        var g = new Grid { Width = 20, Height = 20 };
        foreach (var d in Icons[key])
        {
            bool dashed = d.StartsWith('~');
            var path = new Path
            {
                Data = ParseGeometry(dashed ? d[1..] : d),
                Stroke = B(color),
                StrokeThickness = 1.4,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
            };
            if (dashed) path.StrokeDashArray = new DoubleCollection { 1.8, 1.4 };
            g.Children.Add(path);
        }
        return g;
    }

    private static void SetIconColor(FrameworkElement icon, Color color)
    {
        if (icon is Panel panel)
            foreach (var child in panel.Children)
                if (child is Path p) p.Stroke = B(color);
    }

    private static Grid PenSwatch(Color color, double dot)
    {
        var g = new Grid { Width = 20, Height = 20 };
        g.Children.Add(new Ellipse { Width = 20, Height = 20, Stroke = B(color), StrokeThickness = 1.5 });
        g.Children.Add(new Ellipse { Width = dot, Height = dot, Fill = B(color), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        return g;
    }

    private static Canvas BuildLogo()
    {
        // Feather pen nib finishing one squiggle, single colour.
        var canvas = new Canvas { Width = 24, Height = 24 };
        foreach (var d in new[]
                 {
                     "M20,2.5 C14,3.5 10,8 8.5,14.5 L7.5,17",
                     "M20,2.5 C19.2,8 15.5,12 9.5,13.5",
                     "M2.5,21 C4.1,18.4 5.7,22.2 7.3,19.5 C8.9,16.8 10.5,20.7 12.1,18 C13.7,15.3 15.3,19.2 16.9,17.2",
                 })
        {
            canvas.Children.Add(new Path
            {
                Data = ParseGeometry(d),
                Stroke = B(OrangeColor),
                StrokeThickness = 1.6,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
            });
        }
        return canvas;
    }

    // ---------------------------------------------------------------- top bar

    private Border Ring(UIElement child, string label)
    {
        var ring = new Border
        {
            Child = child,
            Width = 36,
            Height = 36,
            // v2: the active tool is a solid orange tile with a black icon, like an engaged switch.
            CornerRadius = new CornerRadius(3),
            BorderThickness = new Thickness(0),
            Margin = new Thickness(1, 0, 1, 0),
        };
        if (child is FrameworkElement fe)
        {
            AutomationProperties.SetName(fe, label);
            ToolTipService.SetToolTip(fe, label);
        }
        _sizedRings.Add(ring);
        return ring;
    }

    private static Button ChromeButton(UIElement content, bool enabled = true)
    {
        var button = new Button
        {
            Content = content,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(4),
            BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            IsEnabled = enabled,
        };
        Neutralize(button);
        return button;
    }

    /// <summary>
    /// Chrome stays neutral graphite: no filled tiles and no system accent colour. Orange is reserved
    /// for "active or selected" and is applied by the ring around a tool, never by hover.
    /// (Lightweight styling has to be set on each control; app-level overrides lose to the control library.)
    /// </summary>
    private static void Neutralize(Control control, Color? checkedFill = null)
    {
        var clear = B(C(0x00000000));
        var hover = B(C(0xFF262421));
        var pressed = B(C(0xFF2C2A27));
        var r = control.Resources;
        foreach (var prefix in new[] { "Button", "ToggleButton" })
        {
            r[prefix + "Background"] = clear;
            r[prefix + "BackgroundPointerOver"] = hover;
            r[prefix + "BackgroundPressed"] = pressed;
            r[prefix + "BackgroundDisabled"] = clear;
            r[prefix + "BorderBrush"] = clear;
            r[prefix + "BorderBrushPointerOver"] = clear;
            r[prefix + "BorderBrushPressed"] = clear;
            r[prefix + "BorderBrushDisabled"] = clear;
        }
        if (checkedFill is { } fill)
        {
            r["ToggleButtonBackgroundChecked"] = B(fill);
            r["ToggleButtonBackgroundCheckedPointerOver"] = B(fill);
            r["ToggleButtonBackgroundCheckedPressed"] = B(fill);
            r["ToggleButtonBackgroundCheckedDisabled"] = clear;
        }
        else
        {
            r["ToggleButtonBackgroundChecked"] = clear;
            r["ToggleButtonBackgroundCheckedPointerOver"] = hover;
            r["ToggleButtonBackgroundCheckedPressed"] = pressed;
        }
        r["ToggleButtonBorderBrushChecked"] = clear;
        r["ToggleButtonBorderBrushCheckedPointerOver"] = clear;
        r["ToggleButtonBorderBrushCheckedPressed"] = clear;
        r["ToggleButtonForegroundChecked"] = B(TextColor);
        r["ToggleButtonForegroundCheckedPointerOver"] = B(TextColor);
        r["ToggleButtonForegroundCheckedPressed"] = B(TextColor);
        control.Background = clear;
    }

    private Border ActionButton(string iconKey, string label, Action? onClick)
    {
        var button = ChromeButton(Icon(iconKey, onClick is null ? DisabledColor : TextColor), onClick is not null);
        if (onClick is not null) button.Click += (_, _) => onClick();
        return Ring(button, onClick is null ? label + " (later milestone)" : label);
    }

    /// <summary>
    /// Graph (placement audit): inserts a vector graph; the menu opens above-left, nearest first: the common
    /// four-quadrant axes, first quadrant, 3D, then a plot of y = f(x).
    /// </summary>
    private Border GraphButton()
    {
        var button = ChromeButton(Icon("plot", TextColor), true);
        var menu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight };
        AddMenu(menu, "Axes, four quadrants", () => Surface.PlaceFromMenu(Squagle.Objects.Graphs.Kind2D));
        AddMenu(menu, "Axes, first quadrant", () => Surface.PlaceFromMenu(Squagle.Objects.Graphs.KindFirst));
        AddMenu(menu, "Axes, 3D (x, y, z)", () => Surface.PlaceFromMenu(Squagle.Objects.Graphs.Kind3D));
        menu.Items.Add(new MenuFlyoutSeparator());
        AddMenu(menu, "Plot of y = f(x)", () => Surface.InsertPanelBlock(Ink.BlockKind.Plot));
        AddMenu(menu, "3D graph of z = f(x, y)", () => Surface.InsertPanelBlock(Ink.BlockKind.Graph3D));
        AddMenu(menu, "3D vectors", Insert3DVectors);
        AddMenu(menu, "3D solid", Insert3DSolid);
        button.Flyout = menu;
        return Ring(button, "Graph: vector axes or a plot");
    }

    private static Border Divider() => new()
    {
        Width = 1,
        Height = 24,
        Background = B(LineColor),
        Margin = new Thickness(6, 0, 6, 0),
        VerticalAlignment = VerticalAlignment.Center,
    };

    private void BuildTopBar()
    {
        // Left cluster, free hand: Home, Undo (nearest the edge after Home), Redo, then Paper, Insert, Export.
        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(ActionButton("home", "Home: recent pages and notebooks (Ctrl H)", ToggleHome));
        left.Children.Add(BuildUndoButton());
        left.Children.Add(ActionButton("redo", "Redo (Ctrl Y, or tap with three fingers)", () => Surface.Redo()));
        left.Children.Add(Divider());
        left.Children.Add(BuildPaperButton());
        left.Children.Add(BuildFileButton());
        left.Children.Add(BuildInsertButton());
        left.Children.Add(BuildSettingsButton());
        left.Children.Add(BuildCheckButton());
        if (TableReady) left.Children.Add(BuildTableButton());
        Grid.SetColumn(left, 0);
        TopBarGrid.Children.Add(left);

        // Centre: the command field. Equal reach for both hands; it finds every tool, setting and page.
        var center = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        center.Children.Add(BuildCommandField());
        Grid.SetColumn(center, 1);
        TopBarGrid.Children.Add(center);

        // Right cluster, pen hand, mirrored: pens nearest the corner, then highlighter, eraser, lasso,
        // then shapes, graph, text, math and instruments. Reading left to right that is the reverse.
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        right.Children.Add(BuildRulerButton());
        right.Children.Add(ToolButton(WritingTools.First(t => t.Key == "latex")));
        right.Children.Add(ToolButton(WritingTools.First(t => t.Key == "text")));
        right.Children.Add(GraphButton());
        right.Children.Add(ToolButton(WritingTools.First(t => t.Key == "shapes")));
        right.Children.Add(Divider());
        right.Children.Add(ToolButton(WritingTools.First(t => t.Key == "lasso")));
        right.Children.Add(ToolButton(WritingTools.First(t => t.Key == "eraser")));
        right.Children.Add(ToolButton(WritingTools.First(t => t.Key == "highlighter")));
        right.Children.Add(Divider());
        right.Children.Add(ToolButton(WritingTools.First(t => t.Key == "pen-2")));
        right.Children.Add(ToolButton(WritingTools.First(t => t.Key == "pen-1")));
        right.Children.Add(ToolButton(WritingTools.First(t => t.Key == "pen-0")));
        Grid.SetColumn(right, 2);
        TopBarGrid.Children.Add(right);
        TopBarGrid.SizeChanged += (_, _) => { FitCentre(); FitTitle(); };

        // The test panel and full screen have no button any more: F12, F11 and the command palette reach them.
        _diagToggle = new ToggleButton { IsChecked = false };
        _diagToggle.Checked += (_, _) => { if (_hud is not null) _hud.Visibility = Visibility.Visible; };
        _diagToggle.Unchecked += (_, _) => { if (_hud is not null) _hud.Visibility = Visibility.Collapsed; };
    }

    private Border _commandField = null!;
    private StackPanel _commandLabel = null!;

    /// <summary>When the window is narrow, the command field shrinks to its icon; tools always stay visible.</summary>
    private void FitCentre()
    {
        double w = TopBarGrid.ActualWidth;
        double target = _tablet ? 44 : 40;
        // 19 buttons (20 with the study table), 3 dividers and padding.
        double free = w - (TableOffered ? 20 : 19) * (target + 2) - 3 * 13 - 8;
        bool wide = free > 300;
        foreach (var child in _commandLabel.Children.Skip(1))
            child.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
        _commandField.Width = wide ? 280 : 40;
        FitTools(target);
    }

    private Border ToolButton(ToolDef def)
    {
        bool works = def.Tool is not null;
        UIElement content = def.IsPen
            ? PenSwatchFor(_settings.Pens[def.PenIndex])
            : Icon(def.IconKey!, works || def.Key == "shapes" ? TextColor : DisabledColor);
        var button = ChromeButton(content, works || def.Key == "shapes");
        if (def.Key == "shapes") button.Click += (_, _) => OpenShapeMenu(button, null);
        if (def.IsPen) TrackPenButton(button, def.PenIndex);
        if (works) button.Click += (_, _) =>
        {
            // Tapping the active eraser again opens its options; options never open on their own.
            if (def.Key == "eraser" && _activeTool == "eraser") ShowEraserOptions(button);
            else SelectTool(def.Key);
        };
        string label = def.IsPen ? PenLabel(def.PenIndex) : def.Shortcut.Length > 0 ? $"{def.Label} ({def.Shortcut})" : def.Label;
        var ring = Ring(button, label);
        if (works) _toolRings.Add((ring, def.Key));
        return ring;
    }

    private void SelectTool(string key)
    {
        var def = WritingTools.First(t => t.Key == key);
        if (def.Tool is not { } tool) return;
        _activeTool = key;
        Surface.Tool = tool;
        if (def.IsPen) Surface.Pen = _settings.Pens[def.PenIndex];
        UpdateToolVisuals();
        CloseWheel();
    }

    private void UpdateToolVisuals()
    {
        // v2: active = solid orange tile, black icon. Pens keep their ink colour on the tile.
        foreach (var (ring, key) in _toolRings)
        {
            bool active = key == _activeTool;
            ring.Background = B(active ? OrangeColor : C(0x00000000));
            if (ring.Child is Button { Content: FrameworkElement icon } && !key.StartsWith("pen-", StringComparison.Ordinal))
                SetIconColor(icon, active ? OnAccentColor : TextColor);
        }
        foreach (var (button, key) in _wheelButtons)
        {
            bool active = key == _activeTool;
            button.BorderBrush = B(active ? OrangeColor : C(0x00000000));
            button.BorderThickness = new Thickness(active ? 1.5 : 0);
        }
    }

    private void SetGrid(bool on) => Surface.ShowGrid = on;

    // ---------------------------------------------------------------- tool wheel

    private Grid BuildWheel()
    {
        var wheel = new Grid { Width = WheelSize, Height = WheelSize };
        _wheelDisc = new Ellipse { Stroke = B(LineColor), StrokeThickness = 1 };
        wheel.Children.Add(_wheelDisc);

        // Inner ring: same tools, same order as the writing ribbon, clockwise from the top.
        double radius = 86, c = WheelSize / 2, size = 44;
        for (int i = 0; i < WritingTools.Length; i++)
        {
            var def = WritingTools[i];
            double angle = -Math.PI / 2 + i * 2 * Math.PI / WritingTools.Length;
            double x = c + radius * Math.Cos(angle) - size / 2;
            double y = c + radius * Math.Sin(angle) - size / 2;
            bool works = def.Tool is not null;
            bool menu = def.Key == "shapes";
            UIElement content = def.IsPen ? PenSwatchFor(_settings.Pens[def.PenIndex]) : Icon(def.IconKey!, works || menu ? TextColor : DisabledColor);
            var button = ChromeButton(content, works || menu);
            if (menu) button.Click += (_, _) => { CloseWheel(); OpenShapeMenu(Surface, null); };
            if (def.IsPen) TrackPenButton(button, def.PenIndex);
            button.Width = size;
            button.Height = size;
            button.CornerRadius = new CornerRadius(size / 2);
            button.HorizontalAlignment = HorizontalAlignment.Left;
            button.VerticalAlignment = VerticalAlignment.Top;
            button.Margin = new Thickness(x, y, 0, 0);
            AutomationProperties.SetName(button, def.Label);
            ToolTipService.SetToolTip(button, def.Label);
            if (works)
            {
                string key = def.Key;
                button.Click += (_, _) => SelectTool(key);
                _wheelButtons.Add((button, key));
            }
            wheel.Children.Add(button);
        }

        AddFavoriteRing(wheel, c);

        // Centre: the command palette, so every command has a pen route with zero travel.
        var palette = ChromeButton(Icon("search", TextColor));
        palette.Width = 40;
        palette.Height = 40;
        palette.CornerRadius = new CornerRadius(20);
        palette.HorizontalAlignment = HorizontalAlignment.Center;
        palette.VerticalAlignment = VerticalAlignment.Center;
        palette.Click += (_, _) => { CloseWheel(); OpenSearch(); };
        AutomationProperties.SetName(palette, "Search or run a command");
        ToolTipService.SetToolTip(palette, "Search or run a command");
        wheel.Children.Add(palette);

        wheel.CenterPoint = new Vector3((float)WheelSize / 2, (float)WheelSize / 2, 0);
        return wheel;
    }

    private void OpenWheel(Point at)
    {
        if (_wheel is null)
        {
            _wheel = BuildWheel();
            WheelLayer.Children.Add(_wheel);
            ApplyEffects(_effectsOn);
        }

        double x = Math.Clamp(at.X - WheelSize / 2, 4, Math.Max(4, Stage.ActualWidth - WheelSize - 4));
        double y = Math.Clamp(at.Y - WheelSize / 2, 4, Math.Max(4, Stage.ActualHeight - WheelSize - 4));
        Canvas.SetLeft(_wheel, x);
        Canvas.SetTop(_wheel, y);
        UpdateToolVisuals();

        _wheel.Visibility = Visibility.Visible;
        Surface.IsToolWheelOpen = true;
        if (_effectsOn)
        {
            // Grows from the pen tip: motion shows where it came from.
            _wheel.Opacity = 0;
            _wheel.Scale = new Vector3(0.85f, 0.85f, 1);
            var wheel = _wheel;
            DispatcherQueue.TryEnqueue(() =>
            {
                wheel.Opacity = 1;
                wheel.Scale = Vector3.One;
            });
        }
        else
        {
            _wheel.Opacity = 1;
            _wheel.Scale = Vector3.One;
        }
    }

    private void CloseWheel()
    {
        if (_wheel is null) return;
        _wheel.Visibility = Visibility.Collapsed;
        Surface.IsToolWheelOpen = false;
    }

    // ---------------------------------------------------------------- test panel

    private CheckBox Option(string label, bool initial, Action<bool> changed)
    {
        var box = new CheckBox { Content = label, IsChecked = initial, FontSize = 12, MinHeight = 28, Padding = new Thickness(6, 4, 0, 0) };
        var orange = B(OrangeColor);
        foreach (var key in new[] { "CheckBoxCheckBackgroundFillChecked", "CheckBoxCheckBackgroundFillCheckedPointerOver",
                                    "CheckBoxCheckBackgroundFillCheckedPressed", "CheckBoxCheckBackgroundStrokeChecked",
                                    "CheckBoxCheckBackgroundStrokeCheckedPointerOver", "CheckBoxCheckBackgroundStrokeCheckedPressed" })
            box.Resources[key] = orange;
        foreach (var key in new[] { "CheckBoxCheckGlyphForegroundChecked", "CheckBoxCheckGlyphForegroundCheckedPointerOver",
                                    "CheckBoxCheckGlyphForegroundCheckedPressed" })
            box.Resources[key] = B(WindowColor);
        box.Checked += (_, _) => changed(true);
        box.Unchecked += (_, _) => changed(false);
        return box;
    }

    private static Button PanelButton(string label, Action onClick)
    {
        var b = new Button
        {
            Content = label,
            FontSize = 12,
            Padding = new Thickness(10, 5, 10, 6),
            CornerRadius = new CornerRadius(4),
            Background = B(C(0xFF2C2A27)),
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    private void BuildHud()
    {
        _hudText = new TextBlock
        {
            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            FontSize = 12,
            Foreground = B(TextColor),
            TextWrapping = TextWrapping.NoWrap,
            LineHeight = 17,
        };

        var options = new StackPanel { Spacing = 0, Margin = new Thickness(0, 8, 0, 0) };
        options.Children.Add(Option("Motion (panels slide, chips fade)", true, ApplyEffects));
        options.Children.Add(Option("Prediction (draws ~12 ms ahead)", true, on => Surface.Prediction = on));
        options.Children.Add(Option("Present on every pen report", true, on => Surface.DirectPresent = on));
        options.Children.Add(Option("Swap pen buttons", false, on => Surface.SwapPenButtons = on));
        options.Children.Add(Option("Rotate the page with a two-finger twist", true, on => Surface.RotationEnabled = on));
        options.Children.Add(Option("Hold the pen still to snap a shape", true, on => Surface.ShapeSnapping = on));

        _copyButton = PanelButton("Copy report", CopyReport);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.Add(_copyButton);
        buttons.Children.Add(PanelButton("Add 2,000 strokes", () => Surface.AddStressStrokes(2000)));
        buttons.Children.Add(PanelButton("Heavy test page", () => Surface.AddHeavyPage()));
        buttons.Children.Add(PanelButton("Add sample blocks", () => _ = Surface.AddSampleBlocksAsync()));
        buttons.Children.Add(PanelButton("Clear page", () => Surface.Document.Clear()));
        buttons.Children.Add(PanelButton("Force quit", ForceQuit));

        var heading = new TextBlock { Text = "Test panel", FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = B(MutedColor), Margin = new Thickness(0, 0, 0, 6) };
        var stack = new StackPanel();
        stack.Children.Add(heading);
        stack.Children.Add(_hudText);
        stack.Children.Add(options);
        stack.Children.Add(buttons);

        _hud = new Border
        {
            Child = stack,
            Background = B(C(0xF2211F1D)),
            BorderBrush = B(LineColor),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 12, 14, 12),
            Margin = new Thickness(16),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
        };
        Stage.Children.Insert(1, _hud);
    }

    private static string OnOff(bool v) => v ? "ON " : "off";

    private void RefreshHud()
    {
        if (_hud.Visibility != Visibility.Visible) return;
        var d = Surface.Diagnostics;
        d.Tick();
        string latency = d.ClockMismatch ? "n/a (clock mismatch)"
            : double.IsNaN(d.LastLatencyMs) ? "write something" : $"{d.LastLatencyMs,5:0.0} ms (Squagle's share of the delay)";
        var (median, p95, n) = d.Stats(d.CurrentBucket);
        string bucket = n > 0 ? $"{median:0.0} median, {p95:0.0} p95 ({n})" : "no samples yet";
        double scale = Root.XamlRoot?.RasterizationScale ?? 1;

        var lines = new List<string>
        {
            $"Pen       pressure {d.Pressure:0.00}  tilt {d.TiltX,3:0}° {d.TiltY,3:0}°",
            $"Signals   contact {OnOff(d.InContact)} range {OnOff(d.InRange)}",
            $"          barrel {OnOff(d.Barrel)}  eraser {OnOff(d.Eraser)}  inverted {OnOff(d.Inverted)}",
            $"Doing     {d.Gesture}",
            $"Draw time {latency}",
            $"This mode {bucket}",
            $"Rate      {d.PointsPerSecond} pen points/s, {d.PresentsPerSecond} frames/s",
            $"Touch     {d.ActiveTouches} active, {d.PalmsRejected} palm contacts ignored",
            $"Mode      {(_tablet ? "tablet" : "laptop")}, effects {(_effectsOn ? "on" : "off")}, {scale * 100:0}% scale",
            $"Page      {Surface.Document.Strokes.Count} strokes, zoom {Surface.Zoom * 100:0}%, turned {Surface.RotationDegrees:0}°",
            $"Pan/zoom  {PanLine()}",
            $"Tiles     {d.TilesDrawn} on screen, {d.TilesInMemory} in memory",
            $"Sharp     {d.Sharpness}",
            $"Saving    {SaveLine()}",
            $"Start     {(double.IsNaN(_startupMs) ? "-" : $"{_startupMs:0} ms to the last page")}, file read in {_store?.LastLoadMs ?? 0:0} ms",
            "Recent",
        };
        lines.AddRange(Enumerable.Reverse(d.RecentEvents.ToList()).Select(e => "  " + e));
        _hudText.Text = string.Join("\n", lines);
    }

    private string PanLine()
    {
        var (median, p95, n) = Surface.Diagnostics.PanStats();
        return n == 0 ? "move the page to measure" : $"{median:0.0} ms median, {p95:0.0} ms p95 per frame ({n})";
    }

    private string SaveLine()
    {
        if (_store is null) return _storeStatus;
        if (_store.SavesCompleted == 0) return $"{_store.Pending} change(s) waiting";
        double ago = (DateTime.UtcNow - _store.LastSaved).TotalSeconds;
        return $"{_store.Pending} waiting, last write {ago:0.0} s ago ({_store.LastSaveMs:0} ms)";
    }

    private string ReportText()
    {
        double scale = Root.XamlRoot?.RasterizationScale ?? 1;
        string extra =
            $"Display scale: {scale * 100:0}%, canvas {Stage.ActualWidth:0}x{Stage.ActualHeight:0} DIPs\n" +
            $"Posture now: {(_tablet ? "tablet" : "laptop")}, UI effects {(_effectsOn ? "on" : "off")}\n" +
            $"Prediction {(Surface.Prediction ? "on" : "off")}, present on every pen report {(Surface.DirectPresent ? "on" : "off")}, " +
            $"pen buttons swapped {(Surface.SwapPenButtons ? "yes" : "no")}\n" +
            $"Strokes on page: {Surface.Document.Strokes.Count}, paper {Surface.Settings.Layout} / {Surface.Settings.Pattern} / {Surface.Settings.Size}\n" +
            $"Start to last page: {(double.IsNaN(_startupMs) ? "not measured" : $"{_startupMs:0} ms")}, notebook read in {_store?.LastLoadMs ?? 0:0} ms\n" +
            $"Start steps (ms): {Platform.StartupTrace.Summary()}\n" +
            $"Saving: {SaveLine()}\n" +
            $"Notebook file: {_store?.FilePath ?? _storeStatus}\n" +
            $"Squagle {AppVersion}, session started {_sessionStart:yyyy-MM-dd HH:mm:ss}";
        return Surface.Diagnostics.BuildReport(extra);
    }

    private void CopyReport()
    {
        var package = new DataPackage();
        package.SetText(ReportText());
        SaveReport();
        Clipboard.SetContent(package);
        _copyButton.Content = "Copied";
        var reset = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        reset.Tick += (_, _) => { reset.Stop(); _copyButton.Content = "Copy report"; };
        reset.Start();
    }

    // ---------------------------------------------------------------- zoom badge

    private void BuildZoomBadge()
    {
        _zoomText = new TextBlock { FontSize = 12, Foreground = B(C(0xFFB8B4AD)) };
        _zoomBadge = new Border
        {
            Child = _zoomText,
            Padding = new Thickness(10, 4, 10, 5),
            CornerRadius = new CornerRadius(8),
            Background = B(RaisedColor),
            BorderBrush = B(LineColor),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(16, 14, 16, 14),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Opacity = 0,
            IsHitTestVisible = false,
        };
        Stage.Children.Insert(1, _zoomBadge);
    }

    private void ShowZoomBadge()
    {
        // Zoom appears only while moving the page, then fades: no permanent status bar.
        float deg = Surface.RotationDegrees;
        _zoomText.Text = MathF.Abs(deg) < 0.5f ? $"{Surface.Zoom * 100:0}%" : $"{Surface.Zoom * 100:0}%  ·  {deg:0}°";
        _zoomBadge.Opacity = 1;
        _zoomHideTimer.Stop();
        _zoomHideTimer.Start();
    }

    // ---------------------------------------------------------------- notebook

    private void OpenNotebook()
    {
        try
        {
            InitLibrary();
        }
        catch (Exception ex)
        {
            App.LogCrash("open notebook", ex);
            _store = null;
            _page = null;
            _storeStatus = "NOT SAVING: " + ex.Message;
            SetPathText("", "", "Not saving. Restart Squagle");
            Surface.Diagnostics.Log("Could not open the notebook: " + ex.Message);
        }
    }

    private void CloseNotebook()
    {
        try
        {
            ShutdownLibrary();
        }
        catch (Exception ex)
        {
            App.LogCrash("close notebook", ex);
        }
        _store = null;
    }

    private void OnViewChanged(bool settled)
    {
        ShowZoomBadge();
        if (_store is not null && _page is not null) _store.SaveView(_page.Id, Surface.View);
    }

    /// <summary>Ends the app the hard way, like a crash or power cut, to check that the last second of ink was saved.</summary>
    private void ForceQuit()
    {
        System.Diagnostics.Process.GetCurrentProcess().Kill();
    }

    // ---------------------------------------------------------------- paper

    private readonly List<(RadioMenuFlyoutItem Item, Func<PageSettings, bool> IsOn)> _paperItems = new();

    private Border BuildPaperButton()
    {
        var menu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft };
        void Item(string text, string group, Func<PageSettings, bool> isOn, Func<PageSettings, PageSettings> apply)
        {
            var item = new RadioMenuFlyoutItem { Text = text, GroupName = group };
            item.Click += (_, _) => ApplyPaper(apply);
            menu.Items.Add(item);
            _paperItems.Add((item, isOn));
        }
        void SubItem(MenuFlyoutSubItem parent, string text, string group, Func<PageSettings, bool> isOn, Func<PageSettings, PageSettings> apply)
        {
            var item = new RadioMenuFlyoutItem { Text = text, GroupName = group };
            item.Click += (_, _) => ApplyPaper(apply);
            parent.Items.Add(item);
            _paperItems.Add((item, isOn));
        }

        // Where a change goes: the open page (default), its section, or the whole notebook.
        var scope = new MenuFlyoutSubItem { Text = "Apply changes to" };
        foreach (var (label, value) in new[] { ("This page", 0), ("This section", 1), ("Whole notebook", 2) })
        {
            var item = new RadioMenuFlyoutItem { Text = label, GroupName = "scope", IsChecked = value == 0 };
            int v = value;
            item.Click += (_, _) => { _paperScope = v; scope.Text = "Apply changes to: " + label.ToLowerInvariant(); };
            scope.Items.Add(item);
        }
        scope.Text = "Apply changes to: this page";
        menu.Items.Add(scope);
        menu.Items.Add(new MenuFlyoutSeparator());
        Item("Pages", "layout", s => s.Layout == PageLayout.Pages, s => s with { Layout = PageLayout.Pages });
        Item("Infinite canvas", "layout", s => s.Layout == PageLayout.Infinite, s => s with { Layout = PageLayout.Infinite });
        menu.Items.Add(new MenuFlyoutSeparator());
        var patterns = new MenuFlyoutSubItem { Text = "Paper pattern" };
        void Pattern(string text, PaperPattern p) => SubItem(patterns, text, "pattern", s => s.Pattern == p, s => s with { Pattern = p });
        Pattern("Engineering grid, 5 mm", PaperPattern.EngineeringGrid);
        Pattern("Square grid, 5 mm", PaperPattern.Grid5mm);
        Pattern("Square grid, 1/4 inch", PaperPattern.GridQuarterInch);
        Pattern("Graph paper with axes", PaperPattern.GraphAxes);
        Pattern("Lined, college rule", PaperPattern.Lined);
        Pattern("Lined, wide rule", PaperPattern.LinedWide);
        Pattern("Dots, 5 mm", PaperPattern.Dots);
        Pattern("Isometric", PaperPattern.Isometric);
        Pattern("Semi-log", PaperPattern.SemiLog);
        Pattern("Log-log", PaperPattern.LogLog);
        Pattern("Polar", PaperPattern.Polar);
        Pattern("Blank", PaperPattern.Blank);
        menu.Items.Add(patterns);
        var layouts = new MenuFlyoutSubItem { Text = "Page layout" };
        void Layout(string text, PageTemplate t) => SubItem(layouts, text, "template", s => s.Template == t, s => s with { Template = t });
        Layout("None", PageTemplate.None);
        Layout("Cornell notes", PageTemplate.Cornell);
        Layout("Problem set: given, find, solution, answer", PageTemplate.ProblemSet);
        Layout("Lab report", PageTemplate.LabReport);
        Layout("Lecture notes: course, date, topic", PageTemplate.LectureNotes);
        Layout("Weekly planner", PageTemplate.WeeklyPlanner);
        Layout("Drawing frame: zones A-F, 1-8 (ISO 5457)", PageTemplate.DrawingFrame);
        menu.Items.Add(layouts);
        menu.Items.Add(new MenuFlyoutSeparator());
        Item("Letter (8.5 x 11 in)", "size", s => s.Size == PaperSize.Letter, s => s with { Size = PaperSize.Letter });
        Item("A4 (210 x 297 mm)", "size", s => s.Size == PaperSize.A4, s => s with { Size = PaperSize.A4 });
        menu.Opening += (_, _) => UpdatePaperChecks();

        var button = ChromeButton(Icon("paper", TextColor));
        button.Flyout = menu;
        return Ring(button, "Paper and template");
    }

    private int _paperScope;

    /// <summary>Applies one paper change to the open page, and to its section or notebook when chosen.</summary>
    private void ApplyPaper(Func<PageSettings, PageSettings> change)
    {
        SetPaper(change(Surface.Settings));
        if (_paperScope == 0 || _store is null || _page is null) return;
        string? section = _paperScope == 1 ? _store.SectionOf(_page.Id) : null;
        int n = _store.ApplySettings(section, change);
        ShowNotice(n == 0 ? "All pages already use it" : $"Changed {n} page{(n == 1 ? "" : "s")} in this {(_paperScope == 1 ? "section" : "notebook")}");
    }

    private void SetPaper(PageSettings settings)
    {
        Surface.Settings = settings;
        if (_store is not null && _page is not null) _store.SaveSettings(_page.Id, settings);
        UpdatePaperChecks();
        Surface.Diagnostics.Log($"Paper: {settings.Layout}, {settings.Pattern}, {settings.Size}, {settings.Template}");
    }

    private void UpdatePaperChecks()
    {
        foreach (var (item, isOn) in _paperItems) item.IsChecked = isOn(Surface.Settings);
    }

    // ---------------------------------------------------------------- editing (M2)

    private ToggleButton _snapToggle = null!;
    private ToggleButton _measureToggle = null!;

    /// <summary>A precision toggle: yellow icon and underline when on, like the grid.</summary>
    private Border YellowToggle(string iconKey, string label, bool initial, Action<bool> changed, out ToggleButton toggle)
    {
        var icon = Icon(iconKey, initial ? YellowColor : TextColor);
        var underline = new Rectangle
        {
            Height = 2, RadiusX = 1, RadiusY = 1, Fill = B(YellowColor),
            Margin = new Thickness(10, 0, 10, 3), VerticalAlignment = VerticalAlignment.Bottom,
            Visibility = initial ? Visibility.Visible : Visibility.Collapsed,
        };
        var content = new Grid { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch };
        content.Children.Add(new Grid { Children = { icon }, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        content.Children.Add(underline);
        var t = new ToggleButton
        {
            Content = content, IsChecked = initial, Padding = new Thickness(0), CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch,
        };
        Neutralize(t);
        void Apply(bool on)
        {
            SetIconColor(icon, on ? YellowColor : TextColor);
            underline.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            changed(on);
        }
        t.Checked += (_, _) => Apply(true);
        t.Unchecked += (_, _) => Apply(false);
        toggle = t;
        return Ring(t, label);
    }

    private FrameworkElement _rulerIcon = null!;

    private Border BuildRulerButton()
    {
        var menu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft };
        var ruler = new RadioMenuFlyoutItem { Text = "Ruler (R)", GroupName = "ruler" };
        var protractor = new RadioMenuFlyoutItem { Text = "Protractor", GroupName = "ruler" };
        var none = new RadioMenuFlyoutItem { Text = "Hide", GroupName = "ruler" };
        ruler.Click += (_, _) => SetRuler(RulerKind.Ruler);
        protractor.Click += (_, _) => SetRuler(RulerKind.Protractor);
        none.Click += (_, _) => SetRuler(RulerKind.None);
        menu.Items.Add(ruler);
        menu.Items.Add(protractor);
        menu.Items.Add(none);
        menu.Items.Add(new MenuFlyoutSeparator());
        var table = new MenuFlyoutItem { Text = "Periodic table (Ctrl E)" };
        table.Click += (_, _) => TogglePeriodicTable();
        menu.Items.Add(table);
        menu.Opening += (_, _) =>
        {
            ruler.IsChecked = Surface.Ruler == RulerKind.Ruler;
            protractor.IsChecked = Surface.Ruler == RulerKind.Protractor;
            none.IsChecked = Surface.Ruler == RulerKind.None;
        };
        _rulerIcon = Icon("ruler", TextColor);
        var button = ChromeButton(_rulerIcon);
        button.Flyout = menu;
        return Ring(button, "Instruments: ruler (R), protractor, periodic table (Ctrl E)");
    }

    private void SetRuler(RulerKind kind)
    {
        Surface.Ruler = kind;
        SetIconColor(_rulerIcon, kind == RulerKind.None ? TextColor : YellowColor);
        Surface.Diagnostics.Log(kind == RulerKind.None ? "Ruler hidden" : $"{kind} shown: move it with one finger, turn it with two");
    }

    private void ShowEraserOptions(FrameworkElement anchor)
    {
        var menu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight };
        void Item(string text, string group, bool on, Action apply)
        {
            var item = new RadioMenuFlyoutItem { Text = text, GroupName = group, IsChecked = on };
            item.Click += (_, _) => apply();
            menu.Items.Add(item);
        }
        Item("Whole strokes", "mode", !Surface.PixelEraser, () => Surface.PixelEraser = false);
        Item("Only what it touches", "mode", Surface.PixelEraser, () => Surface.PixelEraser = true);
        menu.Items.Add(new MenuFlyoutSeparator());
        Item("Small", "size", Surface.EraserSize == 6, () => Surface.EraserSize = 6);
        Item("Medium", "size", Surface.EraserSize == 10, () => Surface.EraserSize = 10);
        Item("Large", "size", Surface.EraserSize == 20, () => Surface.EraserSize = 20);
        menu.ShowAt(anchor);
    }

    // The selection bar floats above a lasso selection.
    private Border? _selectionBar;
    private Button? _dashButton, _fillButton, _arrowButton, _ticksButton, _gridButton, _tangentButton, _areaButton,
        _groupButton, _ungroupButton, _mergeButton, _mirrorButton;

    private void CycleShapeStyle(Func<Squagle.Objects.SmartStyle, Squagle.Objects.SmartStyle> next, string what)
    {
        if (Surface.SelectedShape is not { } shape) return;
        var style = next(shape.Style);
        Surface.SetShapeStyle(style);
        string state = what switch
        {
            "Line" => style.Dash switch { Squagle.Objects.DashStyle.CentreLine => "centre line", var d => d.ToString().ToLowerInvariant() },
            "Fill" => style.Fill switch { Squagle.Objects.FillStyle.Solid => "shade", var f => f.ToString().ToLowerInvariant() },
            _ => (style.ArrowStart, style.ArrowEnd) switch { (true, true) => "both ends", (false, true) => "end", _ => "none" },
        };
        ShowNotice($"{what}: {state}");
        _propsBuiltFor = null;
        UpdateInspector();
    }
    private Button? _editButton;
    private Button? _convertButton;
    private Button? _runButton;
    private Button? _plotButton;

    /// <summary>
    /// The selection chip: one row of icon actions on a raised surface with a 1 px border, above and left of the
    /// selection. Edit, Run and Convert appear only when they apply, so at most six show at once; Copy and Cut
    /// live under More (and on Ctrl C / Ctrl X).
    /// </summary>
    private Border BuildSelectionBar()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 0 };
        Button IconButton(string icon, string tip, Action onClick)
        {
            var b = ChromeButton(Icon(icon, TextColor));
            b.Width = _tablet ? 44 : 40;
            b.Height = _tablet ? 44 : 40;
            b.HorizontalAlignment = HorizontalAlignment.Left;
            b.Click += (_, _) => onClick();
            ToolTipService.SetToolTip(b, tip);
            AutomationProperties.SetName(b, tip);
            row.Children.Add(b);
            return b;
        }
        _editButton = IconButton("edit", "Edit the text, formula, calculation, plot or code", () => Surface.EditSelection());
        _plotButton = IconButton("plot", "Plot this formula", () => ShowNotice(Surface.PlotSelectedMath()));
        _runButton = IconButton("run", "Run this Python code with the Python on this PC", () => _ = RunSelectedPythonAsync());
        var convert = IconButton("convert", "Convert handwriting to typed text or LaTeX", () => { });
        var convertMenu = new MenuFlyout();
        var toText = new MenuFlyoutItem { Text = "Handwriting to text" };
        toText.Click += (_, _) => _ = ConvertSelectionToTextAsync();
        var toLatex = new MenuFlyoutItem { Text = "Handwriting to LaTeX formula" };
        toLatex.Click += (_, _) => _ = ConvertSelectionToFormulaAsync();
        convertMenu.Items.Add(toText);
        convertMenu.Items.Add(toLatex);
        var toPlot = new MenuFlyoutItem { Text = "Handwriting to plot (y = ...)" };
        toPlot.Click += (_, _) => _ = ConvertSelectionToPlotAsync();
        convertMenu.Items.Add(toPlot);
        convert.Flyout = convertMenu;
        _convertMenu = convertMenu;
        _convertButton = convert;
        // Several objects: Group first (the reason you lasso several parts), then Merge. A group: Ungroup first.
        _groupButton = IconButton("group", "Group (Ctrl G)", () => Surface.GroupSelection());
        _ungroupButton = IconButton("ungroup", "Ungroup (Ctrl Shift G)", () => Surface.UngroupSelection());
        _mergeButton = IconButton("merge", "Merge outlines: union, subtract, intersect", () => { });
        var mergeMenu = new MenuFlyout();
        foreach (var (label, op) in new[] { ("Union (join)", Squagle.Precision.MergeOp.Union), ("Subtract the others from the lowest", Squagle.Precision.MergeOp.Subtract), ("Intersect (common area)", Squagle.Precision.MergeOp.Intersect) })
            AddMenu(mergeMenu, label, () =>
            {
                if (Surface.MergeSelection(op) is { } area) ShowNotice($"Merged: area {Squagle.Objects.Curves.Sig3(area)} mm²");
                else ShowNotice("Nothing left after the merge");
                _propsBuiltFor = null; UpdateInspector();
            });
        _mergeButton.Flyout = mergeMenu;
        // Shape chip (placement audit): style changes come first, since they happen right after drawing.
        _dashButton = IconButton("dash", "Line: solid, dashed, dotted, centre line", () => CycleShapeStyle(s => s with { Dash = (Squagle.Objects.DashStyle)(((int)s.Dash + 1) % 4) }, "Line"));
        _fillButton = IconButton("fill", "Fill: none, shade, hatch", () => CycleShapeStyle(s => s with { Fill = (Squagle.Objects.FillStyle)(((int)s.Fill + 1) % 3) }, "Fill"));
        _arrowButton = IconButton("arrow", "Arrowheads: none, end, both ends", () => CycleShapeStyle(Squagle.Precision.Arrowheads.Cycle, "Arrows"));
        _mirrorButton = IconButton("mirror", "Mirror copy: tap a line to mirror across it, or anywhere for a vertical mirror", () =>
        {
            ShowNotice("Tap the mirror line, or anywhere for a vertical mirror there");
            Surface.PlaceNextTap = world => Surface.MirrorSelectionAt(world);
        });
        // Curve chip: tangent and area come first (the grade is the handle on the curve itself).
        _tangentButton = IconButton("tangent", "Tangent: tap a point on the curve", () =>
        {
            ShowNotice("Tap the point on the curve for the tangent");
            Surface.PlaceNextTap = world => { if (!Surface.AddTangent(world)) ShowNotice("Select a curve first"); };
        });
        _areaButton = IconButton("area", "Area under the curve: tap the two limits", () =>
        {
            ShowNotice("Tap the first limit on the curve");
            Surface.PlaceNextTap = a =>
            {
                ShowNotice("Tap the second limit");
                Surface.PlaceNextTap = b =>
                {
                    if (Surface.AddAreaUnder(a, b) is { } area)
                        ShowNotice("Area = " + Squagle.Objects.Curves.Sig3(area) + " square units (one unit = one tick)");
                };
            };
        });
        // Graph chip: tick step and grid, in place of line style.
        _ticksButton = IconButton("measure", "Ticks: 5, 10, 20 mm", () =>
        {
            if (Surface.SelectedShape?.Graph is not { } g) return;
            var next = g with { Tick = Squagle.Objects.Graphs.NextTick(g.Tick) };
            Surface.SetGraph(next);
            ShowNotice("Ticks: " + Squagle.Objects.Graphs.TickLabel(next.Tick));
            _propsBuiltFor = null; UpdateInspector();
        });
        _gridButton = IconButton("grid", "Grid lines on or off", () =>
        {
            if (Surface.SelectedShape?.Graph is not { } g) return;
            Surface.SetGraph(g with { Grid = !g.Grid });
            ShowNotice(g.Grid ? "Grid: off" : "Grid: on");
            _propsBuiltFor = null; UpdateInspector();
        });
        IconButton("duplicate", "Duplicate (Ctrl D)", () => Surface.DuplicateSelection());
        var colour = IconButton("colour", "Colour", () => { });
        var flyout = new Flyout();
        flyout.Opening += (_, _) => flyout.Content = ColourGrid(c => { Surface.RecolorSelection(c); flyout.Hide(); });
        colour.Flyout = flyout;
        var thickness = IconButton("thickness", "Line thickness", () => { });
        var widths = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var widthFlyout = new Flyout { Content = widths };
        foreach (var (name, w) in new[] { ("Fine", 1.2f), ("Thin", 2f), ("Medium", 3f), ("Thick", 5f), ("Bold", 8f) })
        {
            var b = new Button
            {
                Width = 44, Height = 40, Padding = new Thickness(0), CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(0),
                Content = new Rectangle { Width = 26, Height = Math.Max(1, w), Fill = B(TextColor) },
            };
            Neutralize(b);
            ToolTipService.SetToolTip(b, name);
            AutomationProperties.SetName(b, name);
            b.Click += (_, _) => { Surface.RewidthSelection(w); widthFlyout.Hide(); };
            widths.Children.Add(b);
        }
        thickness.Flyout = widthFlyout;
        IconButton("delete", "Delete (Del)", () => Surface.DeleteSelection());
        var more = IconButton("more", "More", () => { });
        var moreMenu = new MenuFlyout();
        AddMenu(moreMenu, "Copy (Ctrl C)", () => Surface.CopySelection());
        AddMenu(moreMenu, "Cut (Ctrl X)", () => Surface.CutSelection());
        AddMenu(moreMenu, "Select all (Ctrl A)", () => Surface.SelectAll());
        more.Flyout = moreMenu;

        return RaisedPanel(row, new Thickness(2), Visibility.Collapsed);
    }

    private void PlaceSelectionBar()
    {
        if (_selectionBar is null)
        {
            _selectionBar = BuildSelectionBar();
            WheelLayer.Children.Insert(0, _selectionBar);
        }
        if (Surface.SelectionScreenBounds is not { } r)
        {
            if (_selectionBar.Visibility == Visibility.Visible) AnimateOut(_selectionBar, 6);
            HideInspector();
            return;
        }
        if (_selectionBar.Visibility != Visibility.Visible || _selectionBar.Opacity < 1) AnimateIn(_selectionBar, 6);
        if (_editButton is not null)
            _editButton.Visibility = Surface.CanEditSelection ? Visibility.Visible : Visibility.Collapsed;
        if (_plotButton is not null)
            _plotButton.Visibility = Surface.CanPlotSelection ? Visibility.Visible : Visibility.Collapsed;
        if (_runButton is not null)
            _runButton.Visibility = Surface.SelectedPythonBlock is not null ? Visibility.Visible : Visibility.Collapsed;
        var shape = Surface.SelectedShape;
        var graph = shape?.Graph;
        if (graph is not null) shape = null;
        bool curve = shape?.Curve is not null;
        bool many = Surface.CanGroup, isGroup = Surface.SelectionIsGroup;
        if (_groupButton is not null) _groupButton.Visibility = many ? Visibility.Visible : Visibility.Collapsed;
        if (_ungroupButton is not null) _ungroupButton.Visibility = isGroup ? Visibility.Visible : Visibility.Collapsed;
        if (_mergeButton is not null) _mergeButton.Visibility = Surface.CanMerge ? Visibility.Visible : Visibility.Collapsed;
        if (_mirrorButton is not null) _mirrorButton.Visibility = (shape is not null && graph is null) || isGroup ? Visibility.Visible : Visibility.Collapsed;
        if (_tangentButton is not null) _tangentButton.Visibility = curve ? Visibility.Visible : Visibility.Collapsed;
        if (_areaButton is not null) _areaButton.Visibility = curve ? Visibility.Visible : Visibility.Collapsed;
        static Visibility Show(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
        if (_dashButton is not null) _dashButton.Visibility = Show(shape is not null);
        if (_fillButton is not null) _fillButton.Visibility = Show(shape is { Geometry.IsClosed: true });
        if (_arrowButton is not null) _arrowButton.Visibility = Show(shape is { Geometry.IsClosed: false, Curve: null });
        if (_ticksButton is not null) _ticksButton.Visibility = Show(graph is not null);
        if (_gridButton is not null) _gridButton.Visibility = Show(graph is { Axes: not Squagle.Objects.GraphAxes.ThreeAxis });
        if (_convertButton is not null)
            _convertButton.Visibility = Surface.SelectedInk.Any(s => !s.IsShape) ? Visibility.Visible : Visibility.Collapsed;
        _selectionBar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = _selectionBar.DesiredSize;
        // Above and left of the selection: the right hand covers below-right of the pen tip. The chip ends left
        // of the rotate handle (top centre) so the two never overlap.
        double x = Math.Min(r.X - size.Width / 2, r.X + r.Width / 2 - 28 - size.Width);
        double y = r.Y - size.Height - 12;
        if (y < 8) y = r.Y + r.Height + 16;
        x = Math.Clamp(x, 8, Math.Max(8, Stage.ActualWidth - size.Width - 8));
        y = Math.Clamp(y, 8, Math.Max(8, Stage.ActualHeight - size.Height - 8));
        Canvas.SetLeft(_selectionBar, x);
        Canvas.SetTop(_selectionBar, y);
        UpdateInspector();
    }

    // ---------------------------------------------------------------- modes

    private void ApplyEffects(bool on)
    {
        _effectsOn = on;
        // v0.14: no Mica or acrylic. Wallpaper tint changes contrast from day to day; the shell is flat graphite.
        // The setting now only controls motion.
        SystemBackdrop = null;
        Root.Background = B(WindowColor);
        if (_wheelDisc is not null) _wheelDisc.Fill = B(RaisedColor);
        if (_wheel is not null)
        {
            _wheel.OpacityTransition = on ? new ScalarTransition { Duration = TimeSpan.FromMilliseconds(120) } : null;
            _wheel.ScaleTransition = on ? new Vector3Transition { Duration = TimeSpan.FromMilliseconds(120) } : null;
        }
        _zoomBadge.OpacityTransition = on ? new ScalarTransition { Duration = TimeSpan.FromMilliseconds(250) } : null;
        UpdateBucket();
    }

    private void CheckPosture()
    {
        bool tablet = NativeMethods.IsTabletPosture();
        if (tablet == _tablet) return;
        _tablet = tablet;
        Surface.Diagnostics.Log($"Switched to {(tablet ? "tablet" : "laptop")} mode");
        ApplyPosture();
    }

    private void ApplyPosture()
    {
        // Tablet: 48 px bar with 44 px touch targets. Laptop: 44 px bar, 40 px targets.
        TopBar.Height = _tablet ? 48 : 44;
        foreach (var ring in _sizedRings)
        {
            // v2: 36 px tiles on a 40 px pitch (44 in tablet mode for touch).
            ring.Width = _tablet ? 44 : 36;
            ring.Height = _tablet ? 44 : 36;
            ring.Margin = new Thickness(_tablet ? 1 : 2, 0, _tablet ? 1 : 2, 0);
        }
        if (_commandLabel is not null) FitCentre();
        ApplyRailWidth();
        UpdateBucket();
    }

    private void UpdateBucket() =>
        Surface.Diagnostics.CurrentBucket = $"{(_tablet ? "tablet" : "laptop")}, effects {(_effectsOn ? "on" : "off")}";

    private void ToggleFullScreen()
    {
        if (AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen)
            AppWindow.SetPresenter(AppWindowPresenterKind.Overlapped);
        else
            AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
    }

    // ---------------------------------------------------------------- insert

    /// <summary>Insert (top left, beside the paper tools): pictures from a file, the camera or the clipboard.</summary>
    private Border BuildInsertButton()
    {
        var menu = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
        void Item(string text, Action onClick)
        {
            var item = new MenuFlyoutItem { Text = text };
            item.Click += (_, _) => onClick();
            menu.Items.Add(item);
        }
        Item("Text (T)", () => SelectTool("text"));
        Item("LaTeX formula (M)", () => SelectTool("latex"));
        Item("Graph of y = f(x)", () => Surface.InsertPanelBlock(Ink.BlockKind.Plot));
        Item("3D graph of z = f(x, y)", () => Surface.InsertPanelBlock(Ink.BlockKind.Graph3D));
        Item("3D vectors", Insert3DVectors);
        Item("3D solid", Insert3DSolid);
        Item("Moving scene...", () => OpenSceneMenu(Surface));
        Item("Calculation", () => Surface.InsertPanelBlock(Ink.BlockKind.Calc));
        Item("Code (Python, MATLAB, C)", () => Surface.InsertPanelBlock(Ink.BlockKind.Code));
        Item("Periodic table (Ctrl+E)", TogglePeriodicTable);
        menu.Items.Add(new MenuFlyoutSeparator());
        Item("Shapes and engineering symbols...", () => OpenShapeMenu(Surface, null));
        menu.Items.Add(new MenuFlyoutSeparator());
        Item("Formula sheet for this notebook", () => { if (_store is { } nb) _ = MakeFormulaSheetAsync(nb); });

        var button = ChromeButton(Icon("plus", TextColor));
        button.Flyout = menu;
        return Ring(button, "Insert: text, LaTeX, graph, 3D graph, moving scene, calculation, code, periodic table or a symbol");
    }

    private async Task InsertPictureFromFileAsync()
    {
        try
        {
            var picker = new Windows.Storage.Pickers.FileOpenPicker
            {
                SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.PicturesLibrary,
                ViewMode = Windows.Storage.Pickers.PickerViewMode.Thumbnail,
            };
            foreach (var ext in new[] { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".heic" })
                picker.FileTypeFilter.Add(ext);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            var files = await picker.PickMultipleFilesAsync();
            foreach (var file in files) await Surface.InsertPictureFileAsync(file);
        }
        catch (Exception ex)
        {
            Surface.Diagnostics.Log("Picture picker failed: " + ex.Message);
            ShowNotice("Couldn't open the picture picker.");
        }
    }

    private async Task InsertPhotoAsync()
    {
        try
        {
            var camera = new Microsoft.Windows.Media.Capture.CameraCaptureUI(AppWindow.Id);
            camera.PhotoSettings.Format = Microsoft.Windows.Media.Capture.CameraCaptureUIPhotoFormat.Jpeg;
            camera.PhotoSettings.AllowCropping = true;
            var file = await camera.CaptureFileAsync(Microsoft.Windows.Media.Capture.CameraCaptureUIMode.Photo);
            if (file is not null) await Surface.InsertPictureFileAsync(file);
        }
        catch (Exception ex)
        {
            Surface.Diagnostics.Log("Camera failed: " + ex.Message);
            ShowNotice("The camera isn't available.");
        }
    }

    private Border? _notice;
    private readonly DispatcherTimer _noticeTimer = new() { Interval = TimeSpan.FromSeconds(3.5) };

    /// <summary>A short message at the bottom of the page that fades on its own.</summary>
    private void ShowNotice(string message)
    {
        if (_notice is null)
        {
            _notice = new Border
            {
                Background = B(RaisedColor),
                BorderBrush = B(LineColor),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(14, 8, 14, 9),
                Child = new TextBlock { FontSize = 13, Foreground = B(TextColor), TextWrapping = TextWrapping.Wrap },
                IsHitTestVisible = false,
            };
            WheelLayer.Children.Add(_notice);
            _noticeTimer.Tick += (_, _) => { _noticeTimer.Stop(); AnimateOut(_notice!); };
        }
        ((TextBlock)_notice.Child).Text = message;
        _notice.MaxWidth = Math.Max(240, Math.Min(560, Stage.ActualWidth - 16));
        _noticeTimer.Interval = TimeSpan.FromSeconds(Math.Max(3.5, message.Length / 15.0)); // long enough to read
        if (_notice.Visibility != Visibility.Visible || _notice.Opacity < 1) AnimateIn(_notice);
        _notice.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(_notice, Math.Max(8, (Stage.ActualWidth - _notice.DesiredSize.Width) / 2));
        Canvas.SetTop(_notice, Math.Max(8, Stage.ActualHeight - _notice.DesiredSize.Height - 32));
        _noticeTimer.Stop();
        _noticeTimer.Start();
    }

    // ---------------------------------------------------------------- keyboard

    private void AddKeyboardShortcuts()
    {
        Root.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
        Accel(VirtualKey.Z, VirtualKeyModifiers.Control, () => Surface.Undo());
        Accel(VirtualKey.Y, VirtualKeyModifiers.Control, () => Surface.Redo());
        Accel(VirtualKey.Z, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, () => Surface.Redo());
        Accel(VirtualKey.P, VirtualKeyModifiers.None, () => SelectTool("pen-0"));
        Accel(VirtualKey.H, VirtualKeyModifiers.None, () => SelectTool("highlighter"));
        Accel(VirtualKey.E, VirtualKeyModifiers.None, () => SelectTool("eraser"));
        Accel(VirtualKey.V, VirtualKeyModifiers.None, () => SelectTool("lasso"));
        Accel(VirtualKey.T, VirtualKeyModifiers.None, () => SelectTool("text"));
        Accel(VirtualKey.M, VirtualKeyModifiers.None, () => SelectTool("latex"));
        Accel(VirtualKey.G, VirtualKeyModifiers.None, () => _gridToggle.IsChecked = _gridToggle.IsChecked != true);
        Accel(VirtualKey.Delete, VirtualKeyModifiers.None, () => Surface.DeleteSelection());
        Accel(VirtualKey.C, VirtualKeyModifiers.Control, () => Surface.CopySelection());
        Accel(VirtualKey.X, VirtualKeyModifiers.Control, () => Surface.CutSelection());
        Accel(VirtualKey.V, VirtualKeyModifiers.Control, () => _ = Surface.PasteAsync());
        Accel(VirtualKey.D, VirtualKeyModifiers.Control, () => Surface.DuplicateSelection());
        Accel(VirtualKey.G, VirtualKeyModifiers.Control, () => Surface.GroupSelection());
        Accel(VirtualKey.G, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, () => Surface.UngroupSelection());
        Accel(VirtualKey.A, VirtualKeyModifiers.Control, () => Surface.SelectAll());
        Accel(VirtualKey.S, VirtualKeyModifiers.None, () => _snapToggle.IsChecked = _snapToggle.IsChecked != true);
        Accel(VirtualKey.D, VirtualKeyModifiers.None, () => _measureToggle.IsChecked = _measureToggle.IsChecked != true);
        Accel(VirtualKey.N, VirtualKeyModifiers.None, ChangeNumber);
        Accel(VirtualKey.Number3, VirtualKeyModifiers.None, Turn3DGraph);
        Accel(VirtualKey.F7, VirtualKeyModifiers.None, CheckNow);
        Accel(VirtualKey.F7, VirtualKeyModifiers.Shift, NextMark);
        Accel(VirtualKey.F8, VirtualKeyModifiers.None, () => _orthoToggle.IsChecked = _orthoToggle.IsChecked != true);
        Accel(VirtualKey.R, VirtualKeyModifiers.None, () => SetRuler(Surface.Ruler == RulerKind.None ? RulerKind.Ruler : RulerKind.None));
        Accel(VirtualKey.Escape, VirtualKeyModifiers.None, () => { if (SettingsOpen) { if (_settingsSearch.Text.Length > 0) _settingsSearch.Text = ""; else CloseSettings(); return; } if (StopWatching()) return; CloseWheel(); Surface.PlaceNextTap = null; Surface.ClearSelection(); });
        Accel(VirtualKey.Number0, VirtualKeyModifiers.Control, () => Surface.ResetView());
        Accel(VirtualKey.F11, VirtualKeyModifiers.None, ToggleFullScreen);
        Accel(VirtualKey.K, VirtualKeyModifiers.Control, OpenSearch);
        Accel(VirtualKey.F, VirtualKeyModifiers.Control, OpenSearch);
        Accel(VirtualKey.T, VirtualKeyModifiers.Control, () => _ = NewPageAsync());
        Accel(VirtualKey.W, VirtualKeyModifiers.Control, () => { if (_active is not null) _ = CloseTabAsync(_active); });
        Accel(VirtualKey.Tab, VirtualKeyModifiers.Control, () => _ = CycleTabAsync(1));
        Accel(VirtualKey.Tab, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, () => _ = CycleTabAsync(-1));
        Accel(VirtualKey.E, VirtualKeyModifiers.Control, TogglePeriodicTable);
        Accel(VirtualKey.T, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, ToggleTable);
        Accel(VirtualKey.L, VirtualKeyModifiers.Control, ToggleLibrary);
        Accel(VirtualKey.H, VirtualKeyModifiers.Control, ToggleHome);
        Accel(VirtualKey.H, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, () => OpenHistory());
        Accel(VirtualKey.P, VirtualKeyModifiers.Control, () => _ = ExportPdfAsync());
        Accel((VirtualKey)188, VirtualKeyModifiers.Control, () => { if (SettingsOpen) CloseSettings(); else _ = OpenSettingsAsync(); }); // Ctrl+, (VK_OEM_COMMA)
        Accel(VirtualKey.F12, VirtualKeyModifiers.None, () => _diagToggle.IsChecked = _diagToggle.IsChecked != true);
    }

    private void Accel(VirtualKey key, VirtualKeyModifiers modifiers, Action action)
    {
        var accelerator = new KeyboardAccelerator { Key = key, Modifiers = modifiers };
        accelerator.Invoked += (_, e) =>
        {
            // While typing, keys belong to the text box (its own copy, paste, undo and letters).
            if (FocusManager.GetFocusedElement(Root.XamlRoot) is TextBox) return;
            // The settings page covers the canvas: only Esc and Ctrl+, act there, so letters never switch tools.
            if (SettingsOpen && key != VirtualKey.Escape && key != (VirtualKey)188) return;
            if (HiddenByTable(key)) return;
            action();
            e.Handled = true;
        };
        Root.KeyboardAccelerators.Add(accelerator);
    }
}
