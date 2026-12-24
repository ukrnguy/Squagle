using System.Globalization;

namespace Squagle.Calc;

/// <summary>One line of a calculation block: what was typed, and its value or what's wrong with it.</summary>
public sealed record CalcLine(string Input, string? Result, string? Error);

/// <summary>
/// The engineering calculator behind calculation and plot blocks. Each line is an expression, an
/// assignment (<c>L = 2.5</c>) or a function definition (<c>f(x) = x^2 + 1</c>); later lines can use
/// earlier names. Numbers can be written 2.5e-3; <c>2x</c>, <c>3(a+b)</c> and <c>30 deg</c> multiply.
/// Angles are radians; <c>deg</c> is π/180, so <c>sin(30 deg)</c> works. Lines starting with # are notes.
/// </summary>
public sealed partial class Calculator
{
    private readonly Dictionary<string, Quantity> _vars = new(StringComparer.Ordinal);
    private bool _energy;
    private readonly Dictionary<string, (string[] Params, Node Body)> _funcs = new(StringComparer.Ordinal);

    public static readonly IReadOnlyDictionary<string, double> Constants = new Dictionary<string, double>
    {
        ["pi"] = Math.PI, ["π"] = Math.PI, ["e"] = Math.E, ["g"] = 9.80665, ["deg"] = Math.PI / 180, ["inf"] = double.PositiveInfinity,
    };

    internal static readonly Dictionary<string, Func<double[], double>> Builtins = new(StringComparer.Ordinal)
    {
        ["sin"] = a => Math.Sin(a[0]), ["cos"] = a => Math.Cos(a[0]), ["tan"] = a => Math.Tan(a[0]),
        ["asin"] = a => Math.Asin(a[0]), ["acos"] = a => Math.Acos(a[0]), ["atan"] = a => Math.Atan(a[0]),
        ["atan2"] = a => Math.Atan2(a[0], a[1]),
        ["sinh"] = a => Math.Sinh(a[0]), ["cosh"] = a => Math.Cosh(a[0]), ["tanh"] = a => Math.Tanh(a[0]),
        ["sqrt"] = a => Math.Sqrt(a[0]), ["cbrt"] = a => Math.Cbrt(a[0]), ["abs"] = a => Math.Abs(a[0]),
        ["ln"] = a => Math.Log(a[0]), ["log"] = a => a.Length > 1 ? Math.Log(a[0], a[1]) : Math.Log10(a[0]),
        ["log10"] = a => Math.Log10(a[0]), ["log2"] = a => Math.Log2(a[0]), ["exp"] = a => Math.Exp(a[0]),
        ["floor"] = a => Math.Floor(a[0]), ["ceil"] = a => Math.Ceiling(a[0]),
        ["round"] = a => a.Length > 1 ? Math.Round(a[0], (int)a[1]) : Math.Round(a[0]),
        ["min"] = a => a.Min(), ["max"] = a => a.Max(), ["hypot"] = a => Math.Sqrt(a.Sum(v => v * v)),
        ["sign"] = a => Math.Sign(a[0]),
        ["todeg"] = a => a[0] * 180 / Math.PI, ["torad"] = a => a[0] * Math.PI / 180,
    };

    private static readonly Dictionary<string, int> Arity = new()
    {
        ["atan2"] = 2, ["min"] = -1, ["max"] = -1, ["hypot"] = -1, ["log"] = -2, ["round"] = -2,
    };

    /// <summary>Evaluates every line in order.</summary>
    public static IReadOnlyList<CalcLine> Run(string source) => Run(source, new Calculator());

    /// <summary>
    /// Evaluates every line in order on <paramref name="calc"/>, which keeps its names afterwards: the blocks of a
    /// page run top to bottom on one calculator, so a later block can use what an earlier one defined (v0.17).
    /// </summary>
    public static IReadOnlyList<CalcLine> Run(string source, Calculator calc) =>
        source.Replace("\r\n", "\n").Split('\n').Select(calc.RunLine).ToList();

