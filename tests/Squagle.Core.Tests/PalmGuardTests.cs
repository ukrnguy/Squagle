using System.Numerics;
using Squagle.Ink;
using Xunit;

namespace Squagle.Core.Tests;

public class PalmGuardTests
{
    [Fact]
    public void HandZoneIsBelowRightOfThePenAndExpires()
    {
        var pen = new Vector2(400, 300);
        Assert.True(PalmGuard.InHandZone(new(520, 420), pen, 200));
        Assert.True(PalmGuard.InHandZone(new(380, 310), pen, 200)); // heel of the hand just left of the tip
        Assert.False(PalmGuard.InHandZone(new(200, 420), pen, 200)); // left: the other hand
        Assert.False(PalmGuard.InHandZone(new(520, 100), pen, 200)); // above
        Assert.False(PalmGuard.InHandZone(new(1200, 900), pen, 200)); // far away
        Assert.False(PalmGuard.InHandZone(new(520, 420), pen, PalmGuard.ZoneMs + 1));
    }

    [Fact]
    public void PalmSizeFallsBackToDefault()
    {
        Assert.True(PalmGuard.IsPalm(80, 20, 0));
        Assert.False(PalmGuard.IsPalm(60, 60, 0));
        Assert.True(PalmGuard.IsPalm(50, 20, 45));
    }

    [Fact]
    public void LearnsBetweenFingerAndPalm()
    {
        var size = PalmGuard.LearnPalmSize([60, 64, 70, 90, 110], [18, 22, 20]);
        Assert.NotNull(size);
        Assert.InRange(size!.Value, 40, 45);
        Assert.Equal(64 * 0.7f, PalmGuard.LearnPalmSize([60, 64, 70, 90, 110], [])!.Value, 2);
    }

    [Fact]
    public void RefusesWhenPalmsLookLikeFingers()
    {
        Assert.Null(PalmGuard.LearnPalmSize([22, 24, 25], [22]));
        Assert.Null(PalmGuard.LearnPalmSize([80], [20]));
    }
}
