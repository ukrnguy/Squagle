using System.Numerics;
using Squagle.Calc;
using Squagle.Ink;
using Squagle.Precision;
using Squagle.Rendering;

namespace Squagle.Controls;

/// <summary>
/// Calculations across a page (v0.17 part E): calculation blocks run top to bottom on one calculator, so a later
/// block can use what an earlier one defined; and any formula can become a plot.
/// </summary>
public sealed partial class InkSurface
{
    private void HookCalcScope() => BlockRenderer.CalcScope = ScopeOf;

    private LiveSheet? _sheet;
    private readonly List<Stroke> _sheetStrokes = new(); // the sheet's block ids are places in this list

    /// <summary>The page's calculations, formulas and plots as one sheet, made again after one of them changes.</summary>
    private LiveSheet Sheet
    {
        get
        {
            if (_sheet is not null) return _sheet;
            _sheetStrokes.Clear();
            // Top to bottom; blocks side by side (within half a line) left to right.
            _sheetStrokes.AddRange(Document.Strokes.Where(s => InSheet(s.Block)).OrderBy(PageOrder));
            return _sheet = new LiveSheet(_sheetStrokes.Select((s, i) => s.Block switch
            {
                CalcContent c => new LiveBlock(i, LiveKind.Calc, c.Source),
                MathContent m => new LiveBlock(i, LiveKind.Formula, m.Latex),
                SceneContent sc => new LiveBlock(i, LiveKind.Scene, sc.Source, sc.Scene),
                Graph3DContent g => new LiveBlock(i, LiveKind.Graph3D, g.Source),
                Scene3DContent g => new LiveBlock(i, LiveKind.Scene3D, g.Source),
                _ => new LiveBlock(i, LiveKind.Plot, ((PlotContent)s.Block!).Source),
            }));
        }
    }

    private static bool InSheet(BlockContent? b) => b is CalcContent or MathContent or PlotContent or SceneContent or Turnable3D;
    private static (float, float) PageOrder(Stroke s) => (MathF.Round(s.Bounds.Y / 12f), s.Bounds.X);

    /// <summary>
    /// Everything the blocks above this one define. A block that isn't on the page yet (one being typed) counts
    /// from where it is drawn.
    /// </summary>
    private Calculator ScopeOf(Stroke block)
    {
        if (_editing is not null && ReferenceEquals(block, _editPreview)) block = _editing;
        var sheet = Sheet;
        int id = _sheetStrokes.IndexOf(block);
        if (id < 0)
        {
            var at = PageOrder(block);
            id = _sheetStrokes.FindIndex(s => PageOrder(s).CompareTo(at) > 0);
        }
        return id < 0 ? sheet.ScopeBelow() : sheet.Scope(id);
    }

    /// <summary>The names the block in the open box can use.</summary>
    private Calculator EditScope() =>
        ScopeOf(_editing ?? Stroke.CreateBlock(new CalcContent("", CalcContent.DefaultFontSize, 1, 1), _editOrigin, 0));

    /// <summary>A calculation or formula changed: answers and plots that use it may differ now.</summary>
    private void RefreshCalcBlocks(StrokeChange change)
    {
        if (!change.Strokes.Any(s => InSheet(s.Block))) return;
        _sheet = null;
        PutBackLive(); // something else changed the page under a number being tried
        Refresh3D();
        var changed = change.Strokes.ToHashSet();
        foreach (var s in Document.Strokes)
        {
            if (s.Block is not (CalcContent or PlotContent or SceneContent or Turnable3D)) continue;
            s.InvalidateCache();
            if (!changed.Contains(s)) _tiles?.Invalidate(s.Bounds);
        }
    }

    public bool CanPlotSelection => _selection.Count == 1 && _selection[0].Block is MathContent m && LatexToCalc.PlotSource(m.Latex) is not null;

    /// <summary>Places a plot of the selected formula under it.</summary>
    public string PlotSelectedMath()
    {
        if (_selection.Count != 1 || _selection[0].Block is not MathContent m) return "Select a formula to plot";
        return PlotLatexBelow(_selection[0], m.Latex);
    }

    private string PlotLatexBelow(Stroke anchor, string latex)
    {
        if (LatexToCalc.PlotSource(latex) is not { } src) return "Squagle can't plot that formula yet";
        var at = new Vector2(anchor.Bounds.X, anchor.Bounds.Y + anchor.Bounds.Height + 24);
        bool surface = LatexToCalc.IsSurface(src);
        if (surface) at = Snapping.ToGrid(at, _settings);
        var plot = Stroke.CreateBlock(surface ? Graph3DContent.Of(src) : new PlotContent(src, PlotContent.DefaultWidth, PlotContent.DefaultHeight), at, anchor.Color);
        Document.Add(plot);
        Document.Commit(new AddOp(new[] { plot }));
        Diagnostics.Log($"Plotted {latex} as {src}");
        Select(new[] { plot });
        if (surface) return TurnGraphs ? "Plotted in 3D. Tap it with the pen to turn it" : "Plotted in 3D. Press 3 to turn it";
        return "Plotted. Edit the plot to change the range (x = -5 .. 5)";
    }

    /// <summary>Handwriting to LaTeX, then a plot of it under the new formula.</summary>
    public async Task<string> ConvertSelectionToPlotAsync(Squagle.Recognition.FormulaRecognizer recognizer)
    {
        string message = await ConvertSelectionToFormulaAsync(recognizer);
        if (_selection.Count == 1 && _selection[0].Block is MathContent m) return PlotLatexBelow(_selection[0], m.Latex);
        return message;
    }
}
