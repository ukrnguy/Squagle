using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Squagle.Connector;
using Squagle.Ink;
using Squagle.Table;

namespace Squagle.Study;

/// <summary>One line of working: handwriting, or a row of a typed formula (then <see cref="Typed"/> is its LaTeX).</summary>
/// <param name="Signature">What the ink looks like, wherever it is on the page. Changes when the line changes.</param>
public sealed record WorkingLine(RectF Box, IReadOnlyList<Stroke> Ink, string? Typed, string Signature)
{
    /// <summary>The box drawn round this line's answer. It ends the problem.</summary>
    public AnswerBox? Answer { get; init; }
}

public sealed record WorkingProblem(IReadOnlyList<WorkingLine> Lines)
{
    public bool Boxed => Lines[^1].Answer is not null;
    public RectF Area => Lines.Select(l => l.Box).Aggregate((a, b) => a.Union(b));
    public string Key => string.Join("|", Lines.Select(l => l.Signature)) + (Boxed ? "|box" : "");
}

/// <summary>
/// Finds the pieces of working on a page (build 8). A problem ends at a boxed answer, a typed heading, a line ruled
/// across, or a gap of three line heights. Columns side by side are kept apart.
/// </summary>
public static class ProblemFinder
{
    private const int MinStrokes = 3; // "x=" is already more; fewer is a bullet, a tick or a stray mark

    public static List<WorkingProblem> Find(IReadOnlyList<Stroke> strokes)
    {
        var boxes = AnswerBoxes.Find(strokes);
        var boxStrokes = boxes.Where(b => !b.Box.IsBlock).Select(b => b.Box).ToHashSet();
        var ink = strokes.Where(s => !s.IsBlock && !s.IsHighlighter && !boxStrokes.Contains(s) && s.Points.Count > 0).ToList();
        float letter = LetterHeight(ink.Where(Written));
        var breaks = strokes.Where(s => s.Block is TextContent).Select(s => s.Bounds).ToList();
        breaks.AddRange(Rules(ink, letter, out var ruled));

        var lines = WrittenLines(ink.Where(s => Written(s) && !ruled.Contains(s)).ToList(), letter);
        lines.AddRange(strokes.Where(s => s.Block is MathContent).SelectMany(TypedLines));
        foreach (var box in boxes)
        {
            // A box round several lines marks the last of them.
            int at = -1;
            for (int i = 0; i < lines.Count; i++)
                if (Holds(box, lines[i]) && (at < 0 || lines[i].Box.Center.Y > lines[at].Box.Center.Y)) at = i;
            if (at >= 0) lines[at] = lines[at] with { Answer = box };
        }
        return Group(lines.Select(l => l.Typed is { } t && Boxed.Match(t) is { Success: true } m ? l with { Typed = m.Groups[1].Value } : l).ToList(), breaks);
    }

    // The checker reads what is in the box; the box itself only says where the answer is.
    private static readonly Regex Boxed = new(@"^\s*\\boxed\s*\{(.*)\}\s*$", RegexOptions.Compiled | RegexOptions.Singleline);

    private static bool Written(Stroke s) => !s.IsShape && s.Smart is null;

    private static bool Holds(AnswerBox box, WorkingLine line) =>
        line.Typed is null ? line.Ink.Any(box.Hides)
        : box.Box.IsBlock ? ReferenceEquals(box.Box, line.Ink[0]) && line.Typed.Contains(@"\boxed", StringComparison.Ordinal)
        : box.Area.Contains(line.Box.Center);

    // ------------------------------------------------------------------ lines

    private static float LetterHeight(IEnumerable<Stroke> ink)
    {
        var tall = ink.Select(s => s.Bounds.Height).Where(h => h >= 5).Order().ToList();
        return tall.Count == 0 ? 14 : Math.Clamp(tall[tall.Count / 2], 6, 60);
    }

