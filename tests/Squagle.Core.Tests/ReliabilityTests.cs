using System.Numerics;
using Squagle.Gestures;
using Squagle.Ink;
using Squagle.Objects;
using Squagle.Precision;

namespace Squagle.Tests;

/// <summary>Edge cases from the v0.13 reliability pass: odd input must never throw or produce NaN.</summary>
public class ReliabilityTests
{
    private static ShapeFit Line(float x0, float y0, float x1, float y1) => new(ShapeKind.Line, [new(x0, y0), new(x1, y1)]);

    [Fact]
    public void Constraints_to_a_deleted_shape_are_ignored()
    {
        var gone = Guid.NewGuid();
        var line = SmartObject.For(Line(0, 0, 50, 0)) with { Links = [new SmartLink(LinkKind.Coincident, "end0", gone, "v0")] };
        var moved = line.WithGeometry(Line(10, 10, 60, 10));
        var result = Constraints.Solve([moved], [moved.Id]);
        Assert.All(result.Changed.Values, o => Assert.All(o.Geometry.Vertices, v => Assert.True(float.IsFinite(v.X) && float.IsFinite(v.Y))));
    }

    [Fact]
    public void Constraint_cycles_settle()
    {
        var a = SmartObject.For(Line(0, 0, 50, 0));
        var b = SmartObject.For(Line(50, 0, 50, 50));
        var c = SmartObject.For(Line(50, 50, 0, 0));
        a = a with { Links = [new SmartLink(LinkKind.Coincident, "end1", b.Id, "end0"), new SmartLink(LinkKind.Coincident, "end0", c.Id, "end1")] };
        b = b with { Links = [new SmartLink(LinkKind.Coincident, "end0", a.Id, "end1"), new SmartLink(LinkKind.Coincident, "end1", c.Id, "end0")] };
        c = c with { Links = [new SmartLink(LinkKind.Coincident, "end0", b.Id, "end1"), new SmartLink(LinkKind.Coincident, "end1", a.Id, "end0")] };
        var edited = a.WithGeometry(Line(0, 0, 60, 5));
        var result = Constraints.Solve([edited, b, c], [a.Id]);
        Assert.True(result.Changed.Count <= 3);
    }

    [Fact]
    public void Zero_size_shapes_have_finite_properties()
    {
        var dot = Line(5, 5, 5, 5);
        foreach (var p in ShapeProperties.Of(dot)) Assert.True(float.IsFinite(p.Value));
        var set = ShapeProperties.Set(dot, "length", 20);
        Assert.Equal(20, ShapeProperties.Value(set, "length"), 3);
        var rect = new ShapeFit(ShapeKind.Rectangle, [new(0, 0), new(0, 0), new(0, 0), new(0, 0)]);
        var r = ShapeProperties.Set(rect, "width", 10);
        Assert.All(r.Vertices, v => Assert.True(float.IsFinite(v.X)));
        Assert.Equal(0, ShapeProperties.Chip(new ShapeFit(ShapeKind.Polygon, [new(0, 0), new(1, 0), new(0, 1)])).Length);
    }

    [Fact]
    public void Gestures_cope_with_tiny_and_degenerate_strokes()
    {
        Assert.Empty(ShapeSuggestions.ForStroke([]));
        Assert.Empty(ShapeSuggestions.ForStroke([new(1, 1)]));
        Assert.Empty(ShapeSuggestions.ForStroke([new(1, 1), new(1, 1), new(1, 1)]));
        Assert.Null(ScratchOut.Evaluate([new(1, 1), new(1, 1)], 10, 2, []));
        Assert.Empty(LoopSelect.Enclosed([new(0, 0)], []));
        var same = Enumerable.Repeat(new Vector2(3, 3), 40).ToList();
        Assert.Empty(LoopSelect.Enclosed(same, []));
        Assert.False(ScratchOut.LooksLikeScribble(same, 100));
    }

    [Fact]
    public void Damaged_smart_json_is_rejected_not_thrown()
    {
        foreach (var bad in new[] { "", "{", "null", "{\"v\":99}", "{\"v\":1,\"kind\":\"shape.circle\"}", "[1,2,3]" })
            Assert.Null(Record.Exception(() => SmartCodec.Decode(System.Text.Encoding.UTF8.GetBytes(bad))));
    }

    [Fact]
    public void Enforce_with_unknown_lock_is_harmless()
    {
        var line = Line(0, 0, 50, 0);
        var moved = Line(0, 0, 80, 0);
        Assert.Equal(moved, ShapeProperties.Enforce(moved, line, ["radius", "nonsense"]));
    }
}
