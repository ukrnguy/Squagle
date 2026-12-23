using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;
using Squagle.Calc;
using Squagle.Ink;
using Squagle.Pages;
using Windows.UI;
using L = Squagle.Calc.SceneLayout;

namespace Squagle.Rendering;

/// <summary>
/// Draws a moving scene as part of the sheet: 1 px sheet lines on the grid, drafting lettering, no panel behind it.
/// In the block's own coordinates.
/// </summary>
internal static class SceneRenderer
{
    private const float G = PageGeometry.GridSpacing, Size = 0.62f * G, Pad = 0.4f * G;
    private static readonly Color Rule = Color.FromArgb(255, 0x5A, 0x57, 0x50);
    private static readonly Color Muted = Color.FromArgb(255, 0x9C, 0x98, 0x90);
    private static readonly Color Dimension = Color.FromArgb(255, 0xE0, 0xA8, 0x2E);
    private static readonly CanvasStrokeStyle Round = new() { LineJoin = CanvasLineJoin.Round, StartCap = CanvasCapStyle.Round, EndCap = CanvasCapStyle.Round };
    private static readonly CanvasStrokeStyle Dashed = new() { DashStyle = CanvasDashStyle.Dash };

    private static CanvasTextFormat? _format;

    /// <summary>The sheet's lettering, or Segoe UI when the font file can't be opened.</summary>
    private static CanvasTextFormat Format
    {
        get
        {
            if (_format is not null) return _format;
            var f = new CanvasTextFormat { FontFamily = PaperRenderer.IsoFont, FontSize = Size, WordWrapping = CanvasWordWrapping.NoWrap };
            try { using var probe = new CanvasTextLayout(CanvasDevice.GetSharedDevice(), "0", f, 1000, 100); }
            catch (Exception) { f = new CanvasTextFormat { FontFamily = "Segoe UI", FontSize = Size, WordWrapping = CanvasWordWrapping.NoWrap }; }
            return _format = f;
        }
    }

    private static float Width(string text)
    {
        if (text.Length == 0) return 0;
        using var layout = new CanvasTextLayout(CanvasDevice.GetSharedDevice(), text, Format, 100000, 1000);
        return (float)layout.LayoutBounds.Width;
    }

    /// <param name="was">The scene before a number was tried: its bend stays as a dashed line, its answers struck through.</param>
    /// <param name="hide">Guess first: the new answers and bend wait for the pen to lift.</param>
    public static void Draw(CanvasDrawingSession ds, SceneContent c, Color ink, SceneResult now, SceneResult? was = null, bool hide = false)
    {
        Picture(ds, ink, now, was, hide, labels: true);
        ds.DrawRectangle(0, 0, c.Width, c.Height, Rule, 1);
        ds.DrawLine(0, L.PictureHeight, c.Width, L.PictureHeight, Rule, 1);
        ds.DrawLine(L.Middle, L.PictureHeight, L.Middle, c.Height, Rule, 1);
        for (float y = L.PictureHeight + L.Row; y < c.Height - 1; y += L.Row) ds.DrawLine(0, y, c.Width, y, Color.FromArgb(0x60, Rule.R, Rule.G, Rule.B), 1);

        for (int i = 0; i < now.Givens.Count; i++)
        {
            var g = now.Givens[i];
            Text(ds, g.Text, Pad, RowMiddle(i), g.Missing || g.SourceLine < 0 ? Muted : ink);
        }
        for (int i = 0; i < now.Answers.Count; i++)
        {
            var a = now.Answers[i];
            string? before = was?.Answers[i].Text;
            bool changed = was is not null && before != a.Text;
            float y = RowMiddle(i);
            string shown = a.Text is null || changed && hide ? "?" : a.Text;
            float x = c.Width - Pad - Width(shown);
            Text(ds, a.Name, L.Middle + Pad, y, ink);
            Text(ds, shown, x, y, a.Text is null ? Muted : BlockRenderer.ResultColor);
            if (!changed || before is null) continue;
            float w = Width(before), at = x - Pad - w;
            if (at < L.Middle + Pad * 2 + Width(a.Name)) continue; // no room: the new value alone
            Text(ds, before, at, y, Muted);
            ds.DrawLine(at - 2, y, at + w + 2, y, Muted, 1);
        }
    }

    private static float RowMiddle(int row) => L.PictureHeight + (row + 0.5f) * L.Row;

