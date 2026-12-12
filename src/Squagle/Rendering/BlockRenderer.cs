using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;
using Squagle.Formulas;
using Squagle.Ink;
using Windows.Foundation;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Storage.Streams;
using Windows.UI;

namespace Squagle.Rendering;

/// <summary>
/// Draws text, formula and picture blocks in their own coordinates (the caller's transform plus the
/// block's frame). Pictures load in the background: until then a placeholder is drawn and
/// <see cref="PictureLoaded"/> asks the surface to redraw that area.
/// </summary>
internal static class BlockRenderer
{
    public const string FontFamily = "Segoe UI";
    private static readonly Color ErrorColor = Color.FromArgb(255, 0xFF, 0x4D, 0x5E);
    private static readonly Color PlaceholderColor = Color.FromArgb(255, 0x5A, 0x58, 0x54);

    private static readonly Dictionary<string, CanvasBitmap> Bitmaps = new();
    private static readonly HashSet<string> Loading = new();
    private static readonly Dictionary<(string, float), MathFigure> Figures = new();

    /// <summary>Where picture bytes come from (the open notebook).</summary>
    public static IAssetStore? Assets { get; set; }

    /// <summary>A picture finished loading; blocks showing it need redrawing.</summary>
    public static event Action<string>? PictureLoaded;

    public static CanvasTextFormat TextFormat(float size) => new()
    {
        FontFamily = FontFamily,
        FontSize = size,
        WordWrapping = CanvasWordWrapping.Wrap,
    };

    /// <summary>Height of wrapped text at a width, at least one line.</summary>
    public static float MeasureText(string text, float fontSize, float width)
    {
        var device = CanvasDevice.GetSharedDevice();
        using var format = TextFormat(fontSize);
        using var layout = new CanvasTextLayout(device, text.Length == 0 ? " " : text, format, width, 100000);
        using var one = new CanvasTextLayout(device, "Ag", format, width, 100000);
        float h = (float)layout.LayoutBounds.Height;
        if (text.EndsWith('\n')) h += (float)one.LayoutBounds.Height; // a trailing empty line still takes space
        return MathF.Ceiling(MathF.Max(h, (float)one.LayoutBounds.Height));
    }

    public static MathFigure Figure(string latex, float fontSize)
    {
        if (Figures.TryGetValue((latex, fontSize), out var fig)) return fig;
        if (Figures.Count > 400) Figures.Clear();
        fig = MathLayout.Layout(latex, fontSize);
        Figures[(latex, fontSize)] = fig;
        return fig;
    }

    /// <summary>Size of a formula block: the laid-out formula, or its source text when it doesn't parse.</summary>
    public static (float Width, float Height) MathSize(string latex, float fontSize)
    {
        var fig = Figure(latex, fontSize);
        if (fig.Ok) return (fig.Width, fig.Height);
        float size = fontSize * 0.7f;
        var device = CanvasDevice.GetSharedDevice();
        using var format = new CanvasTextFormat { FontFamily = "Consolas", FontSize = size, WordWrapping = CanvasWordWrapping.NoWrap };
        using var layout = new CanvasTextLayout(device, latex, format, 100000, 1000);
        return ((float)layout.LayoutBounds.Width + 8, (float)layout.LayoutBounds.Height + 8);
    }

    public static void Draw(CanvasDrawingSession ds, Stroke s)
    {
        if (s.Block is not { } block || s.Points.Count < 3) return;
        var old = ds.Transform;
        ds.Transform = s.BlockToWorld * old;
        try
        {
            switch (block)
            {
                case TextContent t:
                    DrawText(ds, t, s.Color.ToColor());
                    break;
                case MathContent m:
                    DrawMath(ds, m, s.Color.ToColor());
                    break;
                case ImageContent i:
                    DrawImage(ds, i);
                    break;
                case PdfPageContent pp:
                    DrawPdfPage(ds, pp);
                    break;
            }
        }
        finally
        {
            ds.Transform = old;
        }
    }

    private static void DrawText(CanvasDrawingSession ds, TextContent t, Color color)
    {
        if (t.Text.Length == 0) return;
        using var format = TextFormat(t.FontSize);
        using var layout = new CanvasTextLayout(ds, t.Text, format, t.Width, MathF.Max(t.Height, 1));
        ds.DrawTextLayout(layout, 0, 0, color);
    }

