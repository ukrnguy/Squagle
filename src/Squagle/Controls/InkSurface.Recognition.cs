using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.UI;
using Squagle.Ink;
using Squagle.Storage;
using Squagle.Recognition;
using Squagle.Rendering;
using Windows.UI;
using WinInk = Windows.UI.Input.Inking;

namespace Squagle.Controls;

/// <summary>
/// Handwriting to typed text (the Windows handwriting recogniser, offline) and to LaTeX (Pix2Text's
/// formula model, offline). The selected ink is replaced by a text or formula block in one undoable step.
/// </summary>
public sealed partial class InkSurface
{
    /// <summary>The selected handwriting (not blocks), for the Convert menu.</summary>
    public IReadOnlyList<Stroke> SelectedInk => _selection.Where(s => !s.IsBlock).ToList();

    private static RectF BoundsOf(IEnumerable<Stroke> strokes)
    {
        var r = RectF.Empty;
        foreach (var s in strokes) r = r.Union(s.Bounds);
        return r;
    }

    // ------------------------------------------------------------------ text

    /// <summary>Recognises the selected handwriting as text and replaces it with a text block.</summary>
    public async Task<string> ConvertSelectionToTextAsync()
    {
        var ink = SelectedInk;
        if (ink.Count == 0) return "Select some handwriting first";
        string? text;
        try
        {
            text = await RecognizeTextAsync(ink);
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Text recognition failed: " + ex.Message);
            return "Windows couldn't read that handwriting (" + ex.Message + ")";
        }
        if (string.IsNullOrWhiteSpace(text)) return "No words recognised. Is an English handwriting pack installed? (Settings > Time & language > Language)";

        var box = BoundsOf(ink);
        int lines = text.Count(c => c == '\n') + 1;
        float size = Math.Clamp(box.Height / lines * 0.62f, 12f, 48f);
        float width = Math.Max(box.Width * 1.1f, 120f);
        var content = new TextContent(text, size, width, BlockRenderer.MeasureText(text, size, width));
        ReplaceInk(ink, content, new Vector2(box.X, box.Y));
        Diagnostics.Log($"Handwriting to text: {text.Length} characters");
        return "Converted to text. Ctrl+Z puts your handwriting back";
    }

    /// <summary>Windows' own recogniser, word by word, read in lines from top to bottom.</summary>
    public static async Task<string> RecognizeTextAsync(IReadOnlyList<Stroke> ink)
    {
        var builder = new WinInk.InkStrokeBuilder();
        var container = new WinInk.InkStrokeContainer();
        // Same cleaning as handwriting search: no taps, repeated or broken points reach Windows' recogniser.
        foreach (var s in InkReading.Clean(ink.Select(s => (IReadOnlyList<InkPoint>)s.Points)))
        {
            var pts = s.Select(p => new WinInk.InkPoint(new Windows.Foundation.Point(p.X, p.Y), p.Pressure)).ToList();
            container.AddStroke(builder.CreateStrokeFromInkPoints(pts, Matrix3x2.Identity));
        }
        if (container.GetStrokes().Count == 0) return "";
        var recognizer = new WinInk.InkRecognizerContainer();
        var results = await recognizer.RecognizeAsync(container, WinInk.InkRecognitionTarget.All);
        var words = results
            .Select(r => (Rect: r.BoundingRect, Text: r.GetTextCandidates().FirstOrDefault() ?? ""))
            .Where(w => w.Text.Length > 0)
            .ToList();
        if (words.Count == 0) return "";

        // Group words into lines: a word joins a line when its middle is within that line's height.
        double typical = words.Select(w => w.Rect.Height).OrderBy(h => h).ElementAt(words.Count / 2);
        var lines = new List<List<(Windows.Foundation.Rect Rect, string Text)>>();
        foreach (var w in words.OrderBy(w => w.Rect.Y + w.Rect.Height / 2))
        {
            double mid = w.Rect.Y + w.Rect.Height / 2;
            var line = lines.FirstOrDefault(l => Math.Abs(l.Average(x => x.Rect.Y + x.Rect.Height / 2) - mid) < typical * 0.6);
            if (line is null) lines.Add(line = new());
            line.Add(w);
        }
        return string.Join("\n", lines.Select(l => string.Join(" ", l.OrderBy(w => w.Rect.X).Select(w => w.Text))));
    }

