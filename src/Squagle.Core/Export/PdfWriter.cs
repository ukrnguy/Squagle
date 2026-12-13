using System.Globalization;
using System.IO.Compression;
using System.Numerics;
using System.Text;

namespace Squagle.Export;

/// <summary>
/// A small PDF 1.4 writer: pages with pictures (Flate RGB with an alpha mask, or JPEG) and vector lines,
/// polylines and dots. Coordinates are DIPs with the origin at the top left, as on screen; the writer
/// converts to PDF points (72 per inch) and flips the y axis.
/// </summary>
public sealed class PdfWriter
{
    private readonly List<PdfPage> _pages = new();

    public PdfPage AddPage(float widthDips, float heightDips)
    {
        var page = new PdfPage(widthDips, heightDips);
        _pages.Add(page);
        return page;
    }

    public int PageCount => _pages.Count;

    public byte[] ToBytes()
    {
        using var ms = new MemoryStream();
        Save(ms);
        return ms.ToArray();
    }

    public void Save(Stream output)
    {
        var objects = new List<byte[]>(); // object n is objects[n-1]
        int Reserve() { objects.Add(Array.Empty<byte>()); return objects.Count; }
        void Set(int n, string s) => objects[n - 1] = Encoding.ASCII.GetBytes(s);
        void SetStream(int n, string dict, byte[] data) =>
            objects[n - 1] = Concat(Encoding.ASCII.GetBytes($"{dict.TrimEnd('>', ' ')} /Length {data.Length} >>\nstream\n"), data, "\nendstream"u8.ToArray());

        int catalog = Reserve(), pagesObj = Reserve();
        var pageIds = new List<int>();
        foreach (var page in _pages)
        {
            int pageId = Reserve(), contentId = Reserve();
            pageIds.Add(pageId);
            var xobjects = new StringBuilder();
            for (int i = 0; i < page.Images.Count; i++)
            {
                var img = page.Images[i];
                int imgId = Reserve();
                string smask = "";
                if (img.Alpha is { } alpha)
                {
                    int maskId = Reserve();
                    SetStream(maskId, $"<< /Type /XObject /Subtype /Image /Width {img.Width} /Height {img.Height} /ColorSpace /DeviceGray /BitsPerComponent 8 /Filter /FlateDecode >>", alpha);
                    smask = $" /SMask {maskId} 0 R";
                }
                string filter = img.IsJpeg ? "/DCTDecode" : "/FlateDecode";
                SetStream(imgId, $"<< /Type /XObject /Subtype /Image /Width {img.Width} /Height {img.Height} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter {filter}{smask} >>", img.Data);
                xobjects.Append($" /Im{i} {imgId} 0 R");
            }
            var gstates = new StringBuilder();
            foreach (var (alpha, name) in page.Alphas)
                gstates.Append($" /{name} << /Type /ExtGState /ca {F(alpha)} /CA {F(alpha)} >>");
            var content = Deflate(Encoding.ASCII.GetBytes(page.Content.ToString()));
            SetStream(contentId, "<< /Filter /FlateDecode >>", content);
            Set(pageId, $"<< /Type /Page /Parent {pagesObj} 0 R /MediaBox [0 0 {F(page.Width * PdfPage.Pt)} {F(page.Height * PdfPage.Pt)}] " +
                $"/Resources << /XObject <<{xobjects}>> /ExtGState <<{gstates}>> >> /Contents {contentId} 0 R >>");
        }
        Set(pagesObj, $"<< /Type /Pages /Kids [{string.Join(" ", pageIds.Select(id => $"{id} 0 R"))}] /Count {pageIds.Count} >>");
        Set(catalog, $"<< /Type /Catalog /Pages {pagesObj} 0 R >>");

        var offsets = new List<long>();
        void Write(byte[] b) => output.Write(b, 0, b.Length);
        long pos = 0;
        void W(byte[] b) { Write(b); pos += b.Length; }
        W("%PDF-1.4\n%\xE2\xE3\xCF\xD3\n"u8.ToArray());
        for (int i = 0; i < objects.Count; i++)
        {
            offsets.Add(pos);
            W(Encoding.ASCII.GetBytes($"{i + 1} 0 obj\n"));
            W(objects[i]);
            W("\nendobj\n"u8.ToArray());
        }
        long xref = pos;
        var sb = new StringBuilder();
        sb.Append($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) sb.Append(o.ToString("0000000000", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
        sb.Append($"trailer\n<< /Size {objects.Count + 1} /Root {catalog} 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        W(Encoding.ASCII.GetBytes(sb.ToString()));
    }

    internal static string F(float v) => MathF.Round(v, 3).ToString("0.###", CultureInfo.InvariantCulture);

    private static byte[] Concat(params byte[][] parts)
    {
        var r = new byte[parts.Sum(p => p.Length)];
        int o = 0;
        foreach (var p in parts) { Buffer.BlockCopy(p, 0, r, o, p.Length); o += p.Length; }
        return r;
    }

    internal static byte[] Deflate(byte[] data)
    {
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true)) z.Write(data, 0, data.Length);
        return ms.ToArray();
    }
}

public sealed class PdfImage
{
    public int Width { get; private init; }
    public int Height { get; private init; }
    internal byte[] Data { get; private init; } = Array.Empty<byte>();
    internal byte[]? Alpha { get; private init; }
    internal bool IsJpeg { get; private init; }