    private static readonly System.Text.RegularExpressions.Regex ConvertTo =
        new(@"^(?<expr>.+?)\s*(?:->|→|\bto\b)\s*(?<unit>[A-Za-zμΩ][A-Za-zμΩ0-9/*·^ ]*)$", System.Text.RegularExpressions.RegexOptions.Compiled);

    public CalcLine RunLine(string line)
    {
        string text = line.Trim();
        if (text.Length == 0 || text.StartsWith('#')) return new CalcLine(line, null, null);
        try
        {
            // "F -> kN" or "F to kN": show the answer in that unit.
            string? unitName = null;
            if (ConvertTo.Match(text) is { Success: true } conv)
            {
                text = conv.Groups["expr"].Value.Trim();
                unitName = conv.Groups["unit"].Value.Trim();
            }
            if (System.Text.RegularExpressions.Regex.IsMatch(line, @"\b[kM]?J\b|\b[kM]?W\b")) _energy = true;
            string Show(Quantity q) => unitName is null ? Units.Format(q, _energy)
                : Units.FormatIn(q, Eval(new Parser(unitName).Expression(atEnd: true), null), unitName);

            var parser = new Parser(text);
            var stmt = parser.Statement();
            switch (stmt)
            {
                case Assign a:
                    if (Constants.ContainsKey(a.Name) || Builtins.ContainsKey(a.Name))
                        throw new CalcException($"{a.Name} is built in; pick another name");
                    var v = Eval(a.Value, null);
                    _vars[a.Name] = v;
                    return new CalcLine(line, Show(v), null);
                case Define d:
                    if (Builtins.ContainsKey(d.Name)) throw new CalcException($"{d.Name} is built in; pick another name");
                    _funcs[d.Name] = (d.Params, d.Body);
                    return new CalcLine(line, null, null);
                default:
                    return new CalcLine(line, Show(Eval(((ExprStmt)stmt).Value, null)), null);
            }
        }
        catch (CalcException ex)
        {
            return new CalcLine(line, null, ex.Message);
        }
    }

    /// <summary>A one-variable function of x from an expression, using this calculator's names.</summary>
    public Func<double, double> Compile(string expression, string variable = "x")
    {
        var node = new Parser(expression).Expression(atEnd: true);
        CheckNames(node, new HashSet<string> { variable });
        var locals = new Dictionary<string, Quantity>(); // one for every point: a plot asks for hundreds
        return x =>
        {
            locals[variable] = Quantity.Of(x);
            try { return Eval(node, locals).Value; }
            catch (CalcException) { return double.NaN; }
        };
    }

    /// <summary>A function of two variables from an expression, using this calculator's names.</summary>
    public Func<double, double, double> Compile2(string expression, string first = "x", string second = "y")
    {
        var node = new Parser(expression).Expression(atEnd: true);
        CheckNames(node, new HashSet<string> { first, second });
        var locals = new Dictionary<string, Quantity>();
        return (a, b) =>
        {
            locals[first] = Quantity.Of(a);
            locals[second] = Quantity.Of(b);
            try { return Eval(node, locals).Value; }
            catch (CalcException) { return double.NaN; }
        };
    }

    /// <summary>The value of one expression, using this calculator's names.</summary>
    public double Value(string expression)
    {
        var node = new Parser(expression).Expression(atEnd: true);
        return Eval(node, null).Value;
    }

    /// <summary>The value of one expression with its units.</summary>
    public Quantity Measure(string expression) => Eval(new Parser(expression).Expression(atEnd: true), null);

    /// <summary>Names defined so far (variables), for the next block on the page.</summary>
    public IReadOnlyDictionary<string, Quantity> Variables => _vars;

    public bool IsDefined(string name) => _vars.ContainsKey(name) || _funcs.ContainsKey(name) || Constants.ContainsKey(name);

    private void CheckNames(Node n, HashSet<string> locals)
    {
        switch (n)
        {
            case Name v when !locals.Contains(v.Id) && !_vars.ContainsKey(v.Id) && !Constants.ContainsKey(v.Id) && !Units.All.ContainsKey(v.Id):
                throw new CalcException($"{v.Id} isn't defined");
            case Unary u: CheckNames(u.Arg, locals); break;
            case Binary b: CheckNames(b.Left, locals); CheckNames(b.Right, locals); break;
            case Call c:
                if (!Builtins.ContainsKey(c.Fn) && !_funcs.ContainsKey(c.Fn))
                {
                    if (c.Args.Length != 1) throw new CalcException($"{c.Fn}() isn't a function");
                    CheckNames(new Name(c.Fn), locals);
                }
                foreach (var a in c.Args) CheckNames(a, locals);
                break;
        }
    }

