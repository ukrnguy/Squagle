using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Squagle.Calc;
using Node = Squagle.Calc.Calculator.Node;

namespace Squagle.Study;

/// <summary>d(Body)/d(Var), worked out numerically.</summary>
internal sealed record DerivNode(Node Body, char Var) : Node;

/// <summary>An integral. Without limits it runs from a fixed start, which only shifts it by a constant.</summary>
internal sealed record IntegralNode(Node Body, char Var, Node? Low, Node? High) : Node;

/// <summary>[F] from Low to High. Var is null when F names nothing that changes.</summary>
internal sealed record LimitsNode(Node Body, char? Var, Node Low, Node High) : Node;

/// <summary>One side of an equation. A side that is just a number remembers how it was written.</summary>
internal sealed record Side(Node Node, double? Written = null, int Decimals = 0);

/// <summary>
/// One line of working: sides joined by "=", or several such lines ("x = 2 or x = -3"). <see cref="Continues"/> is
/// set when the line starts with "=".
/// </summary>
internal sealed record StepLine(bool Continues, IReadOnlyList<Side[]> Alternatives, bool HasDecimals, bool HasUnits, bool HasCalculus);

/// <summary>What the one-character names in a <see cref="StepLine"/> stand for.</summary>
internal sealed class StepSymbols
{
    private const char First = '\u4E00'; // letters no one writes in a formula
    private readonly Dictionary<string, char> _byKey = new(StringComparer.Ordinal);
    private readonly List<(string Key, Quantity? Fixed, bool Unit)> _all = [];

    public char Variable(string key) => Get(key, null, false);
    public char Unit(string name) => Get("unit " + name, Units.All[name], true);
    public char Constant(string name) => Get(name, Quantity.Of(Calculator.Constants[name]), false);
    public bool Knows(string key) => _byKey.ContainsKey(key);
    public IEnumerable<string> LongNames => _byKey.Keys.Where(k => k.Length > 1 && !k.StartsWith("unit ", StringComparison.Ordinal));

    private char Get(string key, Quantity? value, bool unit)
    {
        if (_byKey.TryGetValue(key, out var c)) return c;
        c = (char)(First + _all.Count);
        _byKey[key] = c;
        _all.Add((key, value, unit));
        return c;
    }

    public static bool IsSymbol(char c) => c >= First && c < First + 4096;
    public bool IsUnit(char c) => _all[c - First].Unit;
    public Quantity? Fixed(char c) => _all[c - First].Fixed;
    public string Key(char c) => _all[c - First].Key;
}

/// <param name="letterNames">Letters to read as names, not units, right after a number: the m in "5 m".</param>
/// <summary>
/// Reads one line of maths, as LaTeX or as typed, for <see cref="StepChecker"/>. Letters side by side multiply
/// (wL is w times L), subscripts are part of a name, and a unit is a unit only right after a number. Anything that
/// can't be read with certainty gives null.
/// </summary>
internal sealed class StepReader(StepSymbols symbols, IReadOnlySet<string>? letterNames = null, bool looseSlash = false)
{
    private static readonly string[] FunctionNames =
        ["arcsin", "arccos", "arctan", "asin", "acos", "atan", "sinh", "cosh", "tanh", "sqrt", "cbrt", "sin", "cos", "tan", "abs", "log", "exp", "ln"];
    private static readonly HashSet<string> Greek =
        ["theta", "alpha", "beta", "omega", "lambda", "mu", "sigma", "tau", "phi", "delta", "Delta", "gamma", "rho", "epsilon", "eta"];
    private static readonly HashSet<string> SafeUnits =
        ["kN", "MN", "kPa", "MPa", "GPa", "Pa", "kg", "km", "cm", "mm", "kJ", "MJ", "kW", "MW", "Hz", "kHz", "MHz", "mol", "ohm", "kohm", "rad", "deg", "inch", "ft", "lbf", "psi", "ksi", "kip"];
    /// <summary>These letters are nearly always names in written work, not litres and coulombs.</summary>
    private static readonly HashSet<string> NotUnits = ["L", "C", "min", "bar", "us", "gram"];
    private static readonly HashSet<string> Words =
        ["and", "the", "so", "then", "thus", "where", "let", "since", "for", "find", "when", "with", "from", "also", "hence", "note", "but", "use", "using"];

