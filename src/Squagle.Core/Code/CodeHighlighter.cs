using System.Text.RegularExpressions;

namespace Squagle.Code;

public enum TokenKind : byte { Plain, Keyword, Builtin, String, Number, Comment, Function }

/// <summary>A coloured run of a line: [Start, Start+Length) of that line.</summary>
public readonly record struct CodeToken(int Start, int Length, TokenKind Kind);

/// <summary>
/// Light syntax colouring for code blocks: keywords, built-ins, strings, numbers, comments and function
/// names, line by line. Not a parser; good enough to read code at a glance.
/// </summary>
public static class CodeHighlighter
{
    public static readonly string[] Languages = ["python", "matlab", "c", "text"];

    public static string Label(string language) => language switch
    {
        "python" => "Python", "matlab" => "MATLAB", "c" => "C", _ => "Text",
    };

    private sealed record Lang(HashSet<string> Keywords, HashSet<string> Builtins, string LineComment, string? BlockOpen, string? BlockClose, bool SingleQuoteIsString);

    private static readonly Dictionary<string, Lang> Langs = new()
    {
        ["python"] = new(Set("False None True and as assert async await break class continue def del elif else except finally for from global if import in is lambda nonlocal not or pass raise return try while with yield match case"),
            Set("print len range int float str list dict set tuple abs min max sum round enumerate zip map filter sorted open input isinstance type np plt math"),
            "#", null, null, true),
        ["matlab"] = new(Set("break case catch classdef continue else elseif end for function global if otherwise parfor persistent return spmd switch try while"),
            Set("disp fprintf sprintf plot figure hold xlabel ylabel title legend grid zeros ones eye linspace size length numel sum max min abs sqrt sin cos tan exp log inv det"),
            "%", "%{", "%}", true),
        ["c"] = new(Set("auto break case char const continue default do double else enum extern float for goto if inline int long register restrict return short signed sizeof static struct switch typedef union unsigned void volatile while bool true false NULL"),
            Set("printf scanf malloc free memcpy memset strlen strcpy sqrt pow sin cos fabs fopen fclose fprintf main include define"),
            "//", "/*", "*/", false),
    };

    private static HashSet<string> Set(string words) => new(words.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static readonly Regex Word = new(@"\G[A-Za-z_][A-Za-z0-9_]*");
    private static readonly Regex Number = new(@"\G(0[xX][0-9a-fA-F]+|\d+\.?\d*([eE][+-]?\d+)?|\.\d+([eE][+-]?\d+)?)[a-zA-Z]*");

    /// <summary>Colours every line; a block comment (C /* */, MATLAB %{ %}) can span lines.</summary>
    public static List<List<CodeToken>> Tokenize(string language, string source)
    {
        var lines = source.Replace("\r\n", "\n").Split('\n');
        var result = new List<List<CodeToken>>(lines.Length);
        if (!Langs.TryGetValue(language, out var lang))
        {
            foreach (var l in lines) result.Add(l.Length == 0 ? new() : new() { new CodeToken(0, l.Length, TokenKind.Plain) });
            return result;
        }
        bool inBlock = false;
        foreach (var line in lines)
        {
            var tokens = new List<CodeToken>();
            int i = 0;
            while (i < line.Length)
            {
                if (inBlock)
                {
                    int end = line.IndexOf(lang.BlockClose!, i, StringComparison.Ordinal);
                    int stop = end < 0 ? line.Length : end + lang.BlockClose!.Length;
                    tokens.Add(new(i, stop - i, TokenKind.Comment));
                    if (end >= 0) inBlock = false;
                    i = stop;
                    continue;
                }
                char c = line[i];
                if (lang.BlockOpen is not null && string.CompareOrdinal(line, i, lang.BlockOpen, 0, lang.BlockOpen.Length) == 0 &&
                    (language != "matlab" || line.Trim() == "%{"))
                {
                    inBlock = true;
                    continue;
                }
                if (string.CompareOrdinal(line, i, lang.LineComment, 0, lang.LineComment.Length) == 0)
                {
                    tokens.Add(new(i, line.Length - i, TokenKind.Comment));
                    break;
                }
                if (c == '"' || (c == '\'' && lang.SingleQuoteIsString && !(language == "matlab" && IsTransposeQuote(line, i))))
                {
                    int j = i + 1;
                    while (j < line.Length && line[j] != c) j += line[j] == '\\' && language != "matlab" ? 2 : 1;
                    j = Math.Min(line.Length, j + 1);
                    tokens.Add(new(i, j - i, TokenKind.String));
                    i = j;
                    continue;
                }
                if (c == '\'' && language == "c")
                {
                    int j = line.IndexOf('\'', i + 1);
                    j = j < 0 ? line.Length : j + 1;
                    tokens.Add(new(i, j - i, TokenKind.String));
                    i = j;
                    continue;
                }
                if (char.IsDigit(c) || (c == '.' && i + 1 < line.Length && char.IsDigit(line[i + 1])))
                {
                    var m = Number.Match(line, i);
                    if (m.Success && (i == 0 || !char.IsLetterOrDigit(line[i - 1]) && line[i - 1] != '_'))
                    {
                        tokens.Add(new(i, m.Length, TokenKind.Number));
                        i += m.Length;
                        continue;
                    }
                }
                if (char.IsLetter(c) || c == '_' || (c == '#' && language == "c"))
                {
                    var m = Word.Match(line, c == '#' ? i + 1 : i);
                    int start = i, len = (c == '#' ? 1 : 0) + m.Length;
                    string w = m.Value;
                    var kind = c == '#' ? TokenKind.Keyword
                        : lang.Keywords.Contains(w) ? TokenKind.Keyword
                        : NextNonSpace(line, start + len) == '(' ? TokenKind.Function
                        : lang.Builtins.Contains(w) ? TokenKind.Builtin
                        : TokenKind.Plain;
                    tokens.Add(new(start, len, kind));
                    i = start + Math.Max(1, len);
                    continue;
                }
                // Plain punctuation/space: merge into the previous plain run.
                if (tokens.Count > 0 && tokens[^1].Kind == TokenKind.Plain && tokens[^1].Start + tokens[^1].Length == i)
                    tokens[^1] = tokens[^1] with { Length = tokens[^1].Length + 1 };
                else tokens.Add(new(i, 1, TokenKind.Plain));
                i++;
            }
            result.Add(tokens);
        }
        return result;
    }

    private static char NextNonSpace(string s, int i)
    {
        while (i < s.Length && s[i] == ' ') i++;
        return i < s.Length ? s[i] : '\0';
    }

    /// <summary>In MATLAB, a quote right after a name, number, bracket or another quote transposes (A').</summary>
    private static bool IsTransposeQuote(string s, int i) =>
        i > 0 && (char.IsLetterOrDigit(s[i - 1]) || s[i - 1] is ')' or ']' or '}' or '_' or '.' or '\'');

    /// <summary>Guesses the language of pasted code, for the default.</summary>
    public static string Guess(string source)
    {
        if (Regex.IsMatch(source, @"#include|\bint\s+main\s*\(|\bprintf\s*\(|^\s*(int|double|float|char|void)\s+\w+", RegexOptions.Multiline)) return "c";
        if (Regex.IsMatch(source, @"^\s*(function|end)\b|\bdisp\(|^\s*%|\bzeros\(|\.\*|\.\^", RegexOptions.Multiline)) return "matlab";
        return "python";
    }
}