    /// <summary>How many handwriting recognisers Windows offers (0 means no handwriting language pack).</summary>
    public static int TextRecognizerCount()
    {
        try { return new WinInk.InkRecognizerContainer().GetRecognizers().Count; }
        catch { return -1; }
    }

    // ------------------------------------------------------------------ formulas

    /// <summary>Recognises the selected handwriting as a formula and replaces it with a LaTeX block.</summary>
    public async Task<string> ConvertSelectionToFormulaAsync(FormulaRecognizer recognizer)
    {
        var ink = SelectedInk;
        if (ink.Count == 0) return "Select a handwritten formula first";
        var started = DateTime.Now;
        string latex, raw;
        try
        {
            (raw, latex) = await ReadFormulaAsync(recognizer, ink.Select(s => (IReadOnlyList<InkPoint>)s.Points.ToList()).ToList());
        }
        catch (Exception ex)
        {
            Diagnostics.Log("Formula recognition failed: " + ex.Message);
            return "Couldn't read that formula (" + ex.Message + ")";
        }
        Diagnostics.Log($"Handwriting to LaTeX in {(DateTime.Now - started).TotalMilliseconds:0} ms: {latex}");
        if (latex.Length == 0) return "No formula recognised";

        var box = BoundsOf(ink);
        var (_, h22) = BlockRenderer.MathSize(latex, MathContent.DefaultFontSize);
        float size = Math.Clamp(MathContent.DefaultFontSize * box.Height / Math.Max(h22, 1), 14f, 64f);
        var (mw, mh) = BlockRenderer.MathSize(latex, size);
        ReplaceInk(ink, new MathContent(latex, size, mw, mh), new Vector2(box.X, box.Y));
        if (_selection.LastOrDefault(s => s.IsBlock) is { } placed) _recognisedLatex[placed.Id] = raw;
        return "Converted to LaTeX. Edit to fix a symbol; Ctrl+Z puts your handwriting back";
    }

    /// <summary>Fixes this hand made to recognised formulas; null = don't remember them.</summary>
    public FormulaFixes? FormulaFixes { get; set; }
    public string FormulaFixesPath { get; set; } = Squagle.Recognition.FormulaFixes.DefaultPath;

    /// <summary>What the model read for each formula block made this session, so an edit to it can be learned.</summary>
    private readonly Dictionary<Guid, string> _recognisedLatex = new();

    /// <summary>
    /// Reads handwritten math (v0.17 part D): split into lines, each line read on its own with beam search, lines
    /// joined into one aligned block, then remembered fixes applied. Returns what the model read and the result.
    /// </summary>
    public async Task<(string Raw, string Latex)> ReadFormulaAsync(FormulaRecognizer recognizer, IReadOnlyList<IReadOnlyList<InkPoint>> strokes)
    {
        var bounds = strokes.Select(s => RectF.Bounds(s.Select(p => p.Position).ToArray())).ToList();
        var lines = FormulaLines.Split(bounds.Select(b => (b.Y, b.Y + b.Height)).ToList());
        var read = new List<string>();
        foreach (var line in lines)
        {
            var (gray, w, h) = RenderGray(line.Select(i => strokes[i]).ToList());
            read.Add(await Task.Run(() => recognizer.Recognize(gray, w, h)));
        }
        string raw = FormulaLines.Join(read);
        string latex = FormulaFixes?.Apply(raw) ?? raw;
        if (lines.Count > 1) Diagnostics.Log($"Formula read as {lines.Count} lines");
        if (latex != raw) Diagnostics.Log($"Remembered fix applied: {raw} -> {latex}");
        return (raw, latex);
    }

