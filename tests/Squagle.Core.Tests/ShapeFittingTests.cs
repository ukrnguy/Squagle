using System.Numerics;
using Squagle.Ink;
using Squagle.Precision;
using Xunit.Abstractions;
using static Squagle.Tests.ShapeTests;

namespace Squagle.Tests;

/// <summary>
/// v0.17 part A: shakier strokes than ShapeTests, hooks at the ends, lines-and-arcs outlines, and pen timing.
/// Each case must be recognised in at least 19 of 20 tries.
/// </summary>
public class ShapeFittingTests(ITestOutputHelper output)
{
    /// <summary>A path of straight pieces and circular arcs: (corner, arc radius at that corner).</summary>
    internal static List<Vector2> Rounded(Vector2[] corners, float r, bool closed)
    {
        var pts = new List<Vector2>();
        int n = corners.Length;
        int count = closed ? n : n;
        for (int i = 0; i < count; i++)
        {
            if (!closed && (i == 0 || i == n - 1)) { if (i == 0) pts.Add(corners[0]); else pts.AddRange(Path(pts[^1], corners[^1]).Skip(1)); continue; }
            var prev = corners[(i - 1 + n) % n]; var at = corners[i]; var next = corners[(i + 1) % n];
            var a = Vector2.Normalize(prev - at); var b = Vector2.Normalize(next - at);
            float half = MathF.Acos(Math.Clamp(Vector2.Dot(a, b), -1, 1)) / 2;
            float back = r / MathF.Tan(half);
            var p1 = at + a * back; var p2 = at + b * back;
            var bis = Vector2.Normalize(a + b);
            var c = at + bis * (r / MathF.Sin(half));
            if (pts.Count > 0) pts.AddRange(Path(pts[^1], p1).Skip(1)); else pts.Add(p1);
            float a0 = MathF.Atan2(p1.Y - c.Y, p1.X - c.X), a1 = MathF.Atan2(p2.Y - c.Y, p2.X - c.X);
            float sweep = MathF.IEEERemainder(a1 - a0, MathF.Tau);
            int steps = Math.Max(6, (int)(MathF.Abs(sweep) * r / 4));
            for (int k = 1; k <= steps; k++) { float t = a0 + sweep * k / steps; pts.Add(c + new Vector2(MathF.Cos(t), MathF.Sin(t)) * r); }
        }
        if (closed) pts.AddRange(Path(pts[^1], pts[0]).Skip(1));
        return pts;
    }

    private int Hits(string name, Func<int, ShapeFit?> make, Func<ShapeFit, bool> ok, int trials = 20)
    {
        int hits = 0;
        var misses = new List<string>();
        for (int seed = 0; seed < trials; seed++)
        {
            var fit = make(seed);
            if (fit is not null && ok(fit)) hits++; else misses.Add(fit?.Kind.ToString() ?? "none");
        }
        output.WriteLine($"{name}: {hits}/{trials} {(misses.Count > 0 ? "missed as " + string.Join(",", misses) : "")}");
        return hits;
    }

    private static bool Mixed(ShapeFit f, bool closed) => f.Kind == ShapeKind.Curve && f.IsClosed == closed;

    [Fact]
    public void Shaky_strokes_and_mixed_outlines_are_recognised()
    {
        var rect = new Vector2[] { new(0, 0), new(220, 0), new(220, 130), new(0, 130) };
        var results = new List<(string, int)>
        {
            ("shaky circle", Hits("shaky circle", s => ShapeRecognizer.Recognize(Sketch(Ellipse(new(100, 100), 70, 70, 0, s * 0.3f, MathF.Tau * 1.04f), s, 5)),
                f => f.Kind == ShapeKind.Circle && MathF.Abs(f.RadiusX - 70) < 0.05f * 70 && Vector2.Distance(f.Center, new(100, 100)) < 5)),
            ("shaky ellipse", Hits("shaky ellipse", s => ShapeRecognizer.Recognize(Sketch(Ellipse(new(100, 100), 110, 55, 0.2f, 0, MathF.Tau * 1.04f), s, 4.5f)),
                f => f.Kind == ShapeKind.Ellipse && MathF.Abs(f.RadiusX - 110) < 8 && MathF.Abs(f.RadiusY - 55) < 6)),
            ("circle with a landing hook", Hits("circle with a landing hook", s => ShapeRecognizer.Recognize(
                Sketch(Path(new(170 + 6, 100 + 6), new(170, 100)).Concat(Ellipse(new(100, 100), 70, 68, 0, 0, MathF.Tau * 1.03f)), s, 2.5f)),
                f => f.Kind == ShapeKind.Circle)),
            ("line with a lift flick", Hits("line with a lift flick", s => ShapeRecognizer.Recognize(
                Sketch(Path(new(0, 0), new(240, 20 + s), new(236, 28 + s)), s, 2.5f)), f => f.Kind == ShapeKind.Line)),
            ("rounded rectangle", Hits("rounded rectangle", s => ShapeRecognizer.Recognize(Sketch(Rounded(rect, 26, closed: true), s, 2.5f)), f => Mixed(f, true))),
            ("slot", Hits("slot", s => ShapeRecognizer.Recognize(Sketch(Rounded([new(0, 0), new(240, 0), new(240, 80), new(0, 80)], 39.5f, closed: true), s, 2.5f)), f => Mixed(f, true))),
            ("fillet", Hits("fillet", s => ShapeRecognizer.Recognize(Sketch(Rounded([new(0, 0), new(0, 160), new(180, 160)], 45, closed: false), s, 2f)), f => Mixed(f, false))),
        };
        Assert.All(results, r => Assert.True(r.Item2 >= 19, $"{r.Item1}: {r.Item2}/20"));
    }

