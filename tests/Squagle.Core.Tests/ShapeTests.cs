using System.Numerics;
using Squagle.Precision;
using Xunit.Abstractions;

namespace Squagle.Tests;

/// <summary>
/// Harder sketches than PrecisionTests: sloppier hands, overshoot, gaps, rotation, uneven speed.
/// Each case must be recognised in at least 19 of 20 tries, and handwriting never.
/// </summary>
public class ShapeTests(ITestOutputHelper output)
{
    internal static List<Vector2> Sketch(IEnumerable<Vector2> pts, int seed, float amount)
    {
        var rng = new Random(seed * 7919 + 13);
        float phase = (float)rng.NextDouble() * 6;
        var list = pts.ToList();
        var result = new List<Vector2>();
        for (int i = 0; i < list.Count; i++)
        {
            // Low-frequency drift (a hand isn't a ruler) plus jitter, and uneven pen speed (skip some points).
            float w = MathF.Sin(i * 0.07f + phase) * amount + MathF.Sin(i * 0.23f + phase * 2) * amount * 0.4f;
            if (rng.NextDouble() < 0.25) continue;
            result.Add(list[i] + new Vector2(w + (float)(rng.NextDouble() - 0.5) * amount * 0.8f, -w * 0.7f + (float)(rng.NextDouble() - 0.5) * amount * 0.8f));
        }
        return result;
    }

    internal static IEnumerable<Vector2> Path(params Vector2[] corners)
    {
        for (int c = 1; c < corners.Length; c++)
        {
            int n = Math.Max(8, (int)(Vector2.Distance(corners[c - 1], corners[c]) / 4));
            for (int i = 0; i < n; i++) yield return Vector2.Lerp(corners[c - 1], corners[c], i / (float)n);
        }
        yield return corners[^1];
    }

    internal static IEnumerable<Vector2> Ellipse(Vector2 c, float a, float b, float rot, float from, float sweep, int n = 120)
    {
        var m = Matrix3x2.CreateRotation(rot);
        for (int i = 0; i <= n; i++)
        {
            float t = from + sweep * i / n;
            yield return c + Vector2.Transform(new Vector2(MathF.Cos(t) * a, MathF.Sin(t) * b), m);
        }
    }

    private static Vector2[] Rotate(float deg, params Vector2[] p)
    {
        var m = Matrix3x2.CreateRotation(deg * MathF.PI / 180, new Vector2(100, 100));
        return p.Select(v => Vector2.Transform(v, m)).ToArray();
    }

    private int Hits(string name, ShapeKind expected, Func<int, IEnumerable<Vector2>> make, int trials = 20)
    {
        int hits = 0;
        var misses = new List<string>();
        for (int seed = 0; seed < trials; seed++)
        {
            var kind = ShapeRecognizer.Recognize(make(seed).ToList())?.Kind;
            if (kind == expected) hits++; else misses.Add(kind?.ToString() ?? "none");
        }
        output.WriteLine($"{name}: {hits}/{trials} {(misses.Count > 0 ? "missed as " + string.Join(",", misses) : "")}");
        return hits;
    }

    [Fact]
    public void Sloppy_sketches_are_recognised()
    {
        var results = new List<(string, int)>
        {
            ("line", Hits("line", ShapeKind.Line, s => Sketch(Path(new(10, 10), new(250, 40 + s * 5)), s, 3))),
            ("circle overshoot", Hits("circle overshoot", ShapeKind.Circle, s => Sketch(Ellipse(new(100, 100), 55 + s, 52 + s, 0, s * 0.3f, MathF.Tau * (1.08f + s * 0.01f)), s, 3))),
            ("circle short", Hits("circle short", ShapeKind.Circle, s => Sketch(Ellipse(new(100, 100), 70, 66, 0, s * 0.3f, MathF.Tau * 0.9f), s, 3))),
            ("ellipse", Hits("ellipse", ShapeKind.Ellipse, s => Sketch(Ellipse(new(100, 100), 100, 45, s * 0.15f, 0, MathF.Tau * 1.05f), s, 3))),
            ("rectangle gap", Hits("rectangle gap", ShapeKind.Rectangle, s => Sketch(Path(new(0, 0), new(170 + s * 3, 0), new(170 + s * 3, 100), new(0, 100), new(0, 18)), s, 3))),
            ("rectangle overshoot", Hits("rectangle overshoot", ShapeKind.Rectangle, s => Sketch(Path(new(0, 0), new(150, 0), new(150, 110), new(0, 110), new(0, -6), new(20, -6)), s, 3))),
            ("rectangle rotated", Hits("rectangle rotated", ShapeKind.Rectangle, s => Sketch(Path(Rotate(20 + s, new(0, 0), new(160, 0), new(160, 90), new(0, 90), new(0, 3))), s, 3))),
            ("square", Hits("square", ShapeKind.Rectangle, s => Sketch(Path(new(0, 0), new(120, 0), new(120, 118), new(0, 120), new(0, 4)), s, 3))),
            ("triangle", Hits("triangle", ShapeKind.Triangle, s => Sketch(Path(new(0, 120), new(70 + s * 2, 0), new(150, 120), new(5, 118)), s, 3))),
            ("right triangle", Hits("right triangle", ShapeKind.Triangle, s => Sketch(Path(new(0, 0), new(0, 120), new(160, 120), new(3, 4)), s, 3))),
            ("pentagon", Hits("pentagon", ShapeKind.Polygon, s => Sketch(Path(Enumerable.Range(0, 6).Select(i => new Vector2(100, 100) + 80 * new Vector2(MathF.Cos(i * MathF.Tau / 5 - MathF.PI / 2), MathF.Sin(i * MathF.Tau / 5 - MathF.PI / 2))).ToArray()), s, 2.5f))),
            ("arc", Hits("arc", ShapeKind.Arc, s => Sketch(Ellipse(new(100, 100), 90, 90, 0, s * 0.2f, MathF.PI * (0.6f + s * 0.03f)), s, 2.5f))),
            ("zigzag", Hits("zigzag", ShapeKind.Polyline, s => Sketch(Path(new(0, 100), new(60, 0), new(120, 100), new(180, 0)), s, 2.5f))),
            ("arrow", Hits("arrow", ShapeKind.Arrow, s => Sketch(Path(new(0, 100), new(200, 60 - s), new(178, 44 - s), new(200, 60 - s), new(182, 78 - s)), s, 2f))),
        };
        Assert.All(results, r => Assert.True(r.Item2 >= 19, $"{r.Item1}: {r.Item2}/20"));
    }