    private Quantity Lookup(Name v, Dictionary<string, Quantity>? locals)
    {
        if (locals is not null && locals.TryGetValue(v.Id, out var lv)) return lv;
        if (_vars.TryGetValue(v.Id, out var gv)) return gv;
        if (Constants.TryGetValue(v.Id, out var cv)) return v.Id == "g" ? new Quantity(cv, new Dim(1, 0, -2, 0, 0, 0)) : Quantity.Of(cv);
        if (Units.All.TryGetValue(v.Id, out var uv)) return uv;
        throw new CalcException($"{v.Id} isn't defined");
    }

    private Quantity Eval(Node n, Dictionary<string, Quantity>? locals, int depth = 0)
    {
        if (depth > 200) throw new CalcException("A function calls itself too deeply");
        switch (n)
        {
            case Num k: return Quantity.Of(k.Value);
            case Name v: return _plain ? Quantity.Of(Lookup(v, locals).Value) : Lookup(v, locals);
            case Unary u:
            {
                var a = Eval(u.Arg, locals, depth);
                return a with { Value = -a.Value };
            }
            case Binary b:
            {
                Quantity l = Eval(b.Left, locals, depth), r = Eval(b.Right, locals, depth);
                switch (b.Op)
                {
                    case '+':
                    case '-':
                    case '%':
                        if (l.Dim != r.Dim) throw new CalcException($"Can't {(b.Op == '+' ? "add" : b.Op == '-' ? "subtract" : "take")} {Units.BaseName(r.Dim)} {(b.Op == '+' ? "to" : b.Op == '-' ? "from" : "of")} {Units.BaseName(l.Dim)}");
                        return new Quantity(b.Op == '+' ? l.Value + r.Value : b.Op == '-' ? l.Value - r.Value : l.Value % r.Value, l.Dim);
                    case '*': return new Quantity(l.Value * r.Value, l.Dim * r.Dim);
                    case '/': return new Quantity(l.Value / r.Value, l.Dim / r.Dim);
                    case '^':
                    {
                        if (!r.Dim.IsNone) throw new CalcException("A power can't have units");
                        if (l.Dim.IsNone) return Quantity.Of(Math.Pow(l.Value, r.Value));
                        double p = r.Value;
                        if (Math.Abs(p - Math.Round(p)) < 1e-9)
                            return new Quantity(Math.Pow(l.Value, p), l.Dim.Pow((int)Math.Round(p)));
                        double inv = 1 / p;
                        if (Math.Abs(inv - Math.Round(inv)) < 1e-9 && l.Dim.Root((int)Math.Round(inv)) is { } root)
                            return new Quantity(Math.Pow(l.Value, p), root);
                        throw new CalcException($"Can't raise {Units.BaseName(l.Dim)} to {Format(p)}");
                    }
                    default: throw new CalcException($"Unknown operator {b.Op}");
                }
            }
            case Call c:
            {
                var args = c.Args.Select(a => Eval(a, locals, depth)).ToArray();
                if (!_funcs.ContainsKey(c.Fn) && !Builtins.ContainsKey(c.Fn) && args.Length == 1)
                {
                    var k = Eval(new Name(c.Fn), locals, depth); // L(a+b) multiplies
                    return new Quantity(k.Value * args[0].Value, k.Dim * args[0].Dim);
                }
                if (_funcs.TryGetValue(c.Fn, out var f))
                {
                    if (args.Length != f.Params.Length)
                        throw new CalcException($"{c.Fn}() takes {f.Params.Length} value{(f.Params.Length == 1 ? "" : "s")}");
                    var scope = new Dictionary<string, Quantity>();
                    for (int i = 0; i < args.Length; i++) scope[f.Params[i]] = args[i];
                    return Eval(f.Body, scope, depth + 1);
                }
                if (!Builtins.TryGetValue(c.Fn, out var fn)) throw new CalcException($"{c.Fn}() isn't a function");
                int want = Arity.TryGetValue(c.Fn, out var a2) ? a2 : 1;
                if (want > 0 && args.Length != want) throw new CalcException($"{c.Fn}() takes {want} value{(want == 1 ? "" : "s")}");
                if (want == -2 && args.Length is < 1 or > 2) throw new CalcException($"{c.Fn}() takes 1 or 2 values");
                if (want == -1 && args.Length == 0) throw new CalcException($"{c.Fn}() needs at least one value");
                return CallBuiltin(c.Fn, fn, args);
            }
            default: throw new CalcException("Can't work that out");
        }
    }

