using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Squagle.Calc;
using Squagle.Ink;
using Squagle.Pages;
using Windows.UI;
using L = Squagle.Calc.Graph3DLayout;

namespace Squagle.Rendering;

/// <summary>
/// Draws a 3D graph as part of the sheet: 1 px sheet lines on the grid, drafting lettering, no panel behind it. In
/// the block's own coordinates.
/// </summary>
internal static class View3DRenderer
{
    private const float G = PageGeometry.GridSpacing, Text = 0.62f * G, Pad = 0.4f * G;
    private static readonly Color Rule = Color.FromArgb(255, 0x5A, 0x57, 0x50);
    private static readonly Color Muted = Color.FromArgb(255, 0x9C, 0x98, 0x90);
    private static readonly Color Dimension = Color.FromArgb(255, 0xE0, 0xA8, 0x2E);
    private static readonly Color Active = Color.FromArgb(255, 0xD0, 0x5D, 0x28);
    private static readonly Color Light = Color.FromArgb(255, 0xE8, 0xE6, 0xE1);
    private static readonly Color Dark = Color.FromArgb(255, 0x17, 0x16, 0x14);

    /// <summary>One colour from dark (low) to light (high), in steps so the pictures reuse them.</summary>
    private static readonly (Color Fill, Color Line)[] Ramp = Enumerable.Range(0, 65).Select(i =>
    {
        var c = Mix(i / 64f);
        return (c, Color.FromArgb(255, (byte)(c.R * 0.72f), (byte)(c.G * 0.72f), (byte)(c.B * 0.72f)));
    }).ToArray();

    private static Color Mix(float t)
    {
        Vector3 low = new(0x2B, 0x40, 0x57), middle = new(0x4F, 0x86, 0xB8), high = new(0xDC, 0xE6, 0xEE);
        var c = t < 0.5f ? Vector3.Lerp(low, middle, t * 2) : Vector3.Lerp(middle, high, t * 2 - 1);
        return Color.FromArgb(255, (byte)c.X, (byte)c.Y, (byte)c.Z);
    }

    /// <summary>The graph asleep on the page.</summary>
    public static void Draw(CanvasDrawingSession ds, Graph3DContent c, Color ink, SurfaceSpec spec) =>
        Draw(ds, ink, spec, c.View, awake: false, Surface.Fine, spec.Surface?.Z);

    /// <summary>The graph while a number it uses is dragged: coarse, on one height scale with the old surface so it is seen to move.</summary>
    public static void DrawChanged(CanvasDrawingSession ds, Graph3DContent c, Color ink, SurfaceSpec now, SurfaceSpec was, bool hide)
    {
        var range = (hide ? was : now).Surface?.Z;
        if (!hide && range is { } a && was.Surface?.Z is { } b) range = (Math.Min(a.Min, b.Min), Math.Max(a.Max, b.Max));
        Draw(ds, ink, hide ? was : now, c.View, awake: false, Surface.Coarse, range);
    }

