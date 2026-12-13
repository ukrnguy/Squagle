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
