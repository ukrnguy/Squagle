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
using Windows.Foundation;
using Windows.System;
using Windows.UI;

namespace Squagle.Controls;

/// <summary>
/// The writing surface. One rule drives it: the pen (or mouse) only ever uses the current tool,
/// fingers only ever move the page. There is no ScrollViewer and no text input in here,
/// so the pen can never pan the page and never summons a handwriting or typing panel.
///
/// Rendering: finished ("dry") strokes are cached as vector command lists and composed into a
/// screen-sized bitmap; the stroke being written ("wet") is drawn on top and presented on every
/// pen report, without waiting for the next XAML frame.
/// </summary>
public sealed class InkSurface : Grid
{
    // Design palette
    private static readonly Color CanvasColor = Color.FromArgb(255, 0x14, 0x14, 0x16);
    private static readonly Color GridMinor = Color.FromArgb(255, 0x1F, 0x1F, 0x23);
    private static readonly Color GridMajor = Color.FromArgb(255, 0x2A, 0x2A, 0x2F);
    private static readonly Color Orange = Color.FromArgb(255, 0xFF, 0x7A, 0x1A);
    private static readonly Color Muted = Color.FromArgb(255, 0x8E, 0x8A, 0x84);

    private const float GridSpacing = 18.9f; // 5 mm at 96 DIPs per inch
    private const float EraserRadius = 10f;  // screen DIPs
    private const float MinScale = 0.1f, MaxScale = 8f;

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
    private bool _dryDirty = true;
    private bool _frameRequested;

    // View transform: screen = world * _scale + _offset
    private float _scale = 1f;
    private Vector2 _offset = new(48, 48);

    // Pen gesture state
    private enum Gesture { None, Ink, Erase, Lasso, MoveSelection, Ignored }
    private Gesture _gesture;
    private uint _gesturePointerId;
    private Stroke? _wet;
    private readonly List<Vector2> _lasso = new();
    private readonly List<(int, Stroke)> _erased = new();
    private List<Stroke> _selection = new();
    private HashSet<Stroke> _selectionSet = new();
    private Vector2 _moveStart, _moveDelta;
    private ulong _lastPointTs, _newestTs;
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
    private readonly Dictionary<uint, Vector2> _touchStart = new();
    private readonly HashSet<uint> _rejectedTouches = new();
    private Vector2 _pinchCentroid;
    private float _pinchDistance;
    private long _touchStartAt;
    private int _maxTouches;
    private float _touchTravel;
    private bool _panStarted;
    private float _scaleAtTouchStart;
    private Vector2 _offsetAtTouchStart;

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

