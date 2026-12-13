using System.Numerics;
using Squagle.Ink;
using Xunit;

namespace Squagle.Tests;

public class InkSmoothingTests
{
    private static InkPoint P(float x, float y, float p = 0.5f) => new(x, y, p);

    [Fact]
    public void SlowWritingIsUnchanged()
    {
        var pts = Enumerable.Range(0, 50).Select(i => P(i * 0.8f, MathF.Sin(i * 0.1f))).ToList();
        Assert.Same(pts, InkSmoothing.Densify(pts));
    }

    [Fact]
    public void FastCurvePassesThroughEveryPointAndIsSmooth()
    {
        // A circle of radius 40 sampled every 30 degrees: 21 DIP chords, visibly polygonal before.
        var pts = Enumerable.Range(0, 13).Select(i => P(40 * MathF.Cos(i * MathF.PI / 6), 40 * MathF.Sin(i * MathF.PI / 6))).ToList();
        var dense = InkSmoothing.Densify(pts);
        Assert.True(dense.Count > pts.Count * 10);
        foreach (var p in pts) Assert.Contains(dense, d => Vector2.Distance(d.Position, p.Position) < 1e-3f);
        for (int i = 1; i < dense.Count; i++) Assert.True(Vector2.Distance(dense[i].Position, dense[i - 1].Position) <= 1.5f);
        // Interior points sit near the true circle (straight chords would sag to 38.6).
        foreach (var d in dense.Skip(12).Take(dense.Count - 24)) Assert.InRange(d.Position.Length(), 39.2f, 40.6f);
    }

    [Fact]
    public void PressureIsInterpolated()
    {
        var dense = InkSmoothing.Densify([P(0, 0, 0.2f), P(10, 0, 0.2f), P(20, 0, 0.8f), P(30, 0, 0.8f)]);
        var mid = dense.First(d => MathF.Abs(d.X - 15) < 0.6f);
        Assert.InRange(mid.Pressure, 0.4f, 0.6f);
    }

    [Fact]
    public void StraightFastLineStaysStraight()
    {
        var dense = InkSmoothing.Densify([P(0, 0), P(20, 0), P(40, 0), P(60, 0)]);
        Assert.All(dense, d => Assert.InRange(d.Y, -1e-3f, 1e-3f));
    }
}