    /// <summary>A formula block made from handwriting was edited: remember the fix.</summary>
    private void LearnFormulaFix(Stroke before, Stroke after)
    {
        if (FormulaFixes is null || !_recognisedLatex.Remove(before.Id, out var raw)) return;
        if (after.Block is not MathContent { Latex: var corrected } || corrected == raw) return;
        FormulaFixes.Learn(raw, corrected);
        try { FormulaFixes.Save(FormulaFixesPath); }
        catch (Exception ex) { Diagnostics.Log("Couldn't save formula fixes: " + ex.Message); }
        Diagnostics.Log($"Learned formula fix: {raw} -> {corrected}");
    }

    /// <summary>
    /// The ink drawn black on white, about 100 px tall, as one grey byte per pixel. Strokes are drawn at one even
    /// thickness (2.6 px), whatever the pen width or zoom, like the formulas the model was trained on.
    /// </summary>
    private (byte[] Gray, int W, int H) RenderGray(IReadOnlyList<Stroke> ink) =>
        RenderGray(ink.Select(s => (IReadOnlyList<InkPoint>)s.Points.ToList()).ToList());

    private (byte[] Gray, int W, int H) RenderGray(IReadOnlyList<IReadOnlyList<InkPoint>> ink)
    {
        var box = RectF.Bounds(ink.SelectMany(s => s).Select(p => p.Position).ToArray());
        float scale = Math.Clamp(100f / Math.Max(box.Height, 1), 0.2f, 4f);
        if (box.Width * scale > 1600) scale = 1600 / box.Width;
        const int pad = 10;
        int w = (int)MathF.Ceiling(box.Width * scale) + 2 * pad, h = (int)MathF.Ceiling(box.Height * scale) + 2 * pad;
        using var target = new CanvasRenderTarget(_device, w, h, 96);
        using (var ds = target.CreateDrawingSession())
        {
            ds.Clear(Colors.White);
            ds.Antialiasing = CanvasAntialiasing.Antialiased;
            ds.Transform = Matrix3x2.CreateTranslation(-box.X, -box.Y) * Matrix3x2.CreateScale(scale) * Matrix3x2.CreateTranslation(pad, pad);
            foreach (var s in ink) InkRenderer.DrawPoints(ds, s, Colors.Black, 2.6f / scale, true, null);
        }
        return (ToGray(target.GetPixelBytes()), w, h);
    }

    private static byte[] ToGray(byte[] bgra)
    {
        var g = new byte[bgra.Length / 4];
        for (int i = 0; i < g.Length; i++)
            g[i] = (byte)((bgra[4 * i] * 29 + bgra[4 * i + 1] * 150 + bgra[4 * i + 2] * 77) >> 8);
        return g;
    }

    private void ReplaceInk(IReadOnlyList<Stroke> ink, BlockContent content, Vector2 topLeft)
    {
        var block = Stroke.CreateBlock(content, topLeft, ink[0].Color);
        Document.Remove(ink);
        Document.Add(block);
        Document.Commit(new ReplaceOp(ink.ToList(), new[] { block }));
        Select(_selection.Where(s => s.IsBlock).Append(block));
    }

    /// <summary>
    /// CI check: draws a printed formula black on white and reads it back with the model, so a build proves
    /// the model downloads, loads and decodes. Returns the LaTeX it read.
    /// </summary>
    public (byte[] Gray, int W, int H) RenderSampleFormula(string latex)
    {
        var (mw, mh) = BlockRenderer.MathSize(latex, 40);
        var block = Stroke.CreateBlock(new MathContent(latex, 40, mw, mh), new Vector2(10, 10), 0xFF000000);
        int w = (int)MathF.Ceiling(mw) + 20, h = (int)MathF.Ceiling(mh) + 20;
        using var target = new CanvasRenderTarget(_device, w, h, 96);
        using (var ds = target.CreateDrawingSession())
        {
            ds.Clear(Colors.White);
            InkRenderer.DrawStroke(ds, block);
        }
        return (ToGray(target.GetPixelBytes()), w, h);
    }
}