    /// <param name="along">Patches along each side: fewer while it turns.</param>
    /// <param name="range">The heights shown.</param>
    public static void Draw(CanvasDrawingSession ds, Color ink, SurfaceSpec spec, View3D view, bool awake, int along, (double Min, double Max)? range)
    {
        var z = range ?? (-1, 1);
        using (ds.CreateLayer(1, new Windows.Foundation.Rect(0, 0, L.Width, L.PictureHeight)))
        {
            foreach (var (a, b) in L.Box(view)) ds.DrawLine(a, b, Rule, 1);
            if (spec.Surface is { } surface)
            {
                var corners = new Vector2[4];
                foreach (var p in surface.Patches(view, along, z))
                {
                    (corners[0], corners[1], corners[2], corners[3]) = (L.At(view, p.A), L.At(view, p.B), L.At(view, p.C), L.At(view, p.D));
                    var (fill, line) = Ramp[(int)(Math.Clamp(p.Height, 0, 1) * (Ramp.Length - 1))];
                    using var shape = CanvasGeometry.CreatePolygon(ds, corners);
                    ds.FillGeometry(shape, fill);
                    ds.DrawGeometry(shape, line, 0.5f);
                }
            }
            foreach (var axis in L.Axes(view, spec, z)) Label(ds, axis);
        }

        ds.DrawLine(0, L.PictureHeight, L.Width, L.PictureHeight, Rule, 1);
        float room = (awake ? L.Smaller.X : L.Width) - 2 * Pad, middle = L.PictureHeight + 0.5f * G;
        bool ok = spec.Errors.Count == 0;
        SheetFont.Draw(ds, Fitted(ok ? spec.Label : "Worth another look: " + spec.Errors[0], room), new Vector2(Pad, middle), ok ? ink : Dimension, Text);
        if (awake) Controls(ds, view, ink);
        ds.DrawRectangle(0, 0, L.Width, L.Height, awake ? Active : Rule, awake ? 1.6f : 1);
    }

    /// <summary>The zoom cells and the corner cube of an awake picture.</summary>
    internal static void Controls(CanvasDrawingSession ds, View3D view, Color ink)
    {
        foreach (var (cell, sign) in new[] { (L.Smaller, "−"), (L.Larger, "+") })
        {
            ds.DrawLine(cell.X, cell.Y, cell.X, cell.Bottom, Rule, 1);
            SheetFont.Draw(ds, sign, cell.Center, ink, 0.8f * G, centred: true);
        }
        Cube(ds, view);
    }

    private static void Label(CanvasDrawingSession ds, Axis3D axis)
    {
        if (!axis.Readable) return;
        ds.DrawLine(axis.From, axis.To, Muted, 1);
        string low = Calculator.Format(Rounded(axis.Min)), high = Calculator.Format(Rounded(axis.Max));
        // Far enough out that the widest of them clears the edge.
        float Off(string s) => 0.6f * G + MathF.Abs(axis.Out.X) * SheetFont.Width(s, Text) / 2;
        SheetFont.Draw(ds, low, Vector2.Lerp(axis.From, axis.To, 0.06f) + axis.Out * Off(low), Muted, Text, centred: true);
        SheetFont.Draw(ds, high, Vector2.Lerp(axis.From, axis.To, 0.94f) + axis.Out * Off(high), Muted, Text, centred: true);
        SheetFont.Draw(ds, axis.Name, Vector2.Lerp(axis.From, axis.To, 0.5f) + axis.Out * Off(axis.Name), Dimension, 0.75f * G, centred: true);
    }

    /// <summary>Three figures are enough beside an axis.</summary>
    private static double Rounded(double v) => v == 0 || !double.IsFinite(v) ? v
        : double.Parse(v.ToString("G3", System.Globalization.CultureInfo.InvariantCulture), System.Globalization.CultureInfo.InvariantCulture);

    private static void Cube(CanvasDrawingSession ds, View3D view)
    {
        foreach (var side in Enum.GetValues<ViewSide>())
        {
            var face = L.CubeFace(side);
            bool here = view.IsFrom(side);
            using var shape = CanvasGeometry.CreatePolygon(ds, face);
            ds.FillGeometry(shape, here ? Light : PaperRenderer.Paper);
            ds.DrawGeometry(shape, Muted, 1);
            SheetFont.Draw(ds, side.ToString()[..1], (face[0] + face[2]) / 2, here ? Dark : Light, Text, centred: true);
        }
    }

    internal static string Fitted(string text, float room)
    {
        if (SheetFont.Width(text, Text) <= room) return text;
        int keep = text.Length;
        while (keep > 1 && SheetFont.Width(text[..keep] + "...", Text) > room) keep = Math.Min(keep - 1, keep * 9 / 10);
        return text[..keep] + "...";
    }
}