    /// <summary>The picture alone; without labels it is the small one in the Insert menu.</summary>
    public static void Picture(CanvasDrawingSession ds, Color ink, SceneResult now, SceneResult? was, bool hide, bool labels)
    {
        double limit = L.Limit(now.Kind), factor = Scenes.Exaggeration(now, limit, was);
        if (labels && now.Note is { } note) Text(ds, note, now.Kind == SceneKind.Spring ? 9 * G : Pad, 0.6f * G, Muted);
        if (now.Kind == SceneKind.Spring) Spring(ds, ink, now, was, hide, labels, factor);
        else Beam(ds, ink, now, was, hide, labels, factor);
    }

    private static void Beam(CanvasDrawingSession ds, Color ink, SceneResult now, SceneResult? was, bool hide, bool labels, double factor)
    {
        const float left = L.BeamLeft, right = L.BeamRight, y0 = L.BeamY;
        ds.DrawLine(left, y0, right, y0, Rule, 1, Dashed);
        if (now.Kind == SceneKind.Beam)
        {
            Support(ds, new Vector2(left, y0), ink, roller: false);
            Support(ds, new Vector2(right, y0), ink, roller: true);
        }
        else
        {
            ds.DrawLine(left, y0 - 1.5f * G, left, y0 + 1.5f * G, ink, 1.6f);
            for (int i = 0; i <= 6; i++) ds.DrawLine(left, y0 + (i * 0.5f - 1.5f) * G, left - 0.4f * G, y0 + (i * 0.5f - 1.1f) * G, ink, 1);
        }

        if (was is not null) Curve(ds, L.BeamLine(was, factor), Muted, 1.2f, Dashed);
        var beam = L.BeamLine(hide && was is not null ? was : now, factor);
        Curve(ds, beam, ink, 2.4f, Round);
        var tip = L.LoadPoint(now, beam);
        var tail = tip + new Vector2(0, now.LoadUp ? L.Arrow : -L.Arrow);
        ArrowTo(ds, tail, tip, Dimension);
        if (!labels) return;

        Middle(ds, Label(now, "P"), new Vector2(tail.X, tail.Y + (now.LoadUp ? 0.5f : -0.5f) * G), Dimension);
        string drawn = Scenes.ExaggerationText(now, factor);
        Text(ds, drawn, L.Width - Pad - Width(drawn), 0.6f * G, Muted);
        if (now.Kind == SceneKind.Beam && now.LoadAt > 0.02) Across(ds, left, tip.X, 7.2f * G, Label(now, "a"));
        Across(ds, left, right, 8.2f * G, Label(now, "L"));
    }

    private static void Spring(CanvasDrawingSession ds, Color ink, SceneResult now, SceneResult? was, bool hide, bool labels, double factor)
    {
        const float x = L.SpringX, top = L.SpringTop, rest = top + L.SpringRest, half = L.MassSize / 2;
        ds.DrawLine(x - 2 * G, top, x + 2 * G, top, ink, 1.6f);
        for (int i = 0; i < 8; i++) ds.DrawLine(x + (i * 0.5f - 2) * G, top, x + (i * 0.5f - 1.6f) * G, top - 0.4f * G, ink, 1);
        ds.DrawLine(x - half, rest, x + 5 * G, rest, Rule, 1, Dashed);
        if (was is not null)
        {
            float old = rest + L.Stretch(was, factor);
            ds.DrawRectangle(x - half, old, L.MassSize, L.MassSize, Muted, 1.2f, Dashed);
        }
        float end = rest + L.Stretch(hide && was is not null ? was : now, factor);
        const int coils = 12;
        var coil = new List<Vector2> { new(x, top), new(x, top + 0.3f * G) };
        float from = top + 0.3f * G, to = end - 0.3f * G;
        for (int i = 0; i < coils; i++) coil.Add(new(x + (i % 2 == 0 ? 0.45f : -0.45f) * G, from + (to - from) * (i + 0.5f) / coils));
        coil.Add(new(x, to));
        coil.Add(new(x, end));
        Curve(ds, coil, ink, 1.6f, Round);
        ds.DrawRectangle(x - half, end, L.MassSize, L.MassSize, ink, 2);
        if (!labels) return;
        Middle(ds, Label(now, "m"), new Vector2(x, end + half), ink);
        Text(ds, Label(now, "k"), x + 0.8f * G, (top + rest) / 2, Dimension);
        if (end - rest < 2) return;
        float dx = x + 2 * G;
        ds.DrawLine(x + half, end, dx + 0.4f * G, end, Dimension, 1);
        ArrowTo(ds, new Vector2(dx, rest), new Vector2(dx, end), Dimension);
        Text(ds, "stretch", dx + 0.4f * G, (rest + end) / 2, Dimension);
    }

    private static string Label(SceneResult s, string name) => s.Labels.TryGetValue(name, out var v) ? $"{name} = {v}" : name;

