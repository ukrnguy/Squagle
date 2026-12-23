using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Squagle.Calc;
using Squagle.Ink;
using Squagle.Pages;
using Windows.UI;
using L = Squagle.Calc.Scene3DLayout;

namespace Squagle.Rendering;

/// <summary>
/// Puts a 3D picture of vectors and solids on the sheet: what <see cref="Scene3DLayout"/> worked out, in the sheet's
/// lines and lettering, with its ruled table. In the block's own coordinates.
/// </summary>
internal static class Scene3DRenderer
{
    private const float G = PageGeometry.GridSpacing, Text = 0.62f * G, Pad = 0.4f * G;
    private static readonly Color Rule = Color.FromArgb(255, 0x5A, 0x57, 0x50);
    private static readonly Color Muted = Color.FromArgb(255, 0x9C, 0x98, 0x90);
    private static readonly Color Dimension = Color.FromArgb(255, 0xE0, 0xA8, 0x2E);
    private static readonly Color Accent = Color.FromArgb(255, 0xD0, 0x5D, 0x28);
    private static readonly Color Light = Color.FromArgb(255, 0xE8, 0xE6, 0xE1);
    private static readonly CanvasStrokeStyle Dots = new() { CustomDashStyle = [1, 3] };
    private static readonly CanvasStrokeStyle Dashes = new() { CustomDashStyle = [4, 3] };
    private static readonly CanvasStrokeStyle Round = new() { LineJoin = CanvasLineJoin.Round };

    private static Color ColorOf(Tone tone) => tone switch
    {
        Tone.Vector or Tone.Edge => Light,
        Tone.Cross or Tone.Dimension or Tone.Guide => Dimension,
        Tone.Sum or Tone.Handle => Accent,
        Tone.Face => Color.FromArgb(0x21, Light.R, Light.G, Light.B),
        Tone.FaceLight => Color.FromArgb(0x38, Light.R, Light.G, Light.B),
        _ => Muted,
    };

    /// <summary>The picture asleep on the page.</summary>
    public static void Draw(CanvasDrawingSession ds, Scene3DContent c, Scene3D scene) =>
        Draw(ds, c, scene, scene, L.Picture(scene, c.View, Frame3D.Around(scene)), awake: false);

    /// <summary>The picture while a number it uses is dragged: the old one stays dashed, on one scale with the new.</summary>
    public static void DrawChanged(CanvasDrawingSession ds, Scene3DContent c, Scene3D now, Scene3D was, bool hide)
    {
        var frame = Frame3D.Around(now, was);
        Draw(ds, c, now, was, hide ? L.Picture(was, c.View, frame) : L.Picture(now, c.View, frame, old: was), awake: false, hide);
    }

    /// <summary>The picture while it is turned or a tip is dragged.</summary>
    public static void DrawAwake(CanvasDrawingSession ds, Scene3DContent c, Scene3D scene, Frame3D frame, (int Line, int Axis)? held) =>
        Draw(ds, c, scene, scene, L.Picture(scene, c.View, frame, awake: true, held: held), awake: true);

    /// <param name="hide">Guess first: values that differ from the old ones show "?".</param>
    private static void Draw(CanvasDrawingSession ds, Scene3DContent c, Scene3D scene, Scene3D was, List<Mark3D> marks, bool awake, bool hide = false)
    {
        using (ds.CreateLayer(1, new Windows.Foundation.Rect(0, 0, L.Width, L.PictureHeight)))
        {
            foreach (var mark in marks) Draw(ds, mark);
            if (scene.Errors.Count > 0)
                SheetFont.Draw(ds, View3DRenderer.Fitted("Worth another look: " + scene.Errors[0], L.Width - 2 * Pad), new Vector2(Pad, L.PictureHeight - 0.6f * G), Dimension, Text);
        }

        for (float y = L.PictureHeight; y < c.Height - 1; y += L.Row) ds.DrawLine(0, y, c.Width, y, Rule, 1);
        var before = hide ? L.Table(was) : null;
        var cells = L.Table(scene);
        for (int i = 0; i < cells.Count; i++)
        {
            var cell = cells[i];
            // The zoom cells take the end of the first row.
            if (awake && cell.Row == 0 && cell.X + Pad + SheetFont.Width(cell.Text, Text) > Graph3DLayout.Smaller.X) continue;
            bool secret = before is not null && (i >= before.Count || before[i].Text != cell.Text);
            var color = cell.Heading ? Muted : cell.X > 0 ? BlockRenderer.ResultColor : cell.Role == VectorRole.Sum ? Accent : Light;
            SheetFont.Draw(ds, secret ? "?" : View3DRenderer.Fitted(cell.Text, cell.Room - Pad), new Vector2(cell.X + Pad, L.PictureHeight + (cell.Row + 0.5f) * L.Row), color, Text);
        }
        if (awake) View3DRenderer.Controls(ds, c.View, Light);
        ds.DrawRectangle(0, 0, c.Width, c.Height, awake ? Accent : Rule, awake ? 1.6f : 1);
    }

    private static void Draw(CanvasDrawingSession ds, Mark3D mark)
    {
        var color = ColorOf(mark.Tone);
        switch (mark)
        {
            case Line3D { Points: [var a, var b] } l:
                ds.DrawLine(a, b, color, l.Width, StyleOf(l.Dash));
                break;
            case Line3D l:
            {
                using var path = new CanvasPathBuilder(ds);
                path.BeginFigure(l.Points[0]);
                foreach (var p in l.Points.AsSpan(1)) path.AddLine(p);
                path.EndFigure(CanvasFigureLoop.Open);
                using var shape = CanvasGeometry.CreatePath(path);
                ds.DrawGeometry(shape, color, l.Width, StyleOf(l.Dash));
                break;
            }
            case Fill3D f:
            {
                using var shape = CanvasGeometry.CreatePolygon(ds, f.Points);
                ds.FillGeometry(shape, color);
                break;
            }
            case Word3D w:
                SheetFont.Draw(ds, w.Text, w.At, color, Text, centred: true);
                break;
        }
    }

    private static CanvasStrokeStyle StyleOf(Dash dash) => dash switch { Dash.Dots => Dots, Dash.Dashes => Dashes, _ => Round };
}
