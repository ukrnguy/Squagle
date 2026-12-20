using System.Numerics;

namespace Squagle.Ink;

/// <summary>Whether a stroke is handwriting or a drawing. Unsure strokes are treated as drawings.</summary>
public enum StrokeIntent { Unsure, Writing, Drawing }

/// <summary>A finished stroke, remembered briefly so the next one can be judged in context.</summary>
public readonly record struct RecentStroke(RectF Bounds, double StartMs, double EndMs);

/// <summary>
/// v0.17 part B, the smarter pen: decisions made from what every point already records (position, pressure, tilt
/// and time). Pure functions, so each rule is tested without a pen.
/// </summary>
public static class PenSense
{
    /// <summary>About one written line, in page DIPs (a 5 mm square is 18.9 DIPs; letters are 1-2 squares).</summary>
    public const float LineHeight = 40;

    /// <summary>
    /// Handwriting or drawing, from size, speed, rhythm and how much the stroke winds. Writing is small, comes in
    /// quick runs of strokes along a line, and winds a lot (cursive); drawing is larger, slower and deliberate.
    /// Only clear cases are called writing, so a hold on a small deliberate shape still works.
    /// </summary>
    public static StrokeIntent Classify(IReadOnlyList<InkPoint> pts, double startMs, double endMs, IReadOnlyList<RecentStroke> recent)
    {
        if (pts.Count < 2) return StrokeIntent.Unsure;
        var b = Bounds(pts);
        float diag = MathF.Sqrt(b.Width * b.Width + b.Height * b.Height);
        float length = Length(pts);
        float turning = Turning(pts);
        // Cursive: winds round more than one and a half turns within a line or two of height (a word can be wide).
        if (turning > 3 * MathF.PI && b.Height < 2.2f * LineHeight && length > 2.5f * MathF.Max(b.Width, b.Height)) return StrokeIntent.Writing;
        if (diag > 3.5f * LineHeight) return StrokeIntent.Drawing;
        // A quick small stroke right after another one on the same line: the rhythm of writing.
        double duration = endMs - startMs;
        if (diag < 1.3f * LineHeight && duration < 900)
        {
            foreach (var r in recent)
            {
                double gap = startMs - r.EndMs;
                if (gap < 0 || gap > 1500) continue;
                float dy = MathF.Abs((b.Y + b.Height / 2) - (r.Bounds.Y + r.Bounds.Height / 2));
                float dx = MathF.Max(0, MathF.Max(r.Bounds.X - b.Right, b.X - r.Bounds.Right));
                if (dy < 0.8f * LineHeight && dx < 1.5f * LineHeight && r.Bounds.Height < 1.6f * LineHeight) return StrokeIntent.Writing;
            }
        }
        return diag > 1.8f * LineHeight ? StrokeIntent.Drawing : StrokeIntent.Unsure;
    }

    // ------------------------------------------------------------------ pressure

    /// <summary>
    /// The firm-press threshold from three firm presses and the usual writing pressure (raw 0-1): most of the way from
    /// usual to firm, so ordinary strokes never reach it. Null when the presses weren't clearly firmer.
    /// </summary>
    public static float? FirmThreshold(IReadOnlyList<float> firmPeaks, float usual)
    {
        if (firmPeaks.Count == 0) return null;
        float firm = firmPeaks.Min();
        if (firm < usual + 0.12f) return null;
        return Math.Clamp(usual + 0.65f * (firm - usual), 0.45f, 0.97f);
    }

    /// <summary>A press is firm once the raw pressure stays at or above the threshold for three reports in a row.</summary>
    public static bool IsFirm(IReadOnlyList<float> raw, float threshold) =>
        threshold > 0 && raw.Count >= 3 && raw[^1] >= threshold && raw[^2] >= threshold && raw[^3] >= threshold;

    /// <summary>
    /// A very light stroke: its peak stays under half the usual peak and under 0.3 raw. Light strokes that snap to a
    /// shape become construction lines.
    /// </summary>
    public static bool IsLight(float peak, float usualPeak) => peak > 0 && peak < 0.3f && peak < 0.5f * usualPeak;

    /// <summary>The median of the last stroke peaks: what "usual" means for this hand today.</summary>
    public static float Usual(IEnumerable<float> peaks, float fallback = 0.55f)
    {
        var list = peaks.Where(p => p > 0).OrderBy(p => p).ToList();
        return list.Count < 5 ? fallback : list[list.Count / 2];
    }

    // ------------------------------------------------------------------ tilt

    /// <summary>Angle from upright in degrees, from Windows' X and Y tilt (each -90 to 90).</summary>
    public static float TiltDegrees(sbyte tiltX, sbyte tiltY)
    {
        double tx = Math.Tan(Math.Clamp((int)tiltX, -89, 89) * Math.PI / 180), ty = Math.Tan(Math.Clamp((int)tiltY, -89, 89) * Math.PI / 180);
        return (float)(Math.Atan(Math.Sqrt(tx * tx + ty * ty)) * 180 / Math.PI);
    }

    /// <summary>Laid flat enough to shade like a pencil's side: the first few points average 55 degrees or more.</summary>
    public static bool IsFlat(IReadOnlyList<InkPoint> pts, int look = 5)
    {
        int n = Math.Min(look, pts.Count);
        if (n < 3) return false;
        float sum = 0;
        for (int i = 0; i < n; i++) sum += TiltDegrees(pts[i].TiltX, pts[i].TiltY);
        return sum / n >= 55;
    }

    /// <summary>How much wider a shading stroke is than the pen: 3x at 55 degrees up to 6x lying flat.</summary>
    public static float ShadingWidthFactor(float tiltDegrees) => 3 + 3 * Math.Clamp((tiltDegrees - 55) / 30, 0, 1);

    /// <summary>Share of the stroke's points inside the closed outline (even-odd rule).</summary>
    public static float ShareInside(IReadOnlyList<InkPoint> pts, IReadOnlyList<Vector2> outline)
    {
        if (pts.Count == 0 || outline.Count < 3) return 0;
        int inside = 0;
        foreach (var p in pts) if (Inside(p.Position, outline)) inside++;
        return inside / (float)pts.Count;
    }

    private static bool Inside(Vector2 p, IReadOnlyList<Vector2> poly)
    {
        bool c = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
        {
            var a = poly[i]; var b = poly[j];
            if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X) c = !c;
        }
        return c;
    }

    private static RectF Bounds(IReadOnlyList<InkPoint> pts) => RectF.Bounds(pts.Select(p => p.Position).ToArray());

    private static float Length(IReadOnlyList<InkPoint> pts)
    {
        float l = 0;
        for (int i = 1; i < pts.Count; i++) l += Vector2.Distance(pts[i - 1].Position, pts[i].Position);
        return l;
    }

    /// <summary>Total absolute turning, measured over 3-DIP steps so jitter doesn't count.</summary>
    private static float Turning(IReadOnlyList<InkPoint> pts)
    {
        var s = new List<Vector2> { pts[0].Position };
        foreach (var p in pts) if (Vector2.Distance(s[^1], p.Position) >= 3) s.Add(p.Position);
        float total = 0;
        for (int i = 2; i < s.Count; i++)
        {
            var a = s[i - 1] - s[i - 2]; var b = s[i] - s[i - 1];
            total += MathF.Abs(MathF.Atan2(a.X * b.Y - a.Y * b.X, Vector2.Dot(a, b)));
        }
        return total;
    }
}
