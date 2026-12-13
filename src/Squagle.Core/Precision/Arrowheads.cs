using System.Numerics;
using Squagle.Objects;

namespace Squagle.Precision;

/// <summary>
/// Closed arrowheads (ISO 129 style, 3:1 length to half-width) at the open ends of a shape's path, pointing out
/// along the end tangent. Used the same way on screen and in PDF.
/// </summary>
public static class Arrowheads
{
    public static float Length(float width) => MathF.Max(7f, width * 5f);

    public static List<Vector2[]> For(IReadOnlyList<PathFigure> figures, float width, SmartStyle? style)
    {
        var heads = new List<Vector2[]>();
        if (style is null || (!style.ArrowStart && !style.ArrowEnd)) return heads;
        var open = figures.FirstOrDefault(f => !f.Closed && f.Segments.Count > 0);
        if (open is null) return heads;
        float len = Length(width), half = len / 3f;

        if (style.ArrowStart)
        {
            var first = open.Segments[0];
            var toward = first.IsLine ? first.To : first.C1 == open.Start ? first.C2 : first.C1;
            if (Head(open.Start, open.Start - toward, len, half) is { } h) heads.Add(h);
        }
        if (style.ArrowEnd)
        {
            var last = open.Segments[^1];
            var before = open.Segments.Count > 1 ? open.Segments[^2].To : open.Start;
            var from = last.IsLine ? before : last.C2 == last.To ? last.C1 : last.C2;
            if (Head(last.To, last.To - from, len, half) is { } h) heads.Add(h);
        }
        return heads;
    }

    private static Vector2[]? Head(Vector2 tip, Vector2 dir, float len, float half)
    {
        if (dir.LengthSquared() < 1e-6f) return null;
        dir = Vector2.Normalize(dir);
        var n = new Vector2(-dir.Y, dir.X);
        var back = tip - dir * len;
        return [tip, back + n * half, back - n * half];
    }

    /// <summary>The style's arrow setting as one step of the chip's cycle: none, end, both.</summary>
    public static SmartStyle Cycle(SmartStyle s) =>
        (s.ArrowStart, s.ArrowEnd) switch
        {
            (false, false) => s with { ArrowEnd = true },
            (false, true) => s with { ArrowStart = true, ArrowEnd = true },
            _ => s with { ArrowStart = false, ArrowEnd = false },
        };
}
