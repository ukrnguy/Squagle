using System.Numerics;
using Squagle.Calc;
using Squagle.Ink;
using Xunit;

namespace Squagle.Tests;

public sealed class Scene3DTests
{
    private static Scene3D Read(string source, string? page = null)
    {
        var calc = new Calculator();
        if (page is not null) Calculator.Run(page, calc);
        return Scene3D.Parse(source, calc);
    }

    private static Scene3D Good(string source, string? page = null)
    {
        var s = Read(source, page);
        Assert.Empty(s.Errors);
        return s;
    }

    private static void Near(double x, double y, double z, Vec3 got) =>
        Assert.True((got - new Vec3(x, y, z)).Length <= 1e-9 * Math.Max(1, got.Length), $"({x}, {y}, {z}) but got {got}");

    // ------------------------------------------------------------------ vectors

    [Theory]
    [InlineData("F = 3i + 4j + 5k", 3, 4, 5)]
    [InlineData("F = (3, 4, 5)", 3, 4, 5)]
    [InlineData("(3, 4, 5)", 3, 4, 5)]
    [InlineData("F = 3i - 4j", 3, -4, 0)]
    [InlineData("F = -i + 2.5 k", -1, 0, 2.5)]
    [InlineData("F = 2*(i + j) - k/2", 2, 2, -0.5)]
    [InlineData("F = 3i + 4j + 5k kN", 3000, 4000, 5000)]
    [InlineData("F = (3, 4, 5) kN", 3000, 4000, 5000)]
    [InlineData("F = (3 kN, 0, 500 N)", 3000, 0, 500)]
    [InlineData("F = 3 kN i + 500 N k", 3000, 0, 500)]
    [InlineData("F = 10 kN (0.6i + 0.8j)", 6000, 8000, 0)]
    public void Reads_vectors(string line, double x, double y, double z) => Near(x, y, z, Assert.Single(Good(line).Vectors).V);

    [Fact]
    public void Reads_names_from_the_page_and_its_own()
    {
        var s = Good("b = 2 m\nr = (a, b, 0)\nF = P k at r\nG = 2F + 1000 N i", "a = 3 m\nP = -6 kN\nk = 200 N/m\nr = 7");
        Near(3, 2, 0, s.Vectors[0].V);
        Near(0, 0, -6000, s.Vectors[1].V);
        Near(3, 2, 0, s.Vectors[1].At);
        Near(1000, 0, -12000, s.Vectors[2].V);
        Assert.Equal([VectorRole.Position, VectorRole.Given, VectorRole.Given], s.Vectors.Select(v => v.Role));
    }

    [Fact]
    public void Reads_where_a_vector_starts()
    {
        Near(0, 0, 2, Good("F = 3i + 4j + 5k kN at (0, 0, 2)").Vectors[0].At);
        Near(0.5, 0, 2, Good("F = (1, 2, 3) kN at (0.5, 0, 2) m").Vectors[0].At);
    }

    [Fact]
    public void Size_and_angles()
    {
        var v = Good("F = 3i + 4j + 5k").Vectors[0];
        Assert.Equal(Math.Sqrt(50), v.Size, 12);
        var a = v.Angles!.Value;
        Assert.Equal(64.8959, a.X, 4);
        Assert.Equal(55.5501, a.Y, 4);
        Assert.Equal(45, a.Z, 9);
        double Cos2(double d) => Math.Pow(Math.Cos(d * Math.PI / 180), 2);
        Assert.Equal(1, Cos2(a.X) + Cos2(a.Y) + Cos2(a.Z), 12);
        Assert.Equal((90, 90, 180), Good("(0, 0, -2)").Vectors[0].Angles);
        Assert.Null(Good("(0, 0, 0)").Vectors[0].Angles);
    }

    [Theory]
    [InlineData("M = r x F")]
    [InlineData("M = r × F")]
    [InlineData("M = r cross F")]
    [InlineData("M = r×F")]
    [InlineData("M = (2, 1, 0) m x F")]
    public void Cross_products(string line)
    {
        var s = Good("r = (2, 1, 0) m\nF = 3i + 4j + 5k kN at r\n" + line);
        var m = s.Vectors[2];
        Near(5000, -10000, 5000, m.V);
        Assert.Equal(VectorRole.Cross, m.Role);
        Assert.Equal(0, m.V.X * 3 + m.V.Y * 4 + m.V.Z * 5, 6);
        Assert.Equal("12.2 kN·m", Scene3DLayout.Show(new Quantity(m.Size, m.Dim)));
    }

