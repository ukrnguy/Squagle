using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Squagle.Ink;
using Squagle.Pages;
using Squagle.Precision;
using Squagle.Rendering;
using Squagle.Study;
using Windows.System;
using Windows.UI;

namespace Squagle.Controls;

/// <summary>
/// Checkmarks (build 8), surface side: ticks, flags and dots in the margin, drawn over the page and never part of it.
/// Tapping one opens a note on the sheet with the reason and what was read.
/// </summary>
public sealed partial class InkSurface
{
    private static readonly Color Green = Color.FromArgb(255, 0x3E, 0x9A, 0x57);

    private sealed record ShownMark(CheckedLine Line, CheckedProblem Problem, Vector2 At);
    private sealed record OpenNote(ShownMark Mark, string Title, IReadOnlyList<(string Text, Action Run)> Cells, Stroke? Read, MarkPanel Panel);

    private IReadOnlyList<CheckedProblem> _checked = [];
    private readonly List<ShownMark> _marks = [];
    private OpenNote? _note;
    private StackPanel? _noteButtons;
    private long _pageChangedAt;

    /// <summary>Goes up with every change to the page, so the working on it is only looked for again when it may differ.</summary>
    public int PageVersion { get; private set; }

    /// <summary>How much of the right side a panel covers, so a note opens where it can be seen.</summary>
    public double CoveredRight { get; set; }

    private RectF VisibleBesidePanel => new RectF(0, 0, (float)Math.Max(1, ActualWidth - CoveredRight), (float)ActualHeight).Transform(_view.ScreenToWorld);

    /// <summary>How long nothing was written, and the pen hasn't been near.</summary>
    public double QuietMs => _gesture != Gesture.None ? 0 : Math.Min(MsSince(_penLastSeen), MsSince(_pageChangedAt));

    /// <summary>The pen, mouse or a finger came down on the page: reading stops.</summary>
    public event Action? PressedOnPage;
    public event Action<CheckedLine>? MisreadPicked;
    public event Action<CheckedLine>? NotAMistakePicked;

