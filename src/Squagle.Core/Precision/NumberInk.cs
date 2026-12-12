using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Squagle.Precision;

/// <summary>
/// Handwritten numbers in fields (v0.14): turns what the handwriting recogniser read in a small ink box into a
/// value. Fixes the usual digit misreads (O for 0, l for 1), reads a decimal point, a minus sign, a unit, and
/// simple expressions over named values such as L/2 or 2*R + 5.
/// </summary>
public static partial class NumberInk
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly string[] Units = ["mm", "cm", "m", "in", "sq", "pt", "deg", "rad", "°", "\""];

    /// <summary>Recogniser text tidied for reading numbers: "l2,5 mm" becomes "12.5 mm", "— 3" becomes "-3".</summary>
    public static string Clean(string raw)
    {
        var s = raw.Trim()
            .Replace('—', '-').Replace('–', '-').Replace('−', '-').Replace('_', '-')
            .Replace(',', '.').Replace('×', '*').Replace('·', '*').Replace('÷', '/')
            .Replace("º", "°").Replace("˚", "°");
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            char prev = i > 0 ? s[i - 1] : ' ', next = i + 1 < s.Length ? s[i + 1] : ' ';
            bool nearDigit = char.IsDigit(prev) || char.IsDigit(next) || prev == '.' || next == '.';
            bool startsWord = !char.IsLetter(prev);
            bool endsWord = !char.IsLetter(next);
            // A lone letter touching digits is a misread digit; letters that form a word (a unit) are kept.
            if (nearDigit && startsWord && endsWord)
            {
                c = c switch { 'O' or 'o' => '0', 'l' or 'I' or '|' or 'i' => '1', 'Z' or 'z' => '2', 'S' => '5', 'B' => '8', 'g' or 'q' => '9', _ => c };
            }
            // "x" between numbers means times.
            if ((c == 'x' || c == 'X') && startsWord && endsWord && (char.IsDigit(prev) || prev == ' ') && (char.IsDigit(next) || next == ' ') && i > 0)
                c = '*';
            sb.Append(c);
        }
        // Spaces inside a number ("1 2.5") are gaps between handwritten digits.
        return SpacedDigits().Replace(sb.ToString(), "$1$2").Trim();
    }

    [GeneratedRegex(@"(\d)\s+(?=[\d.])(\.?)")]
    private static partial Regex SpacedDigits();

    /// <summary>
    /// Reads a value and its unit (empty when none) from cleaned text. Names in <paramref name="vars"/> can be used
    /// in the expression and are in the field's own unit. Null when it can't be read.
    /// </summary>
    public static (double Value, string Unit)? Read(string text, IReadOnlyDictionary<string, double>? vars = null)
    {
        text = text.Trim();
        if (text.Length == 0) return null;
        string unit = "";
        foreach (var u in Units.OrderByDescending(u => u.Length))
        {
            if (!text.EndsWith(u, StringComparison.OrdinalIgnoreCase)) continue;
            string before = text[..^u.Length];
            // "L" alone, or "2m" where m isn't a variable: only strip when what remains still reads.
            if (before.Length == 0 || (vars?.ContainsKey(u) ?? false)) continue;
            if (char.IsLetter(u[0]) && before.Length > 0 && char.IsLetter(before[^1])) continue; // part of a word
            unit = u == "\"" ? "in" : u.ToLowerInvariant();
            text = before.Trim();
            break;
        }
        var p = new Parser(text, vars);
        double? v = p.ParseAll();
        return v is { } x && double.IsFinite(x) ? (x, unit) : null;
    }

    private sealed class Parser(string s, IReadOnlyDictionary<string, double>? vars)
    {
        private int _i;

        public double? ParseAll()
        {
            try
            {
                double v = Sum();
                Skip();
                return _i == s.Length ? v : null;
            }
            catch (FormatException) { return null; }
        }

        private void Skip() { while (_i < s.Length && char.IsWhiteSpace(s[_i])) _i++; }
        private bool Eat(char c) { Skip(); if (_i < s.Length && s[_i] == c) { _i++; return true; } return false; }

        private double Sum()
        {
            double v = Product();
            while (true)
            {
                if (Eat('+')) v += Product();
                else if (Eat('-')) v -= Product();
                else return v;
            }
        }

        private double Product()
        {
            double v = Unary();
            while (true)
            {
                if (Eat('*')) v *= Unary();
                else if (Eat('/')) v /= Unary();
                else
                {
                    // Implied multiplication: "2L", "2(3+1)".
                    Skip();
                    if (_i < s.Length && (char.IsLetter(s[_i]) || s[_i] == '(')) v *= Unary();
                    else return v;
                }
            }
        }

        private double Unary()
        {
            if (Eat('-')) return -Unary();
            if (Eat('+')) return Unary();
            return Atom();
        }

        private double Atom()
        {
            Skip();
            if (Eat('('))
            {
                double v = Sum();
                if (!Eat(')')) throw new FormatException();
                return v;
            }
            int start = _i;
            if (_i < s.Length && (char.IsDigit(s[_i]) || s[_i] == '.'))
            {
                while (_i < s.Length && (char.IsDigit(s[_i]) || s[_i] == '.')) _i++;
                return double.TryParse(s[start.._i], NumberStyles.Float, Inv, out double n) ? n : throw new FormatException();
            }
            if (_i < s.Length && char.IsLetter(s[_i]))
            {
                // One letter at a time, so "2LR" is 2·L·R; a known longer name wins.
                if (vars is not null)
                {
                    var name = vars.Keys.Where(k => string.CompareOrdinal(s, _i, k, 0, k.Length) == 0).OrderByDescending(k => k.Length).FirstOrDefault()
                        ?? vars.Keys.FirstOrDefault(k => k.Length == 1 && char.ToUpperInvariant(k[0]) == char.ToUpperInvariant(s[_i]));
                    if (name is not null) { _i += name.Length; return vars[name]; }
                }
                throw new FormatException();
            }
            throw new FormatException();
        }
    }
}
