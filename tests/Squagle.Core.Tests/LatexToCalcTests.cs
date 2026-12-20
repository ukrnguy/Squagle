using Squagle.Calc;
using Xunit;

namespace Squagle.Core.Tests;

public class LatexToCalcTests
{
    private static double At(string latex, double x)
    {
        var src = LatexToCalc.PlotSource(latex);
        Assert.NotNull(src);
        var spec = PlotSpec.Parse(src!);
        Assert.Empty(spec.Errors);
        return spec.Curves[0].F(x);
    }

    [Theory]
    [InlineData(@"y=\frac{1}{2}x^{2}", 2, 2)]
    [InlineData(@"y = 3x + 1", 2, 7)]
    [InlineData(@"y=\sqrt{x}", 9, 3)]
    [InlineData(@"y=\sqrt[3]{x}", 8, 2)]
    [InlineData(@"y=\sin x", 0, 0)]
    [InlineData(@"y=\sin^{2}x+\cos^{2}x", 0.7, 1)]
    [InlineData(@"f(x)=e^{-x}", 0, 1)]
    [InlineData(@"y=2\left(x-1\right)^{2}", 3, 8)]
    [InlineData(@"x^{2}-1", 2, 3)]
    [InlineData(@"y=x\cdot\pi", 1, Math.PI)]
    [InlineData(@"y=\frac{x}{2}\times 4", 3, 6)]
    [InlineData(@"y=\ln{x}", 1, 0)]
    public void PlotsEquations(string latex, double x, double y) => Assert.Equal(y, At(latex, x), 6);

    [Fact]
    public void RefusesWhatItCannotDraw()
    {
        Assert.Null(LatexToCalc.PlotSource(@"\int_{0}^{1}x\,dx = y"));
        Assert.Null(LatexToCalc.Convert(@"\frac{1}{"));
    }
}
