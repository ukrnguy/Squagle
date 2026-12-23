using System.Diagnostics;
using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Squagle.Calc;
using Squagle.Ink;
using Squagle.Pages;
using Squagle.Precision;
using Squagle.Rendering;
using Windows.System;
using Windows.UI;

namespace Squagle.Controls;

/// <summary>
/// Drag a number (build 3): hold a number in a calculation or formula and slide; every answer and plot that uses
/// it follows. The page itself only changes on Keep, as one undo step. Until then the new values are a preview:
/// the blocks they touch are left out of the ink tiles and drawn on top.
/// </summary>
public sealed partial class InkSurface
{
    /// <summary>Holding a number lets it slide. Off: a hold selects the block, as before.</summary>
    public bool DragNumbers { get; set; } = true;

    /// <summary>Changed answers show "?" until the pen lifts.</summary>
    public bool GuessFirst { get; set; }

    private static readonly Color SheetLine = Color.FromArgb(255, 0x5A, 0x57, 0x50);
    private static readonly Color CellText = Color.FromArgb(255, 0x17, 0x16, 0x14);

    private sealed class LiveDrag
    {
        public required Stroke Block;
        public required int Id;
        public required int Token;
        public required NumberDrag Drag;
        public required RectF Box;       // the number as written, in the block's own coordinates
        public required HashSet<Stroke> Hidden;
        public LiveChange? Change;
        public BlockContent Content = null!;
        public RectF NewBox;
        public bool Down;                // the pen is on the number now
        public float LastX;
        public ulong LastTime;
        public readonly Dictionary<int, CanvasCommandList> Drawn = new();
        public CanvasDevice? DrawnOn;
    }

    private LiveDrag? _live;
    private readonly TextBlock _liveSays = new() { Opacity = 0, IsHitTestVisible = false };
    private readonly StackPanel _liveButtons = new() { Opacity = 0, IsHitTestVisible = false, Visibility = Visibility.Collapsed };

    private void InitLive()
    {
        // The cells are drawn on the sheet, where a screen reader can't see them: these stand in for them.
        AutomationProperties.SetLiveSetting(_liveSays, AutomationLiveSetting.Polite);
        Button Cell(string name, Action run)
        {
            var b = new Button { IsTabStop = false };
            AutomationProperties.SetName(b, name);
            b.Click += (_, _) => run();
            return b;
        }
        _liveButtons.Children.Add(Cell("Keep the new number", KeepLive));
        _liveButtons.Children.Add(Cell("Put the old number back", () => PutBackLive()));
        Children.Add(_liveSays);
        Children.Add(_liveButtons);
        PreviewKeyDown += OnLiveKey;
    }

    // ------------------------------------------------------------------ starting

    /// <summary>The number of a block under a page position, or -1.</summary>
    private int NumberAt(Stroke block, Vector2 world)
    {
        if (!DragNumbers || block.Block is not (CalcContent or MathContent or SceneContent)) return -1;
        int id = SheetId(block);
        if (id < 0 || Sheet.Tokens(id).Count == 0 || !Matrix3x2.Invert(block.BlockToWorld, out var toBlock)) return -1;
        var at = Vector2.Transform(world, toBlock);
        float slop = 6 / (_view.Scale * BlockScale(block));
        var boxes = BlockRenderer.NumberBoxes(block.Block);
        if (boxes.Count != Sheet.Tokens(id).Count) return -1;
        int best = -1;
        float nearest = float.MaxValue;
        for (int i = 0; i < boxes.Count; i++)
        {
            float d = Vector2.Distance(boxes[i].Center, at);
            if (!boxes[i].Inflate(slop).Contains(at) || d >= nearest) continue;
            (best, nearest) = (i, d);
        }
        return best < 0 ? SceneLoadAt(block, at) : best;
    }

    private int SheetId(Stroke block)
    {
        _ = Sheet; // fills the list
        return _sheetStrokes.IndexOf(block);
    }

    private static float BlockScale(Stroke s) => MathF.Max(1e-3f, new Vector2(s.BlockToWorld.M11, s.BlockToWorld.M12).Length());

