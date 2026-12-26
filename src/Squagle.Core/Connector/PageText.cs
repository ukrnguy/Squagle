using System.Globalization;
using System.Text.RegularExpressions;
using Squagle.Calc;
using Squagle.Diagrams;
using Squagle.Ink;
using Squagle.Objects;
using Squagle.Storage;
using Squagle.Study;

namespace Squagle.Connector;

/// <summary>A page written out as lines of plain text, for Claude to read.</summary>
public static class PageText
{
    private const int MaxShapes = 100;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // Top to bottom; blocks side by side (within half a line) left to right, as InkSurface.Calc.cs orders them.
    private static (float, float) PageOrder(Stroke s) => (MathF.Round(s.Bounds.Y / 12f), s.Bounds.X);

    public static List<string> Describe(NotebookStore notebook, string pageId)
    {
        var strokes = notebook.StrokesOf(pageId);
        var lines = new List<string>();
        var blocks = strokes.Where(s => s.IsBlock).OrderBy(PageOrder).ToList();
        AddBlocks(lines, blocks, notebook);
        AddChecks(lines, strokes, notebook, pageId);
        AddShapes(lines, strokes);
        AddHandwriting(lines, notebook, pageId);
        if (lines.Count == 0) lines.Add("This page is empty.");
        return lines;
    }

    private static void AddBlocks(List<string> lines, List<Stroke> blocks, NotebookStore notebook)
    {
        if (blocks.Count == 0) return;
        var sheet = new LiveSheet(blocks.Select((s, i) => (s, i)).Select(b => (LiveBlock?)(b.s.Block switch
        {
            CalcContent c => new LiveBlock(b.i, LiveKind.Calc, c.Source),
            MathContent m => new LiveBlock(b.i, LiveKind.Formula, m.Latex),
            SceneContent sc => new LiveBlock(b.i, LiveKind.Scene, sc.Source, sc.Scene),
            Graph3DContent g => new LiveBlock(b.i, LiveKind.Graph3D, g.Source),
            Scene3DContent g => new LiveBlock(b.i, LiveKind.Scene3D, g.Source),
            PlotContent p => new LiveBlock(b.i, LiveKind.Plot, p.Source),
            _ => null,
        })).OfType<LiveBlock>());

        lines.Add("## On the page, top to bottom");
        for (int i = 0; i < blocks.Count; i++)
        {
            switch (blocks[i].Block)
            {
                case TextContent t:
                    lines.Add("Text:");
                    lines.AddRange(Lines(t.Text));
                    break;
                case MathContent m:
                    lines.Add("Formula: " + m.Latex.ReplaceLineEndings(" "));
                    // A letter alone reads as a unit ("A" is an ampere), which says nothing about the page.
                    foreach (var l in sheet.Lines(i).Where(l => l.Result is not null && l.Input.Any(char.IsDigit))) lines.Add("  worked out: " + l.Result);
                    break;
                case CalcContent:
                    lines.Add("Calculation:");
                    foreach (var l in sheet.Lines(i).Where(l => l.Input.Trim().Length > 0))
                        lines.Add("  " + l.Input.Trim() + (l.Result is not null ? $"   [answer: {l.Result}]" : l.Error is not null ? $"   [no answer: {l.Error}]" : ""));
                    break;
                case PlotContent p:
                    var plot = sheet.PlotOf(i);
                    lines.Add($"Graph, x from {N(plot.XMin)} to {N(plot.XMax)}:");
                    lines.AddRange(Lines(p.Source));
                    break;
                case SceneContent sc:
                    var scene = sheet.SceneOf(i);
                    lines.Add($"Moving picture, {Scenes.Title(sc.Scene)}:");
                    lines.AddRange(scene.Givens.Select(g => "  given: " + g.Text + (g.Missing ? " (missing)" : "")));
                    lines.AddRange(scene.Answers.Where(a => a.Text is not null).Select(a => $"  answer: {a.Name} = {a.Text}"));
                    if (scene.Note is not null) lines.Add("  " + scene.Note);
                    break;
                case Graph3DContent g:
                    lines.Add("3D graph:");
                    lines.AddRange(Lines(g.Source));
                    break;
                case Scene3DContent g:
                    var space = sheet.SpaceOf(i);
                    lines.Add("3D picture:");
                    lines.AddRange(Lines(g.Source));
                    lines.AddRange(space.Vectors.Select(v =>
                        $"  vector {v.Name}: ({Q(v.V.X, v.Dim)}, {Q(v.V.Y, v.Dim)}, {Q(v.V.Z, v.Dim)}), size {Q(v.Size, v.Dim)}"));
                    lines.AddRange(space.Solids.Select(s => $"  {s.Kind.ToString().ToLowerInvariant()} {s.Name}: volume {Q(s.Volume, s.Dim.Pow(3))}"));
                    break;
                case CodeContent c:
                    lines.Add($"Code ({c.Language}):");
                    lines.AddRange(Lines(c.Source));
                    if (c.Output.Trim().Length > 0)
                    {
                        lines.Add("Output of its last run:");
                        lines.AddRange(Lines(c.Output));
                    }
                    break;
                case SymbolContent sy:
                    lines.Add("Symbol: " + (Symbols.Find(sy.SymbolId)?.Name ?? sy.SymbolId));
                    break;
                case PdfPageContent pdf:
                    lines.Add($"Imported PDF, page {pdf.PageIndex + 1}:");
                    lines.AddRange(Lines(notebook.PdfTextOf(blocks[i].Id) ?? "(no text in it)"));
                    break;
                case ImageContent:
                    lines.Add("Picture (you can't see it here).");
                    break;
            }
        }
    }