    private static void DrawMath(CanvasDrawingSession ds, MathContent m, Color color)
    {
        var fig = Figure(m.Latex, m.FontSize);
        if (!fig.Ok)
        {
            // Never lose what was typed: show the source in red until it is fixed.
            using var format = new CanvasTextFormat { FontFamily = "Consolas", FontSize = m.FontSize * 0.7f, WordWrapping = CanvasWordWrapping.NoWrap };
            ds.DrawText(m.Latex, 4, 4, ErrorColor, format);
            return;
        }
        // An edited font size or a resize changes the content size; draw the figure to fill it.
        var old = ds.Transform;
        if (fig.Width > 0 && fig.Height > 0)
            ds.Transform = Matrix3x2.CreateScale(m.Width / fig.Width, m.Height / fig.Height) * old;
        foreach (var shape in fig.Shapes)
        {
            var c = shape.Color is { } argb ? argb.ToColor() : color;
            if (shape.IsLine)
            {
                ds.DrawLine(shape.LineFrom, shape.LineTo, c, shape.LineWidth);
                continue;
            }
            using var geometry = BuildGeometry(ds, shape.Path);
            ds.FillGeometry(geometry, c);
        }
        ds.Transform = old;
    }

    private static CanvasGeometry BuildGeometry(ICanvasResourceCreator rc, IReadOnlyList<MathSegment> path)
    {
        using var b = new CanvasPathBuilder(rc);
        b.SetFilledRegionDetermination(CanvasFilledRegionDetermination.Winding);
        bool open = false;
        foreach (var seg in path)
        {
            switch (seg.Kind)
            {
                case MathSegmentKind.MoveTo:
                    if (open) b.EndFigure(CanvasFigureLoop.Closed);
                    b.BeginFigure(seg.P);
                    open = true;
                    break;
                case MathSegmentKind.LineTo when open:
                    b.AddLine(seg.P);
                    break;
                case MathSegmentKind.QuadTo when open:
                    b.AddQuadraticBezier(seg.C1, seg.P);
                    break;
                case MathSegmentKind.CubicTo when open:
                    b.AddCubicBezier(seg.C1, seg.C2, seg.P);
                    break;
                case MathSegmentKind.Close when open:
                    b.EndFigure(CanvasFigureLoop.Closed);
                    open = false;
                    break;
            }
        }
        if (open) b.EndFigure(CanvasFigureLoop.Closed);
        return CanvasGeometry.CreatePath(b);
    }

    private static void DrawImage(CanvasDrawingSession ds, ImageContent i)
    {
        var bitmap = GetBitmap(ds.Device, i.AssetId);
        var dest = new Rect(0, 0, i.Width, i.Height);
        if (bitmap is null)
        {
            ds.DrawRectangle(dest, PlaceholderColor, 1);
            ds.DrawLine(0, 0, i.Width, i.Height, PlaceholderColor, 1);
            ds.DrawLine(i.Width, 0, 0, i.Height, PlaceholderColor, 1);
            return;
        }
        ds.DrawImage(bitmap, dest, bitmap.Bounds, 1, CanvasImageInterpolation.HighQualityCubic);
    }

    // ------------------------------------------------------------------ PDF pages

    private static readonly Color PdfPlaceholder = Color.FromArgb(255, 0x2A, 0x2A, 0x2E);
    private static readonly Dictionary<string, Windows.Data.Pdf.PdfDocument> PdfDocs = new();
    private static readonly LinkedList<string> PdfOrder = new();   // most recently drawn last
    private static readonly Queue<(CanvasDevice Device, PdfPageContent Page, string Key)> PdfQueue = new();
    private static bool _pdfWorking;

    /// <summary>Rendered PDF pages kept in memory (about 14 MB each at twice the page size).</summary>
    public const int MaxPdfPages = 16;

    /// <summary>A rendered PDF page left memory; blocks showing it must drop their cached drawing first.</summary>
    public static event Action<string>? PictureEvicted;

    public static string PdfKey(PdfPageContent p) => p.AssetId + "#" + p.PageIndex;

    private static void DrawPdfPage(CanvasDrawingSession ds, PdfPageContent p)
    {
        var dest = new Rect(0, 0, p.Width, p.Height);
        string key = PdfKey(p);
        if (Bitmaps.TryGetValue(key, out var bitmap) && bitmap.Device == ds.Device)
        {
            PdfOrder.Remove(key);
            PdfOrder.AddLast(key);
            ds.DrawImage(bitmap, dest, bitmap.Bounds, 1, CanvasImageInterpolation.HighQualityCubic);
            return;
        }
        ds.FillRectangle(dest, PdfPlaceholder);
        if (Loading.Add(key))
        {
            PdfQueue.Enqueue((ds.Device, p, key));
            if (!_pdfWorking) _ = RenderPdfQueueAsync();
        }
    }

