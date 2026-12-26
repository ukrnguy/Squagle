using System.Numerics;
using Squagle.Ink;

namespace Squagle.Study;

/// <summary>Where the marks go: in the margin left of the working, one under the other, and never on ink.</summary>
public static class MarkLayout
{
    public const float Half = 9; // a mark is about 18 page units square, less than one 5 mm square

    /// <param name="left">The left edge of the paper, or null on the infinite canvas.</param>
    public static List<Vector2> Spots(CheckedProblem problem, IReadOnlyList<Stroke> strokes, float grid, float? left = null)
    {
        var lines = problem.Lines.Select(l => l.Line.Box).ToList();
        var marked = problem.Lines.Where(l => l.Mark != LineMark.None).Select(l => l.Line.Box).ToList();
        if (marked.Count == 0) return lines.Select(b => new Vector2(b.X, b.Center.Y)).ToList();
        float start = lines.Min(b => b.X) - Half - 5;
        var near = problem.Problem.Area.Inflate(5 * grid);
        // Imported pages and pictures lie under the writing; marks may lie on them.
        var ink = strokes.Where(s => s.Block is not (PdfPageContent or ImageContent) && s.Bounds.Intersects(near)).ToList();
        bool Free(Vector2 at) => (left is null || at.X - Half > left) && !ink.Any(s => Touches(s, at));

        for (int step = 0; step < 4; step++)
        {
            float x = start - step * grid;
            if (marked.All(b => Free(new(x, b.Center.Y)))) return lines.Select(b => new Vector2(x, b.Center.Y)).ToList();
        }
        return lines.Select(b =>
        {
            for (int step = 0; step < 8; step++)
                if (new Vector2(b.Right + Half + 5 + step * grid, b.Center.Y) is var at && Free(at)) return at;
            return new Vector2(b.Right + Half + 5, b.Center.Y);
        }).ToList();
    }

    private static bool Touches(Stroke s, Vector2 at)
    {
        var spot = new RectF(at.X - Half, at.Y - Half, 2 * Half, 2 * Half);
        if (!s.Bounds.Intersects(spot)) return false;
        if (s.IsBlock) return true;
        var p = s.Points;
        for (int i = 0; i < p.Count; i++)
        {
            if (spot.Contains(p[i].Position)) return true;
            if (i > 0 && RectF.Bounds(p[i - 1].Position, p[i].Position) is var part && part.Inflate(1).Intersects(spot) && Closest(p[i - 1].Position, p[i].Position, at) < Half) return true;
        }
        return false;
    }

    private static float Closest(Vector2 a, Vector2 b, Vector2 p)
    {
        var d = b - a;
        float t = d.LengthSquared() < 1e-6f ? 0 : Math.Clamp(Vector2.Dot(p - a, d) / d.LengthSquared(), 0, 1);
        return Vector2.Distance(a + t * d, p);
    }
}

/// <summary>
/// The note a tapped mark opens, drawn on the sheet: a heading, a sentence, what was read, and a row of ruled cells.
/// Its edges lie on the paper's grid.
/// </summary>
public sealed record MarkPanel(RectF Frame, float Unit, IReadOnlyList<RectF> Cells)
{
    /// <param name="line">The line the mark belongs to.</param>
    /// <param name="wide">How wide the text needs it, in units.</param>
    /// <param name="read">How high the formula that was read is, in units.</param>
    /// <param name="origin">Any grid crossing.</param>
    /// <param name="visible">What is on screen; the note goes beside the line if it fits there, else below it.</param>
    public static MarkPanel Layout(RectF line, float wide, float read, int cells, float grid, Vector2 origin, float scale, RectF visible)
    {
        // Zoomed far out the note takes more squares, so a pen can still hit its cells.
        float u = UnitFor(grid, scale);
        float Up(float v, float o) => o + MathF.Ceiling((v - o) / grid - 0.001f) * grid;
        float w = MathF.Max(12, MathF.Ceiling(wide)) * u, h = (3 + MathF.Ceiling(read) + 2) * u;
        float x = Up(line.Right + 2 * u, origin.X), y = Up(line.Y - u, origin.Y);
        if (x + w > visible.Right)
        {
            x = Up(MathF.Min(line.X, visible.Right - w - grid), origin.X);
            y = Up(line.Bottom + 0.5f * u, origin.Y);
        }
        float each = w / Math.Max(1, cells);
        return new MarkPanel(new RectF(x, y, w, h), u, Enumerable.Range(0, cells).Select(i => new RectF(x + i * each, y + h - 2 * u, each, 2 * u)).ToList());
    }

    /// <summary>The least height of a cell on screen. A sheet fitted to a laptop sits at 75 to 95%, where the note must keep its normal size.</summary>
    private const float TapHeight = 28;

    /// <summary>One square of the note: a whole number of grid squares.</summary>
    public static float UnitFor(float grid, float scale) => grid * MathF.Max(1, MathF.Ceiling(TapHeight / (2 * grid * MathF.Max(scale, 0.01f)) - 0.001f));
}