    public void InitChecks()
    {
        Document.Changed += change =>
        {
            PageVersion++;
            _pageChangedAt = Now;
            if (_marks.Count == 0) return;
            // A mark never outlives its ink, not even until the pen is still again.
            var gone = change.Strokes.ToHashSet();
            if (change.Kind != StrokeChangeKind.Restyled && _marks.RemoveAll(m => m.Line.Line.Ink.Any(gone.Contains)) > 0) CloseNote();
        };
        _noteButtons = new StackPanel { Opacity = 0, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        Children.Add(_noteButtons);
        PreviewKeyDown += OnNoteKey;
    }

    public List<WorkingProblem> FindWorking() => ProblemFinder.Find(Document.Strokes);

    /// <summary>One line drawn for the formula reader.</summary>
    public (byte[] Gray, int W, int H) DrawLineToRead(WorkingLine line) => RenderGray(line.Ink);

    public IReadOnlyList<CheckedProblem> Checked => _checked;

    /// <summary>Shows these marks instead of the ones on the page now.</summary>
    public void ShowChecks(IReadOnlyList<CheckedProblem> problems)
    {
        if (problems.Count == 0 && _checked.Count == 0) return;
        _checked = problems;
        _marks.Clear();
        foreach (var p in problems.Where(p => p.HasMarks))
        {
            float? left = _settings.Layout == PageLayout.Pages ? PageGeometry.PageRect(_settings.Size, 0).X : null;
            var spots = MarkLayout.Spots(p, Document.Strokes, PageGeometry.GridSpacing, left);
            for (int i = 0; i < p.Lines.Count; i++)
                if (p.Lines[i].Mark != LineMark.None) _marks.Add(new ShownMark(p.Lines[i], p, spots[i]));
        }
        if (_note is { } note)
        {
            var same = _marks.FirstOrDefault(m => m.Line.Line.Signature == note.Mark.Line.Line.Signature && m.Line.Mark == note.Mark.Line.Mark && m.At == note.Mark.At);
            if (same is null) CloseNote(); else _note = note with { Mark = same };
        }
        Render();
    }

    /// <summary>Another page: its marks are not this one's.</summary>
    public void ForgetChecks()
    {
        CloseNote();
        (_checked, _pageChangedAt) = ([], 0);
        _marks.Clear();
        PageVersion++;
    }

    // ------------------------------------------------------------------ the note

    private void OpenNoteOn(ShownMark mark)
    {
        CloseNote();
        ClearSelection();
        var line = mark.Line;
        var cells = new List<(string, Action)>();
        bool written = line.Line.Typed is null;
        if (written) cells.Add((line.Mark == LineMark.LookAgain ? "Misread, fix it" : "Fix what was read", () => MisreadPicked?.Invoke(line)));
        if (line.Mark == LineMark.LookAgain) cells.Add(("Not a mistake", () => NotAMistakePicked?.Invoke(line)));
        if (cells.Count < 2) cells.Add(("Close", () => { }));
        string title = line.Mark switch { LineMark.Follows => "Follows", LineMark.LookAgain => "Worth another look", _ => "Can't tell" };

        float u = MarkPanel.UnitFor(PageGeometry.GridSpacing, _view.Scale);
        float wide = MathF.Max(SheetFont.Width(line.Why, 0.6f * u), SheetFont.Width(title, 0.85f * u)) / u + 1.2f, high = 0;
        MathContent? read = null;
        if (written && line.Read.Latex.Length > 0)
        {
            float size = 0.8f * u;
            var (w, h) = BlockRenderer.MathSize(line.Read.Latex, size);
            float most = 20 * u;
            if (w > most) { size *= most / w; (w, h) = BlockRenderer.MathSize(line.Read.Latex, size); }
            read = new MathContent(line.Read.Latex, size, w, h);
            wide = MathF.Max(wide, (w + SheetFont.Width("Squagle read", 0.6f * u)) / u + 1.8f);
            high = h / u + 0.6f;
        }
        var visible = VisibleBesidePanel;
        var origin = Snapping.ToGrid(line.Line.Box.Center, _settings);
        var panel = MarkPanel.Layout(line.Line.Box, wide, high, cells.Count, PageGeometry.GridSpacing, origin, _view.Scale, visible);
        Stroke? formula = null;
        if (read is not null)
        {
            float x = panel.Frame.X + 1.2f * u + SheetFont.Width("Squagle read", 0.6f * u);
            formula = Stroke.CreateBlock(read, new Vector2(x, panel.Frame.Y + 2.7f * u + (high * u - read.Height) / 2), 0xFFE8E6E1);
        }
        _note = new OpenNote(mark, title, cells, formula, panel);

        // The cells are drawn on the sheet, where a screen reader can't see them: these stand in for them.
        _noteButtons!.Children.Clear();
        foreach (var (text, run) in cells)
        {
            var b = new Button { IsTabStop = false };
            AutomationProperties.SetName(b, text);
            b.Click += (_, _) => { CloseNote(); run(); };
            _noteButtons.Children.Add(b);
        }
        _noteButtons.Visibility = Visibility.Visible;
        Say($"{title}. {line.Why}" + (line.Read.Latex.Length > 0 ? $" Read as {line.Read.Latex}." : "") + $" Enter: {cells[0].Item1}. Arrow keys go to the next mark");
        Render();
    }

    private void CloseNote()
    {
        if (_note is null) return;
        _note = null;
        _noteButtons!.Visibility = Visibility.Collapsed;
        Render();
    }

    /// <summary>
    /// A press on a mark or on the open note runs it. Anywhere else the note closes and the press goes on to write.
    /// </summary>
    private bool TryPressCheck(Vector2 screen)
    {
        PressedOnPage?.Invoke();
        if (_marks.Count == 0) return false;
        var world = _view.ToWorld(screen);
        var closed = _note?.Mark;
        if (_note is { } note)
        {
            for (int i = 0; i < note.Panel.Cells.Count; i++)
            {
                if (!note.Panel.Cells[i].Contains(world)) continue;
                CloseNote();
                note.Cells[i].Run();
                return true;
            }
            if (note.Panel.Frame.Contains(world)) return true;
            CloseNote();
        }
        float reach = MathF.Max(MarkLayout.Half + 2, 12 / _view.Scale);
        var hit = _marks.Where(m => Vector2.Distance(m.At, world) <= reach).MinBy(m => Vector2.Distance(m.At, world));
        // Zoomed out the reach grows, but the working itself is always for writing.
        if (hit is null || Vector2.Distance(hit.At, world) > MarkLayout.Half + 2 && hit.Problem.Problem.Area.Contains(world)) return false;
        if (hit == closed) return true; // the same mark again just closes it
        OpenNoteOn(hit);
        return true;
    }

    /// <summary>Opens the next mark, starting with the first line worth another look. Returns what to say when there is none.</summary>
    public string? NextMarkByKeys(int step = 1)
    {
        if (_marks.Count == 0) return "No marks on this page. Press F7 to check it";
        int now = _note is { } open ? _marks.IndexOf(open.Mark) : -1;
        int at = now >= 0 ? (now + step + _marks.Count) % _marks.Count : Math.Max(0, _marks.FindIndex(m => m.Line.Mark == LineMark.LookAgain));
        var visible = VisibleBesidePanel;
        if (!visible.Contains(_marks[at].At)) ShowArea(_marks[at].Line.Line.Box);
        OpenNoteOn(_marks[at]);
        Focus(FocusState.Programmatic);
        return null;
    }

    private void OnNoteKey(object sender, KeyRoutedEventArgs e)
    {
        if (_note is not { } note || _gesture != Gesture.None || KeyHeld(VirtualKey.Control)) return;
        switch (e.Key)
        {
            case VirtualKey.Right or VirtualKey.Down: NextMarkByKeys(1); break;
            case VirtualKey.Left or VirtualKey.Up: NextMarkByKeys(-1); break;
            case VirtualKey.Tab: NextMarkByKeys(KeyHeld(VirtualKey.Shift) ? -1 : 1); break;
            case VirtualKey.Enter: CloseNote(); note.Cells[0].Run(); break;
            case VirtualKey.Delete when note.Cells.Any(c => c.Text == "Not a mistake"): CloseNote(); note.Cells.First(c => c.Text == "Not a mistake").Run(); break;
            case VirtualKey.Escape: CloseNote(); Say("Closed"); break;
            default: return;
        }
        e.Handled = true;
    }

    // ------------------------------------------------------------------ drawing, in page coordinates

    private void DrawChecks(CanvasDrawingSession ds)
    {
        if (_marks.Count == 0) return;
        foreach (var p in _checked)
            if (p.Holds && p.Problem.Lines[^1].Answer is { } answer && _marks.Any(m => m.Problem == p))
            {
                var b = answer.Area.Inflate(answer.Box.IsBlock ? 4 : 2);
                ds.DrawRectangle(b.X, b.Y, b.Width, b.Height, Green, 2);
            }
        foreach (var m in _marks) DrawMark(ds, m.Line.Mark, m.At);
        if (_note is { } note) DrawNote(ds, note);
    }

    /// <summary>The three marks differ in shape, so they can be told apart without colour.</summary>
    private static void DrawMark(CanvasDrawingSession ds, LineMark mark, Vector2 at)
    {
        switch (mark)
        {
            case LineMark.Follows:
                ds.DrawLine(at + new Vector2(-7, 0), at + new Vector2(-2, 5), Green, 2.6f, RoundEnds);
                ds.DrawLine(at + new Vector2(-2, 5), at + new Vector2(8, -6), Green, 2.6f, RoundEnds);
                break;
            case LineMark.LookAgain:
                using (var flag = CanvasGeometry.CreatePolygon(ds, [at + new Vector2(-5, -9), at + new Vector2(8, -9), at + new Vector2(4, -4), at + new Vector2(8, 1), at + new Vector2(-5, 1)]))
                    ds.FillGeometry(flag, Yellow);
                ds.DrawLine(at + new Vector2(-5, -9), at + new Vector2(-5, 9), Yellow, 1.8f);
                break;
            case LineMark.CantTell:
                ds.DrawCircle(at, 4.5f, Muted, 2);
                break;
        }
    }

    private static readonly CanvasStrokeStyle RoundEnds = new() { StartCap = CanvasCapStyle.Round, EndCap = CanvasCapStyle.Round };

    private void DrawNote(CanvasDrawingSession ds, OpenNote note)
    {
        float px = 1f / _view.Scale, u = note.Panel.Unit;
        var f = note.Panel.Frame;
        var line = note.Mark.Line.Line.Box;
        var tone = note.Mark.Line.Mark switch { LineMark.Follows => Green, LineMark.LookAgain => Yellow, _ => Muted };

        // The line is underlined, and a leader runs from it to the note.
        ds.DrawLine(line.X, line.Bottom + 3, line.Right, line.Bottom + 3, tone, 1.6f);
        var from = new Vector2(line.Right, line.Bottom + 3);
        ds.FillCircle(from, 2.5f, tone);
        if (f.X > line.Right)
        {
            float y = Math.Clamp(from.Y, f.Y + 0.5f * u, f.Bottom - 0.5f * u), bend = (from.X + f.X) / 2;
            ds.DrawLine(from, new Vector2(bend, from.Y), tone, px);
            ds.DrawLine(bend, from.Y, bend, y, tone, px);
            ds.DrawLine(bend, y, f.X, y, tone, px);
        }
        else ds.DrawLine(from.X, from.Y, from.X, f.Y, tone, px);

        ds.FillRectangle(f.X, f.Y, f.Width, f.Height, PaperRenderer.Paper);
        ds.DrawRectangle(f.X, f.Y, f.Width, f.Height, SheetLine, px);
        float x = f.X + 0.6f * u;
        SheetFont.Draw(ds, note.Title, new Vector2(x, f.Y + 0.95f * u), ChipText, 0.85f * u);
        SheetFont.Draw(ds, note.Mark.Line.Why, new Vector2(x, f.Y + 2.1f * u), ChipText, 0.6f * u);
        if (note.Read is { } read)
        {
            SheetFont.Draw(ds, "Squagle read", new Vector2(x, read.Bounds.Center.Y), Muted, 0.6f * u);
            BlockRenderer.Draw(ds, read);
        }
        for (int i = 0; i < note.Cells.Count; i++)
        {
            var c = note.Panel.Cells[i];
            if (i == 0) ds.FillRectangle(c.X, c.Y, c.Width, c.Height, ChipText);
            ds.DrawRectangle(c.X, c.Y, c.Width, c.Height, SheetLine, px);
            Letter(ds, note.Cells[i].Text, c.Center, i == 0 ? CellText : ChipText, 0.65f * u);
        }
    }

    // ------------------------------------------------------------------ CI

    /// <summary>CI: puts typed working on the page, one line of it off, for the marks and the screenshot.</summary>
    public void AddCheckSample()
    {
        var area = _settings.Layout == PageLayout.Pages ? PageGeometry.PageRect(_settings.Size, 0) : new RectF(0, 0, 760, 1000);
        float y = area.Y + 120;
        var added = new List<Stroke>();
        foreach (var rows in new[] { new[] { "2x + 1 = 5", "2x = 4", "x = 2", "x = 3" }, ["3y - 6 = 9", "3y = 15", "y = 5"] })
        {
            foreach (var latex in rows)
            {
                var (w, h) = BlockRenderer.MathSize(latex, MathContent.DefaultFontSize);
                added.Add(Stroke.CreateBlock(new MathContent(latex, MathContent.DefaultFontSize, w, h), new Vector2(area.X + 120, y), 0xFFEDEBE6));
                y += h + 10;
            }
            y += 150;
        }
        // A box drawn round the last answer.
        var b = added[^1].Bounds.Inflate(6);
        var box = new Stroke(0xFFEDEBE6, 2, false);
        foreach (var (px, py) in new[] { (b.X, b.Y), (b.Right, b.Y + 1), (b.Right, b.Bottom), (b.X + 1, b.Bottom), (b.X, b.Y + 2) }) box.Add(new InkPoint(px, py, 0.5f));
        added.Add(box);
        Document.Add(added);
        ResetView(keepPlace: false);
    }

    /// <summary>CI: what the marks say, line by line.</summary>
    public string MarksInWords() => string.Join(" / ", _checked.Select(p => string.Join(", ", p.Lines.Select(l => l.Mark)) + (p.Holds ? " (holds)" : "")));
}
