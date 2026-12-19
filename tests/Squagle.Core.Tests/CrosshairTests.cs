using System.Numerics;
using Squagle.Precision;

namespace Squagle.Tests;

public class CrosshairTests
{
    [Fact]
    public void Writing_never_shows_it_between_letters()
    {
        var c = new CrosshairPolicy();
        c.Lifted(1000);
        c.Hover(new Vector2(10, 10), 1050);
        c.Hover(new Vector2(30, 12), 1150);
        Assert.False(c.Visible(false, 1150));
        Assert.False(c.Visible(false, 1500)); // still within 800 ms of the lift
    }

    [Fact]
    public void Holding_still_shows_it_after_300_ms()
    {
        var c = new CrosshairPolicy();
        c.Hover(new Vector2(10, 10), 0);
        c.Hover(new Vector2(12, 11), 200); // jitter counts as still
        Assert.False(c.Visible(false, 250));
        Assert.True(c.Visible(false, 310));
        c.Hover(new Vector2(40, 40), 320);
        Assert.False(c.Visible(false, 330));
    }

    [Fact]
    public void Precision_mode_shows_it_at_once_and_off_never()
    {
        var c = new CrosshairPolicy();
        c.Lifted(0);
        c.Hover(new Vector2(1, 1), 10);
        Assert.True(c.Visible(true, 10));
        c.Mode = CrosshairMode.Off;
        Assert.False(c.Visible(true, 5000));
    }

    [Fact]
    public void Always_mode_waits_only_for_the_lift()
    {
        var c = new CrosshairPolicy { Mode = CrosshairMode.Always };
        c.Lifted(0);
        c.Hover(new Vector2(1, 1), 100);
        Assert.False(c.Visible(false, 100));
        Assert.Equal(700, c.WaitMs(false, 100));
        Assert.True(c.Visible(false, 900));
    }

    [Fact]
    public void Wait_covers_the_longer_of_still_and_lift()
    {
        var c = new CrosshairPolicy();
        c.Lifted(0);
        c.Hover(new Vector2(1, 1), 700);
        Assert.Equal(300, c.WaitMs(false, 700)); // still until 1000 > lift guard 800
        c.Away();
        Assert.Null(c.WaitMs(false, 700));
    }
}