    /// <summary>Built-in functions with units: trig and logs need plain numbers; roots take roots of units.</summary>
    private static Quantity CallBuiltin(string name, Func<double[], double> fn, Quantity[] args)
    {
        var values = args.Select(a => a.Value).ToArray();
        if (args.All(a => a.Dim.IsNone)) return Quantity.Of(fn(values));
        var d = args[0].Dim;
        switch (name)
        {
            case "abs": case "floor": case "ceil": case "round": case "sign":
                if (name == "round" && args.Length > 1 && !args[1].Dim.IsNone) break;
                return new Quantity(fn(values), name == "sign" ? Dim.None : d);
            case "min": case "max": case "hypot":
                if (args.Any(a => a.Dim != d)) throw new CalcException($"{name}() needs values in the same units");
                return new Quantity(fn(values), d);
            case "atan2":
                if (args[1].Dim != d) throw new CalcException("atan2() needs both values in the same units");
                return Quantity.Of(fn(values));
            case "sqrt":
            case "cbrt":
                if (d.Root(name == "sqrt" ? 2 : 3) is { } root) return new Quantity(fn(values), root);
                throw new CalcException($"Can't take {name}() of {Units.BaseName(d)}");
        }
        throw new CalcException($"{name}() needs a plain number, not {Units.BaseName(args.First(a => !a.Dim.IsNone).Dim)}");
    }

    /// <summary>Six significant figures; scientific notation for very large or small numbers.</summary>
    public static string Format(double v)
    {
        if (double.IsNaN(v)) return "undefined";
        if (double.IsInfinity(v)) return v > 0 ? "∞" : "−∞";
        if (v == 0) return "0";
        double a = Math.Abs(v);
        string s = a >= 1e7 || a < 1e-4
            ? v.ToString("0.#####e+0", CultureInfo.InvariantCulture)
            : Math.Round(v, Math.Max(0, 5 - (int)Math.Floor(Math.Log10(a)))).ToString("0.###########", CultureInfo.InvariantCulture);
        return s.Replace('-', '−');
    }

    // ------------------------------------------------------------------ syntax tree and parser

    internal abstract record Node;
    internal sealed record Num(double Value) : Node;
    internal sealed record Name(string Id) : Node;
    internal sealed record Unary(Node Arg) : Node;
    internal sealed record Binary(char Op, Node Left, Node Right) : Node;
    internal sealed record Call(string Fn, Node[] Args) : Node;

    internal abstract record Stmt;
    internal sealed record ExprStmt(Node Value) : Stmt;
    internal sealed record Assign(string Name, Node Value) : Stmt;
    internal sealed record Define(string Name, string[] Params, Node Body) : Stmt;

    internal sealed class Parser
    {
        private readonly string _s;
        private int _i;

        public Parser(string s) => _s = s.Replace('×', '*').Replace('·', '*').Replace('÷', '/').Replace('−', '-');

        public Stmt Statement()
        {
            int eq = _s.IndexOf('=');
            if (eq > 0 && _s.IndexOf('=', eq + 1) < 0)
            {
                string left = _s[..eq].Trim();
                var body = new Parser(_s[(eq + 1)..]).Expression(atEnd: true);
                if (IsIdent(left)) return new Assign(left, body);
                int open = left.IndexOf('(');
                if (open > 0 && left.EndsWith(')') && IsIdent(left[..open].Trim()))
                {
                    var ps = left[(open + 1)..^1].Split(',').Select(p => p.Trim()).ToArray();
                    if (ps.All(IsIdent)) return new Define(left[..open].Trim(), ps, body);
                }
                throw new CalcException("The left of = must be a name like L or a function like f(x)");
            }
            return new ExprStmt(Expression(atEnd: true));
        }