    private const string Prime = "′";
    private readonly Dictionary<char, char> _functions = new(); // f in f(x) = ..., and its x
    private readonly Dictionary<char, Node> _special = new();
    private bool _units, _calculus;

    /// <summary>Set when a letter after a number could be a unit or a name, so the other reading matters.</summary>
    public HashSet<string> AmbiguousUnits { get; } = new(StringComparer.Ordinal);
    /// <summary>Set by something like 1/2 m, which can mean 1/(2m).</summary>
    public bool AmbiguousSlash { get; private set; }

    /// <summary>The names written as derivatives: y' is the derivative of y by x.</summary>
    public Dictionary<char, (char Of, char? By)> Derivatives { get; } = new();

    public StepLine? Read(string latex)
    {
        _units = _calculus = false;
        try
        {
            var s = Tidy(latex);
            if (s is null) return null;
            foreach (var (f, x) in _functions)
                s = Regex.Replace(s, $@"(?<![A-Za-z\\]){f}({Prime}*)\s*\(\s*{x}\s*\)", f + "$1");
            if (_functions.Keys.Any(f => Regex.IsMatch(s, $@"(?<![A-Za-z\\]){f}{Prime}*\s*\("))) return null; // f(2) isn't f times 2
            s = Primes(s);
            s = Subscripts(s);

            bool continues = s.StartsWith('=');
            if (continues) s = s[1..];
            var lines = new List<Side[]>();
            foreach (var part in SplitTop(s, ";,"))
                foreach (var variant in part.Contains("±") ? new[] { part.Replace("±", "+"), part.Replace("±", "-") } : [part])
                {
                    var sides = SplitTop(variant, "=").Select(ReadSide).ToArray();
                    if (sides.Any(x => x is null)) return null;
                    lines.Add(sides!);
                }
            // "x = 2, 3": the later answers take the first one's left side.
            if (lines.Count > 1 && lines[0].Length > 1)
                for (int i = 1; i < lines.Count; i++) if (lines[i].Length == 1) lines[i] = [lines[0][0], lines[i][0]];
            if (lines.Count == 0 || lines.Count > 1 && lines.Any(l => l.Length < 2)) return null;
            return new StepLine(continues, lines, Regex.IsMatch(s, @"\d\.\d|\.\d"), _units, _calculus);
        }
        catch (Exception ex) when (ex is CalcException or FormatException)
        {
            return null;
        }
    }