    private static float Overlap(float a0, float a1, float b0, float b1) => MathF.Min(a1, b1) - MathF.Max(a0, b0);
    private static float Across(RectF a, RectF b) => Overlap(a.X, a.Right, b.X, b.Right);
    private static float Down(RectF a, RectF b) => Overlap(a.Y, a.Bottom, b.Y, b.Bottom);

    /// <summary>Lines ruled across the page. A long fraction bar has writing along most of it, close on both sides.</summary>
    private static List<RectF> Rules(List<Stroke> ink, float letter, out HashSet<Stroke> ruled)
    {
        ruled = new HashSet<Stroke>();
        foreach (var s in ink)
        {
            var b = s.Bounds;
            if (b.Width < MathF.Max(150, 8 * letter) || b.Height > 0.08f * b.Width) continue;
            if (!IsBar(b, ink, letter)) ruled.Add(s);
        }
        return ruled.Select(s => s.Bounds).ToList();
    }

    private static bool IsBar(RectF bar, IEnumerable<Stroke> ink, float letter)
    {
        RectF above = RectF.Empty, below = RectF.Empty;
        foreach (var o in ink)
        {
            var b = o.Bounds;
            if (b == bar || Across(bar, b) < 0.5f * b.Width) continue;
            if (bar.Center.Y - b.Bottom is var up && up > -0.3f * letter && up < 0.8f * letter) above = above.Union(b);
            if (b.Y - bar.Center.Y is var down && down > -0.3f * letter && down < 0.8f * letter) below = below.Union(b);
        }
        return !above.IsEmpty && !below.IsEmpty && MathF.Max(Across(bar, above), Across(bar, below)) > 0.6f * bar.Width;
    }

    private static List<WorkingLine> WrittenLines(List<Stroke> ink, float letter)
    {
        ink = ink.OrderBy(s => s.Bounds.X).ToList();
        int n = ink.Count;
        var box = ink.Select(s => Thick(s.Bounds, 0.2f * letter)).ToArray();
        var parent = Enumerable.Range(0, n).ToArray();
        int Root(int i) { while (parent[i] != i) i = parent[i] = parent[parent[i]]; return i; }

        bool Small(int i) => MathF.Max(ink[i].Bounds.Width, ink[i].Bounds.Height) < 0.4f * letter;
        // Letters beside each other share a line when they share enough height.
        var open = new List<int>();
        for (int i = 0; i < n; i++)
        {
            open.RemoveAll(j => box[j].Right < box[i].X - 1.2f * letter);
            foreach (int j in open)
                if (Down(box[i], box[j]) >= 0.3f * MathF.Min(box[i].Height, box[j].Height)) parent[Root(i)] = Root(j);
            open.Add(i);
        }
        for (int i = 0; i < n; i++)
        {
            var b = ink[i].Bounds;
            if (Small(i))
            {
                // The dot of an i, a prime, a degree sign: goes with whatever is nearest.
                int near = -1;
                float best = 0.8f * letter;
                for (int j = 0; j < n; j++)
                {
                    if (j == i || Small(j)) continue;
                    float d = new Vector2(MathF.Max(0, -Across(box[i], box[j])), MathF.Max(0, -Down(box[i], box[j]))).Length();
                    if (d < best) (near, best) = (j, d);
                }
                if (near >= 0) parent[Root(i)] = Root(near);
            }
            else if (b.Width > 0.8f * letter && b.Height < 0.3f * MathF.Max(letter, 0.5f * b.Width) && IsBar(b, ink, letter))
            {
                for (int j = 0; j < n; j++)
                    if (j != i && Across(b, ink[j].Bounds) >= 0.5f * ink[j].Bounds.Width && -Down(b, ink[j].Bounds) < 0.8f * letter) parent[Root(j)] = Root(i);
            }
        }

        // Then whole groups: limits above and below a tall sign, and the parts of one line with wide gaps.
        var groups = Enumerable.Range(0, n).GroupBy(Root).Select(g => (Strokes: g.Select(i => ink[i]).ToList(), Box: g.Select(i => box[i]).Aggregate((a, b) => a.Union(b)))).ToList();
        for (bool joined = true; joined;)
        {
            joined = false;
            for (int i = 0; i < groups.Count; i++)
                for (int j = groups.Count - 1; j >= 0 && i < groups.Count; j--)
                {
                    if (i == j) continue;
                    var (a, b) = (groups[i], groups[j]);
                    bool sameRow = Down(a.Box, b.Box) >= 0.5f * MathF.Min(a.Box.Height, b.Box.Height) && -Across(a.Box, b.Box) < 4 * letter;
                    bool limit = b.Box.Height < 1.1f * letter && b.Box.Width < 3 * letter && -Down(a.Box, b.Box) < 0.35f * letter
                        && a.Strokes.Any(s => s.Bounds.Height > 1.3f * letter && Across(s.Bounds, b.Box) > 0 && -Down(s.Bounds, b.Box) < 0.35f * letter);
                    if (!sameRow && !limit) continue;
                    groups[i] = (a.Strokes.Concat(b.Strokes).ToList(), a.Box.Union(b.Box));
                    groups.RemoveAt(j);
                    if (j < i) i--;
                    joined = true;
                }
        }
        return groups.Where(g => g.Strokes.Count >= MinStrokes && g.Box.Height > 0.4f * letter).Select(g =>
        {
            var strokes = g.Strokes.OrderBy(s => s.Seq).ToList();
            return new WorkingLine(strokes.Select(s => s.Bounds).Aggregate((a, b) => a.Union(b)), strokes, null, Signature(strokes));
        }).ToList();
    }

