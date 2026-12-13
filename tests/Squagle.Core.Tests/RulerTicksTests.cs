using Squagle.Pages;
using Squagle.Precision;
using Xunit;

namespace Squagle.Tests;

public class RulerTicksTests
{
    [Theory]
    [InlineData(0.1f)]
    [InlineData(0.5f)]
    [InlineData(1f)]
    [InlineData(4f)]
    [InlineData(8f)]
    public void Ticks_never_crowd_and_majors_carry_mm(float scale)
    {
        var ticks = RulerTicks.For(48, scale, 0, 1600);
        Assert.NotEmpty(ticks);
        for (int i = 1; i < ticks.Count; i++)
            Assert.True(ticks[i].Screen - ticks[i - 1].Screen >= RulerTicks.MinGap - 0.01f);
        Assert.Contains(ticks, t => t.Major && t.Label == "0" && Math.Abs(t.Screen - 48) < 0.01f);
        Assert.All(ticks.Where(t => !t.Major), t => Assert.Null(t.Label));
    }

    [Fact]
    public void At_100_percent_one_tick_per_square_and_25mm_majors()
    {
        var ticks = RulerTicks.For(0, 1f, 0, PageGeometry.GridSpacing * 10.5f);
        Assert.Equal(11, ticks.Count);
        Assert.Equal("25", ticks[5].Label);
    }
}
