using System.Numerics;
using Squagle.Objects;
using Squagle.Precision;
using Xunit;

namespace Squagle.Tests;

public class ArrowheadsTests
{
    private static readonly PathFigure Line = new(new Vector2(0, 0), [PathSegment.Line(new Vector2(100, 0))], false);

    [Fact]
    public void End_arrow_points_along_the_line()
    {
        var heads = Arrowheads.For([Line], 2, new SmartStyle(ArrowEnd: true));
        var h = Assert.Single(heads);
        Assert.Equal(new Vector2(100, 0), h[0]);
        Assert.True(h[1].X < 100 && h[2].X < 100);
        Assert.Equal(-h[1].Y, h[2].Y, 3);
    }

    [Fact]
    public void Both_and_none_and_closed_shapes()
    {
        Assert.Equal(2, Arrowheads.For([Line], 2, new SmartStyle(ArrowStart: true, ArrowEnd: true)).Count);
        Assert.Empty(Arrowheads.For([Line], 2, SmartStyle.Default));
        var square = new PathFigure(Vector2.Zero, [PathSegment.Line(new(10, 0)), PathSegment.Line(new(10, 10))], true);
        Assert.Empty(Arrowheads.For([square], 2, new SmartStyle(ArrowEnd: true)));
    }

    [Fact]
    public void Cycle_goes_none_end_both_none()
    {
        var s = SmartStyle.Default;
        s = Arrowheads.Cycle(s); Assert.True(!s.ArrowStart && s.ArrowEnd);
        s = Arrowheads.Cycle(s); Assert.True(s.ArrowStart && s.ArrowEnd);
        s = Arrowheads.Cycle(s); Assert.True(!s.ArrowStart && !s.ArrowEnd);
    }
}
