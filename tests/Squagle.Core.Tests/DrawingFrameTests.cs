using System.Numerics;
using Squagle.Pages;
using Xunit;

namespace Squagle.Tests;

public class DrawingFrameTests
{
    [Fact]
    public void Frame_has_margins_zones_and_marks()
    {
        float mm = PageGeometry.DipsPerMm;
        var sheet = new RectF(0, 0, 210 * mm, 297 * mm);
        var f = DrawingFrame.For(sheet);
        Assert.Equal(20 * mm, f.Border.X, 2);
        Assert.Equal(10 * mm, f.Border.Y, 2);
        Assert.Equal(7, f.ColumnLines.Count);
        Assert.Equal(5, f.RowLines.Count);
        Assert.Equal(2 * 8 + 2 * 6, f.Labels.Count);
        Assert.Equal(4, f.CentringMarks.Count);
        Assert.Equal("A1", f.ZoneAt(new Vector2(f.Border.X + 1, f.Border.Y + 1)));
        Assert.Equal("F8", f.ZoneAt(new Vector2(f.Border.Right - 1, f.Border.Bottom - 1)));
        Assert.Null(f.ZoneAt(new Vector2(1, 1)));
    }
}
