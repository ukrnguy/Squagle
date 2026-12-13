using Squagle.Precision;
using Xunit;

namespace Squagle.Tests;

public class NumberInkTests
{
    [Theory]
    [InlineData("l2,5 mm", "12.5 mm")]
    [InlineData("— 3", "- 3")]
    [InlineData("1O0", "100")]
    [InlineData("4 5.2", "45.2")]
    [InlineData("3 x 4", "3 * 4")]
    [InlineData("30º", "30°")]
    [InlineData("L/2", "L/2")]
    public void Clean(string raw, string expected) => Assert.Equal(expected, NumberInk.Clean(raw));

    [Theory]
    [InlineData("12.5", 12.5, "")]
    [InlineData("12.5 mm", 12.5, "mm")]
    [InlineData("-3", -3, "")]
    [InlineData("1.5cm", 1.5, "cm")]
    [InlineData("30°", 30, "°")]
    [InlineData("2*(3+1)", 8, "")]
    [InlineData("3 sq", 3, "sq")]
    public void Reads(string text, double value, string unit)
    {
        var r = NumberInk.Read(text);
        Assert.NotNull(r);
        Assert.Equal(value, r!.Value.Value, 6);
        Assert.Equal(unit, r.Value.Unit);
    }

    [Fact]
    public void ExpressionsUseNamedValues()
    {
        var vars = new Dictionary<string, double> { ["L"] = 40, ["R"] = 10 };
        Assert.Equal(20, NumberInk.Read("L/2", vars)!.Value.Value, 6);
        Assert.Equal(25, NumberInk.Read("2R + 5", vars)!.Value.Value, 6);
        Assert.Equal(20, NumberInk.Read("l/2", vars)!.Value.Value, 6);
        Assert.Equal("mm", NumberInk.Read("L/2 mm", vars)!.Value.Unit);
        Assert.Null(NumberInk.Read("Q/2", vars));
        Assert.Null(NumberInk.Read("hello"));
        Assert.Null(NumberInk.Read(""));
    }
}
