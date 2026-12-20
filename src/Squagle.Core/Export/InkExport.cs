using System.Numerics;
using Squagle.Ink;
using Squagle.Precision;

namespace Squagle.Export;

/// <summary>Ink as vectors in an exported PDF, and the colour change used for printing.</summary>
public static class InkExport
{
    public const float HighlighterOpacity = 0.38f;

    /// <summary>
    /// Writes the pen strokes (not blocks) that touch <paramref name="area"/> onto <paramref name="page"/>, with
    /// <paramref name="area"/>'s top left at the page's top left. Pressure strokes become round-capped segments
    /// of varying width, like on screen; highlighters and shapes become one path each.
    /// </summary>
    public static int WriteInk(PdfPage page, IEnumerable<Stroke> strokes, RectF area, Func<uint, uint>? colour = null, bool construction = false)
    {
        colour ??= c => c;
        // Construction lines (v0.17) are helpers: left out unless asked for, and then drawn faint.
        if (!construction) strokes = strokes.Where(s => !IsConstruction(s));
        int n = 0;
        page.BeginClip(0, 0, area.Width, area.Height);
        page.Push(Matrix3x2.CreateTranslation(-area.X, -area.Y));
        foreach (var s in strokes)
        {
            if (s.IsBlock || !s.Bounds.Intersects(area) || s.Points.Count == 0) continue;
            n++;
            uint c = colour(s.Color) | 0xFF000000;
            var pts = s.IsShape ? s.Points : InkSmoothing.Densify(s.Points);
            if (s.Smart is { Graph: { } spec } graph)
            {
                // PDF has no text, so labels are left out; lines and heads match the screen.
                var d = Squagle.Objects.Graphs.Build(graph.Geometry, spec, s.Width);
                uint faint = (c & 0x00FFFFFF) | 0x48000000;
                foreach (var (p0, p1) in d.Grid) page.Line(p0, p1, MathF.Max(0.5f, s.Width * 0.4f), faint);
                foreach (var (p0, p1) in d.Ticks) page.Line(p0, p1, MathF.Max(0.6f, s.Width * 0.6f), c);
                foreach (var (p0, p1) in d.Axes) page.Line(p0, p1, s.Width, c);
                foreach (var head in d.Heads) page.Polygon(head, c);
                continue;
            }
            if (ShapeGeometry.Of(s) is { } shape)
            {
                uint? fill = s.Smart?.Style.FillColor is uint fc and not 0 ? colour(fc) | 0xFF000000 : null;
                var figures = ShapeGeometry.Figures(shape);
                if (IsConstruction(s))
                {
                    page.Path(figures, ConstructionWidth(s.Width), c, ConstructionOpacity, s.Smart!.Style with { Dash = Squagle.Objects.DashStyle.Dashed }, null);
                    continue;
                }
                page.Path(figures, s.Width, c, s.IsHighlighter ? HighlighterOpacity : ((s.Color >> 24) is var sa and > 0 ? MathF.Max(0.1f, sa / 255f) : 1f), s.Smart?.Style, fill);
                foreach (var head in Arrowheads.For(figures, s.Width, s.Smart?.Style)) page.Polygon(head, c);
                continue;
            }
            float opacity = (s.Color >> 24) is var a and > 0 ? a / 255f : 1f;
            if (s.IsHighlighter || s.IsShape || opacity < 1f)
            {
                page.Polyline(pts.Select(p => p.Position).ToList(), s.Width, c, s.IsHighlighter ? HighlighterOpacity : opacity);
                continue;
            }
            if (pts.Count == 1)
            {
                page.Dot(pts[0].Position, Stroke.WidthFor(s.Width, false, pts[0].Pressure) / 2, c);
                continue;
            }
            for (int i = 1; i < pts.Count; i++)
            {
                float w = (Stroke.WidthFor(s.Width, false, pts[i - 1].Pressure) + Stroke.WidthFor(s.Width, false, pts[i].Pressure)) / 2;
                page.Line(pts[i - 1].Position, pts[i].Position, w, c);
            }
        }
        page.Pop();
        page.EndClip();
        return n;
    }

    public const float ConstructionOpacity = 0.55f;

    public static bool IsConstruction(Stroke s) => s.Smart?.Style.Construction == true;

    /// <summary>Construction lines are half the pen's width, and never under a hairline.</summary>
    public static float ConstructionWidth(float width) => MathF.Max(0.6f, width * 0.5f);

    /// <summary>
    /// Print colours: light becomes dark and dark becomes light while hues stay (white ink turns black,
    /// orange stays orange-ish). Same maths as an invert followed by a 180° hue rotation (SVG feColorMatrix),
    /// which is what the background picture gets in the app.
    /// </summary>
    public static uint PrintColour(uint argb)
    {
        float r = 1 - ((argb >> 16) & 255) / 255f, g = 1 - ((argb >> 8) & 255) / 255f, b = 1 - (argb & 255) / 255f;
        var m = HueRotate180;
        float r2 = m[0] * r + m[1] * g + m[2] * b;
        float g2 = m[3] * r + m[4] * g + m[5] * b;
        float b2 = m[6] * r + m[7] * g + m[8] * b;
        static uint B(float v) => (uint)Math.Clamp(MathF.Round(v * 255), 0, 255);
        return (argb & 0xFF000000) | (B(r2) << 16) | (B(g2) << 8) | B(b2);
    }

    /// <summary>The feColorMatrix hueRotate(180°) matrix, row major.</summary>
    public static readonly float[] HueRotate180 = BuildHueRotate(180);

    private static float[] BuildHueRotate(float degrees)
    {
        float a = degrees * MathF.PI / 180, c = MathF.Cos(a), s = MathF.Sin(a);
        return
        [
            0.213f + c * 0.787f - s * 0.213f, 0.715f - c * 0.715f - s * 0.715f, 0.072f - c * 0.072f + s * 0.928f,
            0.213f - c * 0.213f + s * 0.143f, 0.715f + c * 0.285f + s * 0.140f, 0.072f - c * 0.072f - s * 0.283f,
            0.213f - c * 0.213f - s * 0.787f, 0.715f - c * 0.715f + s * 0.715f, 0.072f + c * 0.928f + s * 0.072f,
        ];
    }
}
