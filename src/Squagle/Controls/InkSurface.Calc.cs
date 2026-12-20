using System.Numerics;
using Squagle.Calc;
using Squagle.Ink;
using Squagle.Rendering;

namespace Squagle.Controls;

/// <summary>
/// Calculations across a page (v0.17 part E): calculation blocks run top to bottom on one calculator, so a later
/// block can use what an earlier one defined; and any formula can become a plot.
/// </summary>
public sealed partial class InkSurface
{
    private void HookCalcScope() => BlockRenderer.CalcScope = PriorCalculator;

    /// <summary>A calculator holding everything the calculation blocks above <paramref name="block"/> defined.</summary>
    private Calculator PriorCalculator(CalcContent block)
    {
        var calc = new Calculator();
        foreach (var s in CalcBlocksInOrder())
        {
            if (ReferenceEquals(s.Block, block)) break;
            Calculator.Run(((CalcContent)s.Block!).Source, calc);
        }
        return calc;
    }

    /// <summary>Top to bottom; blocks side by side (within half a line) left to right.</summary>
    private IEnumerable<Stroke> CalcBlocksInOrder() =>
        Document.Strokes.Where(s => s.Block is CalcContent)
            .OrderBy(s => MathF.Round(s.Bounds.Y / 12f))
            .ThenBy(s => s.Bounds.X);

    /// <summary>A calculation changed: the blocks below it may show different answers now.</summary>
    private void RefreshCalcBlocks(StrokeChange change)
    {
        if (!change.Strokes.Any(s => s.Block is CalcContent)) return;
        foreach (var s in Document.Strokes)
        {
            if (s.Block is not CalcContent || change.Strokes.Contains(s)) continue;
            s.InvalidateCache();
            _tiles?.Invalidate(s.Bounds);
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
        var plot = Stroke.CreateBlock(new PlotContent(src, PlotContent.DefaultWidth, PlotContent.DefaultHeight), at, anchor.Color);
        Document.Add(plot);
        Document.Commit(new AddOp(new[] { plot }));
        Diagnostics.Log($"Plotted {latex} as {src}");
        Select(new[] { plot });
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
