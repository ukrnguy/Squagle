using Squagle.Calc;
using Xunit;

namespace Squagle.Core.Tests;

public class CalcTests
{
    private static string? One(string src) => Calculator.Run(src)[^1].Result;

    [Theory]
    [InlineData("1 + 2 * 3", "7")]
    [InlineData("2^3^2", "512")]
    [InlineData("-2^2", "−4")]
    [InlineData("(1+2)(3+4)", "21")]
    [InlineData("2pi", "6.28319")]
    [InlineData("sin(30 deg)", "0.5")]
    [InlineData("sqrt(3^2 + 4^2)", "5")]
    [InlineData("2.5e-3 * 1000", "2.5")]
    [InlineData("1/3", "0.333333")]
    [InlineData("6.02e23", "6.02e+23")]
    [InlineData("1.5e-6", "1.5e−6")]
    [InlineData("max(1, 7, 3)", "7")]
    [InlineData("log(1000)", "3")]
    [InlineData("atan2(1, 1) / deg", "45")]
    [InlineData("12 345 / 5", null)]
    public void Expressions_evaluate(string expr, string? expected) => Assert.Equal(expected, One(expr));

    [Fact]
    public void Names_and_functions_carry_down_the_lines()
    {
        var lines = Calculator.Run("# cantilever\nP = 2000\nL = 1.5\nE = 200e9\nI = 8.33e-6\ndelta = P L^3 / (3 E I)\nf(x) = P (L - x)\nf(0.5)\nL(2)");
        Assert.Null(lines[0].Result);
        Assert.Equal("2000", lines[1].Result);
        Assert.Equal("0.00135054", lines[5].Result);
        Assert.Null(lines[6].Result);
        Assert.Equal("2000", lines[7].Result);
        Assert.Equal("3", lines[8].Result); // L(2) multiplies
    }

    [Fact]
    public void Mistakes_say_what_is_wrong()
    {
        Assert.Equal("q isn't defined", Calculator.Run("2 q")[0].Error);
        Assert.Equal("A bracket isn't closed", Calculator.Run("(1 + 2")[0].Error);
        Assert.Contains("built in", Calculator.Run("pi = 3")[0].Error);
        Assert.Equal("atan2() takes 2 values", Calculator.Run("atan2(1)")[0].Error);
    }

    [Fact]
    public void Plots_read_curves_ranges_and_definitions()
    {
        var p = PlotSpec.Parse("k = 2\ny = k x\nx^2\nf(x) = sin(x)\nx = 0 .. 2pi\ny = -3 to 3\nbad(");
        Assert.Equal(3, p.Curves.Count);
        Assert.Equal(0, p.XMin);
        Assert.Equal(2 * Math.PI, p.XMax, 6);
        Assert.Equal((-3.0, 3.0), p.YRange());
        Assert.Equal(4, p.Curves[0].F(2));
        Assert.Equal(1, p.Curves[2].F(Math.PI / 2), 6);
        Assert.Single(p.Errors);
    }

    [Fact]
    public void Poles_break_the_line_instead_of_drawing_a_wall()
    {
        var p = PlotSpec.Parse("y = tan(x)\nx = -3 .. 3\ny = -5 .. 5");
        var runs = p.Sample(p.Curves[0], 400, -5, 5);
        Assert.True(runs.Count >= 3, $"expected gaps at ±π/2, got {runs.Count} runs");
        var q = PlotSpec.Parse("y = 1/x");
        Assert.True(q.Sample(q.Curves[0], 401, -3, 3).Count >= 2);
    }

    [Fact]
    public void Ticks_are_round_numbers()
    {
        Assert.Equal(new[] { 0.0, 2, 4, 6, 8, 10 }, PlotSpec.Ticks(0, 10, 5));
        Assert.Equal(new[] { -0.5, 0, 0.5, 1 }, PlotSpec.Ticks(-0.6, 1.1, 4));
    }
}

public class CalcBlockCodecTests
{
    [Fact]
    public void Calculation_and_plot_blocks_round_trip()
    {
        var k = new Squagle.Ink.CalcContent("a = 2\na^2", 16, 200, 46);
        Assert.Equal(k, Squagle.Ink.BlockCodec.Decode(Squagle.Ink.BlockCodec.Encode(k)));
        var p = new Squagle.Ink.PlotContent("y = sin(x)", 380, 260);
        Assert.Equal(p, Squagle.Ink.BlockCodec.Decode(Squagle.Ink.BlockCodec.Encode(p)));
    }
}
