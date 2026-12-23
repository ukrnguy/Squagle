using System.Numerics;
using Squagle.Calc;
using Squagle.Ink;
using Xunit;

namespace Squagle.Tests;

public sealed class Graph3DTests
{
    private static void Near(Vector2 want, Vector2 got) => Assert.True(Vector2.Distance(want, got) < 1e-4f, $"{want} but got {got}");

    [Fact]
    public void Projects_a_unit_cube_at_known_angles()
    {
        // From the front, 30 degrees up: x runs right, height shrinks by cos 30, the far side rises by sin 30.
        var front = new View3D(0, 30, 1);
        Near(new(1, 0), front.Project(Vector3.UnitX));
        Near(new(0, -0.5f), front.Project(Vector3.UnitY));
        Near(new(0, -MathF.Sqrt(3) / 2), front.Project(Vector3.UnitZ));
        Near(new(1, -0.5f - MathF.Sqrt(3) / 2), front.Project(Vector3.One));

        // From the side at x = +1: y runs right, and x comes towards the viewer.
        var side = new View3D(90, 30, 2);
        Near(new(0, 1), side.Project(Vector3.UnitX));
        Near(new(2, 0), side.Project(Vector3.UnitY));

        // A quarter of a quarter turn: both floor edges run equally far sideways.
        var corner = new View3D(45, 30, 1);
        Assert.Equal(corner.Project(Vector3.UnitX).X, corner.Project(Vector3.UnitY).X, 4);
    }

    [Fact]
    public void Tilt_zoom_and_turn_stay_in_range()
    {
        var v = new View3D(-30, 200, 50);
        Assert.Equal((330, 85, 3), (v.Turn, v.Tilt, v.Zoom));
        Assert.Equal((5, 0.5f), (new View3D(0, -10, 0).Tilt, new View3D(0, -10, 0).Zoom));
        Assert.Equal(new View3D(0, 30, 1), new View3D(float.NaN, float.NaN, float.NaN));
        Assert.Equal(View3D.Default, View3D.Default.Turned(360, 0));
        foreach (var side in Enum.GetValues<ViewSide>()) Assert.True(View3D.Default.From(side).IsFrom(side));
    }

    [Fact]
    public void Dragging_right_moves_the_near_side_right_and_down_looks_from_above()
    {
        var near = new Vector3(0, -1, 0);
        var v = new View3D(0, 30, 1);
        Assert.True(v.Turned(10, 0).Project(near).X > v.Project(near).X);
        Assert.Equal(40, v.Turned(0, 10).Tilt);
    }

    [Theory]
    [InlineData(0, 30)]
    [InlineData(35, 30)]
    [InlineData(200, 5)]
    [InlineData(300, 85)]
    public void Far_patches_come_first(float turn, float tilt)
    {
        var view = new View3D(turn, tilt, 1);
        var patches = SurfaceSpec.Parse("z = 0 x").Surface!.Patches(view, Surface.Coarse);
        Assert.Equal(400, patches.Count);
        float last = float.MaxValue;
        foreach (var p in patches)
        {
            float depth = view.Depth((p.A + p.C) / 2);
            Assert.True(depth <= last + 1e-4f);
            last = depth;
        }
        Assert.Equal([2, 0, 1], new View3D(0, 30, 1).BackToFront([new(0, 0, 0), new(0, -1, 0), new(0, 1, 0)]));
    }

    [Fact]
    public void Undefined_points_leave_a_hole()
    {
        // sqrt(4 - x^2 - y^2) has a value only inside a circle of radius 2.
        var cap = SurfaceSpec.Parse("z = sqrt(4 - x^2 - y^2)").Surface!;
        var patches = cap.Patches(View3D.Default);
        Assert.InRange(patches.Count, 400, 1599);
        Assert.All(patches, p => Assert.True(float.IsFinite(p.A.Z + p.B.Z + p.C.Z + p.D.Z)));
        Assert.All(patches, p => Assert.True(new Vector2(p.A.X, p.A.Y).Length() * 3 < 2.01f));
        Assert.Empty(SurfaceSpec.Parse("z = sqrt(-1 - x^2 - y^2)").Surface!.Patches(View3D.Default));
    }

    [Fact]
    public void Spikes_are_cut_but_a_smooth_surface_is_whole()
    {
        Assert.Equal((-9, 9), SurfaceSpec.Parse("z = x^2 - y^2").Surface!.Z);
        Assert.Equal(1600, SurfaceSpec.Parse("z = x^2 - y^2").Surface!.Patches(View3D.Default).Count);

        var spike = SurfaceSpec.Parse("z = 1/(x^2 + y^2 + 1e-9)").Surface!;
        Assert.True(spike.Z.Max < 100);
        var patches = spike.Patches(View3D.Default);
        Assert.All(patches, p => Assert.InRange(p.A.Z, -Surface.Half - 1e-4f, Surface.Half + 1e-4f));

        Assert.Equal((-1, 1), SurfaceSpec.Parse("z = 0 x").Surface!.Z);
        var set = SurfaceSpec.Parse("z = x + y\nz = 0 .. 2").Surface!;
        Assert.Equal((0, 2), set.Z);
        Assert.True(set.Patches(View3D.Default).Count < 1600);
    }

