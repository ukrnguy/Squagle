using System.Numerics;
using Squagle.Gestures;
using Squagle.Ink;
using Squagle.Pages;
using Squagle.Precision;
using Xunit.Abstractions;
using static Squagle.Tests.ShapeTests;

namespace Squagle.Tests;

/// <summary>v0.13 part 2: the hold engine, scratch-out, loop-select, suggestions and measurements.</summary>
public class GestureTests(ITestOutputHelper output)
{
    private static Stroke Ink(IEnumerable<Vector2> pts, float width = 2)
    {
        var s = new Stroke(0xFFFFFFFF, width, false);
        foreach (var p in pts) s.Add(new InkPoint(p.X, p.Y, 0.5f));
        return s;
    }

    /// <summary>A word-like row of loops ("eee"), about 60 x 20 at <paramref name="at"/>.</summary>
    private static Stroke Word(Vector2 at) =>
        Ink(Enumerable.Range(0, 90).Select(i => at + new Vector2(i * 0.7f + 6 * MathF.Sin(i * 0.35f), 8 * MathF.Cos(i * 0.35f))));

    /// <summary>Back-and-forth over a box: <paramref name="passes"/> strokes, each slightly lower.</summary>
    private static List<Vector2> Scribble(RectF box, int passes = 8)
    {
        var pts = new List<Vector2>();
        for (int k = 0; k < passes; k++)
        {
            float y = box.Y + box.Height * (k + 0.5f) / passes;
            for (int i = 0; i <= 12; i++)
            {
                float t = i / 12f;
                float x = k % 2 == 0 ? box.X + box.Width * t : box.Right - box.Width * t;
                pts.Add(new Vector2(x, y + (k % 2 == 0 ? t : 1 - t) * box.Height / passes));
            }
        }
        return pts;
    }

    // ------------------------------------------------------------------ hold engine

    [Fact]
    public void A_hold_fires_once_after_staying_still()
    {
        var h = new HoldEngine();
        h.Start(new(100, 100), 0);
        Assert.Equal(0, h.Progress(100));
        Assert.False(h.Poll(399));
        Assert.False(h.Move(new(102, 101), 200)); // trembling
        Assert.InRange(h.Progress(275), 0.49f, 0.51f);
        Assert.True(h.Poll(400));
        Assert.False(h.Poll(500));
    }

    [Fact]
    public void Moving_restarts_the_hold()
    {
        var h = new HoldEngine { HoldMs = 300 };
        h.Start(new(0, 0), 0);
        Assert.True(h.Move(new(10, 0), 250));
        Assert.False(h.Poll(400));
        Assert.True(h.Poll(551));
    }

    // ------------------------------------------------------------------ scratch-out

    [Fact]
    public void Scribbling_over_a_word_erases_it_and_keeps_the_neighbours()
    {
        var word = Word(new(100, 100));
        var neighbour = Word(new(200, 100));
        var longLine = Ink([new(0, 115), new(400, 115)]);
        var box = word.Bounds;
        var r = ScratchOut.Evaluate(Scribble(box), 700, 2, [word, neighbour, longLine]);
        Assert.NotNull(r);
        Assert.Equal([word], r.Covered);
        Assert.False(r.NeedsConfirm);
    }

    [Fact]
    public void Scribbling_on_empty_paper_is_shading()
    {
        Assert.Null(ScratchOut.Evaluate(Scribble(new RectF(0, 0, 60, 30)), 700, 2, [Word(new(300, 300))]));
    }

    [Fact]
    public void Slow_scribbles_stay_ink()
    {
        var word = Word(new(100, 100));
        Assert.Null(ScratchOut.Evaluate(Scribble(word.Bounds), 2500, 2, [word]));
    }

    [Fact]
    public void Erasing_many_strokes_asks_first()
    {
        var dots = new List<Stroke>();
        for (int i = 0; i < 6; i++)
            for (int j = 0; j < 5; j++)
                dots.Add(Ink([new(10 + i * 10, 10 + j * 8), new(17 + i * 10, 15 + j * 8)]));
        var r = ScratchOut.Evaluate(Scribble(new RectF(5, 5, 60, 40), 10), 900, 2, dots);
        Assert.NotNull(r);
        Assert.Equal(30, r.Covered.Count);
        Assert.True(r.NeedsConfirm);
    }

