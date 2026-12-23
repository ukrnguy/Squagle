using System.Globalization;

namespace Squagle.Calc;

/// <summary>
/// One written number in a block's text that can be dragged. <see cref="Mantissa"/> and <see cref="Exponent"/>
/// split 2.5e-3 into 2.5 and "e-3"; a drag changes the first and keeps the second.
/// </summary>
public sealed record NumberToken(int Start, int Length, string Text, decimal Mantissa, int Decimals, string Exponent, string? Unit)
{
    public int End => Start + Length;
    public double Value => double.Parse(Text.Replace('−', '-'), NumberStyles.Float, CultureInfo.InvariantCulture);
}

/// <summary>
/// Finds the numbers a pen can hold and slide (build 3). Powers, digits inside names (log10, x1), notes and
/// ranges like -5 .. 5 are left out. A minus sign belongs to the number only when it can't mean "subtract".
/// </summary>
public static class NumberTokens
{
    private const string BeforeSign = "=(,*/%+-×·÷−^";

    /// <summary>The numbers of a calculation, in reading order.</summary>
    public static IReadOnlyList<NumberToken> Find(string source)
    {
        var found = new List<NumberToken>();
        int start = 0;
        foreach (var line in source.Split('\n'))
        {
            if (!line.TrimStart().StartsWith('#') && !line.Contains("..")) ScanCalc(line, start, found);
            start += line.Length + 1;
        }
        return found;
    }

    /// <summary>The text with one number replaced.</summary>
    public static string Write(string source, NumberToken token, string text) =>
        string.Concat(source.AsSpan(0, token.Start), text, source.AsSpan(token.End));

    private static bool Digit(string s, int i) => i < s.Length && char.IsAsciiDigit(s[i]);
    private static bool StartsNumber(string s, int i) => Digit(s, i) || i < s.Length && s[i] == '.' && Digit(s, i + 1);
    private static bool IsMinus(char c) => c is '-' or '−';

    private static void ScanCalc(string s, int offset, List<NumberToken> found)
    {
        char prev = '\0'; // the last character that wasn't a space
        for (int i = 0; i < s.Length;)
        {
            char c = s[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (c == '^')
            {
                i = SkipPower(s, i + 1);
                prev = 'a';
            }
            else if (char.IsLetter(c) || c == '_')
            {
                while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_')) i++;
                prev = 'a';
            }
            else if (StartsNumber(s, i) || SignedNumber(s, i, prev))
            {
                i = TakeNumber(s, i, offset, prev, found, latex: false);
                prev = '0';
            }
            else { prev = c; i++; }
        }
    }

    private static bool SignedNumber(string s, int i, char prev) =>
        IsMinus(s[i]) && StartsNumber(s, i + 1) && (prev == '\0' || BeforeSign.Contains(prev));

    /// <summary>After a ^: skips the power, which is a number, a name or a bracket.</summary>
    private static int SkipPower(string s, int i)
    {
        while (i < s.Length && (s[i] == ' ' || IsMinus(s[i]) || s[i] == '+')) i++;
        if (i < s.Length && s[i] == '(') return SkipGroup(s, i, '(', ')');
        while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] is '.' or '_')) i++;
        return i;
    }

    private static int SkipGroup(string s, int i, char open, char close)
    {
        int depth = 0;
        for (; i < s.Length; i++)
        {
            if (s[i] == open) depth++;
            else if (s[i] == close && --depth == 0) return i + 1;
        }
        return i;
    }

    /// <summary>Reads the number at <paramref name="i"/> as the calculator would, and returns where it ends.</summary>
    private static int TakeNumber(string s, int i, int offset, char prev, List<NumberToken> found, bool latex)
    {
        int start = i;
        if (IsMinus(s[i])) i++;
        while (i < s.Length && (char.IsAsciiDigit(s[i]) || s[i] == '.')) i++;
        int mantissaEnd = i;
        if (i < s.Length && s[i] is 'e' or 'E')
        {
            int j = i + 1;
            if (j < s.Length && s[j] is '-' or '+') j++;
            if (Digit(s, j))
            {
                while (Digit(s, j)) j++;
                i = j;
            }
        }
        string text = s[start..i], mantissa = s[start..mantissaEnd];
        int after = i;
        while (after < s.Length && s[after] == ' ') after++;
        // The 10 of 3 × 10^4 belongs to the way the number is written.
        bool powerOfTen = text == "10" && after < s.Length && s[after] == '^' && prev is '*' or '×' or '·';
        if (powerOfTen || mantissa.Length > 18) return i;
        if (!decimal.TryParse(mantissa.Replace('−', '-'), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v)) return i;
        int dot = mantissa.IndexOf('.');
        found.Add(new NumberToken(offset + start, i - start, text, v, dot < 0 ? 0 : mantissa.Length - dot - 1, s[mantissaEnd..i],
            latex ? null : UnitAt(s, after)));
        return i;
    }

    /// <summary>The unit written after a number: kN, or kN/m.</summary>
    private static string? UnitAt(string s, int i)
    {
        int start = i, end = i;
        while (true)
        {
            int j = i;
            while (j < s.Length && (char.IsLetterOrDigit(s[j]) || s[j] == '_')) j++;
            if (j == i || !Units.All.ContainsKey(s[i..j])) break;
            end = j;
            if (j < s.Length && s[j] == '^') { while (j + 1 < s.Length && char.IsAsciiDigit(s[j + 1])) end = ++j + 1; j = end; }
            if (j >= s.Length || s[j] is not ('/' or '*' or '·')) break;
            i = j + 1;
        }
        return end > start ? s[start..end] : null;
    }

    // ------------------------------------------------------------------ formulas

    /// <summary>The numbers of a LaTeX formula, in reading order; the same rules as a calculation.</summary>
    public static IReadOnlyList<NumberToken> FindLatex(string s)
    {
        var found = new List<NumberToken>();
        char prev = '\0';
        for (int i = 0; i < s.Length;)
        {
            char c = s[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (c == '\\')
            {
                int n = ++i;
                while (i < s.Length && char.IsAsciiLetter(s[i])) i++;
                if (i == n) { i++; continue; } // \, and other spacing
                switch (s[n..i])
                {
                    case "text" or "mathrm" or "operatorname" or "color" or "begin" or "end":
                        i = SkipGroup(s, i, '{', '}');
                        prev = 'a';
                        break;
                    case "times" or "cdot" or "div": prev = '*'; break;
                    case "left" or "right" or "quad" or "qquad" or "displaystyle": break;
                    case "sqrt":
                        if (i < s.Length && s[i] == '[') i = SkipGroup(s, i, '[', ']');
                        i = SkipDigits(s, i, 1); // \sqrt12 is the root of 1, then 2: growing the number would change its meaning
                        prev = 'a';
                        break;
                    case "frac" or "dfrac" or "tfrac":
                        i = SkipDigits(s, i, 2);
                        prev = 'a';
                        break;
                    default: prev = 'a'; break;
                }
            }
            else if (c is '^' or '_')
            {
                i++;
                while (i < s.Length && s[i] == ' ') i++;
                if (i < s.Length && s[i] == '{') i = SkipGroup(s, i, '{', '}');
                else if (i < s.Length && s[i] == '\\') { i++; while (i < s.Length && char.IsAsciiLetter(s[i])) i++; }
                else { i++; while (Digit(s, i)) i++; }
                prev = 'a';
            }
            else if (char.IsLetter(c))
            {
                while (i < s.Length && char.IsLetterOrDigit(s[i])) i++; // x2 is a name to the calculator
                prev = 'a';
            }
            else if (StartsNumber(s, i) || SignedNumber(s, i, prev is '{' or '[' ? '(' : prev))
            {
                i = TakeNumber(s, i, 0, prev, found, latex: true);
                prev = '0';
            }
            else { prev = c; i++; }
        }
        return found;
    }

    private static int SkipDigits(string s, int i, int count)
    {
        int j = i;
        while (j < s.Length && s[j] == ' ') j++;
        if (!Digit(s, j)) return i;
        while (count-- > 0 && Digit(s, j)) j++;
        return j;
    }
}

