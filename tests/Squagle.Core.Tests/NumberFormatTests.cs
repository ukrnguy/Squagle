using Squagle.Precision;
using Xunit;

namespace Squagle.Tests;

public class NumberFormatTests
{
    [Theory]
    [InlineData(0, "0")]
    [InlineData(1.234, "1.23")]
    [InlineData(12.345, "12.3")]
    [InlineData(123.45, "123")]
    [InlineData(1234.5, "1230")]
    [InlineData(0.0012345, "0.00123")]
    [InlineData(9.996, "10.0")]
    [InlineData(-45.67, "-45.7")]
    public void Sig3(double v, string expected) => Assert.Equal(expected, NumberFormat.Sig3(v));

    [Theory]
    [InlineData(12500, "N", "12.5 kN")]
    [InlineData(2.1e11, "Pa", "210 GPa")]
    [InlineData(0.0042, "m", "4.20 mm")]
    [InlineData(2.5, "m", "2.50 m")]
    [InlineData(999600, "N", "1.00 MN")]
    [InlineData(5, "N", "5.00 N")]
    [InlineData(250e6, "Pa", "250 MPa")]
    public void Eng(double si, string unit, string expected) => Assert.Equal(expected, NumberFormat.Eng(si, unit));
}