    [Fact]
    public void Writing_never_becomes_shapes()
    {
        int false_ = 0;
        var samples = new List<List<Vector2>>();
        for (int s = 0; s < 20; s++)
        {
            // cursive loops, an "S", a "2", a "z" written fast, and a signature-like squiggle
            samples.Add(Sketch(Enumerable.Range(0, 140).Select(i => new Vector2(i * 1.6f + 12 * MathF.Sin(i * 0.3f), 20 * MathF.Cos(i * 0.3f))), s, 1));
            samples.Add(Sketch(Ellipse(new(50, 30), 30, 30, 0, -MathF.PI / 2, -MathF.PI * 1.5f).Concat(Ellipse(new(50, 90), 30, 30, 0, -MathF.PI / 2, MathF.PI * 1.5f)), s, 1));
            samples.Add(Sketch(Ellipse(new(40, 40), 30, 30, 0, -MathF.PI, MathF.PI * 1.2f).Concat(Path(new(10, 110), new(80, 110))), s, 1));
            samples.Add(Sketch(Enumerable.Range(0, 200).Select(i => new Vector2(i * 1.2f, 25 * MathF.Sin(i * 0.11f) * MathF.Cos(i * 0.043f))), s, 1));
        }
        // Since v0.13 a held "S" or "2" may become a smooth curve (that is what holding asks for), but never a
        // line, polygon or circle; cursive loops and squiggles stay ink.
        for (int i = 0; i < samples.Count; i++)
        {
            if (ShapeRecognizer.Recognize(samples[i]) is not { } fit) continue;
            if (fit.Kind == ShapeKind.Curve && i % 4 is 1 or 2) continue;
            false_++;
            output.WriteLine($"false shape: {fit.Kind} from sample kind {i % 4}");
        }
        Assert.Equal(0, false_);
    }
}

public class ShapeToolTests
{
    private static ShapeFit Rect(float x, float y, float w, float h) =>
        new(ShapeKind.Rectangle, [new(x, y), new(x + w, y), new(x + w, y + h), new(x, y + h)]);

    [Fact]
    public void Shapes_rebuild_exactly_from_their_outline()
    {
        var shapes = new[]
        {
            new ShapeFit(ShapeKind.Line, [new(0, 0), new(50, 20)]),
            new ShapeFit(ShapeKind.Arrow, [new(0, 0), new(80, 30)]),
            Rect(10, 10, 60, 30),
            new ShapeFit(ShapeKind.Triangle, [new(0, 0), new(40, 0), new(10, 30)]),
            new ShapeFit(ShapeKind.Circle, [], new(50, 50), 20, 20),
            new ShapeFit(ShapeKind.Ellipse, [], new(50, 50), 40, 15, 0.3f),
            new ShapeFit(ShapeKind.Arc, [], new(50, 50), 30, 30, 0, 0.5f, 2f),
        };
        foreach (var s in shapes)
        {
            var back = ShapeTools.FromOutline(s.Outline());
            Assert.NotNull(back);
            Assert.Equal(s.Kind, back!.Kind);
            var a = s.Outline(); var b = back.Outline();
            Assert.Equal(a.Count, b.Count);
            for (int i = 0; i < a.Count; i++) Assert.True(Vector2.Distance(a[i], b[i]) < 0.6f, $"{s.Kind} point {i}");
        }
    }

