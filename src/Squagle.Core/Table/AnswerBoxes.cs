using System.Numerics;
using Squagle.Ink;

namespace Squagle.Table;

/// <summary>A box drawn round an answer (or a \boxed formula): its stroke, and the area inside to keep covered.</summary>
public sealed record AnswerBox(Stroke Box, RectF Area)
{
    /// <summary>
    /// Whether a stroke belongs under the cover. One point inside is enough: showing too little is fixed with one
    /// tap, showing too much can't be taken back.
    /// </summary>
    public bool Hides(Stroke s) => s != Box && s.Bounds.Intersects(Area) && s.Points.Any(p => Inside(p.X, p.Y));

    private bool Inside(float x, float y) => x > Area.X && x < Area.Right && y > Area.Y && y < Area.Bottom;
}

/// <summary>Finds the boxed answers on a page, so a study table covers them until their owner taps Show.</summary>
public static class AnswerBoxes
{
    // A box round an answer: from a few letters to about three lines high, in page units (96 to the inch).
    private const float MinWidth = 24, MinHeight = 14, MaxWidth = 600, MaxHeight = 190;

    public static List<AnswerBox> Find(IReadOnlyList<Stroke> strokes)
    {
        var found = new List<AnswerBox>();
        foreach (var s in strokes)
        {
            if (s.Block is MathContent m)
            {
                if (m.Latex.Contains(@"\boxed", StringComparison.Ordinal)) found.Add(new AnswerBox(s, s.Bounds));
                continue;
            }
            if (s.IsBlock || s.IsHighlighter || !IsBox(s, out var outline)) continue;
            var box = new AnswerBox(s, outline.Inflate(-2));
            if (strokes.Any(o => o.IsBlock ? o.Bounds.Intersects(box.Area) : box.Hides(o))) found.Add(box);
        }
        return found;
    }

    /// <summary>One closed stroke that fills most of its own frame: a rectangle does, a circle fills 79%.</summary>
    private static bool IsBox(Stroke s, out RectF outline)
    {
        outline = RectF.Empty;
        var p = s.Points;
        if (p.Count < 4 || s.Bounds is { Width: > MaxWidth + 60 } or { Height: > MaxHeight + 60 } or { Width: < MinWidth } or { Height: < MinHeight }) return false;
        float x0 = p.Min(a => a.X), x1 = p.Max(a => a.X), y0 = p.Min(a => a.Y), y1 = p.Max(a => a.Y);
        float w = x1 - x0, h = y1 - y0;
        if (w is < MinWidth or > MaxWidth || h is < MinHeight or > MaxHeight) return false;
        if (Vector2.Distance(p[0].Position, p[^1].Position) > 0.25f * MathF.Max(w, h)) return false;
        float twice = 0;
        for (int i = 0; i < p.Count; i++)
        {
            var (a, b) = (p[i], p[(i + 1) % p.Count]);
            twice += (a.X - x0) * (b.Y - y0) - (b.X - x0) * (a.Y - y0);
        }
        if (MathF.Abs(twice) / 2 < 0.86f * w * h) return false;
        outline = RectF.FromEdges(x0, y0, x1, y1);
        return true;
    }
}
