using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Text;
using Windows.UI;

namespace Squagle.Rendering;

/// <summary>
/// The sheet's drafting lettering (ISO 3098: osifont, LGPL with font exception). The font file is opened once, by
/// <see cref="Open"/> before the UI starts: opening it makes a blocking Windows call that lets window messages in, and
/// in the middle of a frame that draws a second frame inside the first, or makes XAML end the app (0xc000027b). So
/// there is one format for every size, and text is scaled to the size asked for.
/// </summary>
internal static class SheetFont
{
    private const float Base = 20;
    private static CanvasTextFormat? _format;

    private static CanvasTextFormat Format => _format ??= Load();

    /// <summary>Opens the font. Call it before XAML starts.</summary>
    public static void Open() => _ = Format;

    private static CanvasTextFormat Load()
    {
        // The app may be unpackaged, so the font is named by its file path.
        foreach (var family in new[] { Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts", "osifont-lgpl3fe.ttf") + "#osifont", "Segoe UI" })
        {
            var format = new CanvasTextFormat { FontFamily = family, FontSize = Base, WordWrapping = CanvasWordWrapping.NoWrap };
            try
            {
                using var opened = new CanvasTextLayout(CanvasDevice.GetSharedDevice(), "0", format, 1000, 100);
                return format;
            }
            catch (Exception ex) { App.LogCrash("sheet font " + family, ex); }
        }
        return new CanvasTextFormat { FontSize = Base, WordWrapping = CanvasWordWrapping.NoWrap };
    }

    public static float Width(string text, float size)
    {
        if (text.Length == 0) return 0;
        using var layout = new CanvasTextLayout(CanvasDevice.GetSharedDevice(), text, Format, 100000, 1000);
        return (float)layout.LayoutBounds.Width * size / Base;
    }

    /// <summary>Text starting at a point (or centred on it sideways), centred on its height.</summary>
    public static void Draw(CanvasDrawingSession ds, string text, Vector2 at, Color color, float size, bool centred = false)
    {
        if (text.Length == 0) return;
        using var layout = new CanvasTextLayout(ds, text, Format, 100000, 1000);
        var b = layout.LayoutBounds;
        var old = ds.Transform;
        ds.Transform = Matrix3x2.CreateScale(size / Base) * Matrix3x2.CreateTranslation(at) * old;
        ds.DrawTextLayout(layout, centred ? (float)-b.Width / 2 : 0, (float)-b.Height / 2, color);
        ds.Transform = old;
    }
}