    [Fact]
    public void Line_end_binds_to_a_rectangle_corner_and_a_circle_tangent()
    {
        var rect = Rect(100, 100, 80, 40);
        var line = new ShapeFit(ShapeKind.Line, [new(0, 0), new(97, 104)]);
        var (bound, hints) = ShapeBinder.Bind(line, [rect], 10);
        Assert.Equal(new Vector2(100, 100), bound.Vertices[1]);
        Assert.Contains(hints, h => h.Kind == BindKind.Vertex);

        var circle = new ShapeFit(ShapeKind.Circle, [], new(200, 0), 30, 30);
        // Tangent from the origin to a circle at (200, 0) r 30 touches at about (195.5, 29.7).
        var toward = new ShapeFit(ShapeKind.Line, [new(0, 0), new(194, 33)]);
        var (t, th) = ShapeBinder.Bind(toward, [circle], 10);
        var radius = t.Vertices[1] - circle.Center;
        Assert.True(MathF.Abs(Vector2.Dot(Vector2.Normalize(radius), Vector2.Normalize(t.Vertices[1] - t.Vertices[0]))) < 1e-3f);
        Assert.Contains(th, h => h.Kind == BindKind.Tangent);
    }

    [Fact]
    public void Shapes_share_edges_centres_and_touch()
    {
        var a = Rect(0, 0, 100, 50);
        var b = Rect(104, 3, 60, 50); // drawn next to it, a little off
        var (moved, _) = ShapeBinder.Bind(b, [a], 10);
        Assert.Equal(new Vector2(100, 0), moved.Vertices[0]);

        var c1 = new ShapeFit(ShapeKind.Circle, [], new(300, 300), 40, 40);
        var c2 = new ShapeFit(ShapeKind.Circle, [], new(304, 297), 20, 20);
        var (conc, h) = ShapeBinder.Bind(c2, [c1], 10);
        Assert.Equal(c1.Center, conc.Center);
        Assert.Contains(h, x => x.Kind == BindKind.Concentric);

        // A circle near a line becomes tangent to it.
        var floor = new ShapeFit(ShapeKind.Line, [new(0, 500), new(400, 500)]);
        var ball = new ShapeFit(ShapeKind.Circle, [], new(200, 470), 27, 27);
        var (touch, _) = ShapeBinder.Bind(ball, [floor], 10);
        Assert.Equal(30, touch.RadiusX, 3);
    }

    [Fact]
    public void Lines_turn_parallel_or_perpendicular_to_slanted_lines()
    {
        var incline = new ShapeFit(ShapeKind.Line, [new(0, 200), new(200, 100)]); // a slope
        var normal = new ShapeFit(ShapeKind.Line, [new(100, 150), new(130, 205)]); // nearly perpendicular
        var (n, h) = ShapeBinder.Bind(normal, [incline], 8);
        var d1 = Vector2.Normalize(incline.Vertices[1] - incline.Vertices[0]);
        var d2 = Vector2.Normalize(n.Vertices[1] - n.Vertices[0]);
        Assert.True(MathF.Abs(Vector2.Dot(d1, d2)) < 1e-3f);
        Assert.Contains(h, x => x.Kind == BindKind.Perpendicular);
    }

    [Fact]
    public void Holding_the_pen_resizes_the_new_shape()
    {
        var circle = new ShapeFit(ShapeKind.Circle, [], new(0, 0), 20, 20);
        Assert.Equal(50, ShapeTools.Resize(circle, new(20, 0), new(0, 50)).RadiusX, 3);

        var rect = Rect(0, 0, 100, 50);
        var bigger = ShapeTools.Resize(rect, new(0, 2), new(-50, -30)); // grabbed near the top-left corner
        Assert.Equal(new Vector2(100, 50), bigger.Vertices.OrderByDescending(v => v.X + v.Y).First());
        var b = RectF.Bounds(bigger.Vertices.ToArray());
        Assert.Equal(150, b.Width, 2);
        Assert.Equal(82, b.Height, 2);

        var line = new ShapeFit(ShapeKind.Line, [new(0, 0), new(10, 0)]);
        Assert.Equal(new Vector2(40, 40), ShapeTools.Resize(line, new(10, 0), new(40, 40)).Vertices[1]);
    }

    [Fact]
    public void Handles_edit_finished_shapes()
    {
        var rect = Rect(0, 0, 100, 50);
        var moved = ShapeTools.MoveHandle(rect, 2, new(150, 80));
        Assert.Equal(new Vector2(0, 0), moved.Vertices[0]);
        Assert.Equal(new Vector2(150, 80), moved.Vertices[2]);
        Assert.Equal(new Vector2(150, 0), moved.Vertices[1]);
        Assert.Equal(new Vector2(0, 80), moved.Vertices[3]);

        var circle = new ShapeFit(ShapeKind.Circle, [], new(0, 0), 20, 20);
        Assert.Equal(35, ShapeTools.MoveHandle(circle, 0, new(0, 35)).RadiusX, 3);
        Assert.Equal("r 9.3 mm  ·  d 18.5 mm", ShapeTools.Measure(circle with { RadiusX = 35, RadiusY = 35 }));
    }
}