    [Fact]
    public void Cross_product_order_and_parallel_vectors()
    {
        Near(0, 0, 1, Good("i x j").Vectors[0].V);
        Near(0, 0, -1, Good("j x i").Vectors[0].V);
        Near(0, 0, 0, Good("A = (1, 2, 3)\nB = 2A\nA x B").Vectors[2].V);
        Near(-1, 0, 0, Good("i x j x j").Vectors[0].V); // left to right
        Near(4, 0, 0, Good("F = 2i\n2 x F", "x = 1").Vectors[1].V); // x is a number here
    }

    [Fact]
    public void A_sum_adds_the_forces_and_not_the_arms_or_moments()
    {
        var s = Good("r = (2, 1, 0) m\nF1 = 3i + 4j + 5k kN at r\nF2 = (2, -3, 1) kN at r\nM = r x F1\nR = sum");
        var sum = s.Vectors[^1];
        Assert.Equal((VectorRole.Sum, "R"), (sum.Role, sum.Name));
        Near(5000, 1000, 6000, sum.V);
        Near(2, 1, 0, sum.At);
        Near(5, 1, 6, Good("r = (2, 1, 0)\nF1 = 3i + 4j + 5k\nF2 = (2, -3, 1)\nM = r x F1\nsum").Vectors[^1].V);
        Near(0, 0, 0, Good("0.1i + 0.2i\n-0.3 i\nsum").Vectors[^1].V);
        Near(1, 1, 0, Good("sum\n(1, 0, 0)\n(0, 1, 0)").Vectors[^1].V); // wherever it stands
    }

    // ------------------------------------------------------------------ solids

    [Theory]
    [InlineData("box 2 1 1", 2, 10, 1, 0.5, 0.5)]
    [InlineData("box 2 x 1 x 1", 2, 10, 1, 0.5, 0.5)]
    [InlineData("box 2 1 1 at (1, 0, 3)", 2, 10, 2, 0.5, 3.5)]
    [InlineData("cylinder r=1 h=3", 3 * Math.PI, 8 * Math.PI, 0, 0, 1.5)]
    [InlineData("cylinder d=2 h=3", 3 * Math.PI, 8 * Math.PI, 0, 0, 1.5)]
    [InlineData("cylinder 1 3", 3 * Math.PI, 8 * Math.PI, 0, 0, 1.5)]
    [InlineData("cone r=3 h=4", 12 * Math.PI, 24 * Math.PI, 0, 0, 1)]
    [InlineData("sphere r=3", 36 * Math.PI, 36 * Math.PI, 0, 0, 0)]
    [InlineData("Sphere R = 3 at (0, 0, 3)", 36 * Math.PI, 36 * Math.PI, 0, 0, 3)]
    [InlineData("tube R=2 r=1 h=2", 6 * Math.PI, 18 * Math.PI, 0, 0, 1)]
    public void Volume_surface_and_centroid(string line, double volume, double area, double x, double y, double z)
    {
        var s = Assert.Single(Good(line).Solids);
        Assert.Equal(volume, s.Volume, 9);
        Assert.Equal(area, s.Area, 9);
        Near(x, y, z, s.Centroid);
    }

    [Fact]
    public void Solids_with_units_and_names()
    {
        Assert.Equal(2, Good("box 2 1 1 m").Solids[0].Volume, 9);
        Assert.Equal(2, Good("box 2 mm 1 mm 1 mm").Solids[0].Volume * 1e9, 9);
        var s = Good("A = tube R=a r=a/2 h=2a", "a = 20 mm").Solids[0];
        Assert.Equal(("A", 0.02, 0.01, 0.04), (s.Name, s.A, s.B, s.H));
        Assert.Equal("(10, 5, 5) mm", Scene3DLayout.Show(Good("box 20 10 10 mm").Solids[0].Centroid, Scene3D.Meter));
    }