    /// <summary>Signs and spacing in one form; null when the line holds words or a comparison.</summary>
    private string? Tidy(string s)
    {
        s = s.Trim().Trim('$').Trim();
        s = Regex.Replace(s, @"^(\\(Rightarrow|implies|therefore|to|quad|Longrightarrow|rightarrow)(?![A-Za-z])|⇒|∴|→|\s|\\,)+", "");
        s = s.Replace(@"\left", "").Replace(@"\right", "").Replace("−", "-").Replace("–", "-").Replace("·", @"\cdot ").Replace("×", @"\times ")
            .Replace("²", "^{2}").Replace("³", "^{3}").Replace("√", @"\sqrt ").Replace("π", @"\pi ").Replace("θ", @"\theta ")
            .Replace(@"\approx", "=").Replace("≈", "=").Replace(@"\pm", "±").Replace(@"\mp", "±")
            .Replace("’", Prime).Replace("'", Prime).Replace(@"^{\prime}", Prime).Replace(@"^\prime", Prime).Replace(@"\prime", Prime)
            .Replace(@"\{", "(").Replace(@"\}", ")").Replace(@"\dfrac", @"\frac").Replace(@"\tfrac", @"\frac").Replace(@"\Omega", @"\mathrm{ohm}");
        s = Regex.Replace(s, @"\\(sin|cos|tan)\s*\^\s*\{?\s*-\s*1\s*\}?", @"\arc$1 ");
        s = Regex.Replace(s, @"\^\s*(\{\s*\\circ\s*\}|\\circ(?![A-Za-z]))|°", @"\mathrm{deg}");
        s = Regex.Replace(s, @"(\d[\d.]*)\s*\\mathrm\{deg\}", @"{$1\mathrm{deg}}"); // so cos 30° takes both
        s = Regex.Replace(s, @"\\(text|mathrm)\s*\{\s*or\s*\}|\\(lor|vee)(?![A-Za-z])|\bor\b", ";");
        s = Regex.Replace(s, @"\\(big|Big|bigg|Bigg|displaystyle|limits|mathbf|mathit|boxed)(?![A-Za-z])", "");
        if (s.LastIndexOf(':') is >= 0 and var colon) s = s[(colon + 1)..]; // "ΣM = 0: ..."
        if (s.Count(c => c == '±') > 1) return null;
        if (Regex.IsMatch(s, @"[<>≤≥≠?!]|\\(le|ge|leq|geq|neq|ne|lt|gt|sum|vec|hat|begin)(?![A-Za-z])")) return null;
        foreach (Match m in Regex.Matches(s, @"\\(?:text|mathrm|operatorname)\s*\{([^}]*)\}"))
            if (m.Groups[1].Value.Trim() is var w && !IsUnits(w) && !FunctionNames.Contains(w) && w != "d" && w.Length > 1) return null;
        s = Regex.Replace(s, @"(?<=km\s*\}?\s*(/|\{)\s*)h(?![A-Za-z])", "hr");
        // "V = 12 V" can only be volts, and "2 m/s" only metres a second.
        s = Regex.Replace(s, @"^\s*([A-Z])(\s*=\s*[\d.]+\s*)\1\s*$", m => $"{m.Groups[1].Value}{m.Groups[2].Value}{symbols.Unit(m.Groups[1].Value)}");
        s = Regex.Replace(s, @"(?<=^\s*[mM](_\s*(\w|\{\w+\}))?\s*=\s*[\d.]+\s*)g\s*$", _ => symbols.Unit("gram").ToString()); // a mass, not 9.81
        s = Regex.Replace(s, @"(?<=\d\s*)m(?=\s*/\s*s(?![A-Za-z]))", _ => symbols.Unit("m").ToString());
        // f(x) = ... names a function from here on.
        if (Regex.Match(s, @"^\s*([A-Za-z])" + Prime + @"*\s*\(\s*([a-z])\s*\)\s*=") is { Success: true } def)
            _functions[def.Groups[1].Value[0]] = def.Groups[2].Value[0];
        return s.Trim();
    }

    private static bool IsUnits(string w) => w == "deg" || w.Length > 0 && Regex.Split(w, @"[\s/*^0-9]+").All(u => u.Length == 0 || Units.All.ContainsKey(u));

    /// <summary>y' and dy/dx become one name each.</summary>
    private string Primes(string s)
    {
        s = Regex.Replace(s, @"\\frac\s*\{\s*d\s*([A-Za-z])\s*\}\s*\{\s*d\s*([A-Za-z])\s*\}", m =>
            Derivative(m.Groups[1].Value, m.Groups[2].Value[0]));
        s = Regex.Replace(s, @"(?<![A-Za-z\\])d([A-Za-z])\s*/\s*d([A-Za-z])(?![A-Za-z])", m => Derivative(m.Groups[1].Value, m.Groups[2].Value[0]));
        return Regex.Replace(s, $@"([A-Za-z])({Prime}+)", m =>
        {
            string name = m.Groups[1].Value;
            char? by = _functions.TryGetValue(name[0], out var x) ? x : null;
            string result = name;
            foreach (var _ in m.Groups[2].Value) { result = Derivative(name, by); name += Prime; }
            return result;
        });
    }

    private string Derivative(string of, char? by)
    {
        char d = symbols.Variable(of + Prime);
        if (!Derivatives.TryGetValue(d, out var old) || old.By is null)
            Derivatives[d] = (symbols.Variable(of), by is { } x ? symbols.Variable(x.ToString()) : null);
        return d.ToString();
    }

