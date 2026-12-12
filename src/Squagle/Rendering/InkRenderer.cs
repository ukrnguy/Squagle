using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using System.Numerics;
using Squagle.Ink;
using Squagle.Precision;
using Windows.UI;

namespace Squagle.Rendering;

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

    public static Color ToColor(this uint argb) =>
        Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    public static void DrawStroke(CanvasDrawingSession ds, Stroke s)
    {
        if (s.IsBlock)
        {
            BlockRenderer.Draw(ds, s);
            return;
        }
        if (ShapeGeometry.Of(s) is { } shape)
        {
            // Snapped shapes: true curves, not their saved outline points.
            if (s.IsHighlighter)
                using (ds.CreateLayer(HighlighterOpacity))
                    DrawShape(ds, shape, s.Color.ToColor(), s.Width);
            else
                DrawShape(ds, shape, s.Color.ToColor(), s.Width);
            return;
        }
        if (s.IsHighlighter)
        {
            // Draw opaque inside a translucent layer so overlapping segments don't darken.
            using (ds.CreateLayer(HighlighterOpacity))
                DrawPoints(ds, s.Points, s.Color.ToColor(), s.Width, true, null);
        }
        else
        {
            DrawPoints(ds, s.Points, s.Color.ToColor(), s.Width, s.IsShape, null);
        }
    }

    /// <summary>A shape's exact outline as one Win2D path: arcs, circles and curves as cubic Beziers, at one width.</summary>
    public static void DrawShape(CanvasDrawingSession ds, ShapeFit shape, Color color, float width)
    {
        var figures = ShapeGeometry.Figures(shape);
        if (figures.Count == 0) return;
        using var pb = new CanvasPathBuilder(ds);
        foreach (var f in figures)
        {
            pb.BeginFigure(f.Start);
            foreach (var g in f.Segments)
            {
                if (g.IsLine) pb.AddLine(g.To);
                else pb.AddCubicBezier(g.C1, g.C2, g.To);
            }
            pb.EndFigure(f.Closed ? CanvasFigureLoop.Closed : CanvasFigureLoop.Open);
        }
        using var geometry = CanvasGeometry.CreatePath(pb);
        ds.DrawGeometry(geometry, color, width, Round);
    }

    /// <summary>Returns the stroke's cached vector drawing, building it if needed.</summary>
    public static CanvasCommandList GetCache(CanvasDevice device, Stroke s)
    {
        if (s.RenderCache is CanvasCommandList cached && ReferenceEquals(s.RenderCacheOwner, device)) return cached;
        s.InvalidateCache();
        var list = new CanvasCommandList(device);
        using (var ds = list.CreateDrawingSession())
            DrawStroke(ds, s);
        s.RenderCache = list;
        s.RenderCacheOwner = device;
        return list;
    }

    /// <summary>
    /// Draws a pressure-varying polyline as round-capped segments.
    /// <paramref name="even"/> draws one width throughout (highlighter and shapes).
    /// <paramref name="predicted"/> optionally extends the end with a predicted point (not stored).
    /// </summary>
    public static void DrawPoints(CanvasDrawingSession ds, IReadOnlyList<InkPoint> pts, Color color, float width,
        bool even, InkPoint? predicted)
    {
        if (pts.Count == 0) return;

        if (pts.Count == 1 && predicted is null)
        {
            ds.FillCircle(pts[0].Position, Stroke.WidthFor(width, even, pts[0].Pressure) / 2, color);
            return;
        }

        for (int i = 1; i < pts.Count; i++)
        {
            var a = pts[i - 1];
            var b = pts[i];
            float w = (Stroke.WidthFor(width, even, a.Pressure) + Stroke.WidthFor(width, even, b.Pressure)) / 2;
            ds.DrawLine(a.Position, b.Position, color, w, Round);
        }

        if (predicted is { } p)
        {
            var last = pts[^1];
            float w = Stroke.WidthFor(width, even, last.Pressure);
            ds.DrawLine(last.Position, p.Position, color, w, Round);
        }
    }
}