    [Fact]
    public void Handwriting_and_springs_never_erase()
    {
        // The benchmark's writing samples, plus m, w, M, W and zig-zag springs, each written across existing ink.
        var samples = new List<List<Vector2>>();
        for (int s = 0; s < 20; s++)
        {
            samples.Add(Sketch(Enumerable.Range(0, 140).Select(i => new Vector2(i * 1.6f + 12 * MathF.Sin(i * 0.3f), 20 * MathF.Cos(i * 0.3f))), s, 1));
            samples.Add(Sketch(Ellipse(new(50, 30), 30, 30, 0, -MathF.PI / 2, -MathF.PI * 1.5f).Concat(Ellipse(new(50, 90), 30, 30, 0, -MathF.PI / 2, MathF.PI * 1.5f)), s, 1));
            samples.Add(Sketch(Ellipse(new(40, 40), 30, 30, 0, -MathF.PI, MathF.PI * 1.2f).Concat(Path(new(10, 110), new(80, 110))), s, 1));
            samples.Add(Sketch(Enumerable.Range(0, 200).Select(i => new Vector2(i * 1.2f, 25 * MathF.Sin(i * 0.11f) * MathF.Cos(i * 0.043f))), s, 1));
            // m and M: humps and peaks; w and W the same upside down.
            samples.Add(Sketch(Path(new(0, 40), new(0, 10), new(15, 0), new(25, 40), new(25, 10), new(40, 0), new(50, 40), new(50, 10), new(65, 0), new(75, 40)), s, 0.8f));
            samples.Add(Sketch(Path(new(0, 40), new(5, 0), new(25, 30), new(45, 0), new(50, 40)), s, 0.8f));
            samples.Add(Sketch(Path(new(0, 0), new(12, 40), new(25, 10), new(38, 40), new(50, 0)), s, 0.8f));
            samples.Add(Sketch(Path(new(0, 0), new(10, 40), new(20, 0), new(30, 40), new(40, 0), new(50, 40), new(60, 0)), s, 0.8f));
            // A spring: a long zig-zag drawn over a line.
            samples.Add(Sketch(Path(Enumerable.Range(0, 13).Select(i => new Vector2(i * 12, i % 2 == 0 ? -10 : 10)).ToArray()), s, 0.8f));
        }
        int falses = 0;
        for (int i = 0; i < samples.Count; i++)
        {
            var pts = samples[i];
            var box = RectF.Bounds(pts.ToArray());
            // Existing ink: a line through the middle and a word overlapping one end.
            var page = new[]
            {
                Ink([new(box.X - 20, box.Y + box.Height / 2), new(box.Right + 20, box.Y + box.Height / 2)]),
                Word(new(box.X - 30, box.Y + box.Height / 2)),
            };
            if (ScratchOut.Evaluate(pts, 900, 2, page) is { } r)
            {
                falses++;
                output.WriteLine($"false erase: sample kind {i % 9}, {r.Covered.Count} stroke(s)");
            }
        }
        Assert.Equal(0, falses);
    }

    // ------------------------------------------------------------------ loop select

    [Fact]
    public void A_loop_around_items_offers_them()
    {
        var a = Word(new(100, 100));
        var b = Word(new(100, 130));
        var outside = Word(new(400, 100));
        var loop = Ellipse(new(130, 120), 70, 45, 0, 0, MathF.Tau * 0.97f).ToList();
        var found = LoopSelect.Enclosed(loop, [a, b, outside]);
        Assert.Equal([a, b], found);
        // An open arc, or a loop around nothing, offers nothing.
        Assert.Empty(LoopSelect.Enclosed(Ellipse(new(130, 120), 70, 45, 0, 0, MathF.PI).ToList(), [a, b]));
        Assert.Empty(LoopSelect.Enclosed(Ellipse(new(600, 600), 30, 30, 0, 0, MathF.Tau * 0.97f).ToList(), [a, b]));
    }

    // ------------------------------------------------------------------ suggestions

    [Fact]
    public void Suggestions_rank_the_closest_shape_first()
    {
        // A lumpy closed blob that the recogniser may reject: round shapes should lead.
        var blob = Enumerable.Range(0, 80).Select(i =>
        {
            float t = i / 80f * MathF.Tau;
            float r = 40 + 6 * MathF.Sin(3 * t);
            return new Vector2(100 + r * MathF.Cos(t), 100 + r * MathF.Sin(t));
        }).ToList();
        var s = ShapeSuggestions.ForStroke(blob);
        Assert.InRange(s.Count, 3, 5);
        Assert.Contains(s[0].Shape.Kind, new[] { ShapeKind.Circle, ShapeKind.Ellipse });
        Assert.DoesNotContain(ShapeSuggestions.ForStroke(blob, except: ShapeKind.Circle), x => x.Shape.Kind == ShapeKind.Circle);
        Assert.Equal(5, ShapeSuggestions.AtPoint(new(0, 0), 40).Count);
    }

    // ------------------------------------------------------------------ measurements

    [Fact]
    public void Measurements_count_grid_squares_that_subdivide_with_zoom()
    {
        float sq = PageGeometry.GridSpacing;
        Assert.Equal("10 sq", Measurement.Length(10 * sq, PaperPattern.EngineeringGrid, 1));
        Assert.Equal("10.2 sq", Measurement.Length(10.2f * sq, PaperPattern.EngineeringGrid, 4));
        Assert.Equal("10.24 sq", Measurement.Length(10.24f * sq, PaperPattern.EngineeringGrid, 10));
        Assert.Equal("50.0 mm", Measurement.Length(10 * sq, PaperPattern.Lined, 1));
        Assert.Equal(sq / 5, Measurement.Step(4));
        var settings = PageSettings.Default with { Layout = PageLayout.Infinite };
        Assert.Equal(new Vector2(sq * 0.2f, sq * 1.4f), Snapping.ToGrid(new(sq * 0.21f, sq * 1.38f), settings, Measurement.Step(4)));
        Assert.Equal("r 2 sq", Measurement.Label(new ShapeFit(ShapeKind.Circle, [], default, 2 * sq, 2 * sq), PaperPattern.EngineeringGrid, 1));
    }
}