    // ------------------------------------------------------------------ mistakes

    [Theory]
    [InlineData("F = 3i + 4", "write it like 3i + 4j + 5k")]
    [InlineData("F = i j", "write it like 3i + 4j + 5k")]
    [InlineData("F = i^2", "write it like 3i + 4j + 5k")]
    [InlineData("F = (3, 4)", "a vector needs three numbers, like (3, 4, 5)")]
    [InlineData("F = (3, , 5)", "a vector needs three numbers, like (3, 4, 5)")]
    [InlineData("F = (3 m, 4 N, 5)", "the three numbers need the same units")]
    [InlineData("F = (q, 0, 0)", "q isn't defined")]
    [InlineData("F = 3i at", "write where, like at (0, 0, 2)")]
    [InlineData("F = 3i at 5", "write where, like at (0, 0, 2)")]
    [InlineData("F = 3i at (0, 0, 2) kN", "a place needs lengths, like (0, 0, 2) m")]
    [InlineData("k = 3i", "k is a direction here; pick another name")]
    [InlineData("sum", "there is nothing to add yet")]
    [InlineData("(1, 0, 0) N\n(1, 0, 0) Pa\nsum", "the vectors need the same units")]
    [InlineData("box 2 1", "write it like box 2 1 1")]
    [InlineData("cylinder", "write it like cylinder r=1 h=3")]
    [InlineData("cylinder r=1 q=3", "write it like cylinder r=1 h=3")]
    [InlineData("sphere r=0", "the sizes need to be more than 0")]
    [InlineData("sphere r=2 kN", "the sizes need to be lengths")]
    [InlineData("tube R=1 r=2 h=1", "R is the outside, so it needs to be more than r")]
    [InlineData("hello", "write a vector, like 3i + 4j + 5k, or a solid, like box 2 1 1")]
    [InlineData("", "Write a vector, like F = 3i + 4j + 5k, or a solid, like box 2 1 1")]
    public void Mistakes_are_explained(string source, string message)
    {
        var error = Assert.Single(Read(source).Errors);
        Assert.EndsWith(message, error);
        Assert.DoesNotContain("wrong", error);
    }

    [Fact]
    public void Half_typed_text_never_throws()
    {
        const string full = "# a note\na = 2 m\nr = (a, 1 m, 0)\nF = 3i - 4.5j + 5k kN at r\nM = r x F\nsum\nbox 2 1 1 at (0, 0, 2)\nT = tube R=1 r=0.8 h=2";
        for (int n = 0; n <= full.Length; n++)
        {
            string text = full[..n];
            var s = Read(text);
            Assert.Equal(Scene3DLayout.HeightFor(text), Scene3DLayout.PictureHeight + Scene3DLayout.Row * Math.Max(1, Scene3DLayout.Table(s).Select(c => c.Row + 1).DefaultIfEmpty().Max()));
            Scene3DLayout.Picture(s, View3D.Default, Frame3D.Around(s), awake: true);
        }
        Assert.Empty(Read(full).Errors);
    }

    // ------------------------------------------------------------------ dragging a tip

    [Theory]
    [InlineData("F = 3i + 4j + 5k kN at (0, 0, 2)", 0, 3.5, "F = 3.5i + 4j + 5k kN at (0, 0, 2)")]
    [InlineData("F = 3i + 4j + 5k kN", 1, -1, "F = 3i - j + 5k kN")]
    [InlineData("F = 3i", 2, 2, "F = 3i + 2k")]
    [InlineData("  F = 3i # no", 0, 0, null)]
    [InlineData("F = 3i N", 0, 0, "F = 0i N")]
    [InlineData("F = (3, a, 5) kN", 2, 5.5, "F = (3, a, 5.5) kN")]
    [InlineData("(3, 4, 5)", 0, -2, "(-2, 4, 5)")]
    [InlineData("box 1 1 1\n  F = ( 3 ,4,5) at (1, 1, 1)", 1, 0.25, "box 1 1 1\n  F = ( 3 ,0.25,5) at (1, 1, 1)")]
    public void Writes_a_dragged_component_back(string source, int axis, double value, string? want)
    {
        var s = Read(source, "a = 1");
        if (want is null) { Assert.DoesNotContain(s.Vectors, v => v.HasTip); return; }
        Assert.Empty(s.Errors);
        string got = Scene3D.WithComponent(source, s.Vectors[0], axis, value);
        Assert.Equal(want, got);
        var v = Good(got, "a = 1").Vectors[0];
        Assert.Equal(value * v.Unit, v.V[axis], 9);
    }