    // ------------------------------------------------------------------ step checks

    /// <summary>The lines of an aligned formula, or the formula itself.</summary>
    internal static IEnumerable<string> LatexLines(string latex)
    {
        var m = Regex.Match(latex.Trim(), @"^\\begin\{(aligned|align\*?|gathered)\}(?<body>.*)\\end\{\1\}$", RegexOptions.Singleline);
        if (!m.Success || m.Groups["body"].Value.Contains(@"\begin")) return [latex.Trim()];
        return Regex.Split(m.Groups["body"].Value, @"\\\\").Select(l => l.Replace("&", "").Trim()).Where(l => l.Length > 0);
    }

    /// <summary>The working on the page with Squagle's marks. Handwritten lines count once Squagle has read them.</summary>
    private static void AddChecks(List<string> lines, List<Stroke> strokes, NotebookStore notebook, string pageId)
    {
        var saved = notebook.ChecksOf(pageId); // steps the student called fine get no mark here either
        foreach (var problem in ProblemFinder.Find(strokes).Where(p => p.Lines.Count > 1))
        {
            var reads = problem.Lines.Select(l => l.Typed is { } typed ? LineRead.Typed(typed) : notebook.LineReadOf(l.Signature)).OfType<LineRead>().ToList();
            if (reads.Count < problem.Lines.Count) continue;
            var results = WorkingCheck.Check(problem, reads, saved.IsDismissed).Lines;
            if (results.All(r => r.Mark is LineMark.None or LineMark.CantTell)) continue;
            lines.Add("## Steps, checked by Squagle");
            foreach (var r in results) lines.Add($"{(r.Read.Latex.Length > 0 ? r.Read.Latex : "(a line Squagle couldn't read)")}   [{Words(r)}]");
        }
    }

    private static string Words(CheckedLine r) => r.Mark switch
    {
        LineMark.Follows => (r.First ? "both sides agree" : "follows from the lines above") + (r.Note is null ? "" : ", but it " + r.Note),
        LineMark.LookAgain => "worth another look: " + StepChecker.Words(r.Reason ?? StepReason.Step),
        LineMark.CantTell when !r.Read.Sure => "handwriting, not read for sure",
        _ => "can't tell",
    };

    internal static string Words(StepResult r) => r.Verdict switch
    {
        StepVerdict.Follows => "follows from the lines above" + (r.Note is null ? "" : ", but it " + r.Note),
        StepVerdict.LookAgain => "worth another look: " + StepChecker.Words(r.Reason ?? StepReason.Step),
        _ => "can't tell",
    };

    // ------------------------------------------------------------------ shapes and handwriting

    private static void AddShapes(List<string> lines, List<Stroke> strokes)
    {
        var shapes = strokes.Where(s => s.Smart is not null).OrderBy(PageOrder).ToList();
        int plain = strokes.Count(s => !s.IsBlock && s.IsShape && s.Smart is null);
        if (shapes.Count + plain == 0) return;
        lines.Add("## Shapes (sizes as drawn on the paper)");
        foreach (var s in shapes.Take(MaxShapes))
        {
            var o = s.Smart!;
            string name = Registry.Find(o.Kind)?.Name ?? o.Kind;
            string size = o.Graph is not null ? "" : ShapeProperties.Chip(o.Geometry);
            lines.Add(size.Length > 0 ? $"{name}: {size}" : name);
        }
        int more = Math.Max(0, shapes.Count - MaxShapes) + plain;
        if (more > 0) lines.Add($"and {more} more without sizes");
    }

    private static void AddHandwriting(List<string> lines, NotebookStore notebook, string pageId)
    {
        var (words, current) = notebook.HandwritingWords(pageId);
        if (words.Count > 0)
        {
            lines.Add("## Handwriting, read by Windows");
            lines.Add("It can be misread, above all maths. A word Windows wasn't sure of has its other readings after it.");
            foreach (var line in words)
                lines.Add(string.Join(" ", line.Select(w => w.Alternates.Count == 0 ? w.Text
                    : $"{w.Text} [unsure, or: {string.Join(", ", w.Alternates.Take(3))}]")));
        }
        if (!current) lines.Add("Some handwriting on this page hasn't been read yet, so it is missing here.");
    }

    private static IEnumerable<string> Lines(string text) =>
        text.ReplaceLineEndings("\n").Split('\n').Where(l => l.Trim().Length > 0).Select(l => "  " + l.TrimEnd());

    private static string N(double v) => v.ToString("G6", Inv);
    private static string Q(double v, Dim d) => Units.Format(new Quantity(v, d));
}
