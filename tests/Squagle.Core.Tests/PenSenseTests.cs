using System.Numerics;
using Squagle.Ink;
using Squagle.Precision;

namespace Squagle.Tests;

public class PenSenseTests
{
    private static List<InkPoint> Pts(IEnumerable<Vector2> v, sbyte tx = 0, sbyte ty = 0) =>
        v.Select((p, i) => new InkPoint(p.X, p.Y, 0.5f, tx, ty, (ushort)(i * 8))).ToList();

    [Fact]
    public void Cursive_is_writing_and_big_shapes_are_drawing()
    {
        var cursive = Pts(Enumerable.Range(0, 140).Select(i => new Vector2(i * 1.2f + 8 * MathF.Sin(i * 0.3f), 12 * MathF.Cos(i * 0.3f))));
        Assert.Equal(StrokeIntent.Writing, PenSense.Classify(cursive, 0, 900, []));
        var circle = Pts(ShapeTests.Ellipse(new(200, 200), 90, 90, 0, 0, MathF.Tau));
        Assert.Equal(StrokeIntent.Drawing, PenSense.Classify(circle, 0, 900, []));
        var rect = Pts(ShapeTests.Path(new(0, 0), new(160, 0), new(160, 90), new(0, 90), new(0, 0)));
        Assert.Equal(StrokeIntent.Drawing, PenSense.Classify(rect, 0, 1500, []));
    }

    [Fact]
    public void A_quick_small_stroke_after_another_on_the_line_is_writing()
    {
        var letter = Pts(ShapeTests.Ellipse(new(60, 20), 9, 12, 0, 0, MathF.Tau));
        var before = new RecentStroke(new RectF(20, 6, 25, 28), 0, 1000);
        Assert.Equal(StrokeIntent.Writing, PenSense.Classify(letter, 1300, 1600, [before]));
        // The same small circle drawn on its own, or long after, is not called writing: a hold can still snap it.
        Assert.NotEqual(StrokeIntent.Writing, PenSense.Classify(letter, 1300, 1600, []));
        Assert.NotEqual(StrokeIntent.Writing, PenSense.Classify(letter, 5000, 5300, [before]));
        // Far away on another line: not part of the same word.
        var other = new RecentStroke(new RectF(20, 300, 25, 28), 0, 1000);
        Assert.NotEqual(StrokeIntent.Writing, PenSense.Classify(letter, 1300, 1600, [other]));
    }

    [Fact]
    public void Firm_press_threshold_sits_between_usual_and_firm()
    {
        var t = PenSense.FirmThreshold([0.9f, 0.95f, 0.92f], usual: 0.45f);
        Assert.NotNull(t);
        Assert.InRange(t!.Value, 0.7f, 0.85f);
        Assert.Null(PenSense.FirmThreshold([0.5f, 0.52f, 0.5f], usual: 0.45f)); // not clearly firmer
        Assert.True(PenSense.IsFirm([0.5f, 0.8f, 0.82f, 0.83f], 0.78f));
        Assert.False(PenSense.IsFirm([0.5f, 0.8f, 0.7f, 0.83f], 0.78f)); // one spike is not a press
        Assert.False(PenSense.IsFirm([0.9f, 0.9f, 0.9f], 0)); // off until set up
    }

    [Fact]
    public void Light_strokes_and_usual_pressure()
    {
        float usual = PenSense.Usual([0.5f, 0.6f, 0.55f, 0.58f, 0.52f, 0.61f]);
        Assert.InRange(usual, 0.54f, 0.59f);
        Assert.True(PenSense.IsLight(0.2f, usual));
        Assert.False(PenSense.IsLight(0.45f, usual));
        Assert.Equal(0.55f, PenSense.Usual([0.9f]));
    }

    [Fact]
    public void Tilt_flat_pen_shades_and_shading_inside_a_shape_is_found()
    {
        Assert.InRange(PenSense.TiltDegrees(0, 0), 0, 0.01f);
        Assert.InRange(PenSense.TiltDegrees(60, 0), 59.9f, 60.1f);
        Assert.True(PenSense.TiltDegrees(45, 45) > 54); // both axes add up
        var flat = Pts(ShapeTests.Path(new(10, 10), new(80, 30)), tx: 62);
        var upright = Pts(ShapeTests.Path(new(10, 10), new(80, 30)), tx: 20);
        Assert.True(PenSense.IsFlat(flat));
        Assert.False(PenSense.IsFlat(upright));
        Assert.InRange(PenSense.ShadingWidthFactor(85), 5.9f, 6f);
        var square = new ShapeFit(ShapeKind.Rectangle, [new(0, 0), new(100, 0), new(100, 100), new(0, 100)]).Outline();
        Assert.True(PenSense.ShareInside(flat, square) > 0.9f);
        Assert.Equal(0, PenSense.ShareInside(Pts(ShapeTests.Path(new(200, 10), new(280, 30))), square));
    }

    [Fact]
    public void Hover_preview_lists_corners_midpoints_and_centres()
    {
        var rect = new ShapeFit(ShapeKind.Rectangle, [new(0, 0), new(100, 0), new(100, 60), new(0, 60)]);
        var pts = ShapeBinder.SnapPoints([rect]);
        Assert.Equal(4, pts.Count(p => p.Kind == BindKind.Vertex));
        Assert.Equal(4, pts.Count(p => p.Kind == BindKind.Midpoint));
        Assert.Contains(pts, p => p.Kind == BindKind.Center && Vector2.Distance(p.At, new(50, 30)) < 0.01f);
    }

    [Fact]
    public void ConstructionStyleSurvivesSaving()
    {
        var o = Squagle.Objects.SmartObject.For(new ShapeFit(ShapeKind.Line, [new(0, 0), new(100, 0)]));
        o = o with { Style = o.Style with { Construction = true } };
        var back = Squagle.Objects.SmartCodec.Decode(Squagle.Objects.SmartCodec.Encode(o));
        Assert.True(back!.Style.Construction);
        Assert.False(Squagle.Objects.SmartCodec.Decode(Squagle.Objects.SmartCodec.Encode(o with { Style = o.Style with { Construction = false } }))!.Style.Construction);
    }
}
