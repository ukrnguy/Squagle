using System.Numerics;
using Squagle.Objects;
using Squagle.Pages;
using Squagle.Precision;
using Xunit;

namespace Squagle.Tests;

public class GraphTests
{
    [Fact]
    public void Four_quadrant_graph_has_four_arms_two_heads_and_round_trips()
    {
        var g = Graphs.New(GraphAxes.FourQuadrants, new Vector2(100, 100), 80);
        Assert.Equal(5, g.Geometry.Vertices.Count);
        var d = Graphs.Build(g.Geometry, g.Graph!, 2);
        Assert.Equal(4, d.Axes.Count);
        Assert.Equal(2, d.Heads.Count);
        Assert.Contains(d.Labels, l => l.Text == "x");
        Assert.NotEmpty(d.Ticks);
        Assert.Empty(d.Grid);

        var back = SmartCodec.Decode(SmartCodec.Encode(g with { Graph = g.Graph! with { Grid = true } }))!;
        Assert.Equal(Graphs.Kind2D, back.Kind);
        Assert.True(back.Graph!.Grid);
        Assert.Equal(GraphAxes.FourQuadrants, back.Graph.Axes);
        Assert.NotEmpty(Graphs.Build(back.Geometry, back.Graph, 2).Grid);
    }

    [Fact]
    public void Dragging_a_tip_keeps_direction_and_width_constant_ticks_respace()
    {
        var g = Graphs.New(GraphAxes.FirstQuadrant, Vector2.Zero, 40);
        var moved = Graphs.MoveHandle(g.Geometry, 1, new Vector2(200, 37));
        Assert.Equal(new Vector2(200, 0), moved.Vertices[1]);
        var shorter = Graphs.MoveHandle(g.Geometry, 1, new Vector2(-50, 0));
        Assert.Equal(GraphSpec.MinArm, shorter.Vertices[1].X, 3);
        var whole = Graphs.MoveHandle(g.Geometry, 0, new Vector2(10, 10));
        Assert.Equal(new Vector2(50, 10), whole.Vertices[1]);
        Assert.True(Graphs.Build(moved, g.Graph!, 2).Ticks.Count > Graphs.Build(g.Geometry, g.Graph!, 2).Ticks.Count);
        // Editing keeps it a graph.
        Assert.Equal(Graphs.KindFirst, g.WithGeometry(moved).Kind);
    }

    [Fact]
    public void Three_axis_graph_and_tick_cycle()
    {
        var g = Graphs.New(GraphAxes.ThreeAxis, Vector2.Zero, 60);
        Assert.Equal(4, g.Geometry.Vertices.Count);
        Assert.Equal(3, Graphs.Build(g.Geometry, g.Graph!, 2).Heads.Count);
        float t = PageGeometry.GridSpacing;
        Assert.Equal(2 * t, Graphs.NextTick(t), 3);
        Assert.Equal(t, Graphs.NextTick(4 * t), 3);
        Assert.NotNull(Registry.Find(Graphs.Kind3D));
        Assert.NotEmpty(IconPaths.For(Registry.Find(Graphs.Kind2D)!));
    }
}

public class RoughAxesTests
{
    private static Squagle.Precision.ShapeFit L(float x0, float y0, float x1, float y1) =>
        new(Squagle.Precision.ShapeKind.Line, [new System.Numerics.Vector2(x0, y0), new System.Numerics.Vector2(x1, y1)]);

    [Fact]
    public void A_cross_becomes_four_quadrants_with_drawn_arm_lengths()
    {
        var r = Squagle.Objects.Graphs.FromRoughAxes(L(0, 100, 200, 104), L(98, 0, 102, 220));
        Assert.NotNull(r);
        Assert.Equal(Squagle.Objects.GraphAxes.FourQuadrants, r!.Value.Axes);
        var v = r.Value.Fit.Vertices;
        Assert.Equal(5, v.Count);
        Assert.Equal(100, v[0].X, 1);
        Assert.Equal(102, v[0].Y, 1);
        Assert.True(v[4].Y > v[2].Y);
    }

    [Fact]
    public void An_L_becomes_the_first_quadrant()
    {
        var r = Squagle.Objects.Graphs.FromRoughAxes(L(10, 0, 10, 200), L(8, 198, 250, 202));
        Assert.Equal(Squagle.Objects.GraphAxes.FirstQuadrant, r!.Value.Axes);
        Assert.Equal(3, r.Value.Fit.Vertices.Count);
    }

    [Fact]
    public void Parallel_slanted_or_apart_lines_are_not_axes()
    {
        Assert.Null(Squagle.Objects.Graphs.FromRoughAxes(L(0, 0, 200, 0), L(0, 50, 200, 50)));
        Assert.Null(Squagle.Objects.Graphs.FromRoughAxes(L(0, 0, 200, 100), L(100, 0, 100, 200)));
        Assert.Null(Squagle.Objects.Graphs.FromRoughAxes(L(0, 100, 200, 100), L(500, 0, 500, 200)));
        // A T (vertical hangs from the top line's middle) is neither.
        Assert.Null(Squagle.Objects.Graphs.FromRoughAxes(L(0, 0, 200, 0), L(100, 0, 100, 200)));
    }
}
