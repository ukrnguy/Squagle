using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Windows.UI;

namespace Squagle.Ink;

/// <summary>Draws strokes with Win2D. All coordinates are world coordinates; the caller sets the view transform.</summary>
public static class InkRenderer
{
    public const float HighlighterOpacity = 0.38f;

    private static readonly CanvasStrokeStyle Round = new()
    {
        StartCap = CanvasCapStyle.Round,
        EndCap = CanvasCapStyle.Round,
        LineJoin = CanvasLineJoin.Round,
    };

    public static void DrawStroke(CanvasDrawingSession ds, Stroke s)
    {
        if (s.IsHighlighter)
        {
            // Draw opaque inside a translucent layer so overlapping segments don't darken.
            using (ds.CreateLayer(HighlighterOpacity))
                DrawPoints(ds, s.Points, s.Color, s.Width, true, null);
        }
        else
        {
            DrawPoints(ds, s.Points, s.Color, s.Width, false, null);
        }
    }

    /// <summary>Returns the stroke's cached vector drawing, building it if needed.</summary>
    public static CanvasCommandList GetCache(CanvasDevice device, Stroke s)
    {
        if (s.Cache is { } cached && ReferenceEquals(s.CacheDevice, device)) return cached;
        s.InvalidateCache();
        var list = new CanvasCommandList(device);
        using (var ds = list.CreateDrawingSession())
            DrawStroke(ds, s);
        s.Cache = list;
        s.CacheDevice = device;
        return list;
    }

    /// <summary>
    /// Draws a pressure-varying polyline as round-capped segments.
    /// <paramref name="predicted"/> optionally extends the end with a predicted point (not stored).
    /// </summary>
    public static void DrawPoints(CanvasDrawingSession ds, IReadOnlyList<InkPoint> pts, Color color, float width,
        bool highlighter, InkPoint? predicted)
    {
        if (pts.Count == 0) return;

        if (pts.Count == 1 && predicted is null)
        {
            ds.FillCircle(pts[0].Position, Stroke.WidthFor(width, highlighter, pts[0].Pressure) / 2, color);
            return;
        }

        for (int i = 1; i < pts.Count; i++)
        {
            var a = pts[i - 1];
            var b = pts[i];
            float w = (Stroke.WidthFor(width, highlighter, a.Pressure) + Stroke.WidthFor(width, highlighter, b.Pressure)) / 2;
            ds.DrawLine(a.Position, b.Position, color, w, Round);
        }

        if (predicted is { } p)
        {
            var last = pts[^1];
            float w = Stroke.WidthFor(width, highlighter, last.Pressure);
            ds.DrawLine(last.Position, p.Position, color, w, Round);
        }
    }

    public static void DrawGrid(CanvasDrawingSession ds, Vector2 offset, float scale, float viewW, float viewH,
        float spacing, Color minor, Color major)
    {
        // Thin lines get unreadable when zoomed far out, so step up to the 5x grid.
        float step = spacing * scale;
        int every = 5;
        bool minorVisible = step >= 6;
        if (!minorVisible) { step *= every; spacing *= every; if (step < 6) return; }

        float worldLeft = -offset.X / scale;
        float worldTop = -offset.Y / scale;
        long firstCol = (long)MathF.Floor(worldLeft / spacing);
        long firstRow = (long)MathF.Floor(worldTop / spacing);

        for (long c = firstCol; ; c++)
        {
            float x = c * spacing * scale + offset.X;
            if (x > viewW) break;
            bool isMajor = minorVisible && c % every == 0;
            ds.DrawLine(x, 0, x, viewH, isMajor ? major : minor, 1f);
        }
        for (long r = firstRow; ; r++)
        {
            float y = r * spacing * scale + offset.Y;
            if (y > viewH) break;
            bool isMajor = minorVisible && r % every == 0;
            ds.DrawLine(0, y, viewW, y, isMajor ? major : minor, 1f);
        }
    }
}