    private bool OverLiveNumber(Vector2 world) => PickAt(world) is [var one] && NumberAt(one, world) >= 0;

    /// <summary>The hold landed on a block: if it is on a number, that number can slide now.</summary>
    private bool TryHoldNumber(Stroke block, Vector2 world)
    {
        int token = NumberAt(block, world);
        if (token < 0) return false;
        OpenLive(block, token);
        PenOnNumber();
        return true;
    }

    private void PenOnNumber()
    {
        _gesture = Gesture.Live;
        _live!.Down = true;
        _live.LastX = _lastPenScreen.X;
        _live.LastTime = _newestTs;
        Diagnostics.Gesture = "Dragging a number";
        Render();
    }

    private void OpenLive(Stroke block, int token)
    {
        PutBackLive();
        ClearSelection();
        HideChips();
        int id = SheetId(block);
        var sheet = Sheet;
        var hidden = sheet.Dependents(id, token).Select(i => _sheetStrokes[i]).ToHashSet();
        hidden.Add(block);
        var box = BlockRenderer.NumberBoxes(block.Block!)[token];
        _live = new LiveDrag
        {
            Block = block, Id = id, Token = token, Drag = new NumberDrag(sheet.Tokens(id)[token]),
            Box = box, NewBox = box, Hidden = hidden,
        };
        _hidden = hidden;
        foreach (var s in hidden) _tiles?.Invalidate(s.Bounds);
        _previousTiles?.Dispose();
        _previousTiles = null;
        InvalidateDry();
        TryNumber();
        _liveButtons.Visibility = Visibility.Visible;
        Diagnostics.Log($"Holding a number: {hidden.Count - 1} block(s) follow it");
    }

    // ------------------------------------------------------------------ sliding

    private void ContinueLive(PointerPoint p)
    {
        if (_live is not { Down: true } live || !p.IsInContact) return;
        float x = (float)p.Position.X;
        double ms = p.Timestamp > live.LastTime ? (p.Timestamp - live.LastTime) / 1000.0 : 0;
        if (x == live.LastX) return;
        bool changed = live.Drag.Move(x - live.LastX, ms);
        live.LastX = x;
        live.LastTime = _newestTs = p.Timestamp;
        if (!changed) return;
        TryNumber();
        Render();
    }

    /// <summary>Works out what the page shows with the number as it is now.</summary>
    private void TryNumber()
    {
        var live = _live!;
        live.Change = Sheet.WithNumber(live.Id, live.Token, live.Drag.Text);
        live.Content = NewContent(live, measure: live.Block.Block is MathContent);
        live.NewBox = BlockRenderer.NumberBox(live.Content, live.Token) ?? live.Box;
        ForgetDrawn(live);
    }

    private BlockContent NewContent(LiveDrag live, bool measure)
    {
        string source = live.Change!.Source;
        switch (live.Block.Block)
        {
            case MathContent m:
            {
                // A formula resized by hand keeps its proportions as it gets longer.
                var (w0, h0) = BlockRenderer.MathSize(m.Latex, m.FontSize);
                var (w, h) = BlockRenderer.MathSize(source, m.FontSize);
                return m with { Latex = source, Width = m.Width * w / w0, Height = m.Height * h / h0 };
            }
            case CalcContent k when measure:
            {
                var (w, h) = BlockRenderer.CalcSize(source, k.FontSize, Sheet.Scope(live.Id));
                return k with { Source = source, Width = MathF.Max(w, k.Width), Height = h };
            }
            case CalcContent k: return k with { Source = source };
            case SceneContent sc: return sc with { Source = source };
            default: return live.Block.Block!;
        }
    }

    private static void ForgetDrawn(LiveDrag live)
    {
        foreach (var d in live.Drawn.Values) d.Dispose();
        live.Drawn.Clear();
    }

    /// <summary>The pen lifted: a hold that never slid selects the block, as holds do; otherwise the cells fill in.</summary>
    private void LiveLifted()
    {
        if (_live is not { } live) return;
        live.Down = false;
        if (!live.Drag.Changed)
        {
            var block = live.Block;
            PutBackLive();
            Select([block]);
            return;
        }
        ForgetDrawn(live); // guess first: show the answers now
        Focus(FocusState.Programmatic);
        SayNumber();
    }

