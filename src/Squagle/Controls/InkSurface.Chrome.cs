using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Text;
using Squagle.Ink;
using Squagle.Pages;
using Squagle.Precision;
using Windows.UI;

namespace Squagle.Controls;

// Engineering look v2 on the canvas: 18 px rulers on the top and left edges with an orange marker that follows
// the pen, a thin CAD crosshair with a coordinate tag while the pen hovers, and live W and H dimension lines
// along a selection. All of it is drawn in screen space over the page and never touches ink.
public sealed partial class InkSurface
{
    public const float RulerSize = 18;
    private static readonly Color RulerFill = Color.FromArgb(255, 0x16, 0x15, 0x13);
    private static readonly Color RulerLine = Color.FromArgb(255, 0x2C, 0x2A, 0x27);
    private static readonly Color RulerMinor = Color.FromArgb(255, 0x5C, 0x58, 0x53);
    private static readonly Color RulerMajor = Color.FromArgb(255, 0x9C, 0x98, 0x90);
    private static readonly Color Crosshair = Color.FromArgb(0xB0, 0x9C, 0x98, 0x90);
    private static readonly CanvasTextFormat RulerText = new() { FontSize = 9, FontFamily = "Segoe UI" };
    private static readonly CanvasTextFormat TagText = new() { FontSize = 11, FontFamily = "Consolas" };

    /// <summary>Rulers on the top and left canvas edges (on by default).</summary>
    public bool ShowRulers { get; set; } = true;

    private bool _crosshairShown;

    /// <summary>The CAD crosshair shows while the pen hovers with a drawing tool (not the eraser, not mid-stroke).</summary>
    private bool ShowsCrosshair() =>
        _gesture == Gesture.None && _penInRange && _hoverScreen is not null && _hoverEffectiveTool != InkTool.Eraser;

    private void DrawCrosshair(CanvasDrawingSession ds)
    {
        _crosshairShown = false;
        if (!ShowsCrosshair() || _hoverScreen is not { } p) return;
        const float arm = 24, gap = 4;
        ds.DrawLine(p.X - arm, p.Y, p.X - gap, p.Y, Crosshair, 1);
        ds.DrawLine(p.X + gap, p.Y, p.X + arm, p.Y, Crosshair, 1);
        ds.DrawLine(p.X, p.Y - arm, p.X, p.Y - gap, Crosshair, 1);
        ds.DrawLine(p.X, p.Y + gap, p.X, p.Y + arm, Crosshair, 1);
        var w = _view.ToWorld(p);
        string text = $"{NumberFormat.Sig3(w.X / PageGeometry.DipsPerMm)}, {NumberFormat.Sig3(w.Y / PageGeometry.DipsPerMm)}";
        using var layout = new CanvasTextLayout(ds, text, TagText, 200, 20);
        var b = layout.LayoutBounds;
        // Above-left of the tip: a right hand covers below-right.
        float tw = (float)b.Width + 8, th = (float)b.Height + 4;
        float x = p.X - arm - tw, y = p.Y - arm - th;
        ds.FillRectangle(x, y, tw, th, Color.FromArgb(0xE6, 0x0E, 0x0D, 0x0C));
        ds.DrawTextLayout(layout, x + 4, y + 2, RulerMajor);
        _crosshairShown = true;
    }

