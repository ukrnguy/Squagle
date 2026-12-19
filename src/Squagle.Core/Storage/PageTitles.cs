using System.Globalization;
using Squagle.Ink;

namespace Squagle.Storage;

/// <summary>
/// Pages name themselves (v0.16): from the first line written on them, or the date when that can't be read.
/// Only pages still called "Untitled page" are named; a name you typed is never replaced.
/// </summary>
public static class PageTitles
{
    public const string Default = "Untitled page";
    public const int MaxLength = 48;

    public static bool IsDefault(string? title) =>
        string.IsNullOrWhiteSpace(title) || title.Trim() is Default or "Untitled";

    /// <summary>
    /// The first line on the page: a typed text box at the top gives its first line as text; otherwise the ink
    /// strokes in the topmost band, left to right, for handwriting recognition. Shapes, highlighter, pictures and
    /// other blocks are skipped.
    /// </summary>
    public static (string? Typed, List<Stroke> Ink) FirstLine(IReadOnlyList<Stroke> strokes)
    {
        var items = strokes.Where(s => s.Block is TextContent || (!s.IsBlock && !s.IsShape && !s.IsHighlighter && s.Points.Count > 1)).ToList();
        if (items.Count == 0) return (null, new());
        var top = items.MinBy(s => s.Bounds.Y)!;
        if (top.Block is TextContent t)
        {
            var line = t.Text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
            return (line, new());
        }
        var ink = items.Where(s => !s.IsBlock).OrderBy(s => s.Bounds.Y).ToList();
        // Letter height from the first few strokes; a line is the band one and a half letters tall below the top.
        var heights = ink.Take(30).Select(s => s.Bounds.Height).OrderBy(h => h).ToList();
        float h = Math.Clamp(heights[heights.Count / 2], 10f, 60f);
        float top0 = ink[0].Bounds.Y, bottom = top0 + 1.6f * h;
        var line0 = ink.Where(s => s.Bounds.Y + s.Bounds.Height / 2 <= bottom && s.Bounds.Height < 4 * h).OrderBy(s => s.Bounds.X).ToList();
        return (null, line0);
    }

    /// <summary>A recogniser's text tidied into a title, or null when it doesn't look like words.</summary>
    public static string? Clean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        string s = string.Join(' ', words).Trim(' ', '.', ',', ';', ':', '-', '_', '|');
        if (s.Count(char.IsLetter) < 2) return null;
        if (s.Length > MaxLength)
        {
            int cut = s.LastIndexOf(' ', MaxLength);
            s = (cut > MaxLength / 2 ? s[..cut] : s[..MaxLength]).TrimEnd() + "…";
        }
        return s;
    }

    /// <summary>"Notes, Dec 19" (with the year when it isn't this year).</summary>
    public static string DateTitle(DateTime page, DateTime now) =>
        "Notes, " + page.ToString(page.Year == now.Year ? "MMM d" : "MMM d, yyyy", CultureInfo.InvariantCulture);
}
