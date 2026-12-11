using System.Numerics;
using Squagle.Ink;
using Squagle.Pages;
using Squagle.Precision;

namespace Squagle.Tests;

public class PrecisionTests
{
    // Hand-drawn shapes: a wobble along the path plus jitter, like a quick sketch with a pen.
    private static List<Vector2> Wobble(IEnumerable<Vector2> pts, int seed, float amount)
    {
        var rng = new Random(seed);
        float phase = (float)rng.NextDouble() * 6;
        int i = 0;
        return pts.Select(p =>
        {
            i++;
            float w = MathF.Sin(i * 0.15f + phase) * amount;
            return p + new Vector2(w + (float)(rng.NextDouble() - 0.5) * amount, -w + (float)(rng.NextDouble() - 0.5) * amount);
        }).ToList();
    }

    private static IEnumerable<Vector2> Path(params Vector2[] corners)
    {
        for (int c = 1; c < corners.Length; c++)
            for (int i = 0; i < 20; i++)
                yield return Vector2.Lerp(corners[c - 1], corners[c], i / 20f);
        yield return corners[^1];
    }

    private static IEnumerable<Vector2> Ellipse(Vector2 c, float a, float b, float rot, float from, float sweep, int n = 80)
    {
        var m = Matrix3x2.CreateRotation(rot);
        for (int i = 0; i <= n; i++)
        {
            float t = from + sweep * i / n;
            yield return c + Vector2.Transform(new Vector2(MathF.Cos(t) * a, MathF.Sin(t) * b), m);
        }
    }

    private static int Hits(ShapeKind expected, Func<int, IEnumerable<Vector2>> make, int trials = 20)
    {
        int hits = 0;
        for (int seed = 0; seed < trials; seed++)
            if (ShapeRecognizer.Recognize(make(seed).ToList())?.Kind == expected) hits++;
        return hits;
    }

    [Fact] public void Lines() => Assert.True(Hits(ShapeKind.Line, s => Wobble(Path(new(10, 10), new(210, 60 + s * 3)), s, 1.5f)) >= 18);
    [Fact] public void Circles() => Assert.True(Hits(ShapeKind.Circle, s => Wobble(Ellipse(new(100, 100), 60 + s, 60 + s, 0, s * 0.3f, MathF.Tau * 1.02f), s, 2.5f)) >= 18);
    [Fact] public void Ellipses() => Assert.True(Hits(ShapeKind.Ellipse, s => Wobble(Ellipse(new(100, 100), 90, 45, s * 0.1f, 0, MathF.Tau * 1.02f), s, 2f)) >= 18);
    [Fact] public void Rectangles() => Assert.True(Hits(ShapeKind.Rectangle, s => Wobble(Path(new(0, 0), new(160 + s, 0), new(160 + s, 90), new(0, 90), new(0, 2)), s, 2f)) >= 18);
    [Fact] public void Triangles() => Assert.True(Hits(ShapeKind.Triangle, s => Wobble(Path(new(0, 100), new(60 + s, 0), new(130, 100), new(2, 100)), s, 2f)) >= 18);
    [Fact] public void Arcs() => Assert.True(Hits(ShapeKind.Arc, s => Wobble(Ellipse(new(100, 100), 80, 80, 0, s * 0.2f, MathF.PI * 0.9f), s, 1.5f)) >= 18);

    [Fact]
    public void Handwriting_is_left_alone()
    {
        // A cursive "lle" style loop sequence and an "S": neither is a shape.
        var loops = Enumerable.Range(0, 120).Select(i => new Vector2(i * 2 + 12 * MathF.Sin(i * 0.3f), 20 * MathF.Cos(i * 0.3f))).ToList();
        Assert.Null(ShapeRecognizer.Recognize(loops));
        var s = Ellipse(new(50, 30), 30, 30, 0, -MathF.PI / 2, -MathF.PI * 1.5f)
            .Concat(Ellipse(new(50, 90), 30, 30, 0, -MathF.PI / 2, MathF.PI * 1.5f)).ToList();
        Assert.Null(ShapeRecognizer.Recognize(s));
    }

