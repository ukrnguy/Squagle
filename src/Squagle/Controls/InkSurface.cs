using System.Diagnostics;
using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Squagle.Ink;
using Squagle.Objects;
using Squagle.Pages;
using Squagle.Rendering;
using Windows.Foundation;
using Windows.System;
using Windows.UI;

namespace Squagle.Controls;

/// <summary>
/// The writing surface. One rule drives it: the pen (or mouse) only ever uses the current tool,
/// fingers only ever move the page. There is no ScrollViewer and no text input in here,
/// so the pen can never pan the page and never summons a handwriting or typing panel.
///
/// Rendering has three layers:
///  - paper (sheets and grid), drawn fresh for each view;
///  - finished ink, from a tile cache (see <see cref="TileCache"/>), so panning busy pages stays at 60 fps;
///  - the stroke being written, drawn on top and presented on every pen report.
/// Paper and tiles are composed into one screen-sized bitmap that is reused until the view or the ink changes.
/// </summary>
public sealed partial class InkSurface : Grid
{
    private static readonly Color Orange = Color.FromArgb(255, 0xD0, 0x5D, 0x28);
    private static readonly Color Muted = Color.FromArgb(255, 0x9C, 0x98, 0x90);

    private const int MaxTiles = 240;         // about 100 MB at 125% display scale
    private const double TileBudgetMs = 6;    // per frame, for drawing tiles that are not cached yet
    private const float RotateThreshold = 10 * MathF.PI / 180; // twist needed before the page starts rotating
    private const float RotateSnap = 6 * MathF.PI / 180;       // straightens the page when this close

    private static readonly CanvasStrokeStyle Dashed = new()
    {
        DashStyle = CanvasDashStyle.Dash,
        StartCap = CanvasCapStyle.Round,
        EndCap = CanvasCapStyle.Round,
        LineJoin = CanvasLineJoin.Round,
    };

    private readonly CanvasSwapChainPanel _panel = new();
    private CanvasDevice _device = CanvasDevice.GetSharedDevice();
    private CanvasSwapChain? _swap;
    private CanvasRenderTarget? _dry;
    private TileCache? _tiles, _previousTiles;
    private readonly HashSet<(int, int)> _visibleTiles = new();
    private bool _dryDirty = true;
    private bool _frameRequested;
    private bool _viewMoving;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _settleTimer;

    // Where the page is: screen = rotate(world * scale) + offset
    private ViewState _view = new(48, 48, 1f, 0f);
    private bool _viewInitialized;
    private PageSettings _settings = PageSettings.Default;

    // Pen gesture state
    private enum Gesture { None, Ink, Erase, Lasso, MoveSelection, Place, Live, Turn3D, Ignored }
    private Gesture _gesture;
    private uint _gesturePointerId;
    private Stroke? _wet;
    private readonly List<Vector2> _lasso = new();
    private readonly List<Stroke> _erased = new();
    private List<Stroke> _selection = new();
    private HashSet<Stroke> _selectionSet = new();
    private HashSet<Stroke>? _hidden;
    private Vector2 _lastPenScreen;
    private ulong _lastPointTs, _newestTs, _strokeStartTs;
    private InkPoint? _predicted;
    private readonly Queue<(ulong Ts, Vector2 Pos)> _recent = new();
    private Vector2? _hoverScreen;
    private bool _hoverRingShown;

    // Pen presence and buttons
    private bool _penInRange;
    private long _penLastSeen;
    private bool _upperDown, _contactDuringUpper;
    private long _upperDownAt;
    private bool _lastBarrel, _lastEraser, _lastInverted;

    // Touch state
    private readonly Dictionary<uint, Vector2> _touches = new();
    private readonly List<uint> _touchOrder = new();
    private readonly Dictionary<uint, Vector2> _touchStart = new();
    private readonly HashSet<uint> _rejectedTouches = new();
    private Vector2 _pinchCentroid;
    private float _pinchDistance, _pinchAngle, _twist;
    private bool _rotating;
    private long _touchStartAt;
    private int _maxTouches;
    private float _touchTravel;
    private bool _panStarted;
    private ViewState _viewAtTouchStart;

    // Mouse
    private bool _mousePanning;
    private Vector2 _mouseLast;

    private InkTool _tool = InkTool.Pen;
    private bool _showGrid = true;

    public InkSurface()
    {
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        ManipulationMode = ManipulationModes.None;
        IsHoldingEnabled = false;
        IsRightTapEnabled = false;
        IsDoubleTapEnabled = false;
        IsTapEnabled = false;
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.Cross);

        _panel.IsHitTestVisible = false;
        Children.Add(_panel);

        _settleTimer = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
        _settleTimer.Interval = TimeSpan.FromMilliseconds(180);
        _settleTimer.IsRepeating = false;
        _settleTimer.Tick += (_, _) => ViewSettled();

        Loaded += OnLoaded;
        SizeChanged += (_, _) => EnsureSwapChain();

        PointerPressed += OnPointerPressed;
        PointerMoved += OnPointerMoved;
        PointerReleased += OnPointerReleased;
        PointerCanceled += OnPointerLost;
        PointerCaptureLost += OnPointerLost;
        PointerEntered += OnPointerEntered;
        PointerExited += OnPointerExited;
        PointerWheelChanged += OnPointerWheelChanged;

