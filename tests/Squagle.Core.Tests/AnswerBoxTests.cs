using System.Numerics;
using Squagle.Ink;
using Squagle.Study;
using Xunit;

namespace Squagle.Tests;

public class AnswerBoxTests
{
    private static Stroke Ink(float x, float y, float w = 30)
    {
        var s = new Stroke(0xFFEDEBE6, 2.4f, false);
        for (int i = 0; i <= 10; i++) s.Add(new InkPoint(x + w * i / 10, y + (i % 2) * 3, 0.5f));
        return s;
    }

    private static Stroke Box(float x, float y, float w, float h)
    {
        var s = new Stroke(0xFFEDEBE6, 2.4f, false);
        Vector2[] c = [new(x, y), new(x + w, y), new(x + w, y + h), new(x, y + h), new(x, y + 1)];
        for (int i = 0; i < 4; i++)
            for (int k = 0; k <= 10; k++) { var p = Vector2.Lerp(c[i], c[i + 1], k / 10f); s.Add(new InkPoint(p.X, p.Y, 0.5f)); }
        return s;
    }

    [Fact]
    public void Only_boxes_the_size_of_an_answer_with_something_inside_count()
    {
        Assert.Empty(AnswerBoxes.Find([Box(100, 200, 120, 50)])); // empty
        Assert.Empty(AnswerBoxes.Find([Box(50, 50, 700, 700), Ink(100, 100)])); // a frame round the page
        var circle = new Stroke(0xFFFFFFFF, 2, false);
        for (int i = 0; i <= 40; i++) circle.Add(new InkPoint(200 + 50 * MathF.Cos(i * MathF.Tau / 40), 200 + 50 * MathF.Sin(i * MathF.Tau / 40), 0.5f));
        Assert.Empty(AnswerBoxes.Find([circle, Ink(190, 200, 10)]));
        Assert.Single(AnswerBoxes.Find([Box(100, 200, 120, 50), Ink(110, 215)]));
        var formula = Stroke.CreateBlock(new MathContent(@"\boxed{M = 12}", 22, 100, 30), new Vector2(10, 10), 0xFFFFFFFF);
        Assert.Single(AnswerBoxes.Find([formula]));
    }
}