    /// <summary>From straight or premultiplied BGRA pixels (Win2D's GetPixelBytes). Fully opaque images get no mask.</summary>
    public static PdfImage FromBgra(byte[] bgra, int width, int height, bool premultiplied = true)
    {
        var rgb = new byte[width * height * 3];
        var alpha = new byte[width * height];
        bool opaque = true;
        for (int i = 0, j = 0; i < width * height; i++, j += 4)
        {
            byte a = bgra[j + 3];
            alpha[i] = a;
            if (a != 255) opaque = false;
            int b = bgra[j], g = bgra[j + 1], r = bgra[j + 2];
            if (premultiplied && a is > 0 and < 255) { r = r * 255 / a; g = g * 255 / a; b = b * 255 / a; }
            rgb[i * 3] = (byte)Math.Min(255, r);
            rgb[i * 3 + 1] = (byte)Math.Min(255, g);
            rgb[i * 3 + 2] = (byte)Math.Min(255, b);
        }
        return new PdfImage
        {
            Width = width,
            Height = height,
            Data = PdfWriter.Deflate(rgb),
            Alpha = opaque ? null : PdfWriter.Deflate(alpha),
        };
    }

    public static PdfImage FromJpeg(byte[] jpeg, int width, int height) =>
        new() { Width = width, Height = height, Data = jpeg, IsJpeg = true };
}

public sealed class PdfPage
{
    /// <summary>PDF points per DIP (72 / 96).</summary>
    public const float Pt = 0.75f;

    internal PdfPage(float width, float height)
    {
        Width = width;
        Height = height;
        // Flip once: from here on, content uses DIPs with y down.
        Content.Append($"{F(Pt)} 0 0 {F(-Pt)} 0 {F(height * Pt)} cm\n1 J 1 j\n");
    }

    public float Width { get; }
    public float Height { get; }
    internal StringBuilder Content { get; } = new();
    internal List<PdfImage> Images { get; } = new();
    internal List<(float Alpha, string Name)> Alphas { get; } = new();

    private static string F(float v) => PdfWriter.F(v);

    private string AlphaState(float alpha)
    {
        foreach (var (a, n) in Alphas) if (MathF.Abs(a - alpha) < 0.002f) return n;
        string name = "GS" + Alphas.Count;
        Alphas.Add((alpha, name));
        return name;
    }

    private void Colour(uint argb, bool stroke)
    {
        float r = ((argb >> 16) & 255) / 255f, g = ((argb >> 8) & 255) / 255f, b = (argb & 255) / 255f;
        Content.Append($"{F(r)} {F(g)} {F(b)} {(stroke ? "RG" : "rg")}\n");
    }

    private void WithAlpha(float alpha, Action draw)
    {
        if (alpha >= 0.999f) { draw(); return; }
        Content.Append($"q /{AlphaState(alpha)} gs\n");
        draw();
        Content.Append("Q\n");
    }

    /// <summary>A picture stretched over <paramref name="x"/>, <paramref name="y"/>, <paramref name="w"/>, <paramref name="h"/> (DIPs).</summary>
    public void Image(PdfImage image, float x, float y, float w, float h)
    {
        int i = Images.Count;
        Images.Add(image);
        // Image space is a unit square with y up; flip it back inside our y-down space.
        Content.Append($"q {F(w)} 0 0 {F(-h)} {F(x)} {F(y + h)} cm /Im{i} Do Q\n");
    }

    public void FillRect(float x, float y, float w, float h, uint argb)
    {
        WithAlpha((argb >> 24) / 255f, () =>
        {
            Colour(argb, false);
            Content.Append($"{F(x)} {F(y)} {F(w)} {F(h)} re f\n");
        });
    }

    /// <summary>One round-capped segment.</summary>
    public void Line(Vector2 a, Vector2 b, float width, uint argb)
    {
        WithAlpha((argb >> 24) / 255f, () =>
        {
            Colour(argb, true);
            Content.Append($"{F(width)} w {F(a.X)} {F(a.Y)} m {F(b.X)} {F(b.Y)} l S\n");
        });
    }

    /// <summary>
    /// A constant-width polyline stroked as one path, so a translucent highlighter doesn't darken where its
    /// own segments overlap. <paramref name="alpha"/> overrides the colour's alpha.
    /// </summary>
    public void Polyline(IReadOnlyList<Vector2> points, float width, uint argb, float? alpha = null)
    {
        if (points.Count == 0) return;
        WithAlpha(alpha ?? (argb >> 24) / 255f, () =>
        {
            Colour(argb, true);
            var sb = Content.Append($"{F(width)} w {F(points[0].X)} {F(points[0].Y)} m");
            if (points.Count == 1) sb.Append($" {F(points[0].X)} {F(points[0].Y)} l");
            for (int i = 1; i < points.Count; i++) sb.Append($" {F(points[i].X)} {F(points[i].Y)} l");
            sb.Append(" S\n");
        });
    }