        Document.Changed += () => { InvalidateDry(); Render(); };
    }

    public InkDocument Document { get; } = new();
    public InkDiagnostics Diagnostics { get; } = new();

    public PenPreset Pen { get; set; } = new("White 0.5 mm", Color.FromArgb(255, 0xED, 0xEB, 0xE6), 2.4f);
    public PenPreset Highlighter { get; set; } = new("Highlighter", Color.FromArgb(255, 0xFF, 0xC8, 0x3D), 16f);

    public InkTool Tool
    {
        get => _tool;
        set
        {
            _tool = value;
            if (value == InkTool.Eraser) ClearSelection();
        }
    }

    public bool ShowGrid
    {
        get => _showGrid;
        set { _showGrid = value; InvalidateDry(); Render(); }
    }

    /// <summary>Extend the wet stroke a few milliseconds ahead to hide the remaining latency.</summary>
    public bool Prediction { get; set; } = true;
    public float PredictionMs { get; set; } = 12f;

    /// <summary>Present on every pen report (lowest latency) instead of once per XAML frame.</summary>
    public bool DirectPresent { get; set; } = true;

    /// <summary>Swap which pen button erases and which lassoes.</summary>
    public bool SwapPenButtons { get; set; }

    /// <summary>True while the tool wheel overlay is open; the next pen-down outside it only closes it.</summary>
    public bool IsToolWheelOpen { get; set; }

    public float Zoom => _scale;
    public bool HasSelection => _selection.Count > 0;

    /// <summary>Upper pen button tapped while hovering. Position is relative to this control.</summary>
    public event Action<Point>? ToolWheelRequested;
    public event Action? ToolWheelDismissRequested;
    public event Action? ViewChanged;

    // ------------------------------------------------------------------ commands

    public void Undo() { ClearSelection(); Document.Undo(); }
    public void Redo() { ClearSelection(); Document.Redo(); }

    public void ResetView()
    {
        _scale = 1f;
        _offset = new Vector2(48, 48);
        OnViewChanged();
    }

    public void ClearSelection()
    {
        if (_selection.Count == 0) return;
        _selection = new List<Stroke>();
        _selectionSet = new HashSet<Stroke>();
        Render();
    }

    public void DeleteSelection()
    {
        if (_selection.Count == 0) return;
        var removed = new List<(int, Stroke)>();
        for (int i = Document.Strokes.Count - 1; i >= 0; i--)
        {
            if (_selectionSet.Contains(Document.Strokes[i]))
            {
                removed.Add((i, Document.Strokes[i]));
                Document.Strokes.RemoveAt(i);
            }
        }
        ClearSelection();
        Document.Commit(new EraseOp(removed));
    }

    /// <summary>Adds many random strokes in view, to check that writing stays smooth on a busy page.</summary>
    public void AddStressStrokes(int count)
    {
        var rng = new Random(7);
        var size = _swap?.Size ?? new Size(1000, 700);
        var topLeft = ToWorld(new Point(0, 0));
        float w = (float)size.Width / _scale, h = (float)size.Height / _scale;
        var added = new List<Stroke>();
        for (int n = 0; n < count; n++)
        {
            var s = new Stroke(Pen.Color, Pen.Width, false);
            float x = topLeft.X + (float)rng.NextDouble() * w, y = topLeft.Y + (float)rng.NextDouble() * h;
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
        Document.Strokes.AddRange(added);
        Document.Commit(new AddStrokesOp(added));
        Diagnostics.Log($"Added {count} test strokes ({Document.Strokes.Count} total)");
    }

    // ------------------------------------------------------------------ swap chain

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (XamlRoot is { } root) root.Changed += (_, _) => EnsureSwapChain();
        EnsureSwapChain();
    }

    private void EnsureSwapChain()
    {
        if (XamlRoot is null || ActualWidth < 1 || ActualHeight < 1) return;
        float w = (float)ActualWidth, h = (float)ActualHeight;
        float dpi = 96f * (float)XamlRoot.RasterizationScale;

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

        _dryDirty = true;
        RenderNow(1);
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
        foreach (var s in Document.Strokes) s.InvalidateCache();
        EnsureSwapChain();
    }

    // ------------------------------------------------------------------ rendering

    private Matrix3x2 ViewMatrix => Matrix3x2.CreateScale(_scale) * Matrix3x2.CreateTranslation(_offset);

    private Vector2 ToWorld(Point screen) =>
        new(((float)screen.X - _offset.X) / _scale, ((float)screen.Y - _offset.Y) / _scale);

    private void InvalidateDry() => _dryDirty = true;

    private void Render()
    {
        if (DirectPresent)
        {
            RenderNow(0);
        }
        else if (!_frameRequested)
        {
            _frameRequested = true;
            CompositionTarget.Rendering += OnRendering;
        }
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
            if (_dryDirty) RebuildDry();

            using (var ds = _swap.CreateDrawingSession(CanvasColor))
            {
                ds.DrawImage(_dry);
                ds.Transform = ViewMatrix;

                if (_gesture == Gesture.MoveSelection)
                    foreach (var s in _selection)
                        ds.DrawImage(InkRenderer.GetCache(_device, s), _moveDelta);

                if (_wet is not null)
                {
                    var predicted = Prediction ? _predicted : null;
                    if (_wet.IsHighlighter)
                    {
                        using (ds.CreateLayer(InkRenderer.HighlighterOpacity))
                            InkRenderer.DrawPoints(ds, _wet.Points, _wet.Color, _wet.Width, true, predicted);
                    }
                    else
                    {
                        InkRenderer.DrawPoints(ds, _wet.Points, _wet.Color, _wet.Width, false, predicted);
                    }
                }

                float px = 1f / _scale; // one screen DIP in world units
                if (_lasso.Count > 1)
                {
                    for (int i = 1; i < _lasso.Count; i++)
                        ds.DrawLine(_lasso[i - 1], _lasso[i], Orange, 1.5f * px, Dashed);
                }

                if (_selection.Count > 0 && InkGeometry.Union(_selection) is { } b)
                {
                    float left = (float)b.X + _moveDelta.X - 4 * px, top = (float)b.Y + _moveDelta.Y - 4 * px;
                    float right = left + (float)b.Width + 8 * px, bottom = top + (float)b.Height + 8 * px;
                    ds.DrawRectangle(left, top, right - left, bottom - top, Orange, 1.2f * px, Dashed);
                    float hs = 8 * px;
                    foreach (var c in new[] { new Vector2(left, top), new Vector2(right, top), new Vector2(left, bottom), new Vector2(right, bottom) })
                    {
                        ds.FillRectangle(c.X - hs / 2, c.Y - hs / 2, hs, hs, CanvasColor);
                        ds.DrawRectangle(c.X - hs / 2, c.Y - hs / 2, hs, hs, Orange, px);
                    }
                }

                ds.Transform = Matrix3x2.Identity;
                _hoverRingShown = false;
                if (_hoverScreen is { } hover && ShowsEraserRing())
                {
                    ds.DrawCircle(hover, EraserRadius, Muted, 1f);
                    _hoverRingShown = true;
                }
            }

            _swap.Present(syncInterval);
            Diagnostics.RecordPresent(_newestTs, _gesture == Gesture.Ink);
        }
        catch (Exception ex) when (_device.IsDeviceLost(ex.HResult))
        {
            RecreateDevice();
        }
    }

    private void RebuildDry()
    {
        if (_dry is null) return;
        float w = (float)_dry.Size.Width, h = (float)_dry.Size.Height;
        using (var ds = _dry.CreateDrawingSession())
        {
            ds.Clear(CanvasColor);
            if (_showGrid) InkRenderer.DrawGrid(ds, _offset, _scale, w, h, GridSpacing, GridMinor, GridMajor);

            ds.Transform = ViewMatrix;
            var tl = ToWorld(new Point(0, 0));
            var br = ToWorld(new Point(w, h));
            bool skipSelection = _gesture == Gesture.MoveSelection;
            foreach (var s in Document.Strokes)
            {
                if (skipSelection && _selectionSet.Contains(s)) continue;
                var b = s.Bounds;
                if (b.X > br.X || b.Y > br.Y || b.X + b.Width < tl.X || b.Y + b.Height < tl.Y) continue;
                ds.DrawImage(InkRenderer.GetCache(_device, s));
            }
        }
        _dryDirty = false;
    }

    private bool ShowsEraserRing() =>
        _gesture == Gesture.Erase || (_gesture == Gesture.None && _penInRange && _hoverEffectiveTool == InkTool.Eraser);

    private InkTool _hoverEffectiveTool = InkTool.Pen;

    private void OnViewChanged()
    {
        InvalidateDry();
        Render();
        ViewChanged?.Invoke();
    }

    // ------------------------------------------------------------------ pointer routing

    private static long Now => Stopwatch.GetTimestamp();
    private static double MsSince(long t) => (Stopwatch.GetTimestamp() - t) * 1000.0 / Stopwatch.Frequency;

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var pt = e.GetCurrentPoint(this);
        switch (e.Pointer.PointerDeviceType)
        {
            case PointerDeviceType.Pen:
                PenSeen(pt);
                UpdatePenDiagnostics(pt);
                TrackUpperButton(pt);
                BeginPenGesture(e, pt);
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
                    if (ShowsEraserRing() || _hoverRingShown) Render();
                }
                break;
            }
            case PointerDeviceType.Touch:
                TouchMoved(e);
                break;
            default:
                MouseMoved(e);
                break;
        }
        e.Handled = true;
    }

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
                if (_mousePanning) _mousePanning = false;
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
        if (e.Pointer.PointerDeviceType != PointerDeviceType.Pen) return;
        var pt = e.GetCurrentPoint(this);
        UpdatePenDiagnostics(pt);
        if (_gesture == Gesture.None)
        {
            _penInRange = false;
            _penLastSeen = Now;
            _hoverScreen = null;
            if (_hoverRingShown) Render();
        }
    }

    private void OnPointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        var pt = e.GetCurrentPoint(this);
        int delta = pt.Properties.MouseWheelDelta;
        bool ctrl = (e.KeyModifiers & VirtualKeyModifiers.Control) != 0;
        bool shift = (e.KeyModifiers & VirtualKeyModifiers.Shift) != 0;
        if (ctrl)
        {
            ZoomAround(new Vector2((float)pt.Position.X, (float)pt.Position.Y), MathF.Pow(1.0015f, delta));
        }
        else if (pt.Properties.IsHorizontalMouseWheel)
        {
            _offset.X -= delta;
        }
        else if (shift)
        {
            _offset.X += delta;
        }
        else
        {
            _offset.Y += delta;
        }
        OnViewChanged();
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

    private bool PenNear => _penInRange || MsSince(_penLastSeen) < 500;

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
            if (!_contactDuringUpper && MsSince(_upperDownAt) < 450)
            {
                Diagnostics.Log("Upper button tap: tool wheel");
                ToolWheelRequested?.Invoke(pt.Position);
            }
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
        _newestTs = pt.Timestamp;
        _recent.Clear();
        _predicted = null;

        if (IsToolWheelOpen)
        {
            _gesture = Gesture.Ignored;
            ToolWheelDismissRequested?.Invoke();
            return;
        }

        var tool = EffectiveTool(pt.Properties);
        var world = ToWorld(pt.Position);

        if (_selection.Count > 0)
        {
            if (tool != InkTool.Eraser && InkGeometry.Union(_selection) is { } b)
            {
                float pad = 12f / _scale;
                if (world.X >= b.X - pad && world.X <= b.X + b.Width + pad && world.Y >= b.Y - pad && world.Y <= b.Y + b.Height + pad)
                {
                    _gesture = Gesture.MoveSelection;
                    _moveStart = world;
                    _moveDelta = Vector2.Zero;
                    Diagnostics.Gesture = "Moving selection";
                    InvalidateDry();
                    Render();
                    return;
                }
            }
            ClearSelection();
        }

        switch (tool)
        {
            case InkTool.Pen:
            case InkTool.Highlighter:
            {
                var preset = tool == InkTool.Highlighter ? Highlighter : Pen;
                _wet = new Stroke(preset.Color, preset.Width, tool == InkTool.Highlighter);
                _wet.Add(new InkPoint(world.X, world.Y, pt.Properties.Pressure));
                _recent.Enqueue((pt.Timestamp, world));
                _gesture = Gesture.Ink;
                Diagnostics.Gesture = tool == InkTool.Highlighter ? "Highlighting" : "Inking";
                Diagnostics.CountPoints(1);
                break;
            }
            case InkTool.Eraser:
                _gesture = Gesture.Erase;
                _erased.Clear();
                _hoverScreen = new Vector2((float)pt.Position.X, (float)pt.Position.Y);
                EraseAt(world);
                Diagnostics.Gesture = "Erasing";
                break;
            case InkTool.Lasso:
                _gesture = Gesture.Lasso;
                _lasso.Clear();
                _lasso.Add(world);
                Diagnostics.Gesture = "Lasso";
                break;
        }
        Render();
    }

    private void ContinuePenGesture(PointerRoutedEventArgs e)
    {
        if (_gesture == Gesture.Ignored) return;

        // Every report since the last event, oldest first, so fast strokes keep their full shape.
        var points = e.GetIntermediatePoints(this).OrderBy(p => p.Timestamp).ToList();
        int added = 0;
        foreach (var p in points)
        {
            if (!p.IsInContact || p.Timestamp <= _lastPointTs) continue;
            _lastPointTs = p.Timestamp;
            _newestTs = p.Timestamp;
            var world = ToWorld(p.Position);
            added++;

            switch (_gesture)
            {
                case Gesture.Ink when _wet is not null:
                {
                    var last = _wet.Points[^1];
                    if (Math.Abs(last.X - world.X) < 0.01f && Math.Abs(last.Y - world.Y) < 0.01f) continue;
                    _wet.Add(new InkPoint(world.X, world.Y, p.Properties.Pressure));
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
                    _moveDelta = world - _moveStart;
                    break;
            }
        }

        if (added == 0) return;
        Diagnostics.CountPoints(added);
        UpdatePrediction();
        Render();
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
        float max = 40f / _scale;
        if (ahead.Length() > max) ahead = Vector2.Normalize(ahead) * max;
        var target = newest.Pos + ahead;
        _predicted = new InkPoint(target.X, target.Y, _wet.Points[^1].Pressure);
    }

    private void EndPenGesture()
    {
        switch (_gesture)
        {
            case Gesture.Ink when _wet is not null:
                Document.Strokes.Add(_wet);
                Document.Commit(new AddStrokesOp(new List<Stroke> { _wet }));
                break;
            case Gesture.Erase when _erased.Count > 0:
                Document.Commit(new EraseOp(_erased.ToList()));
                break;
            case Gesture.Lasso:
                _selection = Document.Strokes.Where(s => InkGeometry.IsLassoed(s, _lasso)).ToList();
                _selectionSet = new HashSet<Stroke>(_selection);
                Diagnostics.Log($"Lasso selected {_selection.Count} stroke(s)");
                break;
            case Gesture.MoveSelection when _moveDelta.LengthSquared() > 0.0001f:
                foreach (var s in _selection) s.Translate(_moveDelta.X, _moveDelta.Y);
                Document.Commit(new MoveOp(_selection.ToList(), _moveDelta.X, _moveDelta.Y));
                break;
        }

        _gesture = Gesture.None;
        _wet = null;
        _lasso.Clear();
        _erased.Clear();
        _predicted = null;
        _moveDelta = Vector2.Zero;
        _newestTs = 0;
        Diagnostics.Gesture = "-";
        InvalidateDry();
        Render();
    }

    private void EraseAt(Vector2 world)
    {
        float r = EraserRadius / _scale;
        bool removed = false;
        for (int i = Document.Strokes.Count - 1; i >= 0; i--)
        {
            var s = Document.Strokes[i];
            if (!InkGeometry.HitStroke(s, world, r)) continue;
            Document.Strokes.RemoveAt(i);
            _erased.Add((i, s));
            removed = true;
        }
        if (removed) InvalidateDry();
    }

    // ------------------------------------------------------------------ touch (navigation only)

    private void TouchPressed(PointerRoutedEventArgs e, PointerPoint pt)
    {
        uint id = e.Pointer.PointerId;
        if (_gesture != Gesture.None || PenNear)
        {
            Reject(id, "pen in range");
            return;
        }
        var contact = pt.Properties.ContactRect;
        if (contact.Width > 70 || contact.Height > 70)
        {
            Reject(id, $"palm-sized contact {contact.Width:0}x{contact.Height:0}");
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
            _scaleAtTouchStart = _scale;
            _offsetAtTouchStart = _offset;
        }
        _touches[id] = pos;
        _touchStart[id] = pos;
        _maxTouches = Math.Max(_maxTouches, _touches.Count);
        ResetPinchBaseline();
        Diagnostics.ActiveTouches = _touches.Count;
    }

    private void Reject(uint id, string why)
    {
        if (_rejectedTouches.Add(id))
        {
            Diagnostics.PalmsRejected++;
            Diagnostics.Log($"Touch ignored: {why}");
        }
    }

    private void TouchMoved(PointerRoutedEventArgs e)
    {
        uint id = e.Pointer.PointerId;
        if (_rejectedTouches.Contains(id) || !_touches.ContainsKey(id)) return;
        var pt = e.GetCurrentPoint(this);
        var pos = new Vector2((float)pt.Position.X, (float)pt.Position.Y);
        _touches[id] = pos;
        _touchTravel = Math.Max(_touchTravel, Vector2.Distance(pos, _touchStart[id]));

        if (!_panStarted)
        {
            if (_touchTravel < 8) return;
            _panStarted = true;
            ResetPinchBaseline();
            return;
        }

        var (centroid, spread) = CentroidAndSpread();
        if (_touches.Count >= 2 && _pinchDistance > 1 && spread > 1)
            ZoomAround(_pinchCentroid, spread / _pinchDistance, notify: false);
        _offset += centroid - _pinchCentroid;
        _pinchCentroid = centroid;
        _pinchDistance = spread;
        OnViewChanged();
    }

    private void TouchReleased(uint id)
    {
        if (_rejectedTouches.Remove(id)) return;
        if (!_touches.Remove(id)) return;
        _touchStart.Remove(id);
        Diagnostics.ActiveTouches = _touches.Count;
        ResetPinchBaseline();

        if (_touches.Count > 0) return;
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
        if (MsSince(_touchStartAt) < 600 && (_scale != _scaleAtTouchStart || _offset != _offsetAtTouchStart))
        {
            _scale = _scaleAtTouchStart;
            _offset = _offsetAtTouchStart;
            Diagnostics.Log("Palm moved the page just before writing: moved it back");
            OnViewChanged();
        }
        foreach (var id in _touches.Keys) Reject(id, why);
        _touches.Clear();
        _touchStart.Clear();
        Diagnostics.ActiveTouches = 0;
    }

    private void ResetPinchBaseline()
    {
        (_pinchCentroid, _pinchDistance) = CentroidAndSpread();
    }

    private (Vector2 centroid, float spread) CentroidAndSpread()
    {
        if (_touches.Count == 0) return (Vector2.Zero, 0);
        var sum = Vector2.Zero;
        foreach (var p in _touches.Values) sum += p;
        var centroid = sum / _touches.Count;
        float spread = 0;
        if (_touches.Count >= 2)
        {
            var two = _touches.Values.Take(2).ToArray();
            spread = Vector2.Distance(two[0], two[1]);
        }
        return (centroid, spread);
    }

    private void ZoomAround(Vector2 screen, float factor, bool notify = true)
    {
        float newScale = Math.Clamp(_scale * factor, MinScale, MaxScale);
        float f = newScale / _scale;
        _offset = screen - (screen - _offset) * f;
        _scale = newScale;
        if (notify) OnViewChanged();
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
            _offset += pos - _mouseLast;
            _mouseLast = pos;
            OnViewChanged();
        }
        else if (_gesture != Gesture.None && e.Pointer.PointerId == _gesturePointerId)
        {
            ContinuePenGesture(e);
        }
    }
}