    [Fact]
    public void Reads_ranges_names_and_notes()
    {
        var s = SurfaceSpec.Parse("# a saddle\nk = 2\nz = k xy + x^2y\nx = -pi to pi\ny = 0 .. 4");
        Assert.Empty(s.Errors);
        Assert.Equal((-Math.PI, Math.PI), s.X);
        Assert.Equal((0, 4), s.Y);
        Assert.Equal(2 * 3 * 4 + 9 * 4, s.F!(3, 4), 9);
        Assert.Equal(5, SurfaceSpec.Parse("f(x, y) = hypot(x, y)").F!(3, 4), 9);
        Assert.Equal(Math.Atan2(1, 2), SurfaceSpec.Parse("z = atan2(y, x)").F!(2, 1), 9);
        Assert.Equal(7, SurfaceSpec.Parse("x + y").F!(3, 4), 9);

        Assert.Single(SurfaceSpec.Parse("z = x\nz = y").Errors);
        Assert.Contains("q isn't defined", SurfaceSpec.Parse("z = q x y").Errors[0]);
        Assert.Contains("low to high", SurfaceSpec.Parse("z = x y\nx = 3 .. 1").Errors[0]);
        Assert.Null(SurfaceSpec.Parse("").Surface);
        Assert.Single(SurfaceSpec.Parse("k = 2").Errors);
    }

    [Theory]
    [InlineData(@"z = x^{2} - y^{2}", 3, 2, 5)]
    [InlineData(@"z=xy", 3, 2, 6)]
    [InlineData(@"z=2xy^{2}", 3, 2, 24)]
    [InlineData(@"z=\sin x\cos y", 0, 1, 0)]
    [InlineData(@"\frac{x}{y}=z", 6, 2, 3)]
    [InlineData(@"f(x,y)=x-y", 6, 2, 4)]
    public void A_formula_for_z_with_x_and_y_stays_a_surface(string latex, double x, double y, double z)
    {
        var source = LatexToCalc.PlotSource(latex)!;
        Assert.True(LatexToCalc.IsSurface(source));
        var spec = SurfaceSpec.Parse(source);
        Assert.Empty(spec.Errors);
        Assert.Equal(z, spec.F!(x, y), 9);
    }

    [Theory]
    [InlineData("y=x^{2}", "y = x^(2)")]
    [InlineData("z=x^{2}", "y = x^(2)")]
    [InlineData("x^{2}=z", "y = z")]
    [InlineData("f(x)=2x", "f(x) = 2x")]
    [InlineData("3x+1", "y = 3x+1")]
    [InlineData("2x=y", "y = 2x")]
    public void Curves_plot_as_before(string latex, string source)
    {
        Assert.Equal(source, LatexToCalc.PlotSource(latex));
        Assert.False(LatexToCalc.IsSurface(source));
    }

    [Fact]
    public void Survives_the_notebook_file()
    {
        var c = Graph3DContent.Of("z = x y", new View3D(120, 40, 1.5f));
        var bytes = BlockCodec.Encode(c);
        Assert.Equal(10, bytes[1]);
        Assert.Equal(c, BlockCodec.Decode(bytes));
        Assert.Throws<InvalidDataException>(() => BlockCodec.Decode(bytes[..^3]));
    }

    [Fact]
    public void A_dragged_number_changes_the_surface()
    {
        var sheet = new LiveSheet([
            new LiveBlock(1, LiveKind.Calc, "a = 2\nx = 7\nb = 1"),
            new LiveBlock(2, LiveKind.Graph3D, "z = a x y"),
            new LiveBlock(3, LiveKind.Graph3D, "a = 5\nz = a x y"),
        ]);
        Assert.Equal(12, sheet.SurfaceOf(2).F!(2, 3));
        Assert.Equal([2], sheet.Dependents(1, 0));
        // The graph's own x is not the page's.
        Assert.Empty(sheet.Dependents(1, 1));
        var change = sheet.WithNumber(1, 0, "4");
        Assert.Equal(24, change.Results[2].Surface!.F!(2, 3));
        Assert.Equal(12, sheet.SurfaceOf(2).F!(2, 3));
        Assert.Empty(sheet.Tokens(2));
    }

    [Fact]
    public void Every_part_can_be_pressed_and_the_graph_fits_its_picture()
    {
        foreach (var side in Enum.GetValues<ViewSide>())
        {
            var face = Graph3DLayout.CubeFace(side);
            var part = Graph3DLayout.PartAt((face[0] + face[2]) / 2);
            Assert.Equal(side.ToString(), part.ToString());
            Assert.True(Graph3DLayout.After(View3D.Default, part).IsFrom(side));
        }
        Assert.Equal(Graph3DPart.Larger, Graph3DLayout.PartAt(Graph3DLayout.Larger.Center));
        Assert.Equal(Graph3DPart.Smaller, Graph3DLayout.PartAt(Graph3DLayout.Smaller.Center));
        Assert.Equal(Graph3DPart.Turn, Graph3DLayout.PartAt(Graph3DLayout.Centre));
        Assert.Equal(Graph3DPart.None, Graph3DLayout.PartAt(new(-5, 5)));

        var spec = SurfaceSpec.Parse("z = x y");
        for (int turn = 0; turn < 360; turn += 15)
            for (int tilt = 5; tilt <= 85; tilt += 10)
            {
                var view = new View3D(turn, tilt, 1);
                foreach (var (a, b) in Graph3DLayout.Box(view))
                    foreach (var p in new[] { a, b })
                    {
                        Assert.InRange(p.X, 0, Graph3DLayout.Width);
                        Assert.InRange(p.Y, 0, Graph3DLayout.PictureHeight);
                    }
                Assert.Equal(["x", "y", "z"], Graph3DLayout.Axes(view, spec, (-1, 1)).Select(a => a.Name));
            }
    }
}