    [Fact]
    public void Only_written_numbers_can_be_dragged()
    {
        Assert.Equal((true, false, true), Good("(3, a, 5)", "a = 1").Vectors[0].Slides);
        Assert.False(Good("a i + 3j", "a = 1").Vectors[0].HasTip);
        Assert.DoesNotContain(Good("r = i\nF = j\nM = r x F\nsum").Vectors.Skip(2), v => v.HasTip);
    }

    [Fact]
    public void A_tip_slides_along_one_axis_at_a_time()
    {
        var s = Good("F = 3i + 4j + 5k kN at (0, 0, 2)");
        var v = s.Vectors[0];
        var frame = Frame3D.Around(s);
        foreach (var view in new[] { View3D.Default, new View3D(200, 60, 2) })
        {
            Assert.Equal(v, Scene3DLayout.TipAt(s, view, frame, frame.At(view, frame.Tip(v)) + new Vector2(3, 0), 10));
            Assert.Null(Scene3DLayout.TipAt(s, view, frame, frame.At(view, v.At), 10));
            for (int axis = 0; axis < 3; axis++)
            {
                // Where the tip would be with 2 kN more is where the pen goes.
                var further = v with { V = v.V.With(axis, v.V[axis] + 2000) };
                var moved = frame.At(view, frame.Tip(further)) - frame.At(view, frame.Tip(v));
                Assert.Equal(axis, Scene3DLayout.AxisOf(v, view, moved));
                Assert.Equal(v.V[axis] / 1000 + 2, Scene3DLayout.Slid(v, axis, view, frame, moved), 6);
            }
        }
        // Seen from the top, z points at the reader and can't be followed.
        Assert.NotEqual(2, Scene3DLayout.AxisOf(v, View3D.Default.From(ViewSide.Top), new Vector2(0, -20)));
    }

    // ------------------------------------------------------------------ the picture

    private static readonly string[] Pictures =
    [
        "F = 3i + 4j + 5k kN at (0, 0, 2)", "r = (2, 1, 0) m\nF = 3i + 4j + 5k kN at r\nM = r x F\nsum", "(0, 0, 0)", "(-3, -4, -5)",
        "box 2 1 1", "cylinder r=1 h=3", "cone r=1 h=3", "cone r=5 h=1", "sphere r=1", "tube R=1 r=0.8 h=2", "tube R=2 r=1.9 h=0.1", "box 1 1 1 at (-4, 5, 6)", "",
    ];

    [Fact]
    public void Everything_stays_in_the_picture_from_every_side()
    {
        foreach (var source in Pictures)
        {
            var s = Read(source);
            var frame = Frame3D.Around(s);
            for (int turn = 0; turn < 360; turn += 15)
                foreach (float tilt in new[] { 5f, 30, 60, 85 })
                    foreach (var mark in Scene3DLayout.Picture(s, new View3D(turn, tilt, 1), frame, awake: true))
                    {
                        var points = mark switch { Line3D l => l.Points, Fill3D f => f.Points, Word3D w => [w.At], _ => [] };
                        foreach (var p in points)
                        {
                            Assert.InRange(p.X, 0, Scene3DLayout.Width);
                            Assert.InRange(p.Y, 0, Scene3DLayout.PictureHeight);
                        }
                    }
        }
    }

