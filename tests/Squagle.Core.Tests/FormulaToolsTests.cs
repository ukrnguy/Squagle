using Squagle.Diagnostics;
using Squagle.Recognition;
using Xunit;

namespace Squagle.Core.Tests;

public class FormulaToolsTests
{
    [Theory]
    [InlineData(@"\frac{a + b}{2} = x^{2}", true)]
    [InlineData(@"\sqrt[3]{x}", true)]
    [InlineData(@"\left(\frac{y}{x}\right)", true)]
    [InlineData(@"\begin{aligned}a \\ b\end{aligned}", true)]
    [InlineData(@"\int_{0}^{1}x^{2}dx", true)]
    [InlineData(@"\frac{a}{", false)]
    [InlineData(@"\frac{a}", false)]
    [InlineData(@"x^{}", false)]
    [InlineData(@"x^", false)]
    [InlineData(@"a + b =", false)]
    [InlineData(@"\left( x", false)]
    [InlineData(@"\begin{array}x\end{aligned}", false)]
    [InlineData(@"}x{", false)]
    [InlineData("", false)]
    public void ChecksLatex(string latex, bool ok) => Assert.Equal(ok, LatexCheck.IsWellFormed(latex));

    [Fact]
    public void SplitsLinesButNotFractions()
    {
        // A fraction: numerator, bar, denominator, close together.
        var fraction = new List<(float, float)> { (0, 20), (24, 26), (30, 50) };
        Assert.Single(FormulaLines.Split(fraction));
        // Two lines of writing 20 tall with a 30 gap.
        var two = new List<(float, float)> { (0, 20), (2, 19), (50, 70), (52, 69) };
        var lines = FormulaLines.Split(two);
        Assert.Equal(2, lines.Count);
        Assert.Equal([0, 1], lines[0].Order());
        Assert.Equal(@"\begin{aligned}a=b \\ c=d\end{aligned}", FormulaLines.Join(["a=b", "c=d"]));
        Assert.Equal("a=b", FormulaLines.Join(["a=b", " "]));
    }

    [Fact]
    public void RemembersAFixOnlyAfterTwice()
    {
        var fixes = new FormulaFixes();
        fixes.Learn("a x b", @"a \times b");
        Assert.Equal("axb", fixes.Apply("axb"));
        fixes.Learn("2 x 3", @"2 \times 3");
        Assert.Equal(@"2\times4", fixes.Apply("2x4"));
    }

    [Fact]
    public void AFixKeptElsewhereDoesNotApply()
    {
        var fixes = new FormulaFixes();
        fixes.Learn("a x b", @"a \times b");
        fixes.Learn("2 x 3", @"2 \times 3");
        fixes.Learn("y = x + 1 , 7", "y = x + 1 , 1"); // x kept as x here
        fixes.Learn("y = x , 7", "y = x , 1");
        fixes.Learn("x , 7", "x , 1");
        Assert.Equal("x^{2}", fixes.Apply("x^{2}"));
    }

    [Fact]
    public void FixesSurviveSaving()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        var fixes = new FormulaFixes();
        fixes.Learn("a x b", @"a \times b");
        fixes.Save(path);
        Assert.Single(FormulaFixes.Load(path).Entries);
        File.Delete(path);
    }

    [Fact]
    public void ScoresIgnoringSpacingAndBraces()
    {
        Assert.True(FormulaScore.Same(@"\frac { a + b } { 2 }", @"\frac{a+b}{2}"));
        Assert.True(FormulaScore.Same(@"x^2", @"x^{2}"));
        Assert.True(FormulaScore.Same(@"\left(\frac{y}{x}\right)", @"(\frac{y}{x})"));
        Assert.False(FormulaScore.Same(@"x^{3}", @"x^{2}"));
        Assert.Equal(15, SamplePrompts.Math().Count);
        Assert.All(SamplePrompts.Math(), p => Assert.True(LatexCheck.IsWellFormed(p.Label), p.Label));
    }

    [Fact]
    public void NewModelMustBeClearlyBetter()
    {
        Assert.False(FormulaModel.ClearlyBetter(10, 9, 15));
        Assert.True(FormulaModel.ClearlyBetter(11, 9, 15));
        Assert.False(FormulaModel.ClearlyBetter(13, 11, 40));
        Assert.True(FormulaModel.ClearlyBetter(15, 11, 40));
        Assert.Equal(FormulaModel.Mfr15, FormulaModel.ByName("mfr-1.5"));
        Assert.Equal(FormulaModel.Mfr, FormulaModel.ByName(null));
        Assert.EndsWith("pix2text-mfr-bea257e", FormulaModel.Mfr.Directory);
    }
}