    // ------------------------------------------------------------------ keep, put back

    private void KeepLive()
    {
        if (_live is not { } live) return;
        if (!live.Drag.Changed) { PutBackLive(); return; }
        var kept = live.Block.WithContent(NewContent(live, measure: true));
        string text = live.Drag.Text;
        CloseLive();
        Swap(live.Block, kept);
        Diagnostics.Log("Kept a dragged number");
        Say($"Kept {text}");
    }

    /// <summary>Drops the number being tried. True when there was a changed one, so Undo undoes just that.</summary>
    private bool PutBackLive()
    {
        if (_live is not { } live) return false;
        CloseLive();
        if (live.Drag.Changed) Say("Put back");
        return live.Drag.Changed;
    }

    private void CloseLive()
    {
        var live = _live!;
        _live = null;
        ForgetDrawn(live);
        _hidden = null;
        foreach (var s in live.Hidden) _tiles?.Invalidate(s.Bounds);
        _liveButtons.Visibility = Visibility.Collapsed;
        if (_gesture == Gesture.Live) _gesture = Gesture.Ignored;
        InvalidateDry();
        Render();
    }

    /// <summary>Another page was opened: its blocks are not this one's.</summary>
    private void ForgetLive()
    {
        if (_live is not null) CloseLive();
        _sheet = null;
    }

    /// <summary>
    /// A press while a number is open: the cells run, the number and its scale slide again (pen or mouse). Any
    /// other pen press returns false, and the caller's CommitEdit keeps the number.
    /// </summary>
    private bool TryPressLive(Vector2 screen, bool pen)
    {
        if (_live is not { Down: false } live) return false;
        var world = _view.ToWorld(screen);
        var (panel, _) = LivePanel(live);
        bool keep = panel.Keep.Contains(world);
        if (keep || panel.PutBack.Contains(world))
        {
            if (keep) KeepLive(); else PutBackLive();
            if (pen) _gesture = Gesture.Ignored;
            Render();
            return true;
        }
        if (!pen || !panel.Ruler.Contains(world) && !NumberInWorld(live, live.NewBox).Inflate(6 / _view.Scale).Contains(world)) return false;
        _lastPenScreen = screen;
        PenOnNumber();
        return true;
    }

    // ------------------------------------------------------------------ keyboard and screen reader

    /// <summary>
    /// N: opens the first number of the selected block, or of the first block in view that has one. Returns what to
    /// tell the user when there is none.
    /// </summary>
    public string? ChangeNumberByKeys()
    {
        if (!DragNumbers) return "Drag a number is off in Settings";
        if (_live is not null || _editor is not null) return null;
        var sheet = Sheet;
        var view = new RectF(0, 0, (float)ActualWidth, (float)ActualHeight).Transform(_view.ScreenToWorld);
        bool HasNumber(int i) => sheet.Tokens(i).Count > 0 && BlockRenderer.NumberBoxes(_sheetStrokes[i].Block!).Count == sheet.Tokens(i).Count;
        var ids = Enumerable.Range(0, _sheetStrokes.Count).Where(i => _selection.Count > 0
            ? _selectionSet.Contains(_sheetStrokes[i]) : _sheetStrokes[i].Bounds.Intersects(view));
        if (NewSceneId() is var made and >= 0 && _selection.Count == 0) ids = ids.Prepend(made);
        int id = ids.Where(HasNumber).DefaultIfEmpty(-1).First();
        if (id < 0) return "No calculation, formula or scene with a number here";
        OpenLive(_sheetStrokes[id], 0);
        Focus(FocusState.Programmatic);
        SayNumber();
        Render();
        return null;
    }

