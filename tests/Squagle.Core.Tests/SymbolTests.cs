using System.Numerics;
using Squagle.Diagrams;
using Squagle.Ink;
using Squagle.Precision;
using Xunit;

namespace Squagle.Core.Tests;

public class SymbolTests
{
    [Fact]
    public void Every_symbol_has_ports_inside_its_frame_and_a_unique_id()
    {
        Assert.Equal(Symbols.All.Count, Symbols.All.Select(s => s.Id).Distinct().Count());
        foreach (var s in Symbols.All)
        {
            Assert.NotEmpty(s.Ports);
            Assert.NotEmpty(s.Prims);
            Assert.All(s.Ports, p => Assert.True(p.X >= 0 && p.Y >= 0 && p.X <= s.Width && p.Y <= s.Height, $"{s.Id} port {p}"));
        }
    }

    [Fact]
    public void Ports_follow_the_block_when_it_moves_scales_and_turns()
    {
        var r = Symbols.Find("resistor")!;
        var frame = Matrix3x2.CreateRotation(MathF.PI / 2) * Matrix3x2.CreateTranslation(100, 50);
        var ports = Symbols.Ports(r, 180, 48, frame).ToList(); // twice as big, turned 90°
        Assert.Equal(new Vector2(100 - 24, 50), ports[0], new Approx());
        Assert.Equal(new Vector2(100 - 24, 50 + 180), ports[1], new Approx());
    }

    [Fact]
    public void Line_ends_snap_to_ports_before_anything_else()
    {
        var line = new ShapeFit(ShapeKind.Line, [new Vector2(0, 0), new Vector2(97, 4)]);
        var (fit, hints) = ShapeBinder.Bind(line, [], 12, null, [new Vector2(100, 0)]);
        Assert.Equal(new Vector2(100, 0), fit.Vertices[1], new Approx());
        Assert.Contains(hints, h => h.Kind == BindKind.Port);
    }

    [Fact]
    public void Symbol_blocks_round_trip()
    {
        var c = new SymbolContent("spring", 90, 24);
        Assert.Equal(c, BlockCodec.Decode(BlockCodec.Encode(c)));
    }

    private sealed class Approx : IEqualityComparer<Vector2>
    {
        public bool Equals(Vector2 a, Vector2 b) => Vector2.Distance(a, b) < 0.01f;
        public int GetHashCode(Vector2 v) => 0;
    }
}
