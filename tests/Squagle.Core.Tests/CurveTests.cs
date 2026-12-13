using System.Numerics;
using Squagle.Objects;
using Squagle.Precision;
using Xunit;

namespace Squagle.Tests;

public class CurveTests
{
    private static readonly Vector2 O = new(100, 300);
    private const float U = 20;

    private static List<Vector2> Draw(Func<double, double> f, double x0, double x1, double wobble = 0.12)
    {
        var rnd = new Random(7);
        var pts = new List<Vector2>();
        for (int i = 0; i <= 60; i++)
        {
            double x = x0 + (x1 - x0) * i / 60;
            double y = f(x) + (rnd.NextDouble() - 0.5) * wobble * 2;
            pts.Add(O + new Vector2((float)x, (float)-y) * U);
        }
        return pts;
    }

    [Theory]
    [InlineData(CurveFamily.Line)]
    [InlineData(CurveFamily.Quadratic)]
    [InlineData(CurveFamily.Cubic)]
    [InlineData(CurveFamily.Exponential)]
    [InlineData(CurveFamily.Sine)]
    public void Sloppy_curves_snap_to_their_family(CurveFamily family)
    {
        Func<double, double> f = family switch
        {
            CurveFamily.Line => x => 0.5 * x + 1,
            CurveFamily.Quadratic => x => 0.3 * x * x - 1,
            CurveFamily.Cubic => x => 0.1 * x * x * x - 0.9 * x,
            CurveFamily.Exponential => x => 0.2 * Math.Exp(0.6 * x),
            _ => x => 2 * Math.Sin(1.2 * x),
        };
        double x0 = family == CurveFamily.Exponential ? 0 : -4, x1 = 5;
        var s = Curves.Fit(Draw(f, x0, x1), O, U);
        Assert.NotNull(s);
        Assert.Equal(family, s!.Family);
        Assert.InRange(s.Eval(2), f(2) - 0.15, f(2) + 0.15);
    }

    [Fact]
    public void A_loop_is_not_a_function()
    {
        var pts = Enumerable.Range(0, 40).Select(i => O + new Vector2(MathF.Cos(i * 0.2f), MathF.Sin(i * 0.2f)) * 60).ToList();
        Assert.Null(Curves.Fit(pts, O, U));
    }

    [Theory]
    [InlineData(CurveFamily.Line)]
    [InlineData(CurveFamily.Cubic)]
    [InlineData(CurveFamily.Exponential)]
    [InlineData(CurveFamily.Sine)]
    public void Grade_handle_passes_through_the_pen_and_keeps_the_start(CurveFamily family)
    {
        double[] c = family switch
        {
            CurveFamily.Exponential => [0, 1, 0.3, 0],
            CurveFamily.Sine => [0, 1, 0, 1],
            _ => [0.5, 1, 0.2, 0.05],
        };
        var s = new CurveSpec(family, c, 0, 4, O, U);
        double start = s.Eval(0);
        var g = Curves.SetGrade(s, s.Eval(Curves.GradeX(s)) + 0.7)!;
        Assert.Equal(s.Eval(Curves.GradeX(s)) + 0.7, g.Eval(Curves.GradeX(g)), 3);
        if (family != CurveFamily.Sine) Assert.Equal(start, g.Eval(0), 3);
    }

    [Fact]
    public void Area_under_a_line_and_tangent_slope()
    {
        var s = new CurveSpec(CurveFamily.Line, [1, 1, 0, 0], 0, 4, O, U);
        var (region, area) = Curves.AreaUnder(s, 0, 2);
        Assert.Equal(4, area, 3);
        Assert.Equal(ShapeKind.Polygon, region.Kind);
        var t = Curves.Tangent(s, 1);
        var d = t.Vertices[1] - t.Vertices[0];
        Assert.Equal(-1, d.Y / d.X, 3);
    }

    [Fact]
    public void Curve_survives_save_and_move()
    {
        var o = Curves.New(new CurveSpec(CurveFamily.Quadratic, [0, 0, 0.5, 0], -2, 2, O, U));
        var back = SmartCodec.Decode(SmartCodec.Encode(o))!;
        Assert.Equal(o.Curve, back.Curve);
        Assert.Equal(ShapeKind.Curve, back.Geometry.Kind);
        var moved = back.Transformed(Matrix3x2.CreateTranslation(30, -10));
        Assert.Equal(O.X + 30, moved.Curve!.Origin.X, 2);
        Assert.Equal(O.Y - 10, moved.Curve.Origin.Y, 2);
        Assert.Equal("y = 0.5x²", Curves.Equation(o.Curve!));
    }

    [Fact]
    public void Refit_changes_family_over_the_same_span()
    {
        var s = new CurveSpec(CurveFamily.Quadratic, [0, 0, 0.3, 0], -3, 3, O, U);
        var line = Curves.Refit(s, CurveFamily.Line);
        Assert.Equal(CurveFamily.Line, line.Family);
        Assert.Equal(-3, line.X0, 6);
        Assert.Equal(3, line.X1, 6);
    }
}
