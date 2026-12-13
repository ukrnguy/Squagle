using System.Numerics;
using Squagle.Objects;
using Squagle.Precision;

namespace Squagle.Ink;

/// <summary>
/// The performance budget's test page (v0.14): 300 shapes, 10 graphs, 5 pictures and 2,000 handwriting strokes
/// spread over a few sheets. CI times building, saving and reading it back; the test panel adds it to a page so
/// panning (60 fps) and selecting a shape (Inspector in under 50 ms) can be checked on the device.
/// </summary>
public static class HeavyPage
{
    public const int Shapes = 300, Graphs = 10, Pictures = 5, Strokes = 2000;

    /// <param name="pictureAsset">Asset id of a stored picture, or null to leave pictures out (Core tests).</param>
    public static List<Stroke> Build(int seed = 1, string? pictureAsset = null, float width = 780, float height = 2900)
    {
        var rng = new Random(seed);
        var list = new List<Stroke>(Shapes + Graphs + Pictures + Strokes);
        float R(float max) => (float)rng.NextDouble() * max;
        var kinds = new[] { ShapeKind.Line, ShapeKind.Rectangle, ShapeKind.Circle, ShapeKind.Ellipse, ShapeKind.Triangle, ShapeKind.Arrow };
        for (int i = 0; i < Shapes; i++)
        {
            var at = new Vector2(30 + R(width - 60), 30 + R(height - 60));
            var kind = Registry.All.FirstOrDefault(k => k.Shape == kinds[i % kinds.Length]) ?? Registry.All.First(k => k.Shape == ShapeKind.Line);
            if (ShapeMenu.Geometry(kind, at, 20 + R(50)) is not { } fit) { i--; continue; }
            list.Add(Stroke.ForSmart(SmartObject.For(fit), 0xFFE8E6E1, 2f));
        }
        for (int i = 0; i < Graphs; i++)
            list.Add(Stroke.CreateBlock(new PlotContent("y = sin(x)", 300, 180), new Vector2(40 + R(width - 380), 40 + R(height - 220)), 0xFFE8E6E1));
        if (pictureAsset is not null)
            for (int i = 0; i < Pictures; i++)
                list.Add(Stroke.CreateBlock(new ImageContent(pictureAsset, 64, 64, 160, 160), new Vector2(40 + R(width - 200), 40 + R(height - 200)), 0xFFFFFFFF));
        for (int n = 0; n < Strokes; n++)
        {
            var s = new Stroke(0xFFE8E6E1, 2f, false);
            float x = 20 + R(width - 40), y = 20 + R(height - 40), angle = R(MathF.PI * 2);
            for (int i = 0; i < 40; i++)
            {
                angle += (float)(rng.NextDouble() - 0.5) * 0.8f;
                x += MathF.Cos(angle) * 3;
                y += MathF.Sin(angle) * 3;
                s.Add(new InkPoint(x, y, 0.3f + 0.4f * (float)rng.NextDouble()));
            }
            list.Add(s);
        }
        return list;
    }
}
