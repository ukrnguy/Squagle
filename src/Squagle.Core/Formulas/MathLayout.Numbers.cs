using System.Numerics;
using Squagle.Calc;
using Squagle.Ink;

namespace Squagle.Formulas;

public static partial class MathLayout
{
    /// <summary>
    /// Where each draggable number of a formula sits in its figure, in the order of
    /// <see cref="NumberTokens.FindLatex"/>. The layout has no text positions, so the digits are laid out in
    /// colours nothing else uses and found again by colour. Empty when the formula doesn't lay out.
    /// </summary>
    public static IReadOnlyList<RectF> NumberBoxes(string latex, float fontSize)
    {
        var tokens = NumberTokens.FindLatex(latex);
        if (tokens.Count is 0 or > 200) return [];
        string marked = latex;
        for (int i = tokens.Count - 1; i >= 0; i--)
        {
            // The sign stays outside: inside braces it would be spaced like "minus nothing".
            int start = tokens[i].Start + (tokens[i].Mantissa < 0 ? 1 : 0);
            marked = marked[..start] + $@"\color{{#0102{i + 1:X2}}}{{{marked[start..tokens[i].End]}}}" + marked[tokens[i].End..];
        }
        var fig = Layout(marked, fontSize);
        if (!fig.Ok) return [];
        var boxes = new RectF[tokens.Count];
        for (int i = 0; i < boxes.Length; i++)
        {
            uint argb = 0xFF010200u | (uint)(i + 1);
            var points = fig.Shapes.Where(s => s.Color == argb).SelectMany(s => s.Path)
                .Where(g => g.Kind != MathSegmentKind.Close).Select(g => g.P).ToArray();
            if (points.Length == 0) return [];
            boxes[i] = RectF.Bounds(points);
        }
        return boxes;
    }
}
