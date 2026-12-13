using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Text;
using Squagle.Pages;
using Windows.UI;

namespace Squagle.Rendering;

/// <summary>
/// Draws the paper under the ink: stacked sheets on the window colour in page mode, or one endless sheet,
/// with the engineering grid, lines, dots or nothing. Drawn in world space with the view transform set.
/// </summary>
public static class PaperRenderer
{
    public static readonly Color Window = Color.FromArgb(255, 0x11, 0x10, 0x10);
    public static readonly Color Paper = Color.FromArgb(255, 0x17, 0x16, 0x14);
    private static readonly Color GridMinor = Color.FromArgb(255, 0x23, 0x21, 0x1E);
    private static readonly Color GridMajor = Color.FromArgb(255, 0x2E, 0x2B, 0x27);
    private static readonly Color PageEdge = Color.FromArgb(255, 0x2C, 0x2A, 0x27);
    private static readonly Color Rule = Color.FromArgb(255, 0x2A, 0x28, 0x24);
    private static readonly Color Margin = Color.FromArgb(255, 0x3D, 0x2A, 0x1E); // a dim orange, like a red margin line on dark paper
    private static readonly Color Dot = Color.FromArgb(255, 0x37, 0x34, 0x30);
    private static readonly Color Axis = Color.FromArgb(255, 0x4D, 0x49, 0x43);
    private static readonly Color TemplateLine = Color.FromArgb(255, 0x45, 0x42, 0x3D);
    private static readonly Color TemplateLabel = Color.FromArgb(255, 0x76, 0x72, 0x6C);
    private static readonly CanvasTextFormat LabelFormat = new() { FontFamily = "Segoe UI", FontSize = 11, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
    /// <summary>ISO 3098 drafting lettering (osifont, LGPL with font exception), only on the sheet.</summary>
    /// <remarks>The app is unpackaged, so the font is named by its file path; Segoe UI stands in if it can't load.</remarks>
    public static readonly string IsoFont =
        Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts", "osifont-lgpl3fe.ttf") + "#osifont";
    private static CanvasTextFormat ZoneFormat = new()
    {
        FontFamily = IsoFont, FontSize = 11,
        HorizontalAlignment = CanvasHorizontalAlignment.Center, VerticalAlignment = CanvasVerticalAlignment.Center,
    };

    private static void DrawZoneLabel(CanvasDrawingSession ds, string text, Vector2 at)
    {
        try { ds.DrawText(text, at.X, at.Y, TemplateLabel, ZoneFormat); }
        catch (Exception) when (ZoneFormat.FontFamily != "Segoe UI")
        {
            ZoneFormat = new CanvasTextFormat
            {
                FontFamily = "Segoe UI", FontSize = 11,
                HorizontalAlignment = CanvasHorizontalAlignment.Center, VerticalAlignment = CanvasVerticalAlignment.Center,
            };
            ds.DrawText(text, at.X, at.Y, TemplateLabel, ZoneFormat);
        }
    }
    private static readonly string[] Days = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"];

    /// <param name="visible">World-space bounding box of the screen.</param>
    /// <param name="showPattern">False hides the grid, lines or dots (the G key), but keeps the sheets.</param>
    public static void Draw(CanvasDrawingSession ds, PageSettings s, int pageCount, RectF visible, float scale, bool showPattern)
    {
        var pattern = showPattern ? s.Pattern : PaperPattern.Blank;
        if (s.Layout == PageLayout.Infinite)
        {
            ds.FillRectangle(visible.X, visible.Y, visible.Width, visible.Height, Paper);
            DrawPattern(ds, pattern, visible, Vector2.Zero, scale, null);
            // Templates used to be skipped on the infinite canvas, so choosing one seemed to do nothing:
            // it now sits at the origin, the size of one sheet.
            if (showPattern) DrawTemplate(ds, s.Template, PageGeometry.PageRect(s.Size, 0), 0, 1f / scale);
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
            if (area is { } a)
            {
                DrawPattern(ds, pattern, a, new Vector2(page.X, page.Y), scale, page);
                if (showPattern) DrawTemplate(ds, s.Template, page, i, px);
            }
            ds.DrawRectangle(page.X - px / 2, page.Y - px / 2, page.Width + px, page.Height + px, PageEdge, px);
        }
    }

    private static float SnapTo(float v, float origin) =>
        origin + MathF.Round((v - origin) / PageGeometry.GridSpacing) * PageGeometry.GridSpacing;

    private static void DrawGrid(CanvasDrawingSession ds, RectF area, Vector2 origin, float scale, float spacing, int majorEvery, Color minor)
    {
        float px = 1f / scale;
        bool minorVisible = spacing * scale >= 6;
        if (!minorVisible)
        {
            if (majorEvery <= 0) majorEvery = 5;
            spacing *= majorEvery;
            if (spacing * scale < 6) return;
        }
        long c0 = (long)MathF.Ceiling((area.X - origin.X) / spacing), c1 = (long)MathF.Floor((area.Right - origin.X) / spacing);
        for (long c = c0; c <= c1; c++)
        {
            bool major = minorVisible && majorEvery > 0 && c % majorEvery == 0;
            float x = origin.X + c * spacing;
            ds.DrawLine(x, area.Y, x, area.Bottom, major ? GridMajor : minor, px);
        }
        long r0 = (long)MathF.Ceiling((area.Y - origin.Y) / spacing), r1 = (long)MathF.Floor((area.Bottom - origin.Y) / spacing);
        for (long r = r0; r <= r1; r++)
        {
            bool major = minorVisible && majorEvery > 0 && r % majorEvery == 0;
            float y = origin.Y + r * spacing;
            ds.DrawLine(area.X, y, area.Right, y, major ? GridMajor : minor, px);
        }
    }

    private static readonly Color GridFine = Color.FromArgb(255, 0x19, 0x19, 0x1C);

    /// <summary>
    /// Zoomed in, each grid square splits into 5 (200% to 800%), then 25 (above 800%), drawn very faintly under the
    /// grid: the same step shapes snap to and measurements count in (<see cref="Precision.Measurement"/>).
    /// </summary>
    private static void DrawSubgrid(CanvasDrawingSession ds, RectF area, Vector2 origin, float scale)
    {
        int sub = Precision.Measurement.Subdivisions(scale);
        if (sub == 1) return;
        float step = PageGeometry.GridSpacing / sub;
        if (step * scale < 5) return;
        float px = 1f / scale;
        long c0 = (long)MathF.Ceiling((area.X - origin.X) / step), c1 = (long)MathF.Floor((area.Right - origin.X) / step);
        for (long c = c0; c <= c1; c++)
            if (c % sub != 0) ds.DrawLine(origin.X + c * step, area.Y, origin.X + c * step, area.Bottom, GridFine, px);
        long r0 = (long)MathF.Ceiling((area.Y - origin.Y) / step), r1 = (long)MathF.Floor((area.Bottom - origin.Y) / step);
        for (long r = r0; r <= r1; r++)
            if (r % sub != 0) ds.DrawLine(area.X, origin.Y + r * step, area.Right, origin.Y + r * step, GridFine, px);
    }

    private static void DrawGridRows(CanvasDrawingSession ds, RectF area, float originY, float spacing, float scale, float px)
    {
        if (spacing * scale < 6) spacing *= 5;
        if (spacing * scale < 6) return;
        long r0 = (long)MathF.Ceiling((area.Y - originY) / spacing), r1 = (long)MathF.Floor((area.Bottom - originY) / spacing);
        for (long r = r0; r <= r1; r++)
            ds.DrawLine(area.X, originY + r * spacing, area.Right, originY + r * spacing, r % 5 == 0 ? GridMajor : GridMinor, px);
    }

    /// <summary>Log-scale lines: each decade has lines at log10(1..9) of its width; decade lines heavier.</summary>
    private static void DrawLogLines(CanvasDrawingSession ds, RectF area, float origin, float decade, bool vertical, float px)
    {
        float lo = vertical ? area.X : area.Y, hi = vertical ? area.Right : area.Bottom;
        bool fine = decade / px >= 60; // enough room on screen for the 2..9 lines
        long d0 = (long)MathF.Floor((lo - origin) / decade), d1 = (long)MathF.Floor((hi - origin) / decade);
        for (long d = d0; d <= d1; d++)
        {
            for (int k = 1; k <= 9; k++)
            {
                if (k > 1 && !fine) break;
                float v = origin + d * decade + MathF.Log10(k) * decade;
                if (v < lo || v > hi) continue;
                var color = k == 1 ? GridMajor : GridMinor;
                if (vertical) ds.DrawLine(v, area.Y, v, area.Bottom, color, px);
                else ds.DrawLine(area.X, v, area.Right, v, color, px);
            }
        }
    }

    /// <summary>Parallel lines at an angle (degrees, y down), <paramref name="spacing"/> apart, clipped to the area.</summary>
    private static void DrawLineFamily(CanvasDrawingSession ds, RectF area, Vector2 origin, float angle, float spacing, Color color, float px)
    {
        float rad = angle * MathF.PI / 180;
        var u = new Vector2(MathF.Cos(rad), MathF.Sin(rad));
        var n = new Vector2(-u.Y, u.X);
        Span<Vector2> corners = [new(area.X, area.Y), new(area.Right, area.Y), new(area.Right, area.Bottom), new(area.X, area.Bottom)];
        float kmin = float.MaxValue, kmax = float.MinValue;
        foreach (var c in corners)
        {
            float k = Vector2.Dot(c - origin, n) / spacing;
            kmin = MathF.Min(kmin, k);
            kmax = MathF.Max(kmax, k);
        }
        if (kmax - kmin > 4000) return;
        for (long k = (long)MathF.Ceiling(kmin); k <= (long)MathF.Floor(kmax); k++)
        {
            var p = origin + n * (k * spacing);
            if (Clip(area, p, u, out var a, out var b)) ds.DrawLine(a, b, color, px);
        }
    }

    /// <summary>Clips the infinite line p + t*u to the rectangle.</summary>
    private static bool Clip(RectF r, Vector2 p, Vector2 u, out Vector2 a, out Vector2 b)
    {
        float t0 = float.MinValue, t1 = float.MaxValue;
        bool Axis1(float pv, float uv, float min, float max)
        {
            if (MathF.Abs(uv) < 1e-6f) return pv >= min && pv <= max;
            float ta = (min - pv) / uv, tb = (max - pv) / uv;
            if (ta > tb) (ta, tb) = (tb, ta);
            t0 = MathF.Max(t0, ta);
            t1 = MathF.Min(t1, tb);
            return t0 <= t1;
        }
        bool ok = Axis1(p.X, u.X, r.X, r.Right) && Axis1(p.Y, u.Y, r.Y, r.Bottom);
        a = p + u * t0;
        b = p + u * t1;
        return ok;
    }

    private static void DrawRules(CanvasDrawingSession ds, RectF area, Vector2 origin, float scale, bool isPage, float spacing)
    {
        float px = 1f / scale;
        if (spacing * scale < 4) return;
        float top = isPage ? origin.Y + PageGeometry.LinedTopMargin : origin.Y;
        long r0 = (long)MathF.Ceiling((MathF.Max(area.Y, isPage ? top : float.MinValue) - top) / spacing);
        long r1 = (long)MathF.Floor((area.Bottom - top) / spacing);
        for (long r = r0; r <= r1; r++) ds.DrawLine(area.X, top + r * spacing, area.Right, top + r * spacing, Rule, px);
        if (isPage)
        {
            float x = origin.X + PageGeometry.LinedLeftMargin;
            if (x >= area.X && x <= area.Right) ds.DrawLine(x, area.Y, x, area.Bottom, Margin, px);
        }
    }

    // ------------------------------------------------------------------ page layouts

    /// <summary>Cornell, problem set, lab report, lecture header and weekly planner, drawn over the pattern.</summary>
    private static void DrawTemplate(CanvasDrawingSession ds, PageTemplate template, RectF page, int index, float px)
    {
        if (template == PageTemplate.None) return;
        float l = page.X + 36, r = page.Right - 36, t = page.Y + 36, b = page.Bottom - 36;
        float w = 1.2f * px;
        void Label(string text, float x, float y) => ds.DrawText(text.ToUpperInvariant(), x + 6, y + 4, TemplateLabel, LabelFormat);
        void Box(string label, float x0, float y0, float x1, float y1)
        {
            ds.DrawRoundedRectangle(x0, y0, x1 - x0, y1 - y0, 6, 6, TemplateLine, w);
            Label(label, x0, y0);
        }

        switch (template)
        {
            case PageTemplate.Cornell:
            {
                float cueRight = page.X + page.Width * 0.3f, summaryTop = page.Bottom - page.Height * 0.2f, titleBottom = page.Y + 84;
                ds.DrawLine(l, titleBottom, r, titleBottom, TemplateLine, w);
                ds.DrawLine(cueRight, titleBottom, cueRight, summaryTop, TemplateLine, w);
                ds.DrawLine(l, summaryTop, r, summaryTop, TemplateLine, w);
                Label("Cues and questions", l, titleBottom);
                Label("Notes", cueRight, titleBottom);
                Label("Summary", l, summaryTop);
                break;
            }
            case PageTemplate.ProblemSet:
            {
                float y1 = t + 150, y2 = y1 + 100, answerTop = b - 120;
                Box("Given", l, t, r, y1 - 8);
                Box("Find", l, y1, r, y2 - 8);
                Box("Solution", l, y2, r, answerTop - 8);
                Box("Answer", l + (r - l) * 0.45f, answerTop, r, b);
                break;
            }
            case PageTemplate.LabReport:
            {
                if (index == 0)
                {
                    Label("Lab report: title, partners, date", l, t);
                    ds.DrawLine(l, t + 56, r, t + 56, TemplateLine, w);
                    float split = t + 72 + 180;
                    Box("Objective", l, t + 72, r, split - 8);
                    Box("Procedure", l, split, r, b);
                }
                else if (index == 1) Box("Data", l, t, r, b);
                else if (index == 2)
                {
                    float split = t + (b - t) * 0.62f;
                    Box("Analysis", l, t, r, split - 8);
                    Box("Conclusion", l, split, r, b);
                }
                break;
            }
            case PageTemplate.LectureNotes:
            {
                if (index != 0) break;
                float y = t + 48;
                ds.DrawLine(l, y, r, y, TemplateLine, w);
                float third = (r - l) / 3;
                Label("Course", l, t);
                Label("Date", l + third, t);
                Label("Topic", l + 2 * third, t);
                ds.DrawLine(l + third, t, l + third, y, TemplateLine, w);
                ds.DrawLine(l + 2 * third, t, l + 2 * third, y, TemplateLine, w);
                break;
            }
            case PageTemplate.DrawingFrame:
            {
                var f = DrawingFrame.For(page);
                var bd = f.Border;
                ds.DrawRectangle(bd.X, bd.Y, bd.Width, bd.Height, TemplateLine, 1.6f * px);
                float z = DrawingFrame.ZoneBand;
                var inner = RectF.FromEdges(bd.X + z, bd.Y + z, bd.Right - z, bd.Bottom - z);
                ds.DrawRectangle(inner.X, inner.Y, inner.Width, inner.Height, TemplateLine, 0.8f * px);
                foreach (var x in f.ColumnLines)
                {
                    ds.DrawLine(x, bd.Y, x, inner.Y, TemplateLine, w);
                    ds.DrawLine(x, inner.Bottom, x, bd.Bottom, TemplateLine, w);
                }
                foreach (var y in f.RowLines)
                {
                    ds.DrawLine(bd.X, y, inner.X, y, TemplateLine, w);
                    ds.DrawLine(inner.Right, y, bd.Right, y, TemplateLine, w);
                }
                foreach (var (label, at) in f.Labels) DrawZoneLabel(ds, label, at);
                foreach (var (a, b2) in f.CentringMarks) ds.DrawLine(a, b2, TemplateLine, 1.6f * px);
                break;
            }
            case PageTemplate.WeeklyPlanner:
            {
                Label("Week of", l, t);
                float top = t + 40, split = l + (r - l) * 0.68f, row = (b - top) / 7;
                for (int d = 0; d < 7; d++) Box(Days[d], l, top + d * row, split - 8, top + (d + 1) * row - 6);
                float half = top + (b - top) * 0.5f;
                Box("To do", split, top, r, half - 6);
                Box("Notes", split, half, r, b - 6);
                break;
            }
        }
    }

    private static RectF? Intersect(RectF a, RectF b)
    {
        float l = MathF.Max(a.X, b.X), t = MathF.Max(a.Y, b.Y), r = MathF.Min(a.Right, b.Right), btm = MathF.Min(a.Bottom, b.Bottom);
        return r > l && btm > t ? RectF.FromEdges(l, t, r, btm) : null;
    }

    /// <param name="page">The sheet, in page mode; null on the infinite canvas.</param>
    private static void DrawPattern(CanvasDrawingSession ds, PaperPattern pattern, RectF area, Vector2 origin, float scale, RectF? page)
    {
        bool isPage = page is not null;
        float px = 1f / scale; // one screen DIP in world units
        switch (pattern)
        {
            case PaperPattern.LinedWide:
                DrawRules(ds, area, origin, scale, isPage, PageGeometry.WideLineSpacing);
                break;
            case PaperPattern.Grid5mm:
                DrawSubgrid(ds, area, origin, scale);
                DrawGrid(ds, area, origin, scale, PageGeometry.GridSpacing, 0, GridMinor);
                break;
            case PaperPattern.GridQuarterInch:
                DrawGrid(ds, area, origin, scale, PageGeometry.QuarterInch, 4, GridMinor);
                break;
            case PaperPattern.Isometric:
            {
                float spacing = PageGeometry.GridSpacing;
                if (spacing * scale < 6) spacing *= 5;
                if (spacing * scale < 6) return;
                foreach (float angle in new[] { 30f, 90f, 150f })
                    DrawLineFamily(ds, area, origin, angle, spacing, GridMinor, px);
                break;
            }
            case PaperPattern.GraphAxes:
            {
                DrawSubgrid(ds, area, origin, scale);
                DrawGrid(ds, area, origin, scale, PageGeometry.GridSpacing, PageGeometry.GridMajorEvery, GridMinor);
                // Axes through the middle of the sheet (on a grid line), or through the origin of the canvas.
                var c = page is { } pr
                    ? new Vector2(SnapTo(pr.X + pr.Width / 2, pr.X), SnapTo(pr.Y + pr.Height / 2, pr.Y))
                    : Vector2.Zero;
                if (c.X >= area.X && c.X <= area.Right) ds.DrawLine(c.X, area.Y, c.X, area.Bottom, Axis, 1.4f * px);
                if (c.Y >= area.Y && c.Y <= area.Bottom) ds.DrawLine(area.X, c.Y, area.Right, c.Y, Axis, 1.4f * px);
                break;
            }
            case PaperPattern.SemiLog:
            case PaperPattern.LogLog:
            {
                // Log decades across (3 per sheet) and, for log-log, down (4 per sheet); linear 5 mm steps otherwise.
                const float margin = 48;
                var box = page is { } pr ? new RectF(pr.X + margin, pr.Y + margin, pr.Width - 2 * margin, pr.Height - 2 * margin) : (RectF?)null;
                var clip = box is { } b ? Intersect(b, area) : area;
                if (clip is not { } a) return;
                float decadeW = box is { } bx ? bx.Width / 3 : 240;
                float decadeH = box is { } by ? by.Height / 4 : 240;
                var o = box is { } bo ? new Vector2(bo.X, bo.Y) : Vector2.Zero;
                DrawLogLines(ds, a, o.X, decadeW, vertical: true, px);
                if (pattern == PaperPattern.LogLog) DrawLogLines(ds, a, o.Y, decadeH, vertical: false, px);
                else DrawGridRows(ds, a, o.Y, PageGeometry.GridSpacing, scale, px);
                if (box is { } frame) ds.DrawRectangle(frame.X, frame.Y, frame.Width, frame.Height, Axis, px);
                break;
            }
            case PaperPattern.Polar:
            {
                var c = page is { } pr ? new Vector2(pr.X + pr.Width / 2, pr.Y + pr.Height / 2) : Vector2.Zero;
                float maxR = page is { } p2 ? MathF.Min(p2.Width, p2.Height) / 2 - 24 : 2000;
                float step = 10 * PageGeometry.DipsPerMm;
                if (step * scale < 5) return;
                for (int k = 1; k * step <= maxR; k++)
                    ds.DrawCircle(c, k * step, k % 5 == 0 ? GridMajor : GridMinor, px);
                for (int deg = 0; deg < 360; deg += 15)
                {
                    float rad = deg * MathF.PI / 180;
                    var end = c + new Vector2(MathF.Cos(rad), -MathF.Sin(rad)) * maxR;
                    ds.DrawLine(c, end, deg % 90 == 0 ? Axis : deg % 45 == 0 ? GridMajor : GridMinor, px);
                }
                break;
            }
            case PaperPattern.EngineeringGrid:
            {
                DrawSubgrid(ds, area, origin, scale);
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
