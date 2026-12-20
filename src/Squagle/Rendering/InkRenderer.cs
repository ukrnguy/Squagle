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
        // Pen opacity (v0.15) lives in the colour's alpha: draw opaque inside a translucent layer, so overlapping
        // segments of one stroke don't darken.
        if ((s.Color >> 24) is var a and > 0 and < 255)
        {
            using (ds.CreateLayer(MathF.Max(0.1f, a / 255f)))
                DrawOpaque(ds, s);
            return;
        }
        DrawOpaque(ds, s);
    }

    private static void DrawOpaque(CanvasDrawingSession ds, Stroke s)
    {
        if (s.Smart is { Graph: { } spec } g)
        {
            DrawGraph(ds, Squagle.Objects.Graphs.Build(g.Geometry, spec, s.Width), (s.Color | 0xFF000000).ToColor(), s.Width);
            return;
        }
        if (ShapeGeometry.Of(s) is { } cshape && s.Smart?.Style is { Construction: true } cs)
        {
            // Construction lines (v0.17): thin, dashed and faint, so they guide without competing with the drawing.
            using (ds.CreateLayer(Squagle.Export.InkExport.ConstructionOpacity))
                DrawShape(ds, cshape, (s.Color | 0xFF000000).ToColor(), Squagle.Export.InkExport.ConstructionWidth(s.Width),
                    cs with { Dash = Squagle.Objects.DashStyle.Dashed, Fill = Squagle.Objects.FillStyle.None });
            return;
        }
        if (ShapeGeometry.Of(s) is { } shape)
        {
            // Snapped shapes: true curves, not their saved outline points.
            if (s.IsHighlighter)
                using (ds.CreateLayer(HighlighterOpacity))
                    DrawShape(ds, shape, (s.Color | 0xFF000000).ToColor(), s.Width, s.Smart?.Style);
            else
                DrawShape(ds, shape, (s.Color | 0xFF000000).ToColor(), s.Width, s.Smart?.Style);
            return;
        }
        if (s.IsHighlighter)
        {
            // Draw opaque inside a translucent layer so overlapping segments don't darken.
            using (ds.CreateLayer(HighlighterOpacity))
                DrawPoints(ds, s.Points, (s.Color | 0xFF000000).ToColor(), s.Width, true, null, smooth: !s.IsShape);
        }
        else
        {
            DrawPoints(ds, s.Points, (s.Color | 0xFF000000).ToColor(), s.Width, s.IsShape, null, smooth: !s.IsShape);
        }
    }

    private static Microsoft.Graphics.Canvas.Text.CanvasTextFormat? _graphText;

    /// <summary>A vector graph: constant-width axes at any length, thin ticks, faint grid, filled heads, labels.</summary>
    public static void DrawGraph(CanvasDrawingSession ds, Squagle.Objects.GraphDrawing d, Color color, float width)
    {
        var faint = Color.FromArgb((byte)(color.A * 0.28f), color.R, color.G, color.B);
        foreach (var (a, b) in d.Grid) ds.DrawLine(a, b, faint, MathF.Max(0.5f, width * 0.4f));
        foreach (var (a, b) in d.Ticks) ds.DrawLine(a, b, color, MathF.Max(0.6f, width * 0.6f), Round);
        foreach (var (a, b) in d.Axes) ds.DrawLine(a, b, color, width, Round);
        foreach (var head in d.Heads)
            using (var g = CanvasGeometry.CreatePolygon(ds, head)) ds.FillGeometry(g, color);
        _graphText ??= new Microsoft.Graphics.Canvas.Text.CanvasTextFormat
        {
            FontFamily = "Segoe UI", FontStyle = Windows.UI.Text.FontStyle.Italic, FontSize = 11,
            HorizontalAlignment = Microsoft.Graphics.Canvas.Text.CanvasHorizontalAlignment.Center,
            VerticalAlignment = Microsoft.Graphics.Canvas.Text.CanvasVerticalAlignment.Center,
        };
        foreach (var (text, at) in d.Labels) ds.DrawText(text, at, color, _graphText);
    }

    private static readonly Dictionary<Squagle.Objects.DashStyle, CanvasStrokeStyle> Dashes = new()
    {
        [Squagle.Objects.DashStyle.Dashed] = new() { StartCap = CanvasCapStyle.Round, EndCap = CanvasCapStyle.Round, DashCap = CanvasCapStyle.Round, LineJoin = CanvasLineJoin.Round, CustomDashStyle = [3f, 2.5f] },
        [Squagle.Objects.DashStyle.Dotted] = new() { StartCap = CanvasCapStyle.Round, EndCap = CanvasCapStyle.Round, DashCap = CanvasCapStyle.Round, LineJoin = CanvasLineJoin.Round, CustomDashStyle = [0.01f, 2.2f] },
        [Squagle.Objects.DashStyle.CentreLine] = new() { StartCap = CanvasCapStyle.Round, EndCap = CanvasCapStyle.Round, DashCap = CanvasCapStyle.Round, LineJoin = CanvasLineJoin.Round, CustomDashStyle = [8f, 2f, 1.5f, 2f] },
    };

    /// <summary>
    /// A shape's exact outline as one Win2D path: arcs, circles and curves as cubic Beziers, at one width; with a
    /// smart object's dash and fill (solid, or 45° hatching) when <paramref name="style"/> has them.
    /// </summary>
    public static void DrawShape(CanvasDrawingSession ds, ShapeFit shape, Color color, float width, Squagle.Objects.SmartStyle? style = null)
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
        if (style is { Fill: not Squagle.Objects.FillStyle.None } st && shape.IsClosed)
        {
            var fill = st.FillColor != 0 ? st.FillColor.ToColor() : Color.FromArgb(0x40, color.R, color.G, color.B);
            if (st.Fill == Squagle.Objects.FillStyle.Solid) ds.FillGeometry(geometry, fill);
            else
            {
                var b = geometry.ComputeBounds();
                using (ds.CreateLayer(1f, geometry))
                {
                    float step = MathF.Max(4, width * 3);
                    float span = (float)(b.Width + b.Height);
                    for (float d = 0; d <= span; d += step)
                        ds.DrawLine((float)b.X + d, (float)b.Y, (float)b.X + d - (float)b.Height, (float)(b.Y + b.Height), color, MathF.Max(0.6f, width * 0.4f));
                }
            }
        }
        var stroke = style is { Dash: not Squagle.Objects.DashStyle.Solid } ds2 && Dashes.TryGetValue(ds2.Dash, out var dash) ? dash : Round;
        ds.DrawGeometry(geometry, color, width, stroke);
        foreach (var head in Arrowheads.For(figures, width, style))
        {
            using var tri = CanvasGeometry.CreatePolygon(ds, head);
            ds.FillGeometry(tri, color);
        }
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
        bool even, InkPoint? predicted, bool smooth = false)
    {
        if (pts.Count == 0) return;
        // Handwriting and highlighter: fill long segments with a curve so fast strokes stay round when zoomed.
        if (smooth) pts = InkSmoothing.Densify(pts);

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
