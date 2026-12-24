using System.Numerics;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.Graphics.Canvas;
using Squagle.Ink;
using Squagle.Table;
using Windows.Storage.Streams;
using Windows.UI;

namespace Squagle.Rendering;

/// <summary>
/// The pictures a study table sends: one sheet with its paper, blocks and shapes, or a small one of the page for the
/// others' tiles. Covered answers are painted over before the picture is packed, so they never leave this PC.
/// </summary>
internal static class TablePictures
{
    private const float Scale = 1.5f, ThumbWidth = 240, ThumbHeight = 160;
    private static readonly Color CoverFill = Color.FromArgb(255, 0x1E, 0x1C, 0x1A);
    private static readonly Color CoverHatch = Color.FromArgb(255, 0x4A, 0x47, 0x41);
    private static readonly Color CoverEdge = Color.FromArgb(255, 0x8A, 0x86, 0x7F);
    private static readonly Color CoverText = Color.FromArgb(255, 0xB5, 0xB0, 0xA7);

    /// <param name="sheet">The sheet's number, or -1 for the small picture of the part around <paramref name="focus"/>.</param>
    public static async Task<TablePicture?> DrawAsync(InkDocument doc, SharedPage page, int sheet, Vector2 focus)
    {
        var device = CanvasDevice.GetSharedDevice();
        bool small = sheet < 0;
        if (small) sheet = Nearest(page, focus);
        if (sheet < 0) return null;
        var info = page.Sheets[sheet];
        var area = new RectF(info.X, info.Y, info.W, info.H);
        // Photos and PDF pages load first; everything after this line happens in one go, with fresh covers.
        var pictures = new Dictionary<Guid, CanvasBitmap>();
        foreach (var s in doc.Strokes.Where(s => s.Block is ImageContent or PdfPageContent && s.Bounds.Intersects(area)).ToList())
            if (await BlockRenderer.LoadForExportAsync(device, s.Block) is { } bitmap) pictures[s.Id] = bitmap;
        try
        {
            page.Refresh();
            float w = small ? ThumbWidth : MathF.Round(area.Width * Scale), h = small ? ThumbHeight : MathF.Round(area.Height * Scale);
            float scale = w / area.Width; // the small one shows the sheet's full width and the part near the focus
            float top = small ? Math.Clamp(focus.Y - h / scale / 2, area.Y, MathF.Max(area.Y, area.Bottom - h / scale)) : area.Y;
            using var target = new CanvasRenderTarget(device, w, h, 96);
            using (var ds = target.CreateDrawingSession())
            {
                ds.Clear(PaperRenderer.Paper);
                ds.Transform = Matrix3x2.CreateTranslation(-area.X, -top) * Matrix3x2.CreateScale(scale);
                PaperRenderer.Draw(ds, page.Settings, page.Sheets.Count, area, scale, showPattern: true);
                foreach (var s in doc.Strokes.Where(s => s.IsBlock && s.Bounds.Intersects(area)))
                {
                    if (!pictures.TryGetValue(s.Id, out var bitmap)) { BlockRenderer.Draw(ds, s); continue; }
                    var old = ds.Transform;
                    ds.Transform = s.BlockToWorld * old;
                    ds.DrawImage(bitmap, new Windows.Foundation.Rect(0, 0, s.Block!.Width, s.Block.Height), bitmap.Bounds, 1, CanvasImageInterpolation.HighQualityCubic);
                    ds.Transform = old;
                }
                foreach (var s in doc.Strokes.Where(s => s.IsShape && !s.IsBlock && s.Bounds.Intersects(area))) InkRenderer.DrawStroke(ds, s);
                if (small) foreach (var s in page.Visible().Where(s => s.Bounds.Intersects(area))) InkRenderer.DrawStroke(ds, s);
                foreach (var b in page.Covered.Where(b => b.Area.Intersects(area))) DrawCover(ds, b.Area, null, scale);
            }
            // Line drawings stay sharp as PNG; photos and scanned pages would be too big that way.
            bool photo = small || pictures.Count > 0;
            var bytes = await EncodeAsync(target, photo);
            if (!photo && bytes.Length > 400_000) (photo, bytes) = (true, await EncodeAsync(target, jpeg: true));
            return new TablePicture(photo ? "image/jpeg" : "image/png", bytes);
        }
        finally
        {
            foreach (var s in doc.Strokes) if (s.Block is PdfPageContent && pictures.Remove(s.Id, out var b)) b.Dispose(); // photos stay in the app's own cache
        }
    }

    private static int Nearest(SharedPage page, Vector2 p)
    {
        int best = -1;
        float least = float.MaxValue;
        for (int i = 0; i < page.Sheets.Count; i++)
        {
            var s = page.Sheets[i];
            float d = Vector2.DistanceSquared(p, Vector2.Clamp(p, new Vector2(s.X, s.Y), new Vector2(s.X + s.W, s.Y + s.H)));
            if (d < least) (best, least) = (i, d);
        }
        return best;
    }

    private static async Task<byte[]> EncodeAsync(CanvasRenderTarget target, bool jpeg)
    {
        using var stream = new InMemoryRandomAccessStream();
        await target.SaveAsync(stream, jpeg ? CanvasBitmapFileFormat.Jpeg : CanvasBitmapFileFormat.Png, 0.8f);
        var bytes = new byte[stream.Size];
        stream.Seek(0);
        await stream.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
        return bytes;
    }

    /// <summary>A covered answer: a hatched cell drawn like the sheet, with a note beside it.</summary>
    public static void DrawCover(CanvasDrawingSession ds, RectF a, string? words, float scale)
    {
        ds.FillRectangle(a.X, a.Y, a.Width, a.Height, CoverFill);
        for (float d = 7; d < a.Width + a.Height; d += 7)
        {
            // Each line runs up to the right, from the left or bottom edge to the top or right one.
            var from = d <= a.Height ? new Vector2(a.X, a.Y + d) : new Vector2(a.X + d - a.Height, a.Bottom);
            var to = d <= a.Width ? new Vector2(a.X + d, a.Y) : new Vector2(a.Right, a.Y + d - a.Width);
            ds.DrawLine(from, to, CoverHatch, 1.5f);
        }
        ds.DrawRectangle(a.X, a.Y, a.Width, a.Height, CoverEdge, 1 / scale);
        if (words is not null) SheetFont.Draw(ds, words, new Vector2(a.Right + 10, a.Y + a.Height / 2), CoverText, 13);
    }

    /// <summary>Marker lines the way a laser pointer looks: a soft wide glow under a thin bright line, fading at the end.</summary>
    public static void DrawMarks(CanvasDrawingSession ds, IEnumerable<TableMark> marks, DateTime now)
    {
        foreach (var m in marks)
        {
            if (m.Strength(now) is not (> 0 and var strength)) continue;
            // Both lines are drawn once and kept, so marks cost next to nothing while the pen writes.
            using (ds.CreateLayer(0.25f * (float)strength)) ds.DrawImage(InkRenderer.GetCache(ds.Device, Glows.GetValue(m.Line, Glow)));
            using (ds.CreateLayer((float)strength)) ds.DrawImage(InkRenderer.GetCache(ds.Device, m.Line));
        }
    }

    /// <summary>The line under my own pen, which still grows.</summary>
    public static void DrawMark(CanvasDrawingSession ds, Stroke line) => InkRenderer.DrawStroke(ds, line);

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Stroke, Stroke> Glows = new();

    private static Stroke Glow(Stroke line)
    {
        var glow = new Stroke(line.Color, 12, false);
        glow.AddRange(line.Points);
        return glow;
    }
}
