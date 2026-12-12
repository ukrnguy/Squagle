using System.Numerics;
using Squagle.Pages;

namespace Squagle.Precision;

public static class Snapping
{
    public const float AngleStep = 15 * MathF.PI / 180;

    /// <summary>
    /// The nearest grid crossing. In page mode the grid starts at each sheet's corner, so the point snaps
    /// to the grid of the sheet it is on (or the nearest sheet).
    /// </summary>
    /// <param name="step">The snapping step (a grid square, or a fifth or twenty-fifth of one when zoomed in).</param>
    public static Vector2 ToGrid(Vector2 p, PageSettings settings, float step = PageGeometry.GridSpacing)
    {
        var origin = Vector2.Zero;
        if (settings.Layout == PageLayout.Pages)
        {
            var (_, h) = PageGeometry.SizeOf(settings.Size);
            int index = Math.Max(0, (int)MathF.Floor(p.Y / (h + PageGeometry.PageGap)));
            var page = PageGeometry.PageRect(settings.Size, index);
            origin = new Vector2(page.X, page.Y);
        }
        float g = step;
        var local = p - origin;
        return origin + new Vector2(MathF.Round(local.X / g) * g, MathF.Round(local.Y / g) * g);
    }

    /// <summary>Turns the direction from <paramref name="from"/> to <paramref name="to"/> to the nearest 15 degrees, keeping the length.</summary>
    public static Vector2 ToAngle(Vector2 from, Vector2 to, float step = AngleStep)
    {
        var d = to - from;
        float len = d.Length();
        if (len < 1e-3f) return to;
        float angle = MathF.Round(MathF.Atan2(d.Y, d.X) / step) * step;
        return from + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * len;
    }

    /// <summary>Angle of a direction in degrees, 0 to 360, measured like a protractor (counter-clockwise on screen).</summary>
    public static float Degrees(Vector2 d)
    {
        float deg = -MathF.Atan2(d.Y, d.X) * 180 / MathF.PI;
        return deg < 0 ? deg + 360 : deg;
    }
}

/// <summary>A guide line shown while moving a selection: vertical at X, or horizontal at Y, from Start to End.</summary>
public readonly record struct Guide(bool Vertical, float At, float Start, float End);

public static class AlignmentGuides
{
    /// <summary>
    /// Nudges a moving box so its edges or centre line up with another box's edges or centre when within
    /// <paramref name="tolerance"/>. Returns the nudge and the guides to draw.
    /// </summary>
    public static (Vector2 Nudge, List<Guide> Guides) Find(RectF moving, IEnumerable<RectF> others, float tolerance)
    {
        float[] mx = [moving.X, moving.X + moving.Width / 2, moving.Right];
        float[] my = [moving.Y, moving.Y + moving.Height / 2, moving.Bottom];
        float bestDx = float.MaxValue, bestDy = float.MaxValue;
        var candidates = others.ToList();
        foreach (var o in candidates)
        {
            float[] ox = [o.X, o.X + o.Width / 2, o.Right];
            float[] oy = [o.Y, o.Y + o.Height / 2, o.Bottom];
            foreach (var a in mx)
                foreach (var b in ox)
                    if (MathF.Abs(b - a) <= tolerance && MathF.Abs(b - a) < MathF.Abs(bestDx)) bestDx = b - a;
            foreach (var a in my)
                foreach (var b in oy)
                    if (MathF.Abs(b - a) <= tolerance && MathF.Abs(b - a) < MathF.Abs(bestDy)) bestDy = b - a;
        }
        var nudge = new Vector2(bestDx == float.MaxValue ? 0 : bestDx, bestDy == float.MaxValue ? 0 : bestDy);
        var moved = moving.Offset(nudge.X, nudge.Y);

        var guides = new List<Guide>();
        if (bestDx != float.MaxValue)
        {
            float[] xs = [moved.X, moved.X + moved.Width / 2, moved.Right];
            foreach (var o in candidates)
                foreach (var x in xs)
                    foreach (var ox in new[] { o.X, o.X + o.Width / 2, o.Right })
                        if (MathF.Abs(ox - x) < 0.01f)
                            guides.Add(new Guide(true, x, MathF.Min(moved.Y, o.Y), MathF.Max(moved.Bottom, o.Bottom)));
        }
        if (bestDy != float.MaxValue)
        {
            float[] ys = [moved.Y, moved.Y + moved.Height / 2, moved.Bottom];
            foreach (var o in candidates)
                foreach (var y in ys)
                    foreach (var oy in new[] { o.Y, o.Y + o.Height / 2, o.Bottom })
                        if (MathF.Abs(oy - y) < 0.01f)
                            guides.Add(new Guide(false, y, MathF.Min(moved.X, o.X), MathF.Max(moved.Right, o.Right)));
        }
        return (nudge, guides.Distinct().Take(8).ToList());
    }
}