    private void DrawRulers(CanvasDrawingSession ds)
    {
        if (!ShowRulers) return;
        float w = (float)ActualWidth, h = (float)ActualHeight;
        if (w <= RulerSize || h <= RulerSize) return;
        ds.FillRectangle(0, 0, w, RulerSize, RulerFill);
        ds.FillRectangle(0, 0, RulerSize, h, RulerFill);
        ds.DrawLine(RulerSize, RulerSize - 0.5f, w, RulerSize - 0.5f, RulerLine, 1);
        ds.DrawLine(RulerSize - 0.5f, RulerSize, RulerSize - 0.5f, h, RulerLine, 1);

        // Ticks only make sense when the page isn't rotated.
        if (MathF.Abs(_view.Rotation) < 0.0001f)
        {
            var origin = _view.ToScreen(Vector2.Zero);
            foreach (var t in RulerTicks.For(origin.X, _view.Scale, RulerSize, w))
            {
                float len = t.Major ? 8 : 4;
                ds.DrawLine(t.Screen, RulerSize - len, t.Screen, RulerSize, t.Major ? RulerMajor : RulerMinor, 1);
                if (t.Label is { } label) ds.DrawText(label, t.Screen + 2, 0, RulerMajor, RulerText);
            }
            foreach (var t in RulerTicks.For(origin.Y, _view.Scale, RulerSize, h))
            {
                float len = t.Major ? 8 : 4;
                ds.DrawLine(RulerSize - len, t.Screen, RulerSize, t.Screen, t.Major ? RulerMajor : RulerMinor, 1);
                if (t.Label is { } label)
                {
                    var old = ds.Transform;
                    ds.Transform = Matrix3x2.CreateRotation(-MathF.PI / 2, new Vector2(1, t.Screen - 2)) * old;
                    ds.DrawText(label, 1, t.Screen - 2, RulerMajor, RulerText);
                    ds.Transform = old;
                }
            }
        }

        // The pen's position, marked on both rulers.
        if ((_hoverScreen ?? _readout) is { } p)
        {
            if (p.X > RulerSize) ds.FillRectangle(p.X - 1, 0, 2, RulerSize, Orange);
            if (p.Y > RulerSize) ds.FillRectangle(0, p.Y - 1, RulerSize, 2, Orange);
        }
        ds.FillRectangle(0, 0, RulerSize, RulerSize, RulerFill);
    }

    /// <summary>W and H as yellow ISO-style dimension lines above and left of the selection, in mm.</summary>
    private void DrawSelectionDims(CanvasDrawingSession ds)
    {
        if (_selection.Count == 0) return;
        bool transforming = _gesture == Gesture.MoveSelection;
        if (transforming && _selMode == SelectMode.Handle) return;
        var m = transforming ? _selMatrix : Matrix3x2.Identity;
        var frame = transforming ? _selBounds : InkDocument.Union(_selection);
        if (frame.IsEmpty) return;
        var corners = FrameCorners(frame).Select(p => _view.ToScreen(Vector2.Transform(p, m))).ToArray();
        var box = RectF.Bounds(corners);
        if (box.Width < 24 || box.Height < 24) return;
        var worldSize = RectF.Bounds(FrameCorners(frame).Select(p => Vector2.Transform(p, m)).ToArray());
        float off = 18;
        DimLine(ds, new Vector2(box.X, box.Y - off), new Vector2(box.Right, box.Y - off), new Vector2(0, 1),
            "W " + NumberFormat.Sig3(worldSize.Width / PageGeometry.DipsPerMm));
        DimLine(ds, new Vector2(box.X - off, box.Y), new Vector2(box.X - off, box.Bottom), new Vector2(1, 0),
            "H " + NumberFormat.Sig3(worldSize.Height / PageGeometry.DipsPerMm));
    }

    private static void DimLine(CanvasDrawingSession ds, Vector2 a, Vector2 b, Vector2 toObject, string text)
    {
        var dir = Vector2.Normalize(b - a);
        var n = new Vector2(-dir.Y, dir.X);
        // Extension lines back toward the object, the dimension line, and closed arrowheads (ISO 129).
        ds.DrawLine(a - toObject * 4, a + toObject * 14, Yellow, 1);
        ds.DrawLine(b - toObject * 4, b + toObject * 14, Yellow, 1);
        ds.DrawLine(a, b, Yellow, 1);
        foreach (var (tip, d) in new[] { (a, dir), (b, -dir) })
        {
            var back = tip + d * 7;
            using var geo = Microsoft.Graphics.Canvas.Geometry.CanvasGeometry.CreatePolygon(ds,
                [tip, back + n * 2.2f, back - n * 2.2f]);
            ds.FillGeometry(geo, Yellow);
        }
        using var layout = new CanvasTextLayout(ds, text, TagText, 200, 20);
        var lb = layout.LayoutBounds;
        var mid = (a + b) / 2;
        float tw = (float)lb.Width + 6, th = (float)lb.Height + 2;
        bool vertical = MathF.Abs(dir.Y) > 0.5f;
        float x = vertical ? mid.X - tw - 2 : mid.X - tw / 2;
        float y = vertical ? mid.Y - th / 2 : mid.Y - th - 1;
        ds.FillRectangle(x, y, tw, th, Color.FromArgb(0xE6, 0x0E, 0x0D, 0x0C));
        ds.DrawTextLayout(layout, x + 3, y + 1, Yellow);
    }
}