    /// <summary>Renders queued PDF pages one at a time, newest request first so the page in view wins.</summary>
    private static async Task RenderPdfQueueAsync()
    {
        _pdfWorking = true;
        try
        {
            while (PdfQueue.Count > 0)
            {
                var items = PdfQueue.ToList();
                PdfQueue.Clear();
                items.Reverse();
                var (device, page, key) = items[0];
                foreach (var rest in items.Skip(1)) PdfQueue.Enqueue(rest);
                try
                {
                    var doc = await GetPdfAsync(page.AssetId);
                    if (doc is null || page.PageIndex >= doc.PageCount) continue;
                    using var pdfPage = doc.GetPage((uint)page.PageIndex);
                    using var stream = new InMemoryRandomAccessStream();
                    await pdfPage.RenderToStreamAsync(stream, new Windows.Data.Pdf.PdfPageRenderOptions
                    {
                        DestinationWidth = (uint)Math.Clamp(page.Width * 2, 200, 4000),
                    });
                    stream.Seek(0);
                    var bitmap = await CanvasBitmap.LoadAsync(device, stream, 192);
                    Bitmaps[key] = bitmap;
                    PdfOrder.AddLast(key);
                    TrimPdfPages();
                    PictureLoaded?.Invoke(key);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Trace.WriteLine($"PDF page {key} failed: {ex.Message}");
                }
                finally
                {
                    Loading.Remove(key);
                }
            }
        }
        finally
        {
            _pdfWorking = false;
        }
    }

    private static async Task<Windows.Data.Pdf.PdfDocument?> GetPdfAsync(string assetId)
    {
        if (PdfDocs.TryGetValue(assetId, out var doc)) return doc;
        var bytes = Assets?.Load(assetId);
        if (bytes is null) return null;
        var stream = new InMemoryRandomAccessStream();
        await stream.WriteAsync(bytes.AsBuffer());
        stream.Seek(0);
        doc = await Windows.Data.Pdf.PdfDocument.LoadFromStreamAsync(stream);
        PdfDocs[assetId] = doc;
        return doc;
    }

    private static void TrimPdfPages()
    {
        while (PdfOrder.Count > MaxPdfPages)
        {
            string key = PdfOrder.First!.Value;
            PdfOrder.RemoveFirst();
            PictureEvicted?.Invoke(key); // drops cached drawings that still point at the bitmap
            if (Bitmaps.Remove(key, out var b)) b.Dispose();
        }
    }

    /// <summary>A picture that was just inserted: show it at once instead of reloading it.</summary>
    public static void Prime(string assetId, CanvasBitmap bitmap) => Bitmaps[assetId] = bitmap;

    private static CanvasBitmap? GetBitmap(CanvasDevice device, string id)
    {
        if (Bitmaps.TryGetValue(id, out var b) && b.Device == device) return b;
        if (Loading.Add(id)) _ = LoadAsync(device, id);
        return null;
    }

    private static async Task LoadAsync(CanvasDevice device, string id)
    {
        try
        {
            var bytes = Assets?.Load(id);
            if (bytes is null) return;
            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(bytes.AsBuffer());
            stream.Seek(0);
            Bitmaps[id] = await CanvasBitmap.LoadAsync(device, stream);
            PictureLoaded?.Invoke(id);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine($"Picture {id} failed to load: {ex.Message}");
        }
        finally
        {
            Loading.Remove(id);
        }
    }

    /// <summary>The GPU device was lost: every bitmap has to be reloaded.</summary>
    public static void DeviceLost()
    {
        foreach (var b in Bitmaps.Values) b.Dispose();
        Bitmaps.Clear();
        PdfOrder.Clear();
    }

    /// <summary>
    /// The picture or PDF page a block shows, loaded and ready now (export can't wait for lazy loading).
    /// Pictures come from the shared cache when possible; PDF pages are rendered at twice their size and
    /// belong to the caller. Null for text, formulas and missing files.
    /// </summary>
    public static async Task<CanvasBitmap?> LoadForExportAsync(CanvasDevice device, BlockContent? block)
    {
        try
        {
            switch (block)
            {
                case ImageContent i:
                    if (Bitmaps.TryGetValue(i.AssetId, out var cached) && cached.Device == device) return cached;
                    var bytes = Assets?.Load(i.AssetId);
                    if (bytes is null) return null;
                    using (var stream = new InMemoryRandomAccessStream())
                    {
                        await stream.WriteAsync(bytes.AsBuffer());
                        stream.Seek(0);
                        var bitmap = await CanvasBitmap.LoadAsync(device, stream);
                        Bitmaps[i.AssetId] = bitmap;
                        return bitmap;
                    }
                case PdfPageContent p:
                    var doc = await GetPdfAsync(p.AssetId);
                    if (doc is null || p.PageIndex >= doc.PageCount) return null;
                    using (var page = doc.GetPage((uint)p.PageIndex))
                    using (var stream = new InMemoryRandomAccessStream())
                    {
                        await page.RenderToStreamAsync(stream, new Windows.Data.Pdf.PdfPageRenderOptions
                        {
                            DestinationWidth = (uint)Math.Clamp(p.Width * 2, 200, 4000),
                        });
                        stream.Seek(0);
                        return await CanvasBitmap.LoadAsync(device, stream, 192);
                    }
                default:
                    return null;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine($"Export: block image failed: {ex.Message}");
            return null;
        }
    }
}