    private static RectF Thick(RectF b, float least) => b.Height >= least ? b : new RectF(b.X, b.Center.Y - least / 2, b.Width, least);

    /// <summary>The same ink moved elsewhere keeps its signature, so nothing is read twice.</summary>
    internal static string Signature(IReadOnlyList<Stroke> ink)
    {
        float x0 = ink.Min(s => s.Points.Min(p => p.X)), y0 = ink.Min(s => s.Points.Min(p => p.Y));
        var text = new StringBuilder();
        // In reading order, not in the order the strokes came: undo and redo may change that.
        foreach (var s in ink.Select(s => string.Join(' ', s.Points.Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.X - x0:0},{p.Y - y0:0}")))).Order(StringComparer.Ordinal))
            text.Append(s).Append('/');
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())), 0, 12);
    }

    private static IEnumerable<WorkingLine> TypedLines(Stroke block)
    {
        var rows = PageText.LatexLines(((MathContent)block.Block!).Latex).ToList();
        var b = block.Bounds;
        float h = b.Height / Math.Max(1, rows.Count);
        return rows.Select((r, i) => new WorkingLine(new RectF(b.X, b.Y + i * h, b.Width, h), [block], r, "typed:" + r));
    }

    // ------------------------------------------------------------------ problems

    private static List<WorkingProblem> Group(List<WorkingLine> lines, List<RectF> breaks)
    {
        if (lines.Count == 0) return [];
        float height = lines.Select(l => l.Box.Height).Order().ElementAt((lines.Count - 1) / 2);
        var problems = new List<List<WorkingLine>>();
        foreach (var line in lines.OrderBy(l => l.Box.Center.Y).ThenBy(l => l.Box.X))
        {
            var home = problems.Where(p => Joins(p[^1], line)).MinBy(p => line.Box.Y - p[^1].Box.Bottom);
            if (home is null) problems.Add([line]); else home.Add(line);
        }
        return problems.Select(p => new WorkingProblem(p)).ToList();

        bool Joins(WorkingLine last, WorkingLine next)
        {
            var (a, b) = (last.Box, next.Box);
            float gap = b.Y - a.Bottom;
            if (last.Answer is not null || gap >= 3 * height || gap < -0.4f * MathF.Min(a.Height, b.Height) || Across(a, b) < -2 * height) return false;
            var both = a.Union(b);
            return !breaks.Any(r => r.Center.Y > a.Center.Y && r.Center.Y < b.Center.Y && Across(r, both) > 0.3f * MathF.Min(r.Width, both.Width));
        }
    }
}