    [Fact]
    public void Snapped_corners_land_exactly_on_the_grid()
    {
        var paper = PageSettings.Default;
        var fit = ShapeRecognizer.Recognize(Wobble(Path(new(40, 40), new(200, 40), new(200, 150), new(40, 150), new(40, 42)), 3, 2f))!;
        var snapped = ShapeRecognizer.Snap(fit, paper, grid: true);
        float g = PageGeometry.GridSpacing;
        foreach (var v in snapped.Vertices)
        {
            Assert.Equal(0, MathF.Abs(MathF.IEEERemainder(v.X, g)), 3);
            Assert.Equal(0, MathF.Abs(MathF.IEEERemainder(v.Y, g)), 3);
        }
    }

    [Fact]
    public void Grid_on_the_second_sheet_starts_at_its_corner()
    {
        var paper = PageSettings.Default;
        var sheet = PageGeometry.PageRect(paper.Size, 1);
        var p = Snapping.ToGrid(new Vector2(20, sheet.Y + 20), paper);
        Assert.Equal(sheet.Y + PageGeometry.GridSpacing, p.Y, 3);
    }

    [Fact]
    public void Lines_snap_to_15_degrees_without_grid()
    {
        var end = Snapping.ToAngle(Vector2.Zero, new Vector2(100, 3));
        Assert.Equal(0, end.Y, 3);
        Assert.Equal(100.045f, end.X, 2);
    }

    [Fact]
    public void Pixel_eraser_cuts_a_stroke_in_two()
    {
        var s = new Stroke(0xFFFFFFFF, 2, false);
        for (int i = 0; i <= 10; i++) s.Add(new InkPoint(i * 20, 0, 0.5f));
        var pieces = PixelEraser.Cut(s, new Vector2(100, -30), new Vector2(100, 30), 5)!;
        Assert.Equal(2, pieces.Count);
        Assert.True(pieces[0][^1].X < 100 && pieces[1][0].X > 100);
        Assert.True(pieces[0][^1].X > 85, "the cut is where the eraser passed, not at the next sample");
        Assert.Null(PixelEraser.Cut(s, new Vector2(100, 50), new Vector2(120, 60), 5));
    }

    [Fact]
    public void Guides_line_up_edges()
    {
        var other = new RectF(100, 100, 50, 50);
        var (nudge, guides) = AlignmentGuides.Find(new RectF(103, 300, 50, 50), new[] { other }, 6);
        Assert.Equal(-3, nudge.X, 3);
        Assert.Contains(guides, g => g.Vertical && MathF.Abs(g.At - 100) < 0.01f);
    }

    [Fact]
    public void Transform_recolor_and_replace_undo_exactly()
    {
        var doc = new InkDocument();
        var a = ModelTests.Line(0, 0);
        doc.Add(a);
        var m = Matrix3x2.CreateRotation(0.5f, new Vector2(10, 10)) * Matrix3x2.CreateScale(2);
        var x0 = a.Points[3];
        doc.Transform(new[] { a }, m);
        doc.Commit(new TransformOp(new[] { a }, m));
        Assert.Equal(4.8f, a.Width, 3);
        doc.Undo();
        Assert.Equal(x0.X, a.Points[3].X, 3);
        Assert.Equal(2.4f, a.Width, 3);

        doc.Recolor(new[] { a }, new[] { 0xFFFF0000u });
        doc.Commit(new RecolorOp(new[] { a }, 0xFFFF0000u, new[] { 0xFFEDEBE6u }));
        doc.Undo();
        Assert.Equal(0xFFEDEBE6u, a.Color);

        var piece = ModelTests.Line(50, 50);
        doc.Remove(a); doc.Add(piece);
        doc.Commit(new ReplaceOp(new[] { a }, new[] { piece }));
        doc.Undo();
        Assert.Equal(new[] { a }, doc.Strokes);
    }
}
