using Squagle.Calc;
using Xunit;

namespace Squagle.Core.Tests;

public class UnitsTests
{
    private static string? R(string src) => Calculator.Run(src)[^1].Result;
    private static string? E(string src) => Calculator.Run(src)[^1].Error;

    [Theory]
    [InlineData("F = 12 kN\nA = 300 mm^2\nF / A", "40 MPa")]
    [InlineData("2.5 kN + 300 N", "2.8 kN")]
    [InlineData("6 m / 2 s", "3 m/s")]
    [InlineData("9.81 m/s^2 * 1500 kg", "14.7 kN")]
    [InlineData("0.0123 m", "12.3 mm")]
    [InlineData("1234.5 N", "1.23 kN")]
    [InlineData("sqrt(16 m^2)", "4 m")]
    [InlineData("12 kN -> N", "12000 N")]
    [InlineData("F = 2 kN\nF to lbf", "450 lbf")]
    [InlineData("5 kg * g", "49 N")]
    [InlineData("200 GPa", "200 GPa")]
    [InlineData("sin(30 deg)", "0.5")]
    [InlineData("10 kN * 2 m", "20 kN·m")]
    [InlineData("2 ft", "610 mm")]
    public void WorksWithUnits(string src, string result) => Assert.Equal(result, R(src));

    [Fact]
    public void RefusesMismatchedUnits()
    {
        Assert.Contains("Can't add", E("2 m + 3 s"));
        Assert.Contains("plain number", E("sin(3 m)"));
        Assert.Contains("Can't show", E("3 m -> kN"));
    }

    [Fact]
    public void VariablesBeatUnitNames()
    {
        Assert.Equal("6", R("A = 2\n3A"));
        Assert.Equal("10", R("m = 5\n2m"));
    }

    [Fact]
    public void BlocksCarryVariablesDownThePage()
    {
        var calc = new Calculator();
        Calculator.Run("L = 2 m\nw = 5 kN/m", calc);
        var second = Calculator.Run("M = w L^2 / 8", calc);
        Assert.Equal("2.5 kN·m", second[0].Result);
        Assert.Equal("isn't defined", Calculator.Run("w L")[0].Error![^13..]);
    }
}

public class EnergyUnitsTests
{
    [Fact]
    public void EnergyWhenTheCalculationSpeaksOfIt() =>
        Assert.Equal("150 J", Calculator.Run("E0 = 50 J\n10 N * 15 m")[^1].Result);
}
