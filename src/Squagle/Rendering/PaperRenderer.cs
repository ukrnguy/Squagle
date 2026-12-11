using System.Numerics;
using Microsoft.Graphics.Canvas;
using Squagle.Pages;
using Windows.UI;

namespace Squagle.Rendering;

/// <summary>
/// Draws the paper under the ink: stacked sheets on the window colour in page mode, or one endless sheet,
/// with the engineering grid, lines, dots or nothing. Drawn in world space with the view transform set.
/// </summary>
public static class PaperRenderer
{
    public static readonly Color Window = Color.FromArgb(255, 0x0B, 0x0B, 0x0C);
    public static readonly Color Paper = Color.FromArgb(255, 0x14, 0x14, 0x16);
    private static readonly Color GridMinor = Color.FromArgb(255, 0x1F, 0x1F, 0x23);
    private static readonly Color GridMajor = Color.FromArgb(255, 0x2A, 0x2A, 0x2F);
    private static readonly Color PageEdge = Color.FromArgb(255, 0x2C, 0x2C, 0x30);
    private static readonly Color Rule = Color.FromArgb(255, 0x27, 0x27, 0x2C);
    private static readonly Color Margin = Color.FromArgb(255, 0x3D, 0x2A, 0x1E); // a dim orange, like a red margin line on dark paper
    private static readonly Color Dot = Color.FromArgb(255, 0x34, 0x34, 0x3A);

    /// <param name="visible">World-space bounding box of the screen.</param>
    /// <param name="showPattern">False hides the grid, lines or dots (the G key), but keeps the sheets.</param>
    public static void Draw(CanvasDrawingSession ds, PageSettings s, int pageCount, RectF visible, float scale, bool showPattern)
    {
        var pattern = showPattern ? s.Pattern : PaperPattern.Blank;
        if (s.Layout == PageLayout.Infinite)
        {
            ds.FillRectangle(visible.X, visible.Y, visible.Width, visible.Height, Paper);
            DrawPattern(ds, pattern, visible, Vector2.Zero, scale, isPage: false);
            return;
        }

        ds.FillRectangle(visible.X, visible.Y, visible.Width, visible.Height, Window);
        var (first, last) = PageGeometry.PagesIn(s.Size, visible, pageCount);
        float px = 1f / scale;
        for (int i = first; i <= last; i++)
        {
            var page = PageGeometry.PageRect(s.Size, i);
            if (!page.Intersects(visible)) continue;
            ds.FillRectangle(page.X, page.Y, page.Width, page.Height, Paper);
            var area = Intersect(page, visible);
            if (area is { } a) DrawPattern(ds, pattern, a, new Vector2(page.X, page.Y), scale, isPage: true);
            ds.DrawRectangle(page.X - px / 2, page.Y - px / 2, page.Width + px, page.Height + px, PageEdge, px);
        }
    }

    private static RectF? Intersect(RectF a, RectF b)
    {
        float l = MathF.Max(a.X, b.X), t = MathF.Max(a.Y, b.Y), r = MathF.Min(a.Right, b.Right), btm = MathF.Min(a.Bottom, b.Bottom);
        return r > l && btm > t ? RectF.FromEdges(l, t, r, btm) : null;
    }

    private static void DrawPattern(CanvasDrawingSession ds, PaperPattern pattern, RectF area, Vector2 origin, float scale, bool isPage)
    {
        float px = 1f / scale; // one screen DIP in world units
        switch (pattern)
        {
            case PaperPattern.EngineeringGrid:
            {
                // Thin lines get unreadable when zoomed far out, so step up to the 5x grid.
                float spacing = PageGeometry.GridSpacing;
                int every = PageGeometry.GridMajorEvery;
                bool minorVisible = spacing * scale >= 6;
                if (!minorVisible) { spacing *= every; if (spacing * scale < 6) return; }

                long c0 = (long)MathF.Ceiling((area.X - origin.X) / spacing);
                long c1 = (long)MathF.Floor((area.Right - origin.X) / spacing);
                for (long c = c0; c <= c1; c++)
                {
                    float x = origin.X + c * spacing;
                    bool major = minorVisible && c % every == 0;
                    ds.DrawLine(x, area.Y, x, area.Bottom, major ? GridMajor : GridMinor, px);
                }
                long r0 = (long)MathF.Ceiling((area.Y - origin.Y) / spacing);
                long r1 = (long)MathF.Floor((area.Bottom - origin.Y) / spacing);
                for (long r = r0; r <= r1; r++)
                {
                    float y = origin.Y + r * spacing;
                    bool major = minorVisible && r % every == 0;
                    ds.DrawLine(area.X, y, area.Right, y, major ? GridMajor : GridMinor, px);
                }
                break;
            }
            case PaperPattern.Lined:
            {
                float spacing = PageGeometry.LineSpacing;
                if (spacing * scale < 4) return;
                float top = isPage ? origin.Y + PageGeometry.LinedTopMargin : origin.Y;
                long r0 = (long)MathF.Ceiling((MathF.Max(area.Y, isPage ? top : float.MinValue) - top) / spacing);
                long r1 = (long)MathF.Floor((area.Bottom - top) / spacing);
                for (long r = r0; r <= r1; r++)
                {
                    float y = top + r * spacing;
                    ds.DrawLine(area.X, y, area.Right, y, Rule, px);
                }
                if (isPage)
                {
                    float x = origin.X + PageGeometry.LinedLeftMargin;
                    if (x >= area.X && x <= area.Right) ds.DrawLine(x, area.Y, x, area.Bottom, Margin, px);
                }
                break;
            }
            case PaperPattern.Dots:
            {
                float spacing = PageGeometry.GridSpacing;
                if (spacing * scale < 8) spacing *= PageGeometry.GridMajorEvery;
                if (spacing * scale < 8) return;
                long c0 = (long)MathF.Ceiling((area.X - origin.X) / spacing);
                long c1 = (long)MathF.Floor((area.Right - origin.X) / spacing);
                long r0 = (long)MathF.Ceiling((area.Y - origin.Y) / spacing);
                long r1 = (long)MathF.Floor((area.Bottom - origin.Y) / spacing);
                if ((c1 - c0 + 1) * (r1 - r0 + 1) > 40_000) return;
                float d = 1.6f * px;
                for (long r = r0; r <= r1; r++)
                    for (long c = c0; c <= c1; c++)
                        ds.FillRectangle(origin.X + c * spacing - d / 2, origin.Y + r * spacing - d / 2, d, d, Dot);
                break;
            }
        }
    }
}