        private static bool IsIdent(string s) =>
            s.Length > 0 && (char.IsLetter(s[0]) || s[0] == '_') && s.All(c => char.IsLetterOrDigit(c) || c == '_');

        public Node Expression(bool atEnd)
        {
            var n = Sum();
            Skip();
            if (atEnd && _i < _s.Length) throw new CalcException($"Didn't expect \"{_s[_i]}\" here");
            return n;
        }

        private void Skip() { while (_i < _s.Length && char.IsWhiteSpace(_s[_i])) _i++; }
        private char Peek() { Skip(); return _i < _s.Length ? _s[_i] : '\0'; }

        private Node Sum()
        {
            var n = Product();
            while (Peek() is '+' or '-') { char op = _s[_i++]; n = new Binary(op, n, Product()); }
            return n;
        }

        private Node Product()
        {
            var n = Term();
            while (Peek() is '*' or '/' or '%')
            {
                char c = _s[_i++];
                n = new Binary(c, n, Term());
            }
            return n;
        }

        /// <summary>
        /// Written side by side multiplies, and binds tighter than * and /: 2x, 3(a+b), 30 deg, and 6 m / 2 s is
        /// (6 m) / (2 s), as an engineer writes it.
        /// </summary>
        private Node Term()
        {
            var n = Signed();
            while (Peek() is var c && (c == '(' || char.IsLetter(c) || c == 'π' || c == '_' || c == 'μ' || c == 'Ω'))
                n = new Binary('*', n, Power());
            return n;
        }

        private Node Signed()
        {
            if (Peek() == '-') { _i++; return new Unary(Signed()); }
            if (Peek() == '+') { _i++; return Signed(); }
            return Power();
        }

        private Node Power()
        {
            var b = Atom();
            if (Peek() == '^') { _i++; return new Binary('^', b, Signed()); } // right-associative; 2^-1 works
            return b;
        }

        private Node Atom()
        {
            char c = Peek();
            if (c == '(')
            {
                _i++;
                var n = Sum();
                if (Peek() != ')') throw new CalcException("A bracket isn't closed");
                _i++;
                return n;
            }
            if (char.IsDigit(c) || c == '.')
            {
                int start = _i;
                while (_i < _s.Length && (char.IsDigit(_s[_i]) || _s[_i] == '.')) _i++;
                if (_i < _s.Length && _s[_i] is 'e' or 'E' && _i + 1 < _s.Length &&
                    (char.IsDigit(_s[_i + 1]) || (_s[_i + 1] is '-' or '+' && _i + 2 < _s.Length && char.IsDigit(_s[_i + 2]))))
                {
                    _i += 2;
                    while (_i < _s.Length && char.IsDigit(_s[_i])) _i++;
                }
                if (!double.TryParse(_s[start.._i], NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
                    throw new CalcException($"{_s[start.._i]} isn't a number");
                return new Num(v);
            }
            if (char.IsLetter(c) || c == '_')
            {
                int start = _i;
                while (_i < _s.Length && (char.IsLetterOrDigit(_s[_i]) || _s[_i] == '_')) _i++;
                string id = _s[start.._i];
                if (Peek() == '(' && !Constants.ContainsKey(id))
                {
                    _i++;
                    var args = new List<Node>();
                    if (Peek() != ')')
                    {
                        args.Add(Sum());
                        while (Peek() == ',') { _i++; args.Add(Sum()); }
                    }
                    if (Peek() != ')') throw new CalcException($"{id}( isn't closed");
                    _i++;
                    return new Call(id, args.ToArray());
                }
                return new Name(id);
            }
            if (c == '\0') throw new CalcException("Something is missing at the end");
            throw new CalcException($"Didn't expect \"{c}\" here");
        }
    }
}

public sealed class CalcException(string message) : Exception(message);