    private string Subscripts(string s) =>
        Regex.Replace(s, @"(\\[A-Za-z]+\s*|[A-Za-z])_\s*(\{([^{}]*)\}|\\[A-Za-z]+|[A-Za-z0-9])", m =>
        {
            string name = m.Groups[1].Value.Trim().TrimStart('\\');
            if (name is "int" or "log") return m.Value;
            string sub = Regex.Replace(m.Groups[2].Value, @"\\(text|mathrm)|[^A-Za-z0-9]", "");
            if (sub.Length == 0) throw new FormatException();
            return symbols.Variable(name + sub).ToString();
        });

    // ------------------------------------------------------------------ one side

    private Side? ReadSide(string s)
    {
        if (s.Trim().Length == 0) return null;
        string calc = Resolve(Calculus(s));
        var node = new Calculator.Parser(calc).Expression(atEnd: true);
        node = PutBack(node);
        // A plain number, with or without units.
        var m = Regex.Match(calc, @"^\s*\(?\s*(-?)\s*(\d*\.?\d+|\d+\.)\s*\)?((\s|\(|\)|[*/^\d]|[\u4E00-\u5E00])*)$");
        if (m.Success && m.Groups[3].Value.Where(StepSymbols.IsSymbol).All(c => symbols.IsUnit(c) || symbols.Key(c) == "deg") && !Regex.IsMatch(m.Groups[3].Value, @"(?<!\^)\d"))
        {
            string number = m.Groups[2].Value;
            int dot = number.IndexOf('.');
            double v = double.Parse(number, CultureInfo.InvariantCulture);
            return new Side(node, m.Groups[1].Length > 0 ? -v : v, dot < 0 ? 0 : number.Length - dot - 1);
        }
        return new Side(node);
    }

    private Node ReadInner(string s) => ReadSide(s)?.Node ?? throw new FormatException();

    private string Hold(Node n)
    {
        char c = symbols.Variable("part " + _special.Count + (letterNames is not null ? "n" : "") + (looseSlash ? "s" : ""));
        _special[c] = n;
        _calculus = true;
        return c.ToString();
    }

    private Node PutBack(Node n) => n switch
    {
        Calculator.Name v when _special.TryGetValue(v.Id[0], out var part) => part,
        Calculator.Unary u => new Calculator.Unary(PutBack(u.Arg)),
        Calculator.Binary b => new Calculator.Binary(b.Op, PutBack(b.Left), PutBack(b.Right)),
        Calculator.Call c => new Calculator.Call(c.Fn, c.Args.Select(PutBack).ToArray()),
        _ => n,
    };

    /// <summary>Integrals, d/dx and [F] with limits are read first and stand in the line as one name.</summary>
    private string Calculus(string s)
    {
        for (int guard = 0; guard < 20; guard++)
        {
            int i = s.LastIndexOf(@"\int", StringComparison.Ordinal);
            if (i >= 0)
            {
                int j = i + 4;
                var (low, high) = Limits(s, ref j);
                if (low is null != high is null) throw new FormatException();
                var end = Regex.Match(s[j..], @"(\\,|\\ |\\;|\s)*(\\mathrm\s*\{\s*d\s*\}|(?<![A-Za-z\\])d|(?<=[A-Za-z])d)\s*(\\theta|[A-Za-z])(?![A-Za-z])");
                if (!end.Success) throw new FormatException();
                char v = symbols.Variable(end.Groups[3].Value.TrimStart('\\'));
                string body = s.Substring(j, end.Index);
                var node = new IntegralNode(ReadInner(body.Trim().Length == 0 ? "1" : body), v, low is null ? null : ReadInner(low), high is null ? null : ReadInner(high));
                s = s[..i] + " " + Hold(node) + " " + s[(j + end.Index + end.Length)..];
                continue;
            }
            var d = Regex.Match(s, @"\\frac\s*\{\s*d\s*\}\s*\{\s*d\s*(\\theta|[A-Za-z])\s*\}\s*|(?<![A-Za-z])d\s*/\s*d([a-z])\s*(?=[\[(])");
            if (d.Success)
            {
                int j = d.Index + d.Length;
                string body = j < s.Length && s[j] is '(' or '[' ? Group(s, ref j) : UpToSum(s, ref j);
                string name = d.Groups[1].Success ? d.Groups[1].Value.TrimStart('\\') : d.Groups[2].Value;
                s = s[..d.Index] + " " + Hold(new DerivNode(ReadInner(body), symbols.Variable(name))) + " " + s[j..];
                continue;
            }
            var br = Regex.Match(s, @"\](?=\s*[_^])");
            if (br.Success)
            {
                int open = s.LastIndexOf('[', br.Index);
                if (open < 0) throw new FormatException();
                int j = br.Index + 1;
                var (low, high) = Limits(s, ref j);
                if (low is null || high is null) throw new FormatException();
                var body = ReadInner(s[(open + 1)..br.Index]);
                var names = StepMath.Names(body).Where(c => symbols.Fixed(c) is null).Distinct().ToList();
                char x = symbols.Variable("x");
                char? v = names.Count == 0 ? null : names.Count == 1 ? names[0] : names.Contains(x) ? x : throw new FormatException();
                s = s[..open] + " " + Hold(new LimitsNode(body, v, ReadInner(low), ReadInner(high))) + " " + s[j..];
                continue;
            }
            return s;
        }
        throw new FormatException();
    }

