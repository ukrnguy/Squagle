using System.Numerics;
using Squagle.Ink;
using Squagle.Storage;

namespace Squagle.Tests;

public class PageTitleTests
{
    private static Stroke Ink(float x, float y, float w, float h)
    {
        var s = new Stroke(0xFFFFFFFF, 2, false);
        s.Add(new InkPoint(x, y, 0.5f));
        s.Add(new InkPoint(x + w, y + h, 0.5f));
        return s;
    }

    [Fact]
    public void First_line_is_the_top_band_left_to_right()
    {
        var a = Ink(100, 50, 20, 24);
        var b = Ink(10, 54, 20, 20);
        var below = Ink(10, 120, 20, 22);
        var (typed, ink) = PageTitles.FirstLine(new[] { below, a, b });
        Assert.Null(typed);
        Assert.Equal(new[] { b, a }, ink);
    }

    [Fact]
    public void A_text_box_at_the_top_gives_its_first_line()
    {
        var box = Stroke.CreateBlock(new TextContent("\n  Lab 3: RC circuits\nmore", 18, 300, 60), new Vector2(10, 10), 0xFFFFFFFF);
        var (typed, ink) = PageTitles.FirstLine(new[] { Ink(10, 200, 20, 20), box });
        Assert.Equal("Lab 3: RC circuits", typed);
        Assert.Empty(ink);
    }

    [Fact]
    public void Clean_rejects_noise_and_shortens_long_lines()
    {
        Assert.Null(PageTitles.Clean(" 1 . "));
        Assert.Equal("Free body diagrams", PageTitles.Clean("  Free  body diagrams. "));
        var t = PageTitles.Clean(string.Join(' ', Enumerable.Repeat("beam", 20)))!;
        Assert.True(t.Length <= PageTitles.MaxLength + 1);
        Assert.EndsWith("…", t);
        Assert.True(PageTitles.IsDefault("Untitled page"));
        Assert.False(PageTitles.IsDefault("Statics"));
        Assert.Equal("Notes, Dec 19", PageTitles.DateTitle(new DateTime(2026, 12, 19), new DateTime(2026, 12, 20)));
    }
}