/// <summary>
/// A number being slid: 2 px is one step of its last written digit, and a slow pen moves by a tenth of that. It
/// keeps its written decimals, and stops at zero unless it started negative or zero.
/// </summary>
public sealed class NumberDrag
{
    public const float PixelsPerStep = 2;
    private const double SlowBelow = 0.05, FastAbove = 0.12; // px per ms; the gap keeps the speed from flickering

    private readonly NumberToken _token;
    private readonly decimal _unit; // one tick: a tenth of the last written digit
    private readonly decimal _start;
    private decimal _ticks;
    private float _rest;
    private double _speed = -1;

    public NumberDrag(NumberToken token)
    {
        _token = token;
        _unit = 1;
        for (int i = 0; i <= token.Decimals; i++) _unit /= 10;
        _start = _ticks = token.Mantissa / _unit;
    }

    /// <summary>The pen is slow enough for tenths of a step.</summary>
    public bool Fine { get; private set; }
    public bool Changed => _ticks != _start;
    public string Text => Changed ? Format(_ticks) : _token.Text;

    /// <summary>The number <paramref name="tenths"/> of a step away, for the scale under the pen.</summary>
    public string TextAt(int tenths) => Format(_ticks + tenths);

    /// <summary>Whether the tick that far away is a whole step (a longer line on the scale).</summary>
    public bool IsWholeStep(int tenths) => (_ticks + tenths) % 10 == 0;

    private string Format(decimal ticks) =>
        (ticks * _unit).ToString("F" + (_token.Decimals + (ticks % 10 == 0 ? 0 : 1)), CultureInfo.InvariantCulture) + _token.Exponent;

    /// <summary>The pen moved sideways by <paramref name="dx"/> px in <paramref name="ms"/>. True when the number changed.</summary>
    public bool Move(float dx, double ms)
    {
        double v = Math.Abs(dx) / Math.Max(ms, 0.5);
        _speed = _speed < 0 ? v : _speed * 0.7 + v * 0.3;
        Fine = _speed < (Fine ? FastAbove : SlowBelow);
        _rest += dx;
        int steps = (int)(_rest / PixelsPerStep);
        if (steps == 0) return false;
        _rest -= steps * PixelsPerStep;
        return Step(steps, Fine);
    }

    /// <summary>Moves by whole steps, or tenths. True when the number changed.</summary>
    public bool Step(int steps, bool fine)
    {
        decimal was = _ticks;
        if (fine) _ticks += steps;
        else _ticks = (steps > 0 ? Math.Floor(_ticks / 10) : Math.Ceiling(_ticks / 10)) * 10 + steps * 10;
        if (_start > 0 && _ticks < 0) { _ticks = 0; _rest = 0; }
        return _ticks != was;
    }
}