    private static (string? Low, string? High) Limits(string s, ref int j)
    {
        string? low = null, high = null;
        for (int n = 0; n < 2; n++)
        {
            while (j < s.Length && s[j] == ' ') j++;
            if (j >= s.Length || s[j] is not ('_' or '^')) break;
            bool isLow = s[j++] == '_';
            while (j < s.Length && s[j] == ' ') j++;
            if (j >= s.Length) throw new FormatException();
            string v;
            if (s[j] == '{') v = Group(s, ref j);
            else if (s[j] == '\\') { int k = j++; while (j < s.Length && char.IsLetter(s[j])) j++; v = s[k..j]; }
            else v = s[j++].ToString();
            if (isLow) low = v; else high = v;
        }
        return (low, high);
    }

    private static string Group(string s, ref int j)
    {
        int start = ++j, depth = 1;
        for (; j < s.Length; j++)
        {
            if (s[j] is '(' or '[' or '{') depth++;
            else if (s[j] is ')' or ']' or '}' && --depth == 0) return s[start..j++];
        }
        throw new FormatException();
    }

    private static string UpToSum(string s, ref int j)
    {
        int start = j, depth = 0;
        for (; j < s.Length; j++)
        {
            if (s[j] is '(' or '[' or '{') depth++;
            else if (s[j] is ')' or ']' or '}') depth--;
            else if (depth == 0 && s[j] is '+' or '-' && j > start) break;
        }
        return s[start..j];
    }

