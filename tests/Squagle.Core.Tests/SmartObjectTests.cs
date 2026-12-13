using System.Numerics;
using Microsoft.Data.Sqlite;
using Squagle.Ink;
using Squagle.Objects;
using Squagle.Precision;
using Squagle.Storage;
using Xunit.Abstractions;
using static Squagle.Tests.ShapeTests;

namespace Squagle.Tests;

/// <summary>v0.13 part 1: exact geometry, smooth curves, smart objects, schema 4 and constraints.</summary>
public sealed class SmartObjectTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "squagle-smart-" + Guid.NewGuid().ToString("N"));
    private string File => System.IO.Path.Combine(_dir, "Smart.sqn");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static ShapeFit Rect(float x, float y, float w, float h) =>
        new(ShapeKind.Rectangle, [new(x, y), new(x + w, y), new(x + w, y + h), new(x, y + h)]);

    private static ShapeFit Line(float x0, float y0, float x1, float y1) => new(ShapeKind.Line, [new(x0, y0), new(x1, y1)]);

    // ------------------------------------------------------------------ curves (A3)

    public static IEnumerable<object[]> CurveCases =>
    [
        ["s-curve"], ["parabola"], ["quarter-sine"],
    ];

    private static IEnumerable<Vector2> Ideal(string name) => name switch
    {
        "s-curve" => Enumerable.Range(0, 120).Select(i => { float t = i / 119f; return new Vector2(160 * t, 60 * MathF.Sin(t * MathF.Tau)); }),
        "parabola" => Enumerable.Range(0, 120).Select(i => { float x = -80 + 160 * i / 119f; return new Vector2(x, x * x / 60); }),
        _ => Enumerable.Range(0, 120).Select(i => { float t = i / 119f; return new Vector2(150 * t, -80 * MathF.Sin(t * MathF.PI / 2)); }),
    };

    [Theory]
    [MemberData(nameof(CurveCases))]
    public void Held_smooth_strokes_become_smooth_curves(string name)
    {
        int hits = 0;
        for (int seed = 0; seed < 20; seed++)
        {
            var sketch = Sketch(Ideal(name), seed, 1.5f);
            var fit = ShapeRecognizer.Recognize(sketch);
            // A quarter sine is close enough to a circular arc that an arc (also exact and smooth) is a fair answer.
            if (name == "quarter-sine" && fit is { Kind: ShapeKind.Arc }) { hits++; continue; }
            if (fit is not { Kind: ShapeKind.Curve }) { output.WriteLine($"{name} {seed}: {fit?.Kind.ToString() ?? "none"}"); continue; }
            int pieces = CurveFitter.Pieces(fit.Vertices);
            Assert.InRange(pieces, 1, 6);
            // Smooth: every join between pieces keeps its tangent (no kinks).
            for (int i = 3; i + 1 < fit.Vertices.Count; i += 3)
            {
                var a = Vector2.Normalize(fit.Vertices[i] - fit.Vertices[i - 1]);
                var b = Vector2.Normalize(fit.Vertices[i + 1] - fit.Vertices[i]);
                Assert.True(Vector2.Dot(a, b) > 0.98f, $"{name} {seed}: kink at {i}");
            }
            hits++;
        }
        Assert.True(hits >= 19, $"{name}: {hits}/20");
    }

    [Fact]
    public void Curve_fit_follows_the_samples_within_tolerance()
    {
        var pts = Ideal("s-curve").ToList();
        var controls = CurveFitter.Fit(pts, 1.5f);
        Assert.True(CurveFitter.MaxError(pts, controls) < 2.5f);
        Assert.True(CurveFitter.Pieces(controls) <= 6, $"{CurveFitter.Pieces(controls)} pieces");
    }

    [Fact]
    public void Zigzags_stay_sharp_polylines()
    {
        var fit = ShapeRecognizer.Recognize(Sketch(Path(new(0, 100), new(60, 0), new(120, 100), new(180, 0)), 3, 1.5f));
        Assert.Equal(ShapeKind.Polyline, fit?.Kind);
    }

    // ------------------------------------------------------------------ exact geometry (A2)

    [Fact]
    public void Round_shapes_draw_as_true_curves()
    {
        var circle = new ShapeFit(ShapeKind.Circle, [], new(100, 100), 40, 40);
        var fig = Assert.Single(ShapeGeometry.Figures(circle));
        Assert.True(fig.Closed);
        Assert.Equal(4, fig.Segments.Count);
        Assert.All(fig.Segments, s => Assert.False(s.IsLine));
        // A cubic quarter circle is within 0.03% of the radius.
        var prev = fig.Start;
        foreach (var s in fig.Segments)
        {
            for (float t = 0; t <= 1; t += 0.05f)
                Assert.InRange(Vector2.Distance(ShapeGeometry.Bezier(prev, s.C1, s.C2, s.To, t), circle.Center), 39.98f, 40.02f);
            prev = s.To;
        }
        var arc = new ShapeFit(ShapeKind.Arc, [], new(0, 0), 30, 30, 0, 0.2f, 2.5f);
        Assert.Equal(2, ShapeGeometry.Figures(arc)[0].Segments.Count);
    }

    public static IEnumerable<object[]> Matrices =>
    [
        [Matrix3x2.CreateTranslation(30, -12)],
        [Matrix3x2.CreateRotation(0.7f) * Matrix3x2.CreateTranslation(5, 9)],
        [Matrix3x2.CreateScale(2.5f, 0.6f)],
        [Matrix3x2.CreateRotation(0.4f) * Matrix3x2.CreateScale(1.8f, 0.7f)],
        [Matrix3x2.CreateScale(-1, 1)],
        [new Matrix3x2(1.2f, 0.3f, -0.5f, 0.9f, 10, 20)],
    ];

    [Theory]
    [MemberData(nameof(Matrices))]
    public void Shapes_transform_exactly(Matrix3x2 m)
    {
        var shapes = new[]
        {
            new ShapeFit(ShapeKind.Circle, [], new(50, 50), 20, 20),
            new ShapeFit(ShapeKind.Ellipse, [], new(50, 50), 40, 15, 0.3f),
            new ShapeFit(ShapeKind.Arc, [], new(50, 50), 30, 30, 0, 0.5f, 2f),
            new ShapeFit(ShapeKind.Arc, [], new(10, 0), 30, 12, 0.2f, -1f, -2.5f),
            Rect(0, 0, 40, 20),
            new ShapeFit(ShapeKind.Curve, [new(0, 0), new(20, 30), new(40, -30), new(60, 0)]),
        };
        foreach (var s in shapes)
        {
            var moved = ShapeGeometry.Transform(s, m);
            if (s.Kind == ShapeKind.Curve)
            {
                Assert.Equal(s.Vertices.Select(p => Vector2.Transform(p, m)), moved.Vertices);
                continue;
            }
            var expected = s.Outline().Select(p => Vector2.Transform(p, m)).ToList();
            var actual = moved.Outline();
            Assert.Equal(expected.Count, actual.Count);
            // Same points in the same order (closed shapes may start elsewhere: compare as sets).
            foreach (var p in expected)
                Assert.True(actual.Min(q => Vector2.Distance(p, q)) < 0.05f * MathF.Max(1, moved.RadiusX) + 0.6f, $"{s.Kind}: {p} off");
            if (s.Kind == ShapeKind.Arc)
            {
                Assert.True(Vector2.Distance(expected[0], actual[0]) < 0.01f, $"arc start {expected[0]} vs {actual[0]}");
                Assert.True(Vector2.Distance(expected[^1], actual[^1]) < 0.01f, $"arc end {expected[^1]} vs {actual[^1]}");
            }
        }
    }

    // ------------------------------------------------------------------ smart objects and storage (A1, A6, A7)

    [Fact]
    public void Smart_objects_round_trip_through_json()
    {
        var other = Guid.NewGuid();
        var kinds = new[]
        {
            Line(0, 0, 50, 20), new ShapeFit(ShapeKind.Arrow, [new(0, 0), new(80, 30)]), Rect(10, 10, 60, 30),
            new ShapeFit(ShapeKind.Triangle, [new(0, 0), new(40, 0), new(10, 30)]),
            new ShapeFit(ShapeKind.Polygon, [new(0, 0), new(40, 0), new(50, 30), new(10, 40), new(-5, 20)]),
            new ShapeFit(ShapeKind.Polyline, [new(0, 0), new(40, 10), new(50, 30)]),
            new ShapeFit(ShapeKind.Circle, [], new(50.25f, 50.5f), 20.125f, 20.125f),
            new ShapeFit(ShapeKind.Ellipse, [], new(50, 50), 40, 15, 0.3f),
            new ShapeFit(ShapeKind.Arc, [], new(50, 50), 30, 30, 0, 0.5f, 2f),
            new ShapeFit(ShapeKind.Curve, [new(0, 0), new(20, 30), new(40, -30), new(60, 0)]),
        };
        foreach (var g in kinds)
        {
            var o = SmartObject.For(g) with
            {
                Style = new SmartStyle(DashStyle.Dashed, FillStyle.Hatch, 0xFF112233, ArrowEnd: true),
                Links = [new SmartLink(LinkKind.Coincident, "end0", other, "v2"), new SmartLink(LinkKind.FixedLength, "self", Guid.Empty, Value: 12.5f)],
                Locks = ["radius"],
                Role = "beam",
            };
            var back = SmartCodec.Decode(SmartCodec.Encode(o));
            Assert.NotNull(back);
            Assert.Equal(o.Id, back.Id);
            Assert.Equal(o.Kind, back.Kind);
            Assert.Equal(o.Style, back.Style);
            Assert.Equal(o.Links, back.Links);
            Assert.Equal(o.Locks, back.Locks);
            Assert.Equal(o.Role, back.Role);
            Assert.Equal(g.Kind, back.Geometry.Kind);
            Assert.Equal(g.Vertices, back.Geometry.Vertices);
            Assert.Equal((g.Center, g.RadiusX, g.RadiusY, g.Rotation, g.StartAngle, g.Sweep),
                (back.Geometry.Center, back.Geometry.RadiusX, back.Geometry.RadiusY, back.Geometry.Rotation, back.Geometry.StartAngle, back.Geometry.Sweep));
        }
        Assert.Null(SmartCodec.Decode("{\"v\":99}"u8.ToArray()));
        Assert.Null(SmartCodec.Decode("not json"u8.ToArray()));
    }

    [Fact]
    public void Registry_lists_every_shape_kind_and_the_symbols()
    {
        foreach (var k in Enum.GetValues<ShapeKind>()) Assert.NotNull(Registry.Find(Registry.KindOf(k)));
        Assert.Contains(Registry.All, k => k.SymbolId is not null);
        Assert.Equal("shape.circle", Registry.Search("wheel").First().Id);
    }

    [Fact]
    public void Smart_shapes_keep_exact_geometry_and_links_across_a_restart()
    {
        var circle = SmartObject.For(new ShapeFit(ShapeKind.Circle, [], new(100.3f, 80.7f), 33.3f, 33.3f));
        var line = SmartObject.For(Line(0, 0, 100.3f, 80.7f)) with { Links = [new SmartLink(LinkKind.Coincident, "end1", circle.Id, "centre")] };
        var a = Stroke.ForSmart(circle, 0xFFFFFFFF, 2);
        var b = Stroke.ForSmart(line, 0xFFFFFFFF, 2);
        using (var store = NotebookStore.Open(File))
        {
            var page = store.OpenLastPage();
            var doc = new InkDocument();
            store.Attach(page.Id, doc);
            doc.Add(new[] { a, b });
            doc.Commit(new AddOp(new[] { a, b }));
            doc.Translate(new[] { a }, 10, 0);
            doc.Commit(new MoveOp(new[] { a }, 10, 0));
            store.Flush();
        }
        SqliteConnection.ClearAllPools();
        using (var store = NotebookStore.Open(File))
        {
            var page = store.OpenLastPage();
            var doc = new InkDocument();
            store.Attach(page.Id, doc);
            var c2 = doc.Strokes.Single(s => s.Id == a.Id).Smart;
            var l2 = doc.Strokes.Single(s => s.Id == b.Id).Smart;
            Assert.NotNull(c2);
            Assert.NotNull(l2);
            Assert.Equal(new Vector2(110.3f, 80.7f), c2.Geometry.Center);
            Assert.Equal(33.3f, c2.Geometry.RadiusX);
            Assert.Equal(line.Links, l2.Links);
            Assert.Equal(circle.Id, c2.Id);
        }
    }

    [Fact]
    public void A_version_3_notebook_opens_and_upgrades()
    {
        // Make a notebook, then turn it back into format 3 (no variables table, user_version 3), as v0.12 left it.
        var ink = new Stroke(0xFFFFFFFF, 2, false, isShape: true);
        foreach (var p in new ShapeFit(ShapeKind.Circle, [], new(50, 50), 20, 20).Outline()) ink.Add(new InkPoint(p.X, p.Y, 0.5f));
        using (var store = NotebookStore.Open(File))
        {
            var page = store.OpenLastPage();
            var doc = new InkDocument();
            store.Attach(page.Id, doc);
            doc.Add(ink);
            doc.Commit(new AddOp(new[] { ink }));
            store.Flush();
        }
        SqliteConnection.ClearAllPools();
        using (var db = new SqliteConnection($"Data Source={File};Pooling=False"))
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "DROP TABLE variables; PRAGMA user_version = 3;";
            cmd.ExecuteNonQuery();
        }
        using (var store = NotebookStore.Open(File))
        {
            var page = store.OpenLastPage();
            var doc = new InkDocument();
            store.Attach(page.Id, doc);
            var s = Assert.Single(doc.Strokes);
            Assert.True(s.IsShape);
            Assert.Null(s.Smart); // old shapes are converted on first edit, not in bulk
            Assert.Equal(ShapeKind.Circle, ShapeTools.FromOutline(s.Points.Select(p => p.Position).ToList())?.Kind);
        }
        SqliteConnection.ClearAllPools();
        using (var db = new SqliteConnection($"Data Source={File};Pooling=False"))
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "PRAGMA user_version";
            Assert.Equal((long)NotebookStore.SchemaVersion, (long)cmd.ExecuteScalar()!);
            cmd.CommandText = "SELECT count(*) FROM sqlite_master WHERE name = 'variables'";
            Assert.Equal(1L, (long)cmd.ExecuteScalar()!);
        }
    }

    [Fact]
    public void Pasted_copies_get_a_new_identity_and_moves_keep_it()
    {
        var o = SmartObject.For(Line(0, 0, 10, 0)) with { Links = [new SmartLink(LinkKind.OnCurve, "end0", Guid.NewGuid())] };
        var s = Stroke.ForSmart(o, 1, 1);
        var moved = s.TransformedCopy(Matrix3x2.CreateTranslation(5, 5));
        Assert.Equal(o.Id, moved.Smart!.Id);
        Assert.Equal(o.Links, moved.Smart.Links);
        Assert.Equal(new Vector2(5, 5), moved.Smart.Geometry.Vertices[0]);
        var pasted = s.Clone();
        Assert.NotEqual(o.Id, pasted.Smart!.Id);
        Assert.Empty(pasted.Smart.Links);
    }

    // ------------------------------------------------------------------ constraints (A4)

    [Fact]
    public void Ends_on_ports_and_edges_become_constraints()
    {
        var rect = SmartObject.For(Rect(0, 0, 100, 50));
        var line = SmartObject.For(Line(100, 0, 200, 80));
        var onEdge = SmartObject.For(Line(40, 50, 40, 120));
        Assert.Equal([new SmartLink(LinkKind.Coincident, "end0", rect.Id, "v1")], Constraints.Detect(line, [rect], 0.5f));
        Assert.Equal([new SmartLink(LinkKind.OnCurve, "end0", rect.Id)], Constraints.Detect(onEdge, [rect], 0.5f));
        Assert.Empty(Constraints.Detect(SmartObject.For(Line(300, 300, 400, 400)), [rect], 0.5f));
    }

    [Fact]
    public void Moving_a_shape_drags_the_lines_bound_to_it()
    {
        var rect = SmartObject.For(Rect(0, 0, 100, 50));
        var line = SmartObject.For(Line(100, 0, 200, 80)) with { Links = [new SmartLink(LinkKind.Coincident, "end0", rect.Id, "v1")] };
        var onEdge = SmartObject.For(Line(40, 50, 40, 120)) with { Links = [new SmartLink(LinkKind.OnCurve, "end0", rect.Id)] };
        var movedRect = rect.Transformed(Matrix3x2.CreateTranslation(30, 10));
        var result = Constraints.Solve([movedRect, line, onEdge], [rect.Id]);
        Assert.Equal(new Vector2(130, 10), result.Changed[line.Id].Geometry.Vertices[0]);
        Assert.Equal(new Vector2(200, 80), result.Changed[line.Id].Geometry.Vertices[1]); // the free end stays
        var edgeEnd = result.Changed[onEdge.Id].Geometry.Vertices[0];
        Assert.Equal(60, edgeEnd.Y, 3);
        Assert.False(result.Changed.ContainsKey(rect.Id));
    }

    [Fact]
    public void Joined_lines_move_together_and_chains_ripple()
    {
        var a = SmartObject.For(Line(0, 0, 100, 0));
        var b = SmartObject.For(Line(100, 0, 100, 100)) with { Links = [new SmartLink(LinkKind.Coincident, "end0", a.Id, "end1")] };
        var c = SmartObject.For(Line(100, 100, 0, 100)) with { Links = [new SmartLink(LinkKind.Coincident, "end0", b.Id, "end1")] };
        // Drag b's far end: c's start follows; a is untouched.
        var b2 = b.WithGeometry(Line(100, 0, 120, 140));
        var r = Constraints.Solve([a, b2, c], [b.Id]);
        Assert.Equal(new Vector2(120, 140), r.Changed[c.Id].Geometry.Vertices[0]);
        Assert.False(r.Changed.ContainsKey(a.Id));
        // Drag a's end (that b holds): b's start follows.
        var a2 = a.WithGeometry(Line(0, 0, 90, -20));
        r = Constraints.Solve([a2, b, c], [a.Id]);
        Assert.Equal(new Vector2(90, -20), r.Changed[b.Id].Geometry.Vertices[0]);
    }

    [Fact]
    public void Dragging_an_end_off_a_closed_shape_releases_it_but_a_small_slip_snaps_back()
    {
        var rect = SmartObject.For(Rect(0, 0, 100, 50));
        var line = SmartObject.For(Line(100, 0, 200, 80)) with { Links = [new SmartLink(LinkKind.Coincident, "end0", rect.Id, "v1")] };
        var slipped = line.WithGeometry(Line(108, 5, 200, 80));
        var r = Constraints.Solve([rect, slipped], [line.Id]);
        Assert.Equal(new Vector2(100, 0), r.Changed[line.Id].Geometry.Vertices[0]);
        Assert.Single(r.Changed[line.Id].Links);

        var away = line.WithGeometry(Line(160, 40, 200, 80));
        r = Constraints.Solve([rect, away], [line.Id]);
        Assert.Empty(r.Changed[line.Id].Links);
        Assert.Equal(new Vector2(160, 40), r.Changed[line.Id].Geometry.Vertices[0]);
    }

    [Fact]
    public void Undo_brings_back_constraints_with_the_shapes()
    {
        var doc = new InkDocument();
        var rect = Stroke.ForSmart(SmartObject.For(Rect(0, 0, 100, 50)), 1, 1);
        var lineObj = SmartObject.For(Line(100, 0, 200, 80)) with { Links = [new SmartLink(LinkKind.Coincident, "end0", rect.Smart!.Id, "v1")] };
        var line = Stroke.ForSmart(lineObj, 1, 1);
        doc.Add(new[] { rect, line });
        doc.Commit(new AddOp(new[] { rect, line }));
        var released = line.WithSmart(lineObj with { Links = [] });
        doc.Remove(line);
        doc.Add(released);
        doc.Commit(new ReplaceOp(new[] { line }, new[] { released }));
        Assert.Empty(doc.Strokes.Single(s => s.Smart!.Id == lineObj.Id).Smart!.Links);
        doc.Undo();
        Assert.Single(doc.Strokes.Single(s => s.Smart!.Id == lineObj.Id).Smart!.Links);
    }
}
