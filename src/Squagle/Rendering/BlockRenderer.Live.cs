using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Squagle.Calc;
using Squagle.Formulas;
using Squagle.Ink;
using Windows.UI;

namespace Squagle.Rendering;

/// <summary>Drawing blocks while a number is dragged: new answers beside the old ones, and where the numbers are.</summary>
internal static partial class BlockRenderer
{
    private static readonly CanvasStrokeStyle Round = new() { LineJoin = CanvasLineJoin.Round };
    private static readonly CanvasStrokeStyle Dashed = new() { LineJoin = CanvasLineJoin.Round, DashStyle = CanvasDashStyle.Dash };

    /// <summary>
    /// What a calculation shows. With <paramref name="Was"/>, answers that differ from it show both values (or
    /// "?" when <paramref name="Hide"/>). Lines after <paramref name="GapAfter"/> move down by <paramref name="Gap"/>.
    /// </summary>
    private sealed record CalcLook(IReadOnlyList<CalcLine> Lines, IReadOnlyList<CalcLine>? Was = null, bool Hide = false,
        int GapAfter = int.MaxValue, float Gap = 0);

    /// <summary>Draws a block as it looks with a number tried out.</summary>
    public static void DrawLive(CanvasDrawingSession ds, Stroke s, BlockContent content, LiveResult now, LiveSheet sheet, int id,
        bool hide, int gapAfter, float gap)
    {
        var old = ds.Transform;
        ds.Transform = s.BlockToWorld * old;
        try
        {
            switch (content)
            {
                case CalcContent k when now.Lines is { } lines:
                    DrawCalc(ds, k, s.Color.ToColor(), new CalcLook(lines, sheet.Lines(id), hide, gapAfter, gap));
                    break;
                case PlotContent p when now.Plot is { } plot:
                    DrawPlot(ds, p, s.Color.ToColor(), plot, sheet.PlotOf(id), hide);
                    break;
                case MathContent m:
                    DrawMath(ds, m, s.Color.ToColor());
                    break;
            }
        }
        finally
        {
            ds.Transform = old;
        }
    }

    /// <summary>One changed answer: the new value in its place, the old one struck through beside it.</summary>
    private static bool DrawChangedAnswer(CanvasDrawingSession ds, CalcContent k, CalcLook look, int i, float y,
        Microsoft.Graphics.Canvas.Text.CanvasTextFormat format)
    {
        string now = CalcRight(look.Lines[i]), was = i < look.Was!.Count ? CalcRight(look.Was[i]) : "";
        if (now == was) return false;
        string shown = look.Hide ? "= ?" : now;
        float x = k.Width - TextWidth(shown, format);
        ds.DrawText(shown, x, y, look.Lines[i].Error is null || look.Hide ? ResultColor : ErrorColor, format);
        if (look.Was[i].Result is not { } before) return true;
        // Left of the new value when there is room, otherwise just outside the block.
        float w = TextWidth(before, format), gap = k.FontSize * 0.7f;
        float at = x - gap - w;
        if (at < TextWidth(look.Lines[i].Input.TrimEnd(), format) + gap) at = k.Width + gap;
        ds.DrawText(before, at, y, NoteColor, format);
        float mid = y + k.FontSize * 0.62f;
        ds.DrawLine(at - 2, mid, at + w + 2, mid, NoteColor, 1f);
        return true;
    }

    /// <summary>Height of one line of a calculation, in the block's own coordinates.</summary>
    public static float CalcLineHeight(CalcContent k) => k.FontSize * 1.45f;

    /// <summary>
    /// Where the draggable numbers are, in the block's own coordinates, in the order the live sheet lists them.
    /// </summary>
    public static IReadOnlyList<RectF> NumberBoxes(BlockContent content) => Boxes(content, null);

    /// <summary>One number's box; measures only that one, for every step of a drag.</summary>
    public static RectF? NumberBox(BlockContent content, int token) =>
        content is CalcContent ? (Boxes(content, token) is [var one] ? one : null)
        : Boxes(content, null) is var all && token < all.Count ? all[token] : null;

    private static IReadOnlyList<RectF> Boxes(BlockContent content, int? only)
    {
        switch (content)
        {
            case CalcContent k:
            {
                using var format = CalcFormat(k.FontSize);
                float lineH = CalcLineHeight(k);
                // A trailing space has no width on its own, so a bar is measured after it.
                float bar = TextWidth("|", format);
                float To(string text) => TextWidth(text + "|", format) - bar;
                return NumberTokens.Find(k.Source).Where((_, i) => only is null || i == only).Select(t =>
                {
                    int lineStart = t.Start == 0 ? 0 : k.Source.LastIndexOf('\n', t.Start - 1) + 1;
                    int line = k.Source.AsSpan(0, t.Start).Count('\n');
                    float x = To(k.Source[lineStart..t.Start]);
                    return new RectF(x, line * lineH, To(k.Source[lineStart..t.End]) - x, k.FontSize * 1.25f);
                }).ToList();
            }
            case MathContent m when Figure(m.Latex, m.FontSize) is { Ok: true } fig:
            {
                float sx = m.Width / fig.Width, sy = m.Height / fig.Height;
                return MathLayout.NumberBoxes(m.Latex, m.FontSize)
                    .Select(b => new RectF(b.X * sx, b.Y * sy, b.Width * sx, b.Height * sy)).ToList();
            }
            default: return [];
        }
    }
}