    /// <summary>Points with time stamps: the pen slows to <paramref name="slowFactor"/> of its speed near each of <paramref name="slowAt"/>.</summary>
    internal static List<InkPoint> Timed(List<Vector2> pts, Vector2[] slowAt, float slowFactor)
    {
        var result = new List<InkPoint>();
        double t = 0;
        for (int i = 0; i < pts.Count; i++)
        {
            if (i > 0)
            {
                float d = Vector2.Distance(pts[i - 1], pts[i]);
                float near = slowAt.Length == 0 ? float.MaxValue : slowAt.Min(c => Vector2.Distance(c, pts[i]));
                float speed = 1.2f * (near < 12 ? slowFactor + (1 - slowFactor) * near / 12 : 1); // px per ms
                t += d / speed;
            }
            result.Add(new InkPoint(pts[i].X, pts[i].Y, 0.5f, 0, 0, (ushort)((long)t % 65536)));
        }
        return result;
    }

    [Fact]
    public void Pen_slowing_down_marks_sharp_corners()
    {
        var corners = new Vector2[] { new(0, 0), new(200, 0), new(200, 120), new(0, 120) };
        // Drawn with a pause at each corner: a rectangle.
        int sharp = Hits("timed rectangle", s => ShapeRecognizer.Recognize(Timed(Sketch(Path(corners.Append(new(0, 4)).ToArray()), s, 2.5f), corners, 0.15f)),
            f => f.Kind == ShapeKind.Rectangle);
        // The same outline with soft corners, drawn at an even speed: lines and arcs, not a rectangle.
        int soft = Hits("timed rounded rectangle", s => ShapeRecognizer.Recognize(Timed(Sketch(Rounded(corners, 24, closed: true), s, 2.5f), [], 1)),
            f => Mixed(f, true));
        Assert.True(sharp >= 19, $"timed rectangle {sharp}/20");
        Assert.True(soft >= 19, $"timed rounded rectangle {soft}/20");
        var slow = StrokeFitting.SlowPoints(Timed(Path(corners.Append(corners[0]).ToArray()).ToList(), corners, 0.15f));
        Assert.InRange(slow.Count, 3, 6);
    }

    [Fact]
    public void Geometric_circle_fit_is_not_pulled_by_a_dense_side()
    {
        // Points bunched on one side (a slow part of the stroke) with a small bias outward there.
        var pts = Ellipse(new(0, 0), 50, 50, 0, 0, MathF.PI, 200).Select(p => p * 1.02f)
            .Concat(Ellipse(new(0, 0), 50, 50, 0, MathF.PI, MathF.PI, 20)).ToList();
        var geometric = StrokeFitting.Circle(pts)!.Value;
        Assert.InRange(geometric.Radius, 49.5f, 51.2f);
        Assert.True(geometric.Center.Length() < 1.2f, $"centre {geometric.Center}");
    }

    [Fact]
    public void Hooks_are_trimmed_but_arrow_barbs_are_kept()
    {
        var hooked = Path(new(1, 7), new(0, 0), new(200, 0)).ToList();
        Assert.True(StrokeFitting.TrimHooks(hooked)[0].Y < 1);
        var arrow = Path(new(0, 100), new(200, 60), new(178, 44), new(200, 60), new(182, 78)).ToList();
        Assert.Equal(arrow.Count, StrokeFitting.TrimHooks(arrow).Count);
    }
}