    private static IEnumerable<string> SplitTop(string s, string at)
    {
        int depth = 0, start = 0;
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '\\' && i + 1 < s.Length) { i++; continue; }
            if (s[i] is '(' or '[' or '{') depth++;
            else if (s[i] is ')' or ']' or '}') depth--;
            else if (depth == 0 && at.Contains(s[i])) { yield return s[start..i]; start = i + 1; }
        }
        yield return s[start..];
    }

    /// <summary>Calculator syntax in which every name is one symbol in brackets, so "x (a + b)" can't call x.</summary>
    private string Resolve(string latex)
    {
        string s = LatexToCalc.Convert(latex) ?? throw new FormatException();
        var sb = new StringBuilder();
        bool afterNumber = false, unitChain = false, slash = false, slashNumber = false;
        for (int i = 0; i < s.Length;)
        {
            char c = s[i];
            if (c == ' ') { i++; continue; }
            if (char.IsAsciiDigit(c) || c == '.')
            {
                int start = i;
                while (i < s.Length && (char.IsAsciiDigit(s[i]) || s[i] == '.')) i++;
                sb.Append(s[start..i]);
                bool power = start > 0 && s[..start].TrimEnd().EndsWith('^');
                afterNumber = !power;
                if (!power) unitChain = false;
                slashNumber = slash;
                slash = false;
                continue;
            }
            if (char.IsLetter(c))
            {
                int start = i;
                while (i < s.Length && char.IsLetter(s[i])) i++;
                if (i < s.Length && char.IsAsciiDigit(s[i]) && i == start + 1 && !StepSymbols.IsSymbol(c)) while (i < s.Length && char.IsAsciiDigit(s[i])) i++; // x1
                string run = s[start..i];
                int k = i;
                while (k < s.Length && s[k] == ' ') k++;
                if (Words.Contains(run.ToLowerInvariant()) || run.Length > 5 && !run.Any(StepSymbols.IsSymbol) && !Greek.Contains(run) && !FunctionNames.Any(run.EndsWith)) throw new FormatException();
                if (slashNumber) { AmbiguousSlash = true; if (looseSlash) sb.Append('*'); }
                bool wasUnit = false;
                foreach (var token in SplitRun(run, k < s.Length && s[k] == '(', afterNumber || unitChain, ref wasUnit)) sb.Append(token);
                unitChain = wasUnit;
                afterNumber = false;
                slashNumber = false;
                continue;
            }
            if (c is '*' or '/' && unitChain)
            {
                // "kN*m" and "m/s" go on with units; "4 m * x" and "2 kN / 3" don't.
                int k = i + 1;
                while (k < s.Length && s[k] is ' ' or '(') k++;
                int start = k;
                while (k < s.Length && char.IsLetter(s[k])) k++;
                unitChain = k > start && AllUnits(s[start..k]) is not null;
            }
            else if (c is not ('^' or ')')) unitChain = false;
            if (c is not ')' || !unitChain) afterNumber = false;
            slash = c == '/';
            slashNumber = false;
            sb.Append(c);
            i++;
        }
        return sb.ToString();
    }

    private List<string>? AllUnits(string run)
    {
        var units = new List<string>();
        for (int i = 0; i < run.Length;)
        {
            if (StepSymbols.IsSymbol(run[i]) && symbols.IsUnit(run[i])) { units.Add(run[i++].ToString()); continue; }
            int n = Math.Min(4, run.Length - i);
            while (n > 0 && !(run.Substring(i, n) is var w && (w == "deg" || Units.All.ContainsKey(w) && !NotUnits.Contains(w)))) n--;
            if (n == 0) return null;
            units.Add(run.Substring(i, n));
            i += n;
        }
        return units;
    }

    private IEnumerable<string> SplitRun(string run, bool bracketNext, bool afterNumber, ref bool wasUnit)
    {
        var result = new List<string>();
        if (afterNumber && AllUnits(run) is { } units)
        {
            bool sure = units.All(u => StepSymbols.IsSymbol(u[0]) || SafeUnits.Contains(u)) || run is "kNm";
            if (!sure) AmbiguousUnits.UnionWith(units);
            if (sure || letterNames is null || !units.Any(letterNames.Contains))
            {
                foreach (var u in units) result.Add(u == "deg" ? $"({symbols.Constant("deg")})" : StepSymbols.IsSymbol(u[0]) ? $"({u})" : $"({symbols.Unit(u)})");
                if (units.Any(u => u != "deg")) _units = true;
                wasUnit = true;
                return result;
            }
        }
        if (run.Length > 1 && symbols.Knows(run) && !(bracketNext && FunctionNames.Contains(run))) return [$"({symbols.Variable(run)})"];
        string? fn = bracketNext ? FunctionNames.Where(run.EndsWith).MaxBy(f => f.Length) : null;
        string names = fn is null ? run : run[..^fn.Length];
        for (int i = 0; i < names.Length;)
        {
            if (StepSymbols.IsSymbol(names[i])) { result.Add($"({names[i++]})"); continue; }
            string word = Longest(names[i..]);
            i += word.Length;
            result.Add(word is "pi" or "e" or "inf" or "deg" ? $"({symbols.Constant(word)})" : $"({symbols.Variable(word)})");
        }
        if (fn is not null) result.Add(fn);
        return result;
    }

    private string Longest(string s)
    {
        for (int n = s.Length; n > 1; n--)
            if (s[..n] is var w && (Greek.Contains(w) || w is "pi" or "inf" or "deg" || symbols.Knows(w) || Regex.IsMatch(w, @"^[A-Za-z]\d+$"))) return w;
        return s[..1];
    }
}
