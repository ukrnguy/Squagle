using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Squagle.Ink;

namespace Squagle.Study;

/// <summary>One card: a prompt and its answer. <see cref="IsFormula"/> answers are LaTeX.</summary>
public sealed record Card(string Front, string Back, string PageTitle, bool IsFormula = false)
{
    /// <summary>Stable id from the card's text, so progress survives edits elsewhere on the page.</summary>
    public string Key => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Front + "\u0001" + Back)))[..16];
}

/// <summary>Where a card is in its Leitner box schedule.</summary>
public sealed record CardProgress(int Box, DateTime Due);

/// <summary>
/// Cards written in notes: in a text block, a line <c>term :: meaning</c>, or a <c>Q:</c> line followed by an
/// <c>A:</c> line. A named formula (<c>\sigma = \frac{My}{I}</c>) gives a card "σ = ?" → the formula.
/// </summary>
public static class Flashcards
{
    public static List<Card> FromBlocks(string pageTitle, IEnumerable<BlockContent> blocks)
    {
        var cards = new List<Card>();
        foreach (var b in blocks)
        {
            switch (b)
            {
                case TextContent t:
                    cards.AddRange(FromText(pageTitle, t.Text));
                    break;
                case MathContent m when FormulaPrompt(m.Latex) is { } prompt:
                    cards.Add(new Card(prompt, m.Latex, pageTitle, IsFormula: true));
                    break;
            }
        }
        return cards;
    }

    public static IEnumerable<Card> FromText(string pageTitle, string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n').Select(l => l.Trim()).ToList();
        for (int i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            int sep = line.IndexOf("::", StringComparison.Ordinal);
            if (sep > 0 && sep < line.Length - 2)
            {
                string front = line[..sep].Trim(), back = line[(sep + 2)..].Trim();
                if (front.Length > 0 && back.Length > 0) yield return new Card(front, back, pageTitle);
                continue;
            }
            if (line.StartsWith("Q:", StringComparison.OrdinalIgnoreCase) && i + 1 < lines.Count &&
                lines[i + 1].StartsWith("A:", StringComparison.OrdinalIgnoreCase))
            {
                yield return new Card(line[2..].Trim(), lines[i + 1][2..].Trim(), pageTitle);
                i++;
            }
        }
    }

    /// <summary>"lhs = ?" for a formula with a short left side, so it can be asked; null otherwise.</summary>
    public static string? FormulaPrompt(string latex)
    {
        int eq = latex.IndexOf('=');
        if (eq <= 0 || eq == latex.Length - 1) return null;
        string lhs = latex[..eq].Trim();
        if (lhs.Length == 0 || lhs.Length > 24) return null;
        return lhs + " = ?";
    }

    // ------------------------------------------------------------------ scheduling

    /// <summary>Days until a card is due again, by box: new and missed cards come back the same session.</summary>
    public static readonly int[] BoxDays = [0, 1, 3, 7, 14, 30];

    public static CardProgress Review(CardProgress? current, bool knewIt, DateTime now)
    {
        int box = knewIt ? Math.Min((current?.Box ?? 0) + 1, BoxDays.Length - 1) : 0;
        return new CardProgress(box, now.Date.AddDays(BoxDays[box]));
    }

    /// <summary>Cards to study now: due ones first (lowest box first), then new ones, up to <paramref name="max"/>.</summary>
    public static List<Card> Session(IReadOnlyList<Card> cards, IReadOnlyDictionary<string, CardProgress> progress, DateTime now, int max = 20)
    {
        var due = cards.Where(c => progress.TryGetValue(c.Key, out var p) && p.Due <= now).OrderBy(c => progress[c.Key].Box);
        var fresh = cards.Where(c => !progress.ContainsKey(c.Key));
        return due.Concat(fresh).DistinctBy(c => c.Key).Take(max).ToList();
    }

    // ------------------------------------------------------------------ saving progress

    public static Dictionary<string, CardProgress> Load(string path)
    {
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize<Dictionary<string, CardProgress>>(File.ReadAllText(path)) ?? new();
        }
        catch (Exception ex) when (ex is IOException or JsonException) { }
        return new();
    }

    public static void Save(string path, IReadOnlyDictionary<string, CardProgress> progress)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(progress));
        File.Move(tmp, path, true);
    }
}

/// <summary>Formulas gathered from a notebook for a formula sheet, grouped by the page they came from.</summary>
public static class FormulaSheet
{
    public static List<(string PageTitle, List<string> Latex)> Collect(IEnumerable<(string Title, IEnumerable<BlockContent> Blocks)> pages)
    {
        var seen = new HashSet<string>();
        var result = new List<(string, List<string>)>();
        foreach (var (title, blocks) in pages)
        {
            var list = blocks.OfType<MathContent>().Select(m => m.Latex.Trim()).Where(l => l.Length > 0 && seen.Add(l)).ToList();
            if (list.Count > 0) result.Add((title, list));
        }
        return result;
    }
}