    private static bool KeyHeld(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    private void OnLiveKey(object sender, KeyRoutedEventArgs e)
    {
        if (_live is not { Down: false } live) return;
        bool shift = KeyHeld(VirtualKey.Shift);
        switch (e.Key)
        {
            case VirtualKey.Right or VirtualKey.Up:
            case VirtualKey.Left or VirtualKey.Down:
                if (live.Drag.Step(e.Key is VirtualKey.Right or VirtualKey.Up ? 1 : -1, fine: shift)) TryNumber();
                SayNumber();
                Render();
                break;
            case VirtualKey.Enter: KeepLive(); break;
            case VirtualKey.Escape: PutBackLive(); break;
            case VirtualKey.Tab when !KeyHeld(VirtualKey.Control):
            {
                // The next number of the same block; a changed one is kept on the way.
                int id = live.Id, count = Sheet.Tokens(id).Count;
                int next = (live.Token + (shift ? count - 1 : 1)) % count;
                KeepLive();
                if (id >= 0 && SheetIdOrNone(id) is { } block && next < Sheet.Tokens(id).Count) OpenLive(block, next);
                SayNumber();
                Render();
                break;
            }
            default: return;
        }
        e.Handled = true;
    }

    /// <summary>The block at a place in the sheet; keeping a number replaces its block but not its place.</summary>
    private Stroke? SheetIdOrNone(int id)
    {
        _ = Sheet;
        return id < _sheetStrokes.Count ? _sheetStrokes[id] : null;
    }

    private void SayNumber()
    {
        if (_live is not { } live) return;
        string unit = Sheet.Tokens(live.Id)[live.Token].Unit is { } u ? " " + u : "";
        var answers = live.Change!.Results.Where(r => r.Value.Lines is not null).SelectMany(r => r.Value.Lines!
            .Where((l, i) => l.Result is not null && l.Result != Sheet.Lines(r.Key)[i].Result)
            .Select(l => l.Input.Split('=')[0].Trim() + " is " + l.Result))
            .Concat(SceneAnswersToSay(live)).Take(3);
        Say(live.Drag.Text + unit + ". " + string.Join(", ", answers) + (live.Drag.Changed ? ". Enter keeps it, Escape puts it back" : ". Arrow keys change it"));
    }

    private void Say(string text)
    {
        AutomationProperties.SetName(_liveSays, text);
        FrameworkElementAutomationPeer.CreatePeerForElement(_liveSays)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    // ------------------------------------------------------------------ drawing

    private static RectF NumberInWorld(LiveDrag live, RectF box) => box.Transform(live.Block.BlockToWorld);

    /// <summary>
    /// The scale and cells, and how far a calculation's later lines move down to make room (0 when the panel goes
    /// under the whole block: formulas, last lines, turned blocks).
    /// </summary>
    private (NumberPanel Panel, float Gap) LivePanel(LiveDrag live)
    {
        var number = NumberInWorld(live, live.Box);
        var block = live.Block.Bounds;
        var m = live.Block.BlockToWorld;
        bool opens = live.Block.Block is CalcContent && MathF.Abs(m.M12) < 1e-3f && m.M11 > 0;
        float bottom = opens ? Vector2.Transform(new Vector2(0, live.Box.Y + LineHeight(live)), m).Y : block.Bottom;
        var origin = Snapping.ToGrid(number.Center, _settings);
        var panel = NumberPanel.Layout(number, block, bottom, PageGeometry.GridSpacing, origin, _view.Scale);
        return (panel, opens ? (panel.Frame.Bottom - bottom + 0.2f * panel.Unit) / BlockScale(live.Block) : 0);
    }

    private static float LineHeight(LiveDrag live) => BlockRenderer.CalcLineHeight((CalcContent)live.Block.Block!);
    private static int LineOf(LiveDrag live) => (int)MathF.Round(live.Box.Y / LineHeight(live));

    /// <summary>The blocks a dragged number touches, with their new values, and the panel; in page coordinates.</summary>
    private void DrawLive(CanvasDrawingSession ds)
    {
        if (_live is not { } live) return;
        long start = Stopwatch.GetTimestamp();
        float px = 1f / _view.Scale;
        var visible = new RectF(0, 0, (float)ActualWidth, (float)ActualHeight).Transform(_view.ScreenToWorld);
        var (panel, gap) = LivePanel(live);

        // The sheet shows behind the panel and the lines it moved, framed like a ruled table.
        var block = live.Block.Bounds;
        var table = panel.Frame;
        if (gap > 0)
        {
            float g = PageGeometry.GridSpacing;
            float up = MathF.Ceiling((panel.Frame.Y - block.Y) / g) * g;
            float down = MathF.Ceiling(MathF.Max(0, block.Bottom + gap * BlockScale(live.Block) - panel.Frame.Bottom) / g) * g;
            table = new RectF(panel.Frame.X, panel.Frame.Y - up, panel.Frame.Width, up + panel.Frame.Height + down);
        }
        // Blocks that follow the number and would end up under the panel move down with it, all by the same amount.
        bool InTheWay(Stroke s) => s.Bounds.Y >= block.Center.Y && s.Bounds.X < table.Right && s.Bounds.Right > table.X;
        float push = live.Hidden.Any(s => s != live.Block && InTheWay(s) && s.Bounds.Intersects(table)) ? table.Bottom - block.Bottom : 0;

        if (!ReferenceEquals(live.DrawnOn, _device)) { ForgetDrawn(live); live.DrawnOn = _device; }
        // The held block last, so nothing covers it.
        foreach (var (id, result) in live.Change!.Results.OrderBy(r => r.Key == live.Id))
        {
            var s = _sheetStrokes[id];
            if (id != live.Id && !s.Bounds.Intersects(visible)) continue;
            if (!live.Drawn.TryGetValue(id, out var list))
            {
                // Drawn once per value, so the pen's many reports only replay it.
                live.Drawn[id] = list = new CanvasCommandList(_device);
                using var into = list.CreateDrawingSession();
                BlockRenderer.DrawLive(into, s, id == live.Id ? live.Content : s.Block!, result, Sheet, id,
                    hide: GuessFirst && live.Down, id == live.Id && gap > 0 ? LineOf(live) : int.MaxValue, gap);
            }
            var down = new Vector2(0, id != live.Id && InTheWay(s) ? push : 0);
            var behind = id == live.Id ? table : down.Y > 0 ? s.Bounds.Offset(0, down.Y) : RectF.Empty;
            if (!behind.IsEmpty) ds.FillRectangle(behind.X, behind.Y, behind.Width, behind.Height, PaperRenderer.Paper);
            ds.DrawImage(list, down);
        }

        DrawLivePanel(ds, live, panel, table, px);
        if (live.Down) Diagnostics.RecordPanFrame((Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency);
    }

    private static void DrawLivePanel(CanvasDrawingSession ds, LiveDrag live, NumberPanel p, RectF table, float px)
    {
        float u = p.Unit;
        void Box(RectF r, Color c) => ds.DrawRectangle(r.X, r.Y, r.Width, r.Height, c, px);
        Box(table, SheetLine);
        ds.DrawLine(p.Frame.X, p.Frame.Y, p.Frame.Right, p.Frame.Y, SheetLine, px);
        ds.DrawLine(p.Frame.X, p.Frame.Bottom, p.Frame.Right, p.Frame.Bottom, SheetLine, px);

        // The held number: a box with two grips, and a leader down to the scale.
        var number = NumberInWorld(live, live.NewBox).Inflate(3 * px);
        Box(number, Orange);
        float grip = 6 * px;
        foreach (float x in new[] { number.X, number.Right })
            ds.FillRectangle(x - grip / 2, number.Center.Y - grip / 2, grip, grip, Orange);
        float cx = p.Ruler.Center.X, y = p.Ruler.Y + 0.6f * u;
        ds.DrawLine(cx, number.Bottom, cx, y, Orange, px);

        // The scale: a dimension line, one tick for each tenth of a step, longer on whole steps.
        float half = 2.9f * u, tick = 0.5f * u;
        ds.DrawLine(cx - half, y, cx + half, y, Yellow, px);
        foreach (int side in new[] { -1, 1 })
        {
            var tip = new Vector2(cx + side * half, y);
            ds.DrawLine(tip, tip + new Vector2(-side * 0.3f * u, -0.12f * u), Yellow, px);
            ds.DrawLine(tip, tip + new Vector2(-side * 0.3f * u, 0.12f * u), Yellow, px);
        }
        for (int i = -5; i <= 5; i++)
        {
            float h = (live.Drag.IsWholeStep(i) ? 0.35f : 0.18f) * u;
            ds.DrawLine(cx + i * tick, y - h, cx + i * tick, y + h, Yellow, px);
        }
        ds.FillCircle(cx, y, 0.2f * u, Orange);
        float label = y + 0.95f * u;
        Letter(ds, live.Drag.TextAt(-5), new Vector2(cx - 2.2f * u, label), Yellow, 0.55f * u);
        Letter(ds, live.Drag.Text, new Vector2(cx, label), ChipText, 0.7f * u);
        Letter(ds, live.Drag.TextAt(5), new Vector2(cx + 2.2f * u, label), Yellow, 0.55f * u);

        if (live.Down) return; // the cells fill in when the pen lifts
        ds.FillRectangle(p.Keep.X, p.Keep.Y, p.Keep.Width, p.Keep.Height, ChipText);
        Box(p.Keep, SheetLine);
        Box(p.PutBack, SheetLine);
        Letter(ds, "Keep", p.Keep.Center, CellText, 0.8f * u);
        Letter(ds, "Put back", p.PutBack.Center, ChipText, 0.8f * u);
    }

    private static string _letterFont = PaperRenderer.IsoFont;
    private static readonly Dictionary<(string, float), CanvasTextFormat> LetterFormats = new();

    /// <summary>Drafting lettering centred on a point, sized in page units so it zooms with the sheet.</summary>
    private static void Letter(CanvasDrawingSession ds, string text, Vector2 at, Color color, float size)
    {
        // Kept between frames: opening the font file for each word is slow.
        if (!LetterFormats.TryGetValue((_letterFont, size), out var format)) LetterFormats[(_letterFont, size)] = format = new CanvasTextFormat
        {
            FontFamily = _letterFont, FontSize = size, WordWrapping = CanvasWordWrapping.NoWrap,
            HorizontalAlignment = CanvasHorizontalAlignment.Center, VerticalAlignment = CanvasVerticalAlignment.Center,
        };
        try { ds.DrawText(text, at, color, format); }
        catch (Exception) when (_letterFont != "Segoe UI")
        {
            _letterFont = "Segoe UI";
            Letter(ds, text, at, color, size);
        }
    }

    // ------------------------------------------------------------------ CI

    /// <summary>
    /// CI: slides the first number on the page 120 steps, a frame each, and leaves it open for the screenshot.
    /// Starts with OK when the middle frame stays under 16 ms, or within a fifth of an unchanged frame: showing a frame
    /// waits for the screen, which alone takes 16 ms on the CI machine.
    /// </summary>
    public string RunDragTest()
    {
        if (ChangeNumberByKeys() is { } none) return "FAILED " + none;
        var times = new List<double>();
        var working = new List<double>();
        var still = new List<double>();
        RenderNow(0);
        for (int i = 0; i < 30; i++)
        {
            // The same frame with nothing changed: what this machine needs just to show the page.
            long t = Stopwatch.GetTimestamp();
            RenderNow(0);
            still.Add((Stopwatch.GetTimestamp() - t) * 1000.0 / Stopwatch.Frequency);
        }
        for (int i = 0; i < 120; i++)
        {
            long t = Stopwatch.GetTimestamp();
            _live!.Drag.Step(i < 60 ? 10 : -9, fine: false);
            TryNumber();
            working.Add((Stopwatch.GetTimestamp() - t) * 1000.0 / Stopwatch.Frequency);
            RenderNow(0);
            times.Add((Stopwatch.GetTimestamp() - t) * 1000.0 / Stopwatch.Frequency);
        }
        times.Sort();
        working.Sort();
        still.Sort();
        string result = $"drag a number: {_live!.Change!.Results.Count} blocks, median {times[60]:0.0} ms, p95 {times[114]:0.0} ms a frame ({working[60]:0.0} ms of it working out); a frame with no change {still[15]:0.0} ms";
        Render();
        return (times[60] < Math.Max(16, still[15] * 1.2) ? "OK " : "SLOW ") + result;
    }
}