    /// <summary>
    /// Exact shape outlines (v0.13): straight pieces as <c>l</c>, curves as cubic Bezier <c>c</c> operators, so circles
    /// and curves stay smooth at any zoom. One path, stroked once.
    /// </summary>
    public void Path(IReadOnlyList<Squagle.Precision.PathFigure> figures, float width, uint argb, float? alpha = null,
        Squagle.Objects.SmartStyle? style = null, uint? fillArgb = null)
    {
        if (figures.Count == 0) return;
        WithAlpha(alpha ?? (argb >> 24) / 255f, () =>
        {
            string PathOps()
            {
                var p = new StringBuilder();
                foreach (var f in figures)
                {
                    p.Append($" {F(f.Start.X)} {F(f.Start.Y)} m");
                    foreach (var g in f.Segments)
                    {
                        if (g.IsLine) p.Append($" {F(g.To.X)} {F(g.To.Y)} l");
                        else p.Append($" {F(g.C1.X)} {F(g.C1.Y)} {F(g.C2.X)} {F(g.C2.Y)} {F(g.To.X)} {F(g.To.Y)} c");
                    }
                    if (f.Closed) p.Append(" h");
                }
                return p.ToString();
            }

            bool closed = figures.All(f => f.Closed);
            if (style is { Fill: not Squagle.Objects.FillStyle.None } st && closed)
            {
                uint fill = fillArgb ?? argb;
                if (st.Fill == Squagle.Objects.FillStyle.Solid)
                {
                    WithAlpha(fillArgb is null ? 0.25f : 1f, () =>
                    {
                        Colour(fill, false);
                        Content.Append(PathOps()).Append(" f\n");
                    });
                }
                else
                {
                    var all = figures.SelectMany(f => f.Segments.Select(g => g.To).Prepend(f.Start)).ToList();
                    float x0 = all.Min(p => p.X), y0 = all.Min(p => p.Y), x1 = all.Max(p => p.X), y1 = all.Max(p => p.Y);
                    float step = MathF.Max(4, width * 3), h = y1 - y0;
                    Content.Append("q").Append(PathOps()).Append(" W n\n");
                    Colour(argb, true);
                    var hatch = Content.Append($"{F(MathF.Max(0.6f, width * 0.4f))} w");
                    for (float d = 0; d <= (x1 - x0) + h; d += step)
                        hatch.Append($" {F(x0 + d)} {F(y0)} m {F(x0 + d - h)} {F(y1)} l");
                    Content.Append(" S Q\n");
                }
            }

            Colour(argb, true);
            var sb = Content.Append($"{F(width)} w");
            string dash = style?.Dash switch
            {
                Squagle.Objects.DashStyle.Dashed => $"[{F(width * 3)} {F(width * 2.5f)}] 0 d",
                Squagle.Objects.DashStyle.Dotted => $"[0 {F(width * 2.2f)}] 0 d",
                Squagle.Objects.DashStyle.CentreLine => $"[{F(width * 8)} {F(width * 2)} {F(width * 1.5f)} {F(width * 2)}] 0 d",
                _ => "",
            };
            if (dash.Length > 0) sb.Append(" q ").Append(dash);
            sb.Append(PathOps());
            sb.Append(dash.Length > 0 ? " S Q\n" : " S\n");
        });
    }

    /// <summary>A filled polygon (arrowheads).</summary>
    public void Polygon(IReadOnlyList<Vector2> points, uint argb, float? alpha = null)
    {
        if (points.Count < 3) return;
        WithAlpha(alpha ?? (argb >> 24) / 255f, () =>
        {
            Colour(argb, false);
            Content.Append($"{F(points[0].X)} {F(points[0].Y)} m");
            for (int i = 1; i < points.Count; i++) Content.Append($" {F(points[i].X)} {F(points[i].Y)} l");
            Content.Append(" h f\n");
        });
    }

    public void Dot(Vector2 c, float radius, uint argb) => Line(c, c, radius * 2, argb);

    /// <summary>Starts clipping to a rectangle until <see cref="EndClip"/>.</summary>
    public void BeginClip(float x, float y, float w, float h) => Content.Append($"q {F(x)} {F(y)} {F(w)} {F(h)} re W n\n");

    public void EndClip() => Content.Append("Q\n");

    /// <summary>Applies a transform (DIPs) to what follows, until <see cref="Pop"/>.</summary>
    public void Push(Matrix3x2 m) => Content.Append($"q {F(m.M11)} {F(m.M12)} {F(m.M21)} {F(m.M22)} {F(m.M31)} {F(m.M32)} cm\n");

    public void Pop() => Content.Append("Q\n");
}
