using Squagle.Chemistry;

namespace Squagle.Tests;

public class ChemistryTests
{
    [Fact]
    public void Table_has_118_elements_in_order_and_unique_cells()
    {
        Assert.Equal(118, Elements.All.Count);
        Assert.Equal(Enumerable.Range(1, 118), Elements.All.Select(e => e.Z));
        Assert.Equal(118, Elements.All.Select(e => (e.Col, e.Row)).Distinct().Count());
        Assert.All(Elements.All, e => Assert.InRange(e.Col, 1, 18));
        Assert.Equal("Og", Elements.All[^1].Symbol);
    }

    [Fact]
    public void Spot_check_values_students_use()
    {
        var fe = Elements.Find("Fe")!;
        Assert.Equal("55.845", fe.Mass);
        Assert.Equal("[Ar] 3d⁶ 4s²", fe.ConfigPretty);
        Assert.Equal(1.83, fe.Electronegativity);
        Assert.Equal(ElementCategory.TransitionMetal, fe.Category);
        Assert.Equal(ElementCategory.Halogen, Elements.Find("Cl")!.Category);
        Assert.Equal("[Ar] 3d⁵ 4s¹", Elements.Find("Cr")!.ConfigPretty);
        Assert.Equal("[Xe] 4f¹⁴ 5d¹⁰ 6s¹", Elements.Find("Au")!.ConfigPretty);
        Assert.Equal("-2, -1", Elements.Find("O")!.Oxidation);
        Assert.True(Elements.Find("Tc")!.Radioactive);
        Assert.Equal(Phase.Liquid, Elements.Find("Br")!.Phase);
        Assert.Equal("Iron", Elements.Search("26")[0].Name);
        Assert.Equal("Na", Elements.Search("sod")[0].Symbol);
    }

    [Theory]
    [InlineData("H2O", 18.015)]
    [InlineData("Ca(OH)2", 74.092)]
    [InlineData("CuSO4·5H2O", 249.68)]
    [InlineData("C6H12O6", 180.156)]
    [InlineData("Fe2(SO4)3", 399.86)]
    [InlineData("SO4^2-", 96.06)]
    [InlineData("K4[Fe(CN)6]", 368.35)]
    public void Molar_mass(string formula, double expected)
    {
        var r = MolarMass.Of(formula);
        Assert.NotNull(r);
        Assert.InRange(r!.Mass, expected - 0.02, expected + 0.02);
        Assert.Equal(100, r.Parts.Sum(p => p.Percent), 3);
    }

    [Theory]
    [InlineData("")]
    [InlineData("h2o")]
    [InlineData("Xx2")]
    [InlineData("Ca(OH")]
    public void Not_a_formula(string text) => Assert.Null(MolarMass.Of(text));
}
