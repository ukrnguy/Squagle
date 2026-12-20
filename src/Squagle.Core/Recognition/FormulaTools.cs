using System.Text.Json;
using System.Text.RegularExpressions;

namespace Squagle.Recognition;

/// <summary>
/// Does a LaTeX guess hold together well enough to render? Beam search (v0.17 part D) takes the first of its guesses
/// that passes: braces and brackets balance, environments close, fractions and roots have their arguments,
/// superscripts and subscripts have something to raise, and nothing dangles at the end.
/// </summary>
public static class LatexCheck
{
    private static readonly Regex Command = new(@"\\([A-Za-z]+|.)", RegexOptions.Compiled);

    public static bool IsWellFormed(string latex)
    {
        var s = latex.Trim();
        if (s.Length == 0) return false;
        var stack = new Stack<string>();
        int i = 0;
        while (i < s.Length)
        {
            char c = s[i];
            if (c == '\\')
            {
                var m = Command.Match(s, i);
                string name = m.Groups[1].Value;
                i += m.Length;
                switch (name)
                {
                    case "begin":
                    case "end":
                    {
                        var env = Regex.Match(s[i..], @"^\s*\{([A-Za-z*]+)\}");
                        if (!env.Success) return false;
                        i += env.Length;
                        if (name == "begin") stack.Push("env:" + env.Groups[1].Value);
                        else if (stack.Count == 0 || stack.Pop() != "env:" + env.Groups[1].Value) return false;
                        break;
                    }
                    case "left": stack.Push("left"); SkipDelimiter(s, ref i); break;
                    case "right":
                        if (stack.Count == 0 || stack.Pop() != "left") return false;
                        SkipDelimiter(s, ref i);
                        break;
                    case "frac":
                    case "dfrac":
                    case "tfrac":
                    case "binom":
                        if (!HasArguments(s, i, 2)) return false;
                        break;
                    case "sqrt":
                        if (!HasArguments(s, SkipOptional(s, i), 1)) return false;
                        break;
                }
                continue;
            }
            switch (c)
            {
                case '{': stack.Push("{"); break;
                case '}': if (stack.Count == 0 || stack.Pop() != "{") return false; break;
                case '^':
                case '_':
                {
                    int j = i + 1;
                    while (j < s.Length && s[j] == ' ') j++;
                    if (j >= s.Length || s[j] is '}' or '^' or '_' or '&') return false;
                    if (s[j] == '{' && j + 1 < s.Length && s[j + 1] == '}') return false;
                    break;
                }
            }
            i++;
        }
        if (stack.Count != 0) return false;
        // A guess that ends on an operator or relation was cut off.
        return !Regex.IsMatch(s, @"(?:[+\-=,]|\\(?:times|cdot|div|pm|leq|geq|neq|approx|to|rightarrow))\s*$");
    }

    private static void SkipDelimiter(string s, ref int i)
    {
        while (i < s.Length && s[i] == ' ') i++;
        if (i < s.Length && s[i] == '\\') { var m = Command.Match(s, i); i += m.Length; }
        else if (i < s.Length) i++;
    }

    private static int SkipOptional(string s, int i)
    {
        int j = i;
        while (j < s.Length && s[j] == ' ') j++;
        if (j >= s.Length || s[j] != '[') return i;
        int close = s.IndexOf(']', j);
        return close < 0 ? i : close + 1;
    }

    /// <summary>The next <paramref name="count"/> arguments exist: a braced group each, or a single token.</summary>
    private static bool HasArguments(string s, int i, int count)
    {
        for (int k = 0; k < count; k++)
        {
            while (i < s.Length && s[i] == ' ') i++;
            if (i >= s.Length || s[i] is '}' or '^' or '_' or '&') return false;
            if (s[i] == '{')
            {
                int depth = 0, j = i;
                for (; j < s.Length; j++)
                {
                    if (s[j] == '{') depth++;
                    else if (s[j] == '}' && --depth == 0) break;
                }
                if (j >= s.Length || j == i + 1) return false;
                i = j + 1;
            }
            else if (s[i] == '\\') i += Command.Match(s, i).Length;
            else i++;
        }
        return true;
    }
}

/// <summary>
/// Splits a handwritten selection into lines (v0.17 part D) so each is read on its own; the model reads one line
/// at a time far better than a whole block. A fraction never splits: the gap must be clearly wider than the space
/// between a numerator, its bar and its denominator.
/// </summary>
public static class FormulaLines
{
    /// <summary>Groups stroke indexes into lines, top to bottom, from each stroke's top and bottom.</summary>
    public static List<List<int>> Split(IReadOnlyList<(float Top, float Bottom)> strokes)
    {
        var result = new List<List<int>>();
        if (strokes.Count == 0) return result;
        var heights = strokes.Select(s => s.Bottom - s.Top).Where(h => h > 1).OrderBy(h => h).ToList();
        // Character height: the median of taller strokes (dots, minus signs and bars are flat).
        var tall = heights.Where(h => h >= (heights.Count > 0 ? heights[^1] * 0.15f : 0)).ToList();
        float charH = tall.Count > 0 ? tall[tall.Count / 2] : 10;
        float gapNeeded = 0.8f * charH;

        var order = Enumerable.Range(0, strokes.Count).OrderBy(i => strokes[i].Top).ToList();
        var current = new List<int>();
        float bottom = float.NegativeInfinity;
        foreach (int i in order)
        {
            if (current.Count > 0 && strokes[i].Top - bottom > gapNeeded)
            {
                result.Add(current);
                current = new List<int>();
                bottom = float.NegativeInfinity;
            }
            current.Add(i);
            bottom = MathF.Max(bottom, strokes[i].Bottom);
        }
        result.Add(current);
        return result;
    }

