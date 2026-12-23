using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;
using Squagle.Calc;
using Squagle.Code;
using Squagle.Diagrams;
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
internal static partial class BlockRenderer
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
                case CalcContent k:
                    DrawCalc(ds, k, s.Color.ToColor(), new CalcLook(Calculator.Run(k.Source, CalcScope?.Invoke(s) ?? new Calculator())));
                    break;
                case PlotContent pl:
                    DrawPlot(ds, pl, s.Color.ToColor(), PlotSpec.Parse(pl.Source, CalcScope?.Invoke(s)));
                    break;
                case SceneContent sc:
                    SceneRenderer.Draw(ds, sc, s.Color.ToColor(), Scenes.Work(sc.Scene, sc.Source, CalcScope?.Invoke(s)));
                    break;
                case Graph3DContent g:
                    View3DRenderer.Draw(ds, g, s.Color.ToColor(), SurfaceSpec.Parse(g.Source, CalcScope?.Invoke(s)));
                    break;
                case Scene3DContent g:
                    Scene3DRenderer.Draw(ds, g, Scene3D.Parse(g.Source, CalcScope?.Invoke(s)));
                    break;
                case CodeContent cd:
                    DrawCode(ds, cd);
                    break;
                case SymbolContent sy:
                    DrawSymbol(ds, sy, s.Color.ToColor());
                    break;
            }
        }
        finally
        {
            ds.Transform = old;
        }
    }

    // ------------------------------------------------------------------ calculations

    internal static readonly Color ResultColor = Color.FromArgb(255, 0xFF, 0xC8, 0x3D);
    private static readonly Color NoteColor = Color.FromArgb(255, 0x9C, 0x98, 0x90);

    private static CanvasTextFormat CalcFormat(float size) => new()
    {
        FontFamily = "Consolas", FontSize = size, WordWrapping = CanvasWordWrapping.NoWrap,
    };

    private static float TextWidth(string text, CanvasTextFormat format)
    {
        if (text.Length == 0) return 0;
        using var layout = new CanvasTextLayout(CanvasDevice.GetSharedDevice(), text, format, 100000, 1000);
        return (float)layout.LayoutBounds.Width;
    }

    /// <summary>
    /// The calculator a block starts from: what the blocks above it on the page defined (v0.17). The surface sets
    /// it; without it a block stands alone.
    /// </summary>
    public static Func<Stroke, Calculator>? CalcScope { get; set; }

    /// <summary>Size of a calculation block: inputs on the left, answers lined up on the right.</summary>
    public static (float Width, float Height) CalcSize(string source, float fontSize, Calculator? scope = null)
    {
        var lines = Calculator.Run(source, scope ?? new Calculator());
        using var format = CalcFormat(fontSize);
        float inputW = lines.Max(l => TextWidth(l.Input.TrimEnd(), format));
        float resultW = lines.Max(l => TextWidth(CalcRight(l), format));
        float lineH = fontSize * 1.45f;
        return (MathF.Max(160, inputW + (resultW > 0 ? fontSize * 2 + resultW : 0)), MathF.Max(lineH, lines.Count * lineH));
    }

    private static string CalcRight(CalcLine l) => l.Result is not null ? "= " + l.Result : l.Error is not null ? "⚠ " + l.Error : "";

    private static void DrawCalc(CanvasDrawingSession ds, CalcContent k, Color color, CalcLook look)
    {
        var lines = look.Lines;
        using var format = CalcFormat(k.FontSize);
        using var small = CalcFormat(k.FontSize * 0.8f);
        float lineH = k.FontSize * 1.45f;
        int final = Calculator.FinalLine(lines);
        for (int i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            float y = i * lineH + (i > look.GapAfter ? look.Gap : 0);
            if (i == final) DrawFinalLine(ds, k, l, y, format, look.Final);
            bool note = l.Input.TrimStart().StartsWith('#');
            ds.DrawText(l.Input.TrimEnd(), 0, y, note ? NoteColor : color, format);
            if (look.Was is not null && DrawChangedAnswer(ds, k, look, i, y, format)) continue;
            if (l.Result is not null)
            {
                string r = "= " + l.Result;
                ds.DrawText(r, k.Width - TextWidth(r, format), y, ResultColor, format);
            }
            else if (l.Error is not null)
            {
                string r = "⚠ " + l.Error;
                ds.DrawText(r, k.Width - TextWidth(r, small), y + k.FontSize * 0.15f, ErrorColor, small);
            }
        }
    }

    // ------------------------------------------------------------------ symbols

    private static void DrawSymbol(CanvasDrawingSession ds, SymbolContent c, Color color)
    {
        if (Symbols.Find(c.SymbolId) is not { } sym) return;
        var old = ds.Transform;
        float sx = c.Width / sym.Width, sy = c.Height / sym.Height;
        ds.Transform = Matrix3x2.CreateScale(sx, sy) * old;
        // Lines keep about the same weight however the symbol is stretched.
        float w = 1.6f / MathF.Max(0.2f, MathF.Sqrt(sx * sy));
        using var style = new CanvasStrokeStyle { LineJoin = CanvasLineJoin.Round, StartCap = CanvasCapStyle.Round, EndCap = CanvasCapStyle.Round };
        using var label = new CanvasTextFormat
        {
            FontFamily = "Cambria Math", FontSize = 14, FontStyle = Windows.UI.Text.FontStyle.Italic,
            HorizontalAlignment = CanvasHorizontalAlignment.Center, VerticalAlignment = CanvasVerticalAlignment.Center,
        };
        foreach (var p in sym.Prims)
        {
            switch (p.Kind)
            {
                case PrimKind.Line:
                    ds.DrawLine(p.Pts[0], p.Pts[1], color, w, style);
                    break;
                case PrimKind.Polyline:
                case PrimKind.Polygon:
                case PrimKind.FilledPolygon:
                {
                    using var geo = CanvasGeometry.CreatePolygon(ds, p.Pts);
                    if (p.Kind == PrimKind.FilledPolygon) ds.FillGeometry(geo, color);
                    else if (p.Kind == PrimKind.Polygon) ds.DrawGeometry(geo, color, w, style);
                    else
                    {
                        using var b = new CanvasPathBuilder(ds);
                        b.BeginFigure(p.Pts[0]);
                        for (int i = 1; i < p.Pts.Length; i++) b.AddLine(p.Pts[i]);
                        b.EndFigure(CanvasFigureLoop.Open);
                        using var path = CanvasGeometry.CreatePath(b);
                        ds.DrawGeometry(path, color, w, style);
                    }
                    break;
                }
                case PrimKind.Circle:
                    ds.DrawCircle(p.Pts[0], p.R, color, w);
                    break;
                case PrimKind.FilledCircle:
                    ds.FillCircle(p.Pts[0], p.R, color);
                    break;
                case PrimKind.Arc:
                {
                    using var b = new CanvasPathBuilder(ds);
                    var c0 = p.Pts[0] + p.R * new Vector2(MathF.Cos(p.A0), MathF.Sin(p.A0));
                    b.BeginFigure(c0);
                    b.AddArc(p.Pts[0], p.R, p.R, p.A0, p.A1);
                    b.EndFigure(CanvasFigureLoop.Open);
                    using var path = CanvasGeometry.CreatePath(b);
                    ds.DrawGeometry(path, color, w, style);
                    break;
                }
                case PrimKind.Text:
                    ds.DrawText(p.Text ?? "", p.Pts[0], color, label);
                    break;
            }
        }
        ds.Transform = old;
    }

    // ------------------------------------------------------------------ code

    private static readonly Color CodeBack = Color.FromArgb(255, 0x0E, 0x0D, 0x0C);
    private static readonly Color CodeLine = Color.FromArgb(255, 0x2C, 0x2A, 0x27);
    private static readonly Color CodeText = Color.FromArgb(255, 0xE8, 0xE6, 0xE1);
    private const float CodePad = 10, CodeHeader = 18;

    private static Color TokenColor(TokenKind k) => k switch
    {
        TokenKind.Keyword => Color.FromArgb(255, 0xFF, 0x7A, 0x1A),
        TokenKind.Builtin => Color.FromArgb(255, 0x5F, 0xA8, 0xF5),
        TokenKind.String => Color.FromArgb(255, 0x5F, 0xD3, 0x8D),
        TokenKind.Number => Color.FromArgb(255, 0xFF, 0xC8, 0x3D),
        TokenKind.Comment => NoteColor,
        TokenKind.Function => Color.FromArgb(255, 0xF2, 0xD7, 0xB0),
        _ => CodeText,
    };

    private static string[] Lines(string s) => s.Replace("\r\n", "\n").Replace("\t", "    ").Split('\n');

    /// <summary>Size of a code block: the code with line numbers, plus its output when it has some.</summary>
    public static (float Width, float Height) CodeSize(string source, string output, float fontSize)
    {
        using var format = CalcFormat(fontSize);
        var code = Lines(source);
        var outLines = output.Length > 0 ? Lines(output) : [];
        float gutter = TextWidth(new string('9', code.Length.ToString().Length), format) + 12;
        float widest = code.Concat(outLines.Select(l => l)).Select(l => TextWidth(l, format)).DefaultIfEmpty(0).Max();
        float lineH = fontSize * 1.45f;
        float h = CodeHeader + code.Length * lineH + 2 * CodePad;
        if (outLines.Length > 0) h += CodePad + 6 + outLines.Length * lineH;
        return (MathF.Max(280, gutter + widest + 2 * CodePad + 4), h);
    }

    private static void DrawCode(CanvasDrawingSession ds, CodeContent c)
    {
        ds.FillRoundedRectangle(0, 0, c.Width, c.Height, 6, 6, CodeBack);
        ds.DrawRoundedRectangle(0, 0, c.Width, c.Height, 6, 6, CodeLine, 1);
        using var format = CalcFormat(c.FontSize);
        using var small = new CanvasTextFormat { FontFamily = FontFamily, FontSize = 10, WordWrapping = CanvasWordWrapping.NoWrap };
        string label = CodeHighlighter.Label(c.Language);
        ds.DrawText(label, c.Width - CodePad - TextWidth(label, small), 5, NoteColor, small);

        var code = Lines(c.Source);
        float lineH = c.FontSize * 1.45f;
        float gutter = TextWidth(new string('9', code.Length.ToString().Length), format) + 12;
        float charW = TextWidth("M", format);
        var tokens = CodeHighlighter.Tokenize(c.Language, string.Join("\n", code));
        float y = CodePad + CodeHeader - 6;
        for (int i = 0; i < code.Length; i++, y += lineH)
        {
            string n = (i + 1).ToString();
            ds.DrawText(n, CodePad + gutter - 12 - TextWidth(n, format), y, CodeLine, format);
            foreach (var t in tokens[i])
            {
                // Monospaced: a token's x is its column times the character width.
                ds.DrawText(code[i].Substring(t.Start, t.Length), CodePad + gutter + t.Start * charW, y, TokenColor(t.Kind), format);
            }
        }
        if (c.Output.Length == 0) return;
        y += CodePad / 2;
        ds.DrawLine(CodePad, y, c.Width - CodePad, y, CodeLine, 1);
        y += 6;
        foreach (var line in Lines(c.Output))
        {
            bool err = line.Contains("Error") || line.StartsWith("Traceback") || line.StartsWith("Stopped after");
            ds.DrawText(line, CodePad + gutter, y, err ? ErrorColor : NoteColor, format);
            y += lineH;
        }
    }

    // ------------------------------------------------------------------ plots

    private static readonly Color[] CurveColors =
    [
        Color.FromArgb(255, 0x5F, 0xA8, 0xF5), Color.FromArgb(255, 0xFF, 0x7A, 0x1A), Color.FromArgb(255, 0x5F, 0xD3, 0x8D),
        Color.FromArgb(255, 0xFF, 0xC8, 0x3D), Color.FromArgb(255, 0xFF, 0x4D, 0x5E), Color.FromArgb(255, 0xC0, 0x8B, 0xF0),
    ];

    private static void DrawPlot(CanvasDrawingSession ds, PlotContent p, Color color, PlotSpec spec, PlotSpec? was = null, bool hide = false)
    {
        var (ymin, ymax) = spec.YRange();
        if (was is not null)
        {
            // Room for both, so the curve is seen to move and not the axis.
            var (a, b) = was.YRange();
            (ymin, ymax) = hide ? (a, b) : (Math.Min(a, ymin), Math.Max(b, ymax));
        }
        const float left = 40, bottom = 22, top = 6, right = 8;
        float w = MathF.Max(20, p.Width - left - right), h = MathF.Max(20, p.Height - top - bottom);
        float X(double x) => left + (float)((x - spec.XMin) / (spec.XMax - spec.XMin) * w);
        float Y(double y) => top + h - (float)((y - ymin) / (ymax - ymin) * h);
        var grid = Color.FromArgb(0x40, color.R, color.G, color.B);
        var axis = Color.FromArgb(0xB0, color.R, color.G, color.B);
        using var label = new CanvasTextFormat { FontFamily = FontFamily, FontSize = 10, WordWrapping = CanvasWordWrapping.NoWrap };

        foreach (var t in PlotSpec.Ticks(spec.XMin, spec.XMax, (int)Math.Clamp(w / 60, 3, 10)))
        {
            float x = X(t);
            ds.DrawLine(x, top, x, top + h, grid, 0.6f);
            string s = Calculator.Format(t);
            ds.DrawText(s, x - TextWidth(s, label) / 2, top + h + 4, axis, label);
        }
        foreach (var t in PlotSpec.Ticks(ymin, ymax, (int)Math.Clamp(h / 40, 3, 8)))
        {
            float y = Y(t);
            ds.DrawLine(left, y, left + w, y, grid, 0.6f);
            string s = Calculator.Format(t);
            ds.DrawText(s, left - 4 - TextWidth(s, label), y - 7, axis, label);
        }
        if (spec.XMin < 0 && spec.XMax > 0) ds.DrawLine(X(0), top, X(0), top + h, axis, 1f);
        if (ymin < 0 && ymax > 0) ds.DrawLine(left, Y(0), left + w, Y(0), axis, 1f);
        ds.DrawRectangle(left, top, w, h, grid, 0.8f);

        using var clip = ds.CreateLayer(1f, new Windows.Foundation.Rect(left, top, w, h));
        if (was is not null) Curves(was, Dashed, faint: true);
        if (!hide) Curves(spec, Round, faint: false);
        void Curves(PlotSpec from, CanvasStrokeStyle style, bool faint)
        {
            for (int i = 0; i < from.Curves.Count; i++)
            {
                var c = faint ? NoteColor : CurveColors[i % CurveColors.Length];
                foreach (var run in from.Sample(from.Curves[i], (int)Math.Clamp(w * (was is null ? 1.5f : 0.5f), 100, 1200), ymin, ymax))
                {
                    if (run.Count < 2) continue;
                    using var builder = new CanvasPathBuilder(ds);
                    builder.BeginFigure(X(run[0].X), Y(run[0].Y));
                    for (int j = 1; j < run.Count; j++) builder.AddLine(X(run[j].X), Y(run[j].Y));
                    builder.EndFigure(CanvasFigureLoop.Open);
                    using var geo = CanvasGeometry.CreatePath(builder);
                    ds.DrawGeometry(geo, c, faint ? 1.2f : 1.8f, style);
                }
            }
        }
        float ly = top + 4;
        if (spec.Curves.Count > 1)
            for (int i = 0; i < spec.Curves.Count; i++, ly += 14)
            {
                var c = CurveColors[i % CurveColors.Length];
                ds.FillRectangle(left + 6, ly + 5, 10, 2.5f, c);
                ds.DrawText(spec.Curves[i].Label, left + 20, ly, color, label);
            }
        foreach (var e in spec.Errors.Take(3))
        {
            ds.DrawText("⚠ " + e, left + 6, ly, ErrorColor, label);
            ly += 14;
        }
        if (spec.Curves.Count == 0 && spec.Errors.Count == 0)
            ds.DrawText("Write a curve, e.g. y = sin(x)", left + 6, ly, NoteColor, label);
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

    private static readonly Color PdfPlaceholder = Color.FromArgb(255, 0x2C, 0x2A, 0x27);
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
            await Task.Yield(); // after the frame that asked, see LoadAsync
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
            // Drawing asks for the picture, so let that frame end first: a small picture can be ready at once, and
            // showing it then would start a frame inside a frame.
            await Task.Yield();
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
