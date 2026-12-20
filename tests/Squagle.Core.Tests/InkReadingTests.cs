using Squagle.Ink;
using Squagle.Storage;
using Xunit;

namespace Squagle.Core.Tests;

public class InkReadingTests : IDisposable
{
    private readonly string _guardFile = Path.Combine(Path.GetTempPath(), "squagle-guard-" + Guid.NewGuid().ToString("N") + ".json");

    public void Dispose()
    {
        if (File.Exists(_guardFile)) File.Delete(_guardFile);
    }

    private static List<InkPoint> Line(int n, float x = 0) =>
        Enumerable.Range(0, n).Select(i => new InkPoint(x + i, i * 0.5f, 0.5f)).ToList();

    [Fact]
    public void CleanDropsTapsRepeatsAndBrokenPoints()
    {
        var tap = new List<InkPoint> { new(5, 5, 0.5f) };
        var sameSpot = new List<InkPoint> { new(5, 5, 0.5f), new(5, 5, 0.6f), new(5, 5, 0.7f) };
        var broken = new List<InkPoint> { new(float.NaN, 1, 0.5f), new(1, float.PositiveInfinity, 0.5f), new(3e9f, 1, 0.5f) };
        var good = new List<InkPoint> { new(0, 0, 0f), new(0, 0, 0.5f), new(10, 0, float.NaN), new(20, 5, 2f) };

        var clean = InkReading.Clean([tap, sameSpot, broken, good]);

        var only = Assert.Single(clean);
        Assert.Equal(3, only.Count);
        Assert.All(only, p => Assert.InRange(p.Pressure, 0.05f, 1f));
    }

    [Fact]
    public void LongStrokesAreThinnedButKeepTheirEnds()
    {
        var s = Line(5000);
        var clean = Assert.Single(InkReading.Clean([s]));
        Assert.InRange(clean.Count, 2, InkReading.MaxPointsPerStroke + 1);
        Assert.Equal(s[0], clean[0]);
        Assert.Equal(s[^1], clean[^1]);
    }

    [Fact]
    public void BigPagesAreReadInSmallBatches()
    {
        // About the size of the biggest CHEM103 page: 3934 strokes.
        var strokes = Enumerable.Range(0, 3934).Select(i => Line(2 + i % 300, i)).ToList();
        var batches = InkReading.Batches(InkReading.Clean(strokes));

        Assert.Equal(3934, batches.Sum(b => b.Count));
        Assert.All(batches, b =>
        {
            Assert.InRange(b.Count, 1, InkReading.MaxStrokesPerBatch);
            Assert.True(b.Count == 1 || b.Sum(s => s.Count) <= InkReading.MaxPointsPerBatch);
        });
    }

    [Fact]
    public void APageTheAppDiedOnIsReportedOnceAndCounted()
    {
        var guard = new InkReadGuard(_guardFile);
        Assert.Null(guard.TakeLeftover());

        guard.Begin("a.sqn", "p1", "3:1:9");
        guard.End();
        Assert.Null(new InkReadGuard(_guardFile).TakeLeftover());

        guard.Begin("a.sqn", "p2", "5:2:7");
        // The app closes here; the next start finds the page.
        var next = new InkReadGuard(_guardFile);
        var left = next.TakeLeftover();
        Assert.Equal(new InkReadGuard.Reading("a.sqn", "p2", "5:2:7"), left);
        Assert.Equal(1, next.Crashes);
        Assert.Null(next.TakeLeftover());

        next.Begin("a.sqn", "p3", "1:1:1");
        Assert.NotNull(new InkReadGuard(_guardFile).TakeLeftover());
        Assert.Equal(2, new InkReadGuard(_guardFile).Crashes);
    }

    [Fact]
    public void ABrokenGuardFileIsIgnored()
    {
        File.WriteAllText(_guardFile, "{not json");
        var guard = new InkReadGuard(_guardFile);
        Assert.Null(guard.TakeLeftover());
        Assert.Equal(0, guard.Crashes);
    }
}