    private static void Curve(CanvasDrawingSession ds, IReadOnlyList<Vector2> pts, Color color, float width, CanvasStrokeStyle style)
    {
        using var b = new CanvasPathBuilder(ds);
        b.BeginFigure(pts[0]);
        for (int i = 1; i < pts.Count; i++) b.AddLine(pts[i]);
        b.EndFigure(CanvasFigureLoop.Open);
        using var path = CanvasGeometry.CreatePath(b);
        ds.DrawGeometry(path, color, width, style);
    }

    private static void ArrowTo(CanvasDrawingSession ds, Vector2 tail, Vector2 tip, Color color)
    {
        if (Vector2.Distance(tail, tip) < 1) return;
        var dir = Vector2.Normalize(tip - tail);
        var side = new Vector2(-dir.Y, dir.X);
        float head = MathF.Min(0.5f * G, Vector2.Distance(tail, tip));
        ds.DrawLine(tail, tip - dir * head * 0.8f, color, 1.6f);
        using var geo = CanvasGeometry.CreatePolygon(ds, [tip, tip - dir * head + side * head * 0.35f, tip - dir * head - side * head * 0.35f]);
        ds.FillGeometry(geo, color);
    }

    private static void Support(CanvasDrawingSession ds, Vector2 at, Color ink, bool roller)
    {
        float w = 0.5f * G, h = roller ? 0.7f * G : G, ground = at.Y + G;
        using var tri = CanvasGeometry.CreatePolygon(ds, [at, at + new Vector2(-w, h), at + new Vector2(w, h)]);
        ds.DrawGeometry(tri, ink, 1.4f);
        if (roller)
            foreach (float dx in new[] { -0.25f, 0.25f }) ds.DrawCircle(at.X + dx * G, at.Y + 0.85f * G, 0.15f * G, ink, 1.2f);
        ds.DrawLine(at.X - 0.8f * G, ground, at.X + 0.8f * G, ground, ink, 1.4f);
        for (int i = 0; i < 4; i++) ds.DrawLine(at.X + (i * 0.4f - 0.6f) * G, ground, at.X + (i * 0.4f - 0.8f) * G, ground + 0.25f * G, ink, 1);
    }

    /// <summary>A dimension across the picture, its value in a gap in the line, or beside a line too short for it.</summary>
    private static void Across(CanvasDrawingSession ds, float a, float b, float y, string text)
    {
        foreach (float x in new[] { a, b }) ds.DrawLine(x, y - 0.4f * G, x, y + 0.3f * G, Dimension, 1);
        float w = Width(text) + 0.6f * G, mid = (a + b) / 2;
        if (b - a > w + 1.2f * G)
        {
            ArrowTo(ds, new Vector2(mid - w / 2, y), new Vector2(a, y), Dimension);
            ArrowTo(ds, new Vector2(mid + w / 2, y), new Vector2(b, y), Dimension);
            Middle(ds, text, new Vector2(mid, y), Dimension);
            return;
        }
        ds.DrawLine(a, y, b, y, Dimension, 1);
        Text(ds, text, b + 0.3f * G, y, Dimension);
    }

    private static void Middle(CanvasDrawingSession ds, string text, Vector2 at, Color color) => Text(ds, text, at.X - Width(text) / 2, at.Y, color);

    /// <summary>Text starting at x, centred on a height.</summary>
    private static void Text(CanvasDrawingSession ds, string text, float x, float middle, Color color)
    {
        if (text.Length == 0) return;
        using var layout = new CanvasTextLayout(ds, text, Format, 100000, 1000);
        ds.DrawTextLayout(layout, x, middle - (float)layout.LayoutBounds.Height / 2, color);
    }

    /// <summary>Where the numbers written in the scene are, in the order <see cref="NumberTokens.Find"/> lists them.</summary>
    public static IReadOnlyList<RectF> NumberBoxes(SceneContent c, int? only)
    {
        float bar = Width("|");
        float To(string text) => Width(text + "|") - bar; // a trailing space has no width on its own
        return NumberTokens.Find(c.Source).Where((_, i) => only is null || i == only).Select(t =>
        {
            int lineStart = t.Start == 0 ? 0 : c.Source.LastIndexOf('\n', t.Start - 1) + 1;
            int row = c.Source.AsSpan(0, t.Start).Count('\n');
            // Lines are drawn without the spaces before them.
            while (lineStart < t.Start && char.IsWhiteSpace(c.Source[lineStart])) lineStart++;
            float x = To(c.Source[lineStart..t.Start]);
            return new RectF(Pad + x, L.PictureHeight + row * L.Row + 0.1f * G, To(c.Source[lineStart..t.End]) - x, 0.8f * G);
        }).ToList();
    }
}