    [Fact]
    public void Hidden_edges()
    {
        int Hidden(string source, View3D view) => Scene3DLayout.Edges(Good(source).Solids[0], view).Count(e => e.Hidden);
        for (int turn = 5; turn < 360; turn += 40)
        {
            var view = new View3D(turn, 30, 1);
            // The three that meet in the corner furthest away.
            var box = Scene3DLayout.Edges(Good("box 1 1 1").Solids[0], view);
            Assert.Equal((12, 3), (box.Count, box.Count(e => e.Hidden)));
            var corners = Enumerable.Range(0, 4).Select(i => new Vec3(i & 1, i >> 1, 0));
            var far = corners.MaxBy(c => view.Depth(c.ToVector3()));
            Assert.All(box.Where(e => e.Hidden), e => Assert.Contains(far, e.Points));
            Assert.Equal(1, Hidden("cylinder r=1 h=1", view));
        }
        Assert.Equal(1, Hidden("cone r=1 h=3", View3D.Default));
        Assert.Equal(0, Hidden("cone r=3 h=1", new View3D(0, 60, 1))); // from above the whole side shows
        // Down through a wide low tube the far bottom edge shows, through a tall one it doesn't.
        var low = Scene3DLayout.Edges(Good("tube R=2 r=1.9 h=0.5").Solids[0], new View3D(0, 60, 1));
        Assert.Contains(low, e => !e.Hidden && e.Points.All(p => p.Z == 0 && Math.Abs(p.Length - 1.9) < 1e-9 && p.Y > -1.9));
        Assert.DoesNotContain(Scene3DLayout.Edges(Good("tube R=1 r=0.9 h=9").Solids[0], View3D.Default),
            e => !e.Hidden && e.Points.All(p => p.Z == 0 && Math.Abs(p.Length - 0.9) < 1e-9));
    }

    [Fact]
    public void The_square_corners_are_square()
    {
        var s = Good("r = (2, 1, 0) m\nF = 3i + 4j + 5k kN\nM = r x F");
        var marks = Scene3DLayout.Picture(s, View3D.Default, Frame3D.Around(s)).OfType<Line3D>().Where(l => l.Tone == Tone.Cross && l.Points.Length == 3);
        Assert.Equal(2, marks.Count());
        Assert.DoesNotContain(Scene3DLayout.Picture(Good("i x i"), View3D.Default, Frame3D.Around(Good("i x i"))).OfType<Line3D>(), l => l.Points.Any(p => !float.IsFinite(p.X)));
    }

    [Fact]
    public void The_table_lists_sizes_and_angles()
    {
        var cells = Scene3DLayout.Table(Good("F = 3i + 4j + 5k kN\nbox 2 1 1 m"));
        Assert.Equal(["F", "7.07 kN", "64.9°", "55.6°", "45.0°"], cells.Where(c => c.Row == 1).Select(c => c.Text));
        Assert.Equal(["box", "2 m³", "10 m²", "(1, 0.5, 0.5) m"], cells.Where(c => c.Row == 3).Select(c => c.Text));
        Assert.StartsWith("F, x 3, y 4, z 5, size 7.07 kN, 64.9° to x", Scene3DLayout.Say(Good("F = 3i + 4j + 5k kN")));
    }

    // ------------------------------------------------------------------ on the page

    [Fact]
    public void Survives_saving()
    {
        var c = Scene3DContent.Of("F = 3i\nbox 1 1 1", new View3D(120, 40, 1.5f));
        Assert.Equal(Scene3DLayout.PictureHeight + 4 * Scene3DLayout.Row, c.Height);
        Assert.Equal(c, BlockCodec.Decode(BlockCodec.Encode(c)));
        Assert.Equal(11, (int)c.Kind);
    }

    [Fact]
    public void Follows_the_page()
    {
        var sheet = new LiveSheet(
        [
            new LiveBlock(0, LiveKind.Calc, "P = 6 kN\na = 2 m\nb = 1"),
            new LiveBlock(1, LiveKind.Scene3D, "F = P i at (0, a, 0)"),
            new LiveBlock(2, LiveKind.Scene3D, "P = 3i\nG = 2P"),
            new LiveBlock(3, LiveKind.Scene3D, "cylinder r=a h=3 m"),
        ]);
        Assert.Equal([1], sheet.Dependents(0, 0));
        Assert.Equal([1, 3], sheet.Dependents(0, 1).Order());
        Assert.Empty(sheet.Dependents(0, 2));
        Assert.Empty(sheet.Tokens(1));
        Near(6000, 0, 0, sheet.SpaceOf(1).Vectors[0].V);
        Near(7000, 0, 0, sheet.WithNumber(0, 0, "7").Results[1].Space!.Vectors[0].V);
    }
}