        Document.Changed += OnDocumentChanged;
        HookCalcScope();
        InitBlocks();
        InitLive();
        InitMotion();
        InitView3D();
    }

    public InkDocument Document { get; } = new();
    public InkDiagnostics Diagnostics { get; } = new();

    public PenPreset Pen { get; set; } = new("White 0.5 mm", 0xFFEDEBE6, 2.4f);
    public PenPreset Highlighter { get; set; } = new("Highlighter", 0xFFFFC83D, 16f);

    public InkTool Tool
    {
        get => _tool;
        set
        {
            if (_tool != value) CommitEdit();
            _tool = value;
            if (value == InkTool.Eraser) ClearSelection();
        }
    }

    /// <summary>Shows the paper's grid, lines or dots (G). The sheets stay.</summary>
    public bool ShowGrid
    {
        get => _showGrid;
        set { _showGrid = value; InvalidateDry(); Render(); }
    }

    /// <summary>Page or infinite mode, paper pattern and sheet size.</summary>
    public PageSettings Settings
    {
        get => _settings;
        set
        {
            if (_settings == value) return;
            bool layoutChanged = _settings.Layout != value.Layout || _settings.Size != value.Size;
            _settings = value;
            if (layoutChanged && _viewInitialized) ResetView();
            InvalidateDry();
            Render();
        }
    }

    public int PageCount => _settings.Layout == PageLayout.Pages ? PageGeometry.PageCount(_settings.Size, Document.ContentBottom) : 1;

    /// <summary>Where the page is. Setting it before the surface has a size restores a saved position.</summary>
    public ViewState View
    {
        get => _view;
        set
        {
            _view = value;
            _viewInitialized = true;
            OnViewChanged(settled: true);
        }
    }

    /// <summary>Two-finger twist rotates the page.</summary>
    public bool RotationEnabled { get; set; } = true;

    /// <summary>Extend the wet stroke a few milliseconds ahead to hide the remaining latency.</summary>
    public bool Prediction { get; set; } = true;
    public float PredictionMs { get; set; } = 12f;

    /// <summary>Present on every pen report (lowest latency) instead of once per XAML frame.</summary>
    public bool DirectPresent { get; set; } = true;

    /// <summary>Swap which pen button erases and which lassoes.</summary>
    public bool SwapPenButtons { get; set; }

    /// <summary>True while the tool wheel overlay is open; the next pen-down outside it only closes it.</summary>
    public bool IsToolWheelOpen { get; set; }

    public float Zoom => _view.Scale;
    public float RotationDegrees => _view.Rotation * 180 / MathF.PI;
    public bool HasSelection => _selection.Count > 0;

    /// <summary>The first frame with every visible tile drawn (for the start-up time in the test panel).</summary>
    public event Action? FirstCompleteFrame;
    /// <summary>A pen stroke was added to the page; the kind is set when it was held and snapped to a shape.</summary>
    public event Action<Stroke, Squagle.Precision.ShapeKind?>? InkCommitted;
    private bool _firstCompleteRaised;

    /// <summary>Upper pen button tapped while hovering. Position is relative to this control.</summary>
    public event Action<Point>? ToolWheelRequested;
    public event Action? ToolWheelDismissRequested;

    /// <summary>The view moved. <c>true</c> once it has come to rest (a good time to save it).</summary>
    public event Action<bool>? ViewChanged;

    // ------------------------------------------------------------------ commands

    public void Undo() { if (PutBackLive() || Sleep3D(keep: false)) return; ClearSelection(); Document.Undo(); }
    public void Redo() { PutBackLive(); Sleep3D(keep: false); ClearSelection(); Document.Redo(); }

    /// <summary>Straightens the page and fits the sheet width, keeping the same place in view (Ctrl+0).</summary>
    public void ResetView() => ResetView(keepPlace: true);

    private void ResetView(bool keepPlace)
    {
        float w = (float)Math.Max(ActualWidth, 1), h = (float)Math.Max(ActualHeight, 1);
        var centreWorld = _view.ToWorld(new Vector2(w / 2, h / 2));
        if (_settings.Layout == PageLayout.Pages)
        {
            var (pw, _) = PageGeometry.SizeOf(_settings.Size);
            float scale = Math.Clamp(Math.Min(1f, (w - 64) / pw), ViewState.MinScale, 1f);
            float x = (w - pw * scale) / 2;
            float y = keepPlace ? h / 2 - centreWorld.Y * scale : PageGeometry.PageGap;
            _view = new ViewState(x, y, scale, 0);
        }
        else
        {
            _view = keepPlace
                ? new ViewState(w / 2 - centreWorld.X, h / 2 - centreWorld.Y, 1f, 0)
                : new ViewState(48, 48, 1f, 0);
        }
        _viewInitialized = true;
        OnViewChanged(settled: true);
    }

    public void ClearSelection()
    {
        _groupEdit = null;
        if (_selection.Count == 0) return;
        _selection = new List<Stroke>();
        _selectionSet = new HashSet<Stroke>();
        Render();
        SelectionChanged?.Invoke();
    }

    public void DeleteSelection()
    {
        PutBackLive();
        if (_selection.Count == 0) return;
        var removed = _selection.ToList();
        ClearSelection();
        Document.Remove(removed);
        Document.Commit(new EraseOp(removed));
    }

    /// <summary>The performance budget's page: 300 shapes, 10 graphs and 2,000 strokes in one undoable step.</summary>
    public void AddHeavyPage()
    {
        var added = HeavyPage.Build(Environment.TickCount);
        Document.Add(added);
        Document.Commit(new AddOp(added));
        Diagnostics.Log($"Added the heavy test page: {added.Count} items ({Document.Strokes.Count} total). Paste 5 pictures to complete it.");
    }

    /// <summary>Adds many random strokes in view, to check that writing and panning stay smooth on a busy page.</summary>
    public void AddStressStrokes(int count)
    {
        var rng = new Random(Environment.TickCount);
        float w = (float)Math.Max(ActualWidth, 400), h = (float)Math.Max(ActualHeight, 400);
        var added = new List<Stroke>(count);
        for (int n = 0; n < count; n++)
        {
            var s = new Stroke(Pen.Color, Pen.Width, false);
            var start = _view.ToWorld(new Vector2((float)rng.NextDouble() * w, (float)rng.NextDouble() * h));
            float x = start.X, y = start.Y;
            float angle = (float)(rng.NextDouble() * Math.PI * 2);
            for (int i = 0; i < 40; i++)
            {
                angle += (float)(rng.NextDouble() - 0.5) * 0.8f;
                x += MathF.Cos(angle) * 3;
                y += MathF.Sin(angle) * 3;
                s.Add(new InkPoint(x, y, 0.3f + 0.4f * (float)rng.NextDouble()));
            }
            added.Add(s);
        }
        Document.Add(added);
        Document.Commit(new AddOp(added));
        Diagnostics.Log($"Added {count} test strokes ({Document.Strokes.Count} total)");
    }

    // ------------------------------------------------------------------ swap chain

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (XamlRoot is { } root) root.Changed += (_, _) => EnsureSwapChain();
        EnsureSwapChain();
    }

    private float Dpi => 96f * (float)(XamlRoot?.RasterizationScale ?? 1.0);

    private void EnsureSwapChain()
    {
        if (XamlRoot is null || ActualWidth < 1 || ActualHeight < 1) return;
        float w = (float)ActualWidth, h = (float)ActualHeight;
        float dpi = Dpi;

        if (!_viewInitialized) ResetView(keepPlace: false);

        if (_swap is null)
        {
            _swap = new CanvasSwapChain(_device, w, h, dpi);
            _panel.SwapChain = _swap;
        }
        else if (Math.Abs(_swap.Size.Width - w) > 0.5 || Math.Abs(_swap.Size.Height - h) > 0.5 || Math.Abs(_swap.Dpi - dpi) > 0.01f)
        {
            _swap.ResizeBuffers(w, h, dpi);
        }

        if (_dry is null || Math.Abs(_dry.Size.Width - w) > 0.5 || Math.Abs(_dry.Size.Height - h) > 0.5 || Math.Abs(_dry.Dpi - dpi) > 0.01f)
        {
            _dry?.Dispose();
            _dry = new CanvasRenderTarget(_device, w, h, dpi);
        }

        if (_tiles is not null && Math.Abs(_tiles.Dpi - dpi) > 0.01f) DropTiles();

        _dryDirty = true;
        RenderNow(1);
    }

    private void DropTiles()
    {
        _tiles?.Dispose();
        _tiles = null;
        _previousTiles?.Dispose();
        _previousTiles = null;
    }

    private void RecreateDevice()
    {
        Diagnostics.Log("GPU device lost, recreating");
        _device = CanvasDevice.GetSharedDevice();
        _panel.SwapChain = null;
        _swap?.Dispose();
        _swap = null;
        _dry?.Dispose();
        _dry = null;
        DropTiles();
        BlockRenderer.DeviceLost();
        foreach (var s in Document.Strokes) s.InvalidateCache();
        EnsureSwapChain();
    }

    // ------------------------------------------------------------------ ink changes

    private void OnDocumentChanged(StrokeChange change)
    {
        RefreshCalcBlocks(change);
        // The previous zoom level's tiles would show stale ink: drop them.
        _previousTiles?.Dispose();
        _previousTiles = null;

        if (_tiles is not null)
        {
            if (change.Kind == StrokeChangeKind.Added && change.AppendedOnTop && change.Strokes.Count <= 64
                && !change.Strokes.Any(s => s.IsBlock)) // blocks sit under the ink, so their tiles are drawn again
            {
                try
                {
                    foreach (var s in change.Strokes) _tiles.DrawOnTop(_device, s);
                }
                catch (Exception ex) when (_device.IsDeviceLost(ex.HResult))
                {
                    RecreateDevice();
                    return;
                }
            }
            else
            {
                _tiles.Invalidate(change.Dirty);
            }
        }
        InvalidateDry();
        Render();
    }

    private void HideSelectionForMove()
    {
        _hidden = _selectionSet;
        _tiles?.Invalidate(InkDocument.Union(_selection));
        _previousTiles?.Dispose();
        _previousTiles = null;
        InvalidateDry();
    }

    private void ShowHidden()
    {
        if (_hidden is null) return;
        _tiles?.Invalidate(InkDocument.Union(_hidden));
        _hidden = null;
        InvalidateDry();
    }

    // ------------------------------------------------------------------ rendering

    private Vector2 ToWorld(Point screen) => _view.ToWorld(new Vector2((float)screen.X, (float)screen.Y));

    private void InvalidateDry() => _dryDirty = true;

    private void Render()
    {
        if (DirectPresent)
        {
            RenderNow(0);
        }
        else
        {
            RequestFrame();
        }
    }

    private void RequestFrame()
    {
        if (_frameRequested) return;
        _frameRequested = true;
        CompositionTarget.Rendering += OnRendering;
    }

    private void OnRendering(object? sender, object e)
    {
        CompositionTarget.Rendering -= OnRendering;
        _frameRequested = false;
        RenderNow(1);
    }

    private void RenderNow(int syncInterval)
    {
        if (_swap is null || _dry is null) return;
        try
        {
            long start = Stopwatch.GetTimestamp();
            bool composed = _dryDirty;
            if (_dryDirty) Compose();

            using (var ds = _swap.CreateDrawingSession(PaperRenderer.Window))
            {
                ds.DrawImage(_dry);
                ds.Transform = _view.WorldToScreen;

                if (_wet is not null && _snapped is not null)
                {
                    DrawSnappedPreview(ds);
                }
                else if (_wet is not null)
                {
                    var predicted = Prediction ? _predicted : null;
                    var color = _wet.Color.ToColor();
                    if (_wet.IsHighlighter)
                    {
                        using (ds.CreateLayer(InkRenderer.HighlighterOpacity))
                            InkRenderer.DrawPoints(ds, _wet.Points, color, _wet.Width, true, predicted, smooth: true);
                    }
                    else if (color.A is > 0 and < 255)
                    {
                        using (ds.CreateLayer(MathF.Max(0.1f, color.A / 255f)))
                            InkRenderer.DrawPoints(ds, _wet.Points, Windows.UI.Color.FromArgb(255, color.R, color.G, color.B), _wet.Width, false, predicted, smooth: true);
                    }
                    else
                    {
                        InkRenderer.DrawPoints(ds, _wet.Points, color, _wet.Width, false, predicted, smooth: true);
                    }
                }

                float px = 1f / _view.Scale; // one screen DIP in world units
                if (_lasso.Count > 1)
                {
                    for (int i = 1; i < _lasso.Count; i++)
                        ds.DrawLine(_lasso[i - 1], _lasso[i], Orange, 1.5f * px, Dashed);
                }

                DrawGroupEditFrame(ds);
                DrawSelection(ds);
                DrawEditing(ds);
                DrawCounting(ds);
                DrawAwake3D(ds);
                DrawChecks(ds);
                DrawLive(ds);
                DrawScratchPreview(ds);

                ds.Transform = Matrix3x2.Identity;
                _hoverRingShown = false;
                if (_hoverScreen is { } hover && ShowsEraserRing())
                {
                    ds.DrawCircle(hover, EraserSize, Muted, 1f);
                    _hoverRingShown = true;
                }
                DrawHoverSnap(ds);
                DrawSearchMarks(ds);
                DrawTableMarks(ds);
                DrawRuler(ds);
                DrawGestureOverlay(ds);
                DrawSelectionLabel(ds);
                DrawSelectionDims(ds);
                DrawConstraintLabel(ds, _lastPenScreen);
                DrawCrosshair(ds);
                DrawRulers(ds);
            }

            _swap.Present(syncInterval);
            NextMotionFrame();
            Diagnostics.RecordPresent(_newestTs, _gesture == Gesture.Ink);
            if (composed && _viewMoving)
                Diagnostics.RecordPanFrame((Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency);
        }
        catch (Exception ex) when (_device.IsDeviceLost(ex.HResult))
        {
            RecreateDevice();
        }
        catch (Exception ex)
        {
            // A frame that throws inside CompositionTarget.Rendering would end the app with a XAML fail-fast.
            // Skip the frame instead; the next one usually draws, and the first error is kept in crash.log.
            if (!_frameErrorLogged) { _frameErrorLogged = true; App.LogCrash("drawing a frame", ex); }
            Diagnostics.Log("A frame failed to draw and was skipped: " + ex.Message);
        }
    }

    private bool _frameErrorLogged;

    /// <summary>Paper, then cached ink tiles, into the screen-sized bitmap.</summary>
    private void Compose()
    {
        if (_dry is null) return;
        long start = Stopwatch.GetTimestamp();
        double Elapsed() => (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;

        float w = (float)_dry.Size.Width, h = (float)_dry.Size.Height;
        var visible = new RectF(0, 0, w, h).Transform(_view.ScreenToWorld);
        _tiles ??= new TileCache(_view.Scale, _view.Rotation, _dry.Dpi);
        var tiles = _tiles;
        bool missing = false;
        int drawn = 0;

        using (var ds = _dry.CreateDrawingSession())
        {
            ds.Clear(PaperRenderer.Window);
            ds.Transform = _view.WorldToScreen;
            PaperRenderer.Draw(ds, _settings, PageCount, visible, _view.Scale, _showGrid);

            var toScreen = tiles.ToScreen(_view);
            bool exact = tiles.Matches(_view);
            var interpolation = exact ? CanvasImageInterpolation.NearestNeighbor : CanvasImageInterpolation.Linear;
            var (x0, y0, x1, y1) = tiles.RangeForScreen(_view, w, h);
            var centre = new Vector2((x0 + x1) / 2f, (y0 + y1) / 2f);
            var keys = new List<(int X, int Y)>((x1 - x0 + 1) * (y1 - y0 + 1));
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                    keys.Add((x, y));
            keys.Sort((a, b) => Vector2.DistanceSquared(new(a.X, a.Y), centre).CompareTo(Vector2.DistanceSquared(new(b.X, b.Y), centre)));

            _visibleTiles.Clear();
            var source = new Rect(0, 0, TileCache.Size, TileCache.Size);
            foreach (var key in keys)
            {
                // Rotated views: skip tiles whose square doesn't reach the screen at all.
                if (!tiles.WorldBounds(key).Intersects(visible)) continue;
                _visibleTiles.Add(key);

                bool have = tiles.TryGet(key, out var tile);
                if (!have || tile.Dirty)
                {
                    // Edits must show at once; new areas are filled within the frame budget.
                    if (have || Elapsed() < TileBudgetMs || _previousTiles is null && !_viewMoving)
                    {
                        tile = tiles.Paint(_device, key, Document.Strokes, LeftOut);
                    }
                    else
                    {
                        missing = true;
                        DrawFallback(ds, key, tiles, toScreen);
                        continue;
                    }
                }
                if (tile.Target is null) continue;
                ds.Transform = Matrix3x2.CreateTranslation(key.X * TileCache.Size, key.Y * TileCache.Size) * toScreen;
                ds.DrawImage(tile.Target, Vector2.Zero, source, 1f, interpolation);
                drawn++;
            }
        }

        tiles.Trim(_visibleTiles, MaxTiles);
        Diagnostics.TilesDrawn = drawn;
        Diagnostics.Sharpness = $"tiles {tiles.Scale * 100:0}% at {tiles.Dpi:0} dpi, view {_view.Scale * 100:0}% at {_dry.Dpi:0} dpi, " +
            $"panel {_panel.CompositionScaleX:0.##}x, {(tiles.Matches(_view) ? "exact" : _viewMoving ? "zooming" : "stretched")}";
        Diagnostics.TilesInMemory = tiles.Allocated + (_previousTiles?.Allocated ?? 0);

        if (!missing)
        {
            _previousTiles?.Dispose();
            _previousTiles = null;
            if (!_firstCompleteRaised)
            {
                _firstCompleteRaised = true;
                FirstCompleteFrame?.Invoke();
            }
        }
        _dryDirty = missing;
        if (missing) RequestFrame();
    }

    /// <summary>While a tile isn't drawn yet, show the same area from the previous zoom level's tiles.</summary>
    private void DrawFallback(CanvasDrawingSession ds, (int X, int Y) key, TileCache tiles, Matrix3x2 toScreen)
    {
        if (_previousTiles is not { } prev) return;
        var (x0, y0, x1, y1) = prev.RangeForWorld(tiles.WorldBounds(key));
        if ((long)(x1 - x0 + 1) * (y1 - y0 + 1) > 64) return;
        var prevToScreen = prev.ToScreen(_view);
        ds.Transform = toScreen;
        using var clip = CanvasGeometry.CreateRectangle(_device, key.X * TileCache.Size, key.Y * TileCache.Size, TileCache.Size, TileCache.Size);
        using (ds.CreateLayer(1f, clip))
        {
            var source = new Rect(0, 0, TileCache.Size, TileCache.Size);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    if (!prev.TryGet((x, y), out var t) || t.Dirty || t.Target is null) continue;
                    ds.Transform = Matrix3x2.CreateTranslation(x * TileCache.Size, y * TileCache.Size) * prevToScreen;
                    ds.DrawImage(t.Target, Vector2.Zero, source, 1f, CanvasImageInterpolation.Linear);
                }
        }
    }

    private bool ShowsEraserRing() =>
        _gesture == Gesture.Erase || (_gesture == Gesture.None && _penInRange && _hoverEffectiveTool == InkTool.Eraser);

    private InkTool _hoverEffectiveTool = InkTool.Pen;

    // ------------------------------------------------------------------ view

    /// <summary>Moves the view. Offsets snap to whole device pixels so cached tiles stay sharp.</summary>
    private void SetView(ViewState v, bool settled = false)
    {
        float rs = Dpi / 96f;
        _view = v with { OffsetX = MathF.Round(v.OffsetX * rs) / rs, OffsetY = MathF.Round(v.OffsetY * rs) / rs };
        OnViewChanged(settled);
    }

    private void OnViewChanged(bool settled)
    {
        if (settled)
        {
            _viewMoving = false;
            _settleTimer.Stop();
            Rebase();
        }
        else
        {
            _viewMoving = true;
            _settleTimer.Stop();
            _settleTimer.Start();
            // Far from the tiles' zoom, stretched tiles get blurry or too many: start a new set now.
            if (_tiles is not null && (_view.Scale / _tiles.Scale is < 0.5f or > 2f)) Rebase();
        }
        InvalidateDry();
        Render();
        ViewChanged?.Invoke(settled);
        if (_selection.Count > 0) SelectionChanged?.Invoke();
        PositionEditor();
    }

    /// <summary>Fingers lifted, or the wheel stopped: snap the rotation straight if close, and re-tile sharp.</summary>
    private void ViewSettled()
    {
        if (_touches.Count > 0) { _settleTimer.Start(); return; }
        OnViewChanged(settled: true);
    }

    private void Rebase()
    {
        if (_tiles is null || _tiles.Matches(_view) || _dry is null) return;
        _previousTiles?.Dispose();
        _previousTiles = _tiles;
        _tiles = new TileCache(_view.Scale, _view.Rotation, _dry.Dpi);
    }

    // ------------------------------------------------------------------ pointer routing

    private static long Now => Stopwatch.GetTimestamp();
    private static double MsSince(long t) => (Stopwatch.GetTimestamp() - t) * 1000.0 / Stopwatch.Frequency;

    /// <summary>
    /// Set to place something with the next pen or mouse tap (the Paste picture chip): the tap goes here, with
    /// its page position, instead of drawing. Touch still pans, so the page can be moved first.
    /// </summary>
    public Action<Vector2>? PlaceNextTap { get; set; }

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var pt = e.GetCurrentPoint(this);
        if (PlaceNextTap is { } place && e.Pointer.PointerDeviceType != PointerDeviceType.Touch)
        {
            PlaceNextTap = null;
            place(_view.ToWorld(new Vector2((float)pt.Position.X, (float)pt.Position.Y)));
            e.Handled = true;
            return;
        }
        switch (e.Pointer.PointerDeviceType)
        {
            case PointerDeviceType.Pen:
                PenSeen(pt);
                UpdatePenDiagnostics(pt);
                TrackUpperButton(pt);
                BeginPenGesture(e, pt);
                StopMotion();
                break;
            case PointerDeviceType.Touch:
                TouchPressed(e, pt);
                break;
            default:
                MousePressed(e, pt);
                break;
        }
        e.Handled = true;
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        switch (e.Pointer.PointerDeviceType)
        {
            case PointerDeviceType.Pen:
            {
                var pt = e.GetCurrentPoint(this);
                _readout = new Vector2((float)pt.Position.X, (float)pt.Position.Y);
                PenSeen(pt);
                UpdatePenDiagnostics(pt);
                TrackUpperButton(pt);
                if (_gesture != Gesture.None && e.Pointer.PointerId == _gesturePointerId)
                {
                    ContinuePenGesture(e);
                }
                else
                {
                    _hoverScreen = new Vector2((float)pt.Position.X, (float)pt.Position.Y);
                    _hoverEffectiveTool = EffectiveTool(pt.Properties);
                    CrosshairHover(_hoverScreen.Value);
                    UpdateHoverSnap(_hoverScreen.Value);
                    if (ShowsEraserRing() || _hoverRingShown || ShowsCrosshair() || _crosshairShown || ShowRulers) Render();
                }
                break;
            }
            case PointerDeviceType.Touch:
                TouchMoved(e);
                break;
            default:
            {
                var mp = e.GetCurrentPoint(this).Position;
                _readout = new Vector2((float)mp.X, (float)mp.Y);
                MouseMoved(e);
                if (ShowRulers && _gesture == Gesture.None) Render();
                break;
            }
        }
        e.Handled = true;
    }

    private Vector2? _readout;

    /// <summary>Where the pen or mouse is on the page (DIPs), for the status bar's X and Y; null when it is away.</summary>
    public Vector2? PointerPage => _readout is { } s ? _view.ToWorld(s) : null;

    /// <summary>Length and angle (or radius, size) of the shape being drawn or reshaped, for the status bar.</summary>
    public string? LiveShapeLabel
    {
        get
        {
            var fit = _gesture == Gesture.Ink ? _snapped : _handleFit;
            return fit is null ? null : Squagle.Precision.Measurement.Label(fit, _settings.Pattern, _view.Scale);
        }
    }

    /// <summary>ORTHO in the status bar: rotating a selection always lands on 15 degree steps.</summary>
    public bool Ortho { get; set; }

    private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        switch (e.Pointer.PointerDeviceType)
        {
            case PointerDeviceType.Pen:
            {
                var pt = e.GetCurrentPoint(this);
                UpdatePenDiagnostics(pt);
                TrackUpperButton(pt);
                if (e.Pointer.PointerId == _gesturePointerId) EndPenGesture();
                break;
            }
            case PointerDeviceType.Touch:
                TouchReleased(e.Pointer.PointerId);
                break;
            default:
                if (_mousePanning) { _mousePanning = false; SetView(_view, settled: true); }
                else if (e.Pointer.PointerId == _gesturePointerId) EndPenGesture();
                break;
        }
        ReleasePointerCapture(e.Pointer);
        e.Handled = true;
    }

    private void OnPointerLost(object sender, PointerRoutedEventArgs e)
    {
        switch (e.Pointer.PointerDeviceType)
        {
            case PointerDeviceType.Touch:
                TouchReleased(e.Pointer.PointerId);
                break;
            default:
                _mousePanning = false;
                if (_gesture == Gesture.Ink && _snapped is not null && e.Pointer.PointerId == _gesturePointerId)
                    Diagnostics.Log($"Pen contact lost while holding a snapped shape after {_snapMoves} sizing move(s)");
                if (_gesture != Gesture.None && e.Pointer.PointerId == _gesturePointerId) EndPenGesture();
                break;
        }
    }

    private void OnPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerDeviceType != PointerDeviceType.Pen) return;
        var pt = e.GetCurrentPoint(this);
        PenSeen(pt);
        UpdatePenDiagnostics(pt);
        TrackUpperButton(pt);
    }

    private void OnPointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (_gesture == Gesture.None) _readout = null;
        if (e.Pointer.PointerDeviceType != PointerDeviceType.Pen) return;
        var pt = e.GetCurrentPoint(this);
        UpdatePenDiagnostics(pt);
        if (_gesture == Gesture.None)
        {
            _penInRange = false;
            _penLastSeen = Now;
            _hoverScreen = null;
            _hoverSnap = null;
            CrosshairAway();
            if (_hoverRingShown || _crosshairShown || ShowRulers) Render();
        }
    }

    private void OnPointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        var pt = e.GetCurrentPoint(this);
        int delta = pt.Properties.MouseWheelDelta;
        bool ctrl = (e.KeyModifiers & VirtualKeyModifiers.Control) != 0;
        bool shift = (e.KeyModifiers & VirtualKeyModifiers.Shift) != 0;
        var o = _view.Offset;
        if (!ctrl && TryWheel3D(new Vector2((float)pt.Position.X, (float)pt.Position.Y), delta)) { e.Handled = true; return; }
        if (ctrl)
            SetView(_view.ZoomAround(new Vector2((float)pt.Position.X, (float)pt.Position.Y), MathF.Pow(1.0015f, delta)));
        else if (pt.Properties.IsHorizontalMouseWheel)
            SetView(_view.WithOffset(o with { X = o.X - delta }));
        else if (shift)
            SetView(_view.WithOffset(o with { X = o.X + delta }));
        else
            SetView(_view.WithOffset(o with { Y = o.Y + delta }));
        e.Handled = true;
    }

    // ------------------------------------------------------------------ pen

    private void PenSeen(PointerPoint pt)
    {
        bool wasInRange = _penInRange;
        _penInRange = pt.Properties.IsInRange || pt.IsInContact;
        _penLastSeen = Now;
        if (!wasInRange && _penInRange && _touches.Count > 0)
            CancelTouchGesture("pen came into range");
    }

    private bool PenNear => _penInRange || MsSince(_penLastSeen) < PalmGraceMs;

    /// <summary>
    /// HP Tilt Pen 2.0 (tested on the device): the lower side button reaches apps as Windows' "eraser"
    /// signal (sometimes also "inverted"), and the upper side button as the "barrel" button.
    /// The pen has no eraser end, so the eraser signal always means "lower button".
    /// </summary>
    private static bool LowerSignal(PointerPointProperties props) => props.IsEraser || props.IsInverted;
    private static bool UpperSignal(PointerPointProperties props) => props.IsBarrelButtonPressed;

    private InkTool EffectiveTool(PointerPointProperties props)
    {
        bool lower = LowerSignal(props);
        bool upper = UpperSignal(props);
        if (SwapPenButtons) (lower, upper) = (upper, lower);
        if (lower) return InkTool.Eraser;
        if (upper) return InkTool.Lasso;
        return _tool;
    }

    /// <summary>Upper button: held while touching = lasso; tapped while hovering = tool wheel.</summary>
    private void TrackUpperButton(PointerPoint pt)
    {
        var props = pt.Properties;
        bool upper = SwapPenButtons ? LowerSignal(props) : UpperSignal(props);

        if (props.IsBarrelButtonPressed != _lastBarrel)
        {
            _lastBarrel = props.IsBarrelButtonPressed;
            Diagnostics.Log($"Barrel signal {(_lastBarrel ? "on" : "off")} while {(pt.IsInContact ? "touching" : "hovering")}");
        }
        if (props.IsEraser != _lastEraser)
        {
            _lastEraser = props.IsEraser;
            Diagnostics.Log($"Eraser signal {(_lastEraser ? "on" : "off")} while {(pt.IsInContact ? "touching" : "hovering")}");
        }
        if (props.IsInverted != _lastInverted)
        {
            _lastInverted = props.IsInverted;
            Diagnostics.Log($"Inverted signal {(_lastInverted ? "on" : "off")} while {(pt.IsInContact ? "touching" : "hovering")}");
        }

        if (upper && !_upperDown)
        {
            _upperDown = true;
            _upperDownAt = Now;
            _contactDuringUpper = pt.IsInContact;
        }
        else if (!upper && _upperDown)
        {
            _upperDown = false;
            if (!_contactDuringUpper && MsSince(_upperDownAt) < 450) UpperTapped(pt.Position);
        }
        if (_upperDown && pt.IsInContact) _contactDuringUpper = true;
    }

    private void UpdatePenDiagnostics(PointerPoint pt)
    {
        var p = pt.Properties;
        var d = Diagnostics;
        d.Device = "Pen";
        d.Pressure = p.Pressure;
        d.TiltX = p.XTilt;
        d.TiltY = p.YTilt;
        d.InContact = pt.IsInContact;
        d.InRange = p.IsInRange;
        d.Barrel = p.IsBarrelButtonPressed;
        d.Eraser = p.IsEraser;
        d.Inverted = p.IsInverted;
    }

    private void BeginPenGesture(PointerRoutedEventArgs e, PointerPoint pt)
    {
        CapturePointer(e.Pointer);
        _gesturePointerId = e.Pointer.PointerId;
        _lastPointTs = pt.Timestamp;
        _strokeStartTs = pt.Timestamp;
        _newestTs = pt.Timestamp;
        _recent.Clear();
        _predicted = null;

        if (IsToolWheelOpen)
        {
            _gesture = Gesture.Ignored;
            ToolWheelDismissRequested?.Invoke();
            return;
        }
        if (TryTapChip(new Vector2((float)pt.Position.X, (float)pt.Position.Y)))
        {
            _gesture = Gesture.Ignored;
            return;
        }

        if (TryPressCheck(new Vector2((float)pt.Position.X, (float)pt.Position.Y)))
        {
            _gesture = Gesture.Ignored;
            return;
        }
        if (TryPressLive(new Vector2((float)pt.Position.X, (float)pt.Position.Y), pen: true)) return;
        if (TryPress3D(new Vector2((float)pt.Position.X, (float)pt.Position.Y), pen: true)) return;

        // A tap outside an open text or formula box finishes it first.
        CommitEdit();

        var tool = EffectiveTool(pt.Properties);
        var screen = new Vector2((float)pt.Position.X, (float)pt.Position.Y);
        var world = _view.ToWorld(screen);
        _lastPenScreen = screen;
        _constraint = Constraint.None;

        if (_selection.Count > 0)
        {
            if (TryBeginSelectionGesture(screen, world, tool)) return;
            ClearSelection();
        }

        switch (tool)
        {
            case InkTool.Pen:
            case InkTool.Highlighter:
            {
                var preset = tool == InkTool.Highlighter ? Highlighter : Pen;
                PickConstraint(screen);
                if (_constraint != Constraint.None) world = _view.ToWorld(Constrain(screen));
                if (_constraint == Constraint.None) ArmHold(screen); else _snapped = null;
                _wet = new Stroke(preset.Color, preset.Width, tool == InkTool.Highlighter);
                _wet.Add(Sample(world, pt));
                PenStrokeStarted(pt);
                _recent.Enqueue((pt.Timestamp, world));
                _gesture = Gesture.Ink;
                Diagnostics.Gesture = tool == InkTool.Highlighter ? "Highlighting" : "Inking";
                Diagnostics.CountPoints(1);
                break;
            }
            case InkTool.Eraser:
                _gesture = Gesture.Erase;
                _hoverScreen = screen;
                BeginErase(world);
                Diagnostics.Gesture = "Erasing";
                break;
            case InkTool.Lasso:
                _gesture = Gesture.Lasso;
                _lasso.Clear();
                _lasso.Add(world);
                Diagnostics.Gesture = "Lasso";
                break;
            case InkTool.Text:
            case InkTool.Math:
                BeginPlace(world, tool);
                break;
        }
        Render();
    }

    private void ContinuePenGesture(PointerRoutedEventArgs e)
    {
        if (_gesture == Gesture.Ignored) return;
        if (_gesture == Gesture.Live) { ContinueLive(e.GetCurrentPoint(this)); return; }
        if (_gesture == Gesture.Turn3D) { ContinueTurn3D(e.GetCurrentPoint(this)); return; }

        // Every report since the last event, oldest first, so fast strokes keep their full shape.
        var points = e.GetIntermediatePoints(this).OrderBy(p => p.Timestamp).ToList();
        int added = 0;
        foreach (var p in points)
        {
            if (!p.IsInContact || p.Timestamp <= _lastPointTs) continue;
            _lastPointTs = p.Timestamp;
            _newestTs = p.Timestamp;
            var screen = new Vector2((float)p.Position.X, (float)p.Position.Y);
            _lastPenScreen = screen;
            var world = _view.ToWorld(_gesture == Gesture.Ink ? Constrain(screen) : screen);
            added++;

            switch (_gesture)
            {
                case Gesture.Ink when _wet is not null && _snapped is not null:
                    UpdateSnappedShape(world);
                    break;
                case Gesture.Ink when _wet is not null:
                {
                    PenMovedWhileInking(screen);
                    var last = _wet.Points[^1];
                    if (Math.Abs(last.X - world.X) < 0.01f && Math.Abs(last.Y - world.Y) < 0.01f) continue;
                    _wet.Add(Sample(world, p));
                    PenSampled(p);
                    if (_snapped is not null) break;
                    UpdateScratch();
                    _recent.Enqueue((p.Timestamp, world));
                    while (_recent.Count > 4) _recent.Dequeue();
                    break;
                }
                case Gesture.Erase:
                    _hoverScreen = new Vector2((float)p.Position.X, (float)p.Position.Y);
                    EraseAt(world);
                    break;
                case Gesture.Lasso:
                    _lasso.Add(world);
                    break;
                case Gesture.MoveSelection:
                    ContinueSelectionGesture(world);
                    break;
                case Gesture.Place:
                    _placeEnd = world;
                    break;
            }
        }

        if (added == 0) return;
        Diagnostics.CountPoints(added);
        UpdatePrediction();
        Render();
    }

    private float LassoLength()
    {
        float l = 0;
        for (int i = 1; i < _lasso.Count; i++) l += Vector2.Distance(_lasso[i - 1], _lasso[i]);
        return l;
    }

    private InkPoint Sample(Vector2 world, PointerPoint p)
    {
        var props = p.Properties;
        ulong ms = p.Timestamp > _strokeStartTs ? (p.Timestamp - _strokeStartTs) / 1000 : 0;
        return new InkPoint(world.X, world.Y, Pen.MapPressure(props.Pressure),
            (sbyte)Math.Clamp(props.XTilt, -90f, 90f), (sbyte)Math.Clamp(props.YTilt, -90f, 90f), (ushort)Math.Min(ms, ushort.MaxValue));
    }

    private void UpdatePrediction()
    {
        _predicted = null;
        if (_gesture != Gesture.Ink || _wet is null || _recent.Count < 2) return;
        var oldest = _recent.Peek();
        var newest = _recent.Last();
        double dtMs = (newest.Ts - oldest.Ts) / 1000.0;
        if (dtMs <= 0 || dtMs > 60) return;
        var velocity = (newest.Pos - oldest.Pos) / (float)dtMs; // world units per ms
        var ahead = velocity * PredictionMs;
        float max = 40f / _view.Scale;
        if (ahead.Length() > max) ahead = Vector2.Normalize(ahead) * max;
        var target = newest.Pos + ahead;
        _predicted = new InkPoint(target.X, target.Y, _wet.Points[^1].Pressure);
    }

    private void EndPenGesture()
    {
        var gesture = _gesture;
        _gesture = Gesture.None;
        if (gesture == Gesture.Ink) _penStrokeEndedAt = Now;
        StopHold();
        CrosshairLifted();
        switch (gesture)
        {
            case Gesture.Ink when _wet is not null:
            {
                var stroke = _wet;
                var snapped = _snapped;
                _wet = null;
                _snapped = null;
                _hints.Clear();
                _snapBase = null;
                if (PenStrokeEnding(stroke)) break;
                if (snapped is null && TryTap3D(stroke)) break;
                if (snapped is not null && TryMergeArrowHead(snapped, stroke)) break;
                if (snapped is null && TryScratchErase(stroke)) break;
                Document.Add(stroke);
                Document.Commit(new AddOp(new[] { stroke }));
                if (snapped is null) AfterInkCommitted(stroke);
                InkCommitted?.Invoke(stroke, snapped?.Kind);
                if (snapped is not null)
                {
                    // Two undo steps: the first undo brings back the hand-drawn stroke.
                    var shape = BuildShape(stroke, snapped);
                    if (_snapCurve is { } curve)
                        shape = Stroke.ForSmart(Curves.New(curve), shape.Color, shape.Width, shape.IsHighlighter);
                    else
                        AttachConstraints(shape);
                    MaybeConstruction(shape);
                    Diagnostics.Log($"Snapped {snapped.Kind.ToString().ToLowerInvariant()} placed after {_snapMoves} sizing move(s)");
                    Document.Remove(stroke);
                    Document.Add(shape);
                    Document.Commit(new ReplaceOp(new[] { stroke }, new[] { shape }));
                    if (!TryRoughAxes(shape)) OfferSecondChance(stroke, shape, snapped.Kind);
                }
                break;
            }
            case Gesture.Erase:
                EndErase();
                break;
            case Gesture.Lasso when _lasso.Count > 0 && LassoLength() * _view.Scale < 6:
                if (!TapSelect(_lasso[0])) ClearSelection();
                break;
            case Gesture.Lasso:
                Select(Document.Strokes.Where(s => InkGeometry.IsLassoed(s, _lasso)));
                Diagnostics.Log($"Lasso selected {_selection.Count} stroke(s)");
                break;
            case Gesture.MoveSelection:
                EndSelectionGesture();
                break;
            case Gesture.Place:
                EndPlace();
                break;
            case Gesture.Live:
                LiveLifted();
                break;
            case Gesture.Turn3D:
                Turn3DLifted();
                break;
        }

        _wet = null;
        _snapped = null;
        _snapCurve = null;
        _scratch = null;
        _pendingRing = null;
        _constraint = Constraint.None;
        _lasso.Clear();
        _predicted = null;
        _newestTs = 0;
        Diagnostics.Gesture = "-";
        Render();
    }

    // ------------------------------------------------------------------ touch (navigation only)

    private void TouchPressed(PointerRoutedEventArgs e, PointerPoint pt)
    {
        uint id = e.Pointer.PointerId;
        var touchPos = new Vector2((float)pt.Position.X, (float)pt.Position.Y);
        if (_gesture == Gesture.None && !PenNear && (TryTapChip(touchPos) || TryPressCheck(touchPos) || TryPressLive(touchPos, pen: false) || TryPress3D(touchPos, pen: false))) return;
        if (TryRulerTouchPressed(e, touchPos, pt.Properties.ContactRect)) return;
        var contact = pt.Properties.ContactRect;
        PalmCalibrationSample(contact);
        if (_gesture != Gesture.None || _penInRange)
        {
            Reject(id, PalmReason.PenInRange, "pen in range");
            return;
        }
        if (PenNear)
        {
            Reject(id, PalmReason.AfterPen, "pen just left range");
            return;
        }
        if (PalmGuard.IsPalm((float)contact.Width, (float)contact.Height, PalmSize))
        {
            Reject(id, PalmReason.PalmSize, $"palm-sized contact {contact.Width:0}x{contact.Height:0}");
            return;
        }
        if (InPalmZone(touchPos))
        {
            Reject(id, PalmReason.HandZone, "below-right of the last pen stroke");
            return;
        }

        CapturePointer(e.Pointer);
        var pos = new Vector2((float)pt.Position.X, (float)pt.Position.Y);
        if (_touches.Count == 0)
        {
            _touchStartAt = Now;
            _maxTouches = 0;
            _touchTravel = 0;
            _panStarted = false;
            _rotating = false;
            _twist = 0;
            _viewAtTouchStart = _view;
        }
        _touches[id] = pos;
        _touchOrder.Add(id);
        _touchStart[id] = pos;
        _maxTouches = Math.Max(_maxTouches, _touches.Count);
        ResetPinchBaseline();
        Diagnostics.ActiveTouches = _touches.Count;
    }

    private void Reject(uint id, PalmReason reason, string why)
    {
        if (_rejectedTouches.Add(id))
        {
            Diagnostics.PalmsRejected++;
            Diagnostics.PalmReasons[reason] = Diagnostics.PalmReasons.GetValueOrDefault(reason) + 1;
            Diagnostics.Log($"Touch ignored: {why}");
        }
    }

    private void TouchMoved(PointerRoutedEventArgs e)
    {
        uint id = e.Pointer.PointerId;
        var pt = e.GetCurrentPoint(this);
        var pos = new Vector2((float)pt.Position.X, (float)pt.Position.Y);
        if (RulerTouchMoved(id, pos)) return;
        if (_rejectedTouches.Contains(id) || !_touches.ContainsKey(id)) return;
        _touches[id] = pos;
        _touchTravel = Math.Max(_touchTravel, Vector2.Distance(pos, _touchStart[id]));

        if (!_panStarted)
        {
            if (_touchTravel < 8) return;
            _panStarted = true;
            ResetPinchBaseline();
            return;
        }

        var (centroid, spread, angle) = Pinch();
        var v = _view;
        if (_touches.Count >= 2 && _pinchDistance > 1 && spread > 1)
        {
            v = v.ZoomAround(_pinchCentroid, spread / _pinchDistance);
            if (RotationEnabled)
            {
                float turn = ViewState.NormalizeAngle(angle - _pinchAngle);
                _twist += turn;
                // A small twist while pinching is normal; only a deliberate one rotates the page.
                if (!_rotating && MathF.Abs(_twist) > RotateThreshold)
                {
                    _rotating = true;
                    Diagnostics.Log("Rotating the page");
                }
                if (_rotating) v = v.RotateAround(_pinchCentroid, turn);
            }
        }
        v = v.WithOffset(v.Offset + centroid - _pinchCentroid);
        _pinchCentroid = centroid;
        _pinchDistance = spread;
        _pinchAngle = angle;
        SetView(v);
    }

    private void TouchReleased(uint id)
    {
        if (RulerTouchReleased(id)) return;
        if (_rejectedTouches.Remove(id)) return;
        if (!_touches.Remove(id)) return;
        _touchOrder.Remove(id);
        _touchStart.Remove(id);
        Diagnostics.ActiveTouches = _touches.Count;
        ResetPinchBaseline();

        if (_touches.Count > 0) return;

        if (_rotating)
        {
            // Close to straight (or a quarter turn): make it exactly straight.
            float snapped = ViewState.SnapRotation(_view.Rotation, RotateSnap);
            if (snapped != _view.Rotation)
            {
                var c = new Vector2((float)ActualWidth / 2, (float)ActualHeight / 2);
                _view = _view.RotateAround(c, ViewState.NormalizeAngle(snapped - _view.Rotation)) with { Rotation = snapped };
            }
        }
        if (_panStarted) SetView(_view, settled: true);

        bool quickTap = !_panStarted && _touchTravel < 12 && MsSince(_touchStartAt) < 350;
        if (!quickTap) return;
        if (_maxTouches == 2)
        {
            Diagnostics.Log("Two-finger tap: undo");
            Undo();
        }
        else if (_maxTouches == 3)
        {
            Diagnostics.Log("Three-finger tap: redo");
            Redo();
        }
    }

    /// <summary>A palm that landed just before the pen may have nudged the page: put it back.</summary>
    private void CancelTouchGesture(string why)
    {
        if (MsSince(_touchStartAt) < 600 && _view != _viewAtTouchStart)
        {
            Diagnostics.Log("Palm moved the page just before writing: moved it back");
            SetView(_viewAtTouchStart, settled: true);
        }
        foreach (var id in _touches.Keys) Reject(id, PalmReason.PenInRange, why);
        _touches.Clear();
        _touchOrder.Clear();
        _touchStart.Clear();
        Diagnostics.ActiveTouches = 0;
    }

    private void ResetPinchBaseline()
    {
        (_pinchCentroid, _pinchDistance, _pinchAngle) = Pinch();
    }

    /// <summary>Centre of all fingers, and the distance and angle between the first two.</summary>
    private (Vector2 Centroid, float Spread, float Angle) Pinch()
    {
        if (_touches.Count == 0) return (Vector2.Zero, 0, 0);
        var sum = Vector2.Zero;
        foreach (var p in _touches.Values) sum += p;
        var centroid = sum / _touches.Count;
        if (_touches.Count < 2 || _touchOrder.Count < 2) return (centroid, 0, 0);
        var a = _touches[_touchOrder[0]];
        var b = _touches[_touchOrder[1]];
        var d = b - a;
        return (centroid, d.Length(), MathF.Atan2(d.Y, d.X));
    }

    // ------------------------------------------------------------------ mouse and touchpad

    private void MousePressed(PointerRoutedEventArgs e, PointerPoint pt)
    {
        var props = pt.Properties;
        if (props.IsLeftButtonPressed)
        {
            Diagnostics.Device = "Mouse";
            BeginPenGesture(e, pt);
        }
        else if (props.IsMiddleButtonPressed || props.IsRightButtonPressed)
        {
            _mousePanning = true;
            _mouseLast = new Vector2((float)pt.Position.X, (float)pt.Position.Y);
            CapturePointer(e.Pointer);
        }
    }

    private void MouseMoved(PointerRoutedEventArgs e)
    {
        if (_mousePanning)
        {
            var pt = e.GetCurrentPoint(this);
            var pos = new Vector2((float)pt.Position.X, (float)pt.Position.Y);
            SetView(_view.WithOffset(_view.Offset + pos - _mouseLast));
            _mouseLast = pos;
        }
        else if (_gesture != Gesture.None && e.Pointer.PointerId == _gesturePointerId)
        {
            ContinuePenGesture(e);
        }
    }
}
