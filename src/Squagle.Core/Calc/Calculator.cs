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
public sealed class Calculator
{
    private readonly Dictionary<string, double> _vars = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string[] Params, Node Body)> _funcs = new(StringComparer.Ordinal);

    public static readonly IReadOnlyDictionary<string, double> Constants = new Dictionary<string, double>
    {
        ["pi"] = Math.PI, ["π"] = Math.PI, ["e"] = Math.E, ["g"] = 9.80665, ["deg"] = Math.PI / 180, ["inf"] = double.PositiveInfinity,
    };

    private static readonly Dictionary<string, Func<double[], double>> Builtins = new(StringComparer.Ordinal)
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
    public static IReadOnlyList<CalcLine> Run(string source)
    {
        var calc = new Calculator();
        return source.Replace("\r\n", "\n").Split('\n').Select(calc.RunLine).ToList();
    }

    public CalcLine RunLine(string line)
    {
        string text = line.Trim();
        if (text.Length == 0 || text.StartsWith('#')) return new CalcLine(line, null, null);
        try
        {
            var parser = new Parser(text);
            var stmt = parser.Statement();
            switch (stmt)
            {
                case Assign a:
                    if (Constants.ContainsKey(a.Name) || Builtins.ContainsKey(a.Name))
                        throw new CalcException($"{a.Name} is built in; pick another name");
                    double v = Eval(a.Value, null);
                    _vars[a.Name] = v;
                    return new CalcLine(line, Format(v), null);
                case Define d:
                    if (Builtins.ContainsKey(d.Name)) throw new CalcException($"{d.Name} is built in; pick another name");
                    _funcs[d.Name] = (d.Params, d.Body);
                    return new CalcLine(line, null, null);
                default:
                    return new CalcLine(line, Format(Eval(((ExprStmt)stmt).Value, null)), null);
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
        return x =>
        {
            try { return Eval(node, new Dictionary<string, double> { [variable] = x }); }
            catch (CalcException) { return double.NaN; }
        };
    }

    /// <summary>The value of one expression, using this calculator's names.</summary>
    public double Value(string expression)
    {
        var node = new Parser(expression).Expression(atEnd: true);
        return Eval(node, null);
    }

    public bool IsDefined(string name) => _vars.ContainsKey(name) || _funcs.ContainsKey(name) || Constants.ContainsKey(name);

    private void CheckNames(Node n, HashSet<string> locals)
    {
        switch (n)
        {
            case Name v when !locals.Contains(v.Id) && !_vars.ContainsKey(v.Id) && !Constants.ContainsKey(v.Id):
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

    private double Eval(Node n, Dictionary<string, double>? locals, int depth = 0)
    {
        if (depth > 200) throw new CalcException("A function calls itself too deeply");
        switch (n)
        {
            case Num k: return k.Value;
            case Name v:
                if (locals is not null && locals.TryGetValue(v.Id, out var lv)) return lv;
                if (_vars.TryGetValue(v.Id, out var gv)) return gv;
                if (Constants.TryGetValue(v.Id, out var cv)) return cv;
                throw new CalcException($"{v.Id} isn't defined");
            case Unary u: return -Eval(u.Arg, locals, depth);
            case Binary b:
            {
                double l = Eval(b.Left, locals, depth), r = Eval(b.Right, locals, depth);
                return b.Op switch
                {
                    '+' => l + r, '-' => l - r, '*' => l * r, '/' => l / r, '^' => Math.Pow(l, r), '%' => l % r,
                    _ => throw new CalcException($"Unknown operator {b.Op}"),
                };
            }
            case Call c:
            {
                var args = c.Args.Select(a => Eval(a, locals, depth)).ToArray();
                if (!_funcs.ContainsKey(c.Fn) && !Builtins.ContainsKey(c.Fn) && args.Length == 1)
                    return Eval(new Name(c.Fn), locals, depth) * args[0]; // L(a+b) multiplies
                if (_funcs.TryGetValue(c.Fn, out var f))
                {
                    if (args.Length != f.Params.Length)
                        throw new CalcException($"{c.Fn}() takes {f.Params.Length} value{(f.Params.Length == 1 ? "" : "s")}");
                    var scope = new Dictionary<string, double>();
                    for (int i = 0; i < args.Length; i++) scope[f.Params[i]] = args[i];
                    return Eval(f.Body, scope, depth + 1);
                }
                if (!Builtins.TryGetValue(c.Fn, out var fn)) throw new CalcException($"{c.Fn}() isn't a function");
                int want = Arity.TryGetValue(c.Fn, out var a2) ? a2 : 1;
                if (want > 0 && args.Length != want) throw new CalcException($"{c.Fn}() takes {want} value{(want == 1 ? "" : "s")}");
                if (want == -2 && args.Length is < 1 or > 2) throw new CalcException($"{c.Fn}() takes 1 or 2 values");
                if (want == -1 && args.Length == 0) throw new CalcException($"{c.Fn}() needs at least one value");
                return fn(args);
            }
            default: throw new CalcException("Can't work that out");
        }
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
            var n = Signed();
            while (true)
            {
                char c = Peek();
                if (c is '*' or '/' or '%') { _i++; n = new Binary(c, n, Signed()); }
                else if (c == '(' || char.IsLetter(c) || c == 'π' || c == '_' ) n = new Binary('*', n, Power()); // 2x, 3(a+b), 30 deg
                else return n;
            }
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
