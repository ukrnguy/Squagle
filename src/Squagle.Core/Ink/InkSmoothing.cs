namespace Squagle.Ink;

/// <summary>
/// Sharp ink at every zoom (v0.14): the pen reports points 4 to 10 px apart on a fast stroke, and drawing
/// straight segments between them shows corners when you zoom in. Long segments are filled in with a centripetal
/// Catmull-Rom curve through the same points, so the stroke stays round at any zoom and still passes exactly
/// through every recorded point. Short segments are left alone, so slow writing costs nothing.
/// Not for shapes: their straight edges must stay straight.
/// </summary>
public static class InkSmoothing
{
    /// <summary>Longest straight piece, in page DIPs (about 0.26 mm).</summary>
    public const float MaxStep = 1f;

    /// <summary>Most pieces one recorded segment is split into.</summary>
    public const int MaxPieces = 24;

    /// <summary>The points with long segments subdivided along a smooth curve; the input itself when none is long.</summary>
    public static IReadOnlyList<InkPoint> Densify(IReadOnlyList<InkPoint> pts, float maxStep = MaxStep)
    {
        int n = pts.Count;
        if (n < 3) return pts;
        float max2 = maxStep * maxStep * 4; // only segments over 2 steps are worth curving
        bool any = false;
        for (int i = 1; i < n && !any; i++)
        {
            float dx = pts[i].X - pts[i - 1].X, dy = pts[i].Y - pts[i - 1].Y;
            any = dx * dx + dy * dy > max2;
        }
        if (!any) return pts;

        var result = new List<InkPoint>(n * 2) { pts[0] };
        for (int i = 1; i < n; i++)
        {
            var p1 = pts[i - 1];
            var p2 = pts[i];
            float len = MathF.Sqrt((p2.X - p1.X) * (p2.X - p1.X) + (p2.Y - p1.Y) * (p2.Y - p1.Y));
            int pieces = Math.Min(MaxPieces, (int)MathF.Ceiling(len / maxStep));
            if (pieces > 2)
            {
                var p0 = i >= 2 ? pts[i - 2] : Mirror(p2, p1);
                var p3 = i + 1 < n ? pts[i + 1] : Mirror(p1, p2);
                for (int k = 1; k < pieces; k++)
                {
                    float t = k / (float)pieces;
                    var (x, y) = CatmullRom(p0, p1, p2, p3, t);
                    result.Add(new InkPoint(x, y, p1.Pressure + (p2.Pressure - p1.Pressure) * t, p1.TiltX, p1.TiltY, p1.TimeMs));
                }
            }
            result.Add(p2);
        }
        return result;
    }

    /// <summary>A point past <paramref name="b"/> on the line from <paramref name="a"/>, for the stroke's ends.</summary>
    private static InkPoint Mirror(InkPoint a, InkPoint b) => b with { X = 2 * b.X - a.X, Y = 2 * b.Y - a.Y };

    /// <summary>Centripetal Catmull-Rom (alpha 0.5): no loops or cusps on uneven spacing.</summary>
    private static (float X, float Y) CatmullRom(InkPoint p0, InkPoint p1, InkPoint p2, InkPoint p3, float t)
    {
        static float Knot(InkPoint a, InkPoint b)
        {
            float d = MathF.Sqrt(MathF.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y)));
            return d < 1e-4f ? 1e-4f : d;
        }
        float t0 = 0, t1 = t0 + Knot(p0, p1), t2 = t1 + Knot(p1, p2), t3 = t2 + Knot(p2, p3);
        float u = t1 + (t2 - t1) * t;
        (float, float) L(InkPoint a, InkPoint b, float ta, float tb) =>
            ((tb - u) / (tb - ta) * a.X + (u - ta) / (tb - ta) * b.X, (tb - u) / (tb - ta) * a.Y + (u - ta) / (tb - ta) * b.Y);
        static (float, float) M((float X, float Y) a, (float X, float Y) b, float ta, float tb, float u) =>
            ((tb - u) / (tb - ta) * a.X + (u - ta) / (tb - ta) * b.X, (tb - u) / (tb - ta) * a.Y + (u - ta) / (tb - ta) * b.Y);
        var a1 = L(p0, p1, t0, t1);
        var a2 = L(p1, p2, t1, t2);
        var a3 = L(p2, p3, t2, t3);
        var b1 = M(a1, a2, t0, t2, u);
        var b2 = M(a2, a3, t1, t3, u);
        return M(b1, b2, t1, t2, u);
    }
}