    /// <summary>Several lines read separately become one aligned block; one line stays as it is.</summary>
    public static string Join(IReadOnlyList<string> lines)
    {
        var parts = lines.Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        if (parts.Count <= 1) return parts.FirstOrDefault() ?? "";
        return @"\begin{aligned}" + string.Join(@" \\ ", parts) + @"\end{aligned}";
    }
}

/// <summary>
/// Fixes the user made to recognised formulas (v0.17 part D), remembered so the same misreading is corrected next
/// time. A fix is a small token swap ("x" read where "\times" was meant). It applies only after it was made twice
/// and far more often than the misread token was kept as it was.
/// </summary>
public sealed class FormulaFixes
{
    public sealed class Entry
    {
        public string From { get; set; } = "";
        public string To { get; set; } = "";
        public int Fixed { get; set; }
        public int Kept { get; set; }
    }

    public List<Entry> Entries { get; set; } = new();

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Squagle", "formula-fixes.json");

    private static readonly Regex TokenRx = new(@"\\[A-Za-z]+|\\.|[A-Za-z]|\d|\S", RegexOptions.Compiled);

    public static List<string> Tokens(string latex) => TokenRx.Matches(latex).Select(m => m.Value).ToList();

    /// <summary>Learns from one correction: token swaps of up to three tokens on each side.</summary>
    public void Learn(string recognised, string corrected)
    {
        var a = Tokens(recognised);
        var b = Tokens(corrected);
        if (a.SequenceEqual(b)) return;
        var swaps = Diff(a, b);
        var swapped = new HashSet<string>();
        foreach (var (from, to) in swaps)
        {
            if (from.Count == 0 || from.Count > 3 || to.Count > 3) continue;
            string f = string.Join(" ", from), t = string.Join(" ", to);
            var e = Entries.FirstOrDefault(x => x.From == f && x.To == t);
            if (e is null) Entries.Add(e = new Entry { From = f, To = t });
            e.Fixed++;
            swapped.Add(f);
        }
        // Tokens that some fix changes but were left as they were elsewhere in this formula count against it.
        foreach (var e in Entries)
            if (!swapped.Contains(e.From) && Contains(b, e.From.Split(' '))) e.Kept++;
    }

    /// <summary>Applies every fix that has earned it.</summary>
    public string Apply(string latex)
    {
        var rules = Entries.Where(e => e.Fixed >= 2 && e.Fixed > 2 * e.Kept).OrderByDescending(e => e.From.Split(' ').Length).ToList();
        if (rules.Count == 0) return latex;
        var tokens = Tokens(latex);
        var output = new List<string>();
        for (int i = 0; i < tokens.Count;)
        {
            bool done = false;
            foreach (var r in rules)
            {
                var from = r.From.Split(' ');
                if (i + from.Length <= tokens.Count && tokens.Skip(i).Take(from.Length).SequenceEqual(from))
                {
                    if (r.To.Length > 0) output.AddRange(r.To.Split(' '));
                    i += from.Length;
                    done = true;
                    break;
                }
            }
            if (!done) output.Add(tokens[i++]);
        }
        return LatexCleanup.Clean(Rejoin(output));
    }

    /// <summary>Joins tokens back: a space only after a command word followed by a letter.</summary>
    private static string Rejoin(List<string> tokens)
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < tokens.Count; i++)
        {
            sb.Append(tokens[i]);
            if (i + 1 < tokens.Count && Regex.IsMatch(tokens[i], @"^\\[A-Za-z]+$") && char.IsLetter(tokens[i + 1][0])) sb.Append(' ');
        }
        return sb.ToString();
    }

    private static bool Contains(List<string> hay, string[] needle)
    {
        for (int i = 0; i + needle.Length <= hay.Count; i++)
            if (hay.Skip(i).Take(needle.Length).SequenceEqual(needle)) return true;
        return false;
    }

    /// <summary>The differing runs between two token lists (longest common subsequence).</summary>
    internal static List<(List<string> From, List<string> To)> Diff(List<string> a, List<string> b)
    {
        int n = a.Count, m = b.Count;
        var l = new int[n + 1, m + 1];
        for (int i = n - 1; i >= 0; i--)
            for (int j = m - 1; j >= 0; j--)
                l[i, j] = a[i] == b[j] ? l[i + 1, j + 1] + 1 : Math.Max(l[i + 1, j], l[i, j + 1]);
        var result = new List<(List<string>, List<string>)>();
        var from = new List<string>();
        var to = new List<string>();
        int x = 0, y = 0;
        void Flush()
        {
            if (from.Count > 0 || to.Count > 0) result.Add((from.ToList(), to.ToList()));
            from.Clear();
            to.Clear();
        }
        while (x < n && y < m)
        {
            if (a[x] == b[y]) { Flush(); x++; y++; }
            else if (l[x + 1, y] >= l[x, y + 1]) from.Add(a[x++]);
            else to.Add(b[y++]);
        }
        while (x < n) from.Add(a[x++]);
        while (y < m) to.Add(b[y++]);
        Flush();
        return result;
    }

    public static FormulaFixes Load(string path)
    {
        try
        {
            if (File.Exists(path)) return JsonSerializer.Deserialize<FormulaFixes>(File.ReadAllText(path)) ?? new();
        }
        catch (IOException) { }
        catch (JsonException) { }
        return new();
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}
