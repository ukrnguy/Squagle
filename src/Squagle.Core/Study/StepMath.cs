using System.Globalization;
using Squagle.Calc;
using Node = Squagle.Calc.Calculator.Node;

namespace Squagle.Study;

/// <summary>Two known, different units were added or compared.</summary>
internal sealed class UnitClashException() : Exception("Units don't match");

/// <summary>A value and its units. Units are null when nobody knows them, as for a letter with no value yet.</summary>
internal readonly record struct StepValue(double Value, Dim? Dim);

/// <summary>Works out the trees <see cref="StepReader"/> makes, for one choice of value for each name.</summary>
internal sealed class StepMath(StepSymbols symbols, bool degrees)
{
    private static readonly HashSet<string> Trig = ["sin", "cos", "tan"], InverseTrig = ["asin", "acos", "atan", "arcsin", "arccos", "arctan"];
    private Node? _bumped;
    private double _bump;

    public Dictionary<char, double> Values { get; } = new();

    /// <summary>Where integrals without limits start: any fixed point near the values being tried.</summary>
    public Dictionary<char, double> Starts { get; } = new();

    /// <summary>NaN when it can't be worked out here.</summary>
    public StepValue Eval(Node n)
    {
        switch (n)
        {
            case Calculator.Num k:
                return new(ReferenceEquals(k, _bumped) ? k.Value + _bump : k.Value, k.Value == 0 ? null : Dim.None);
            case Calculator.Name v:
            {
                char c = v.Id[0];
                if (symbols.Fixed(c) is { } q) return degrees && symbols.Key(c) == "deg" ? new(1, Dim.None) : new(q.Value, q.Dim);
                return new(Values.TryGetValue(c, out var x) ? x : double.NaN, null);
            }
            case Calculator.Unary u: { var a = Eval(u.Arg); return a with { Value = -a.Value }; }
            case Calculator.Binary b: return Binary(b.Op, Eval(b.Left), Eval(b.Right));
            case Calculator.Call c: return Call(c);
            case DerivNode d:
            {
                if (!Values.TryGetValue(d.Var, out double x)) return Nothing;
                double h = 1e-4 * Math.Max(1, Math.Abs(x));
                double a = At(d.Body, d.Var, x + h), b = At(d.Body, d.Var, x - h);
                return new((a - b) / (2 * h), null);
            }
            case IntegralNode i:
            {
                double lo, hi;
                if (i.Low is null)
                {
                    if (!Values.TryGetValue(i.Var, out hi) || !Starts.TryGetValue(i.Var, out lo)) return Nothing;
                }
                else (lo, hi) = (Eval(i.Low).Value, Eval(i.High!).Value);
                return new(Simpson(i.Body, i.Var, lo, hi), null);
            }
            case LimitsNode l:
            {
                double lo = Eval(l.Low).Value, hi = Eval(l.High).Value;
                return l.Var is { } v ? new(At(l.Body, v, hi) - At(l.Body, v, lo), null) : new(0, null);
            }
            default: return Nothing;
        }
    }

    private static StepValue Nothing => new(double.NaN, null);

    private double At(Node body, char v, double x)
    {
        bool had = Values.TryGetValue(v, out double old);
        Values[v] = x;
        try { return Eval(body).Value; }
        finally { if (had) Values[v] = old; else Values.Remove(v); }
    }

    private double Simpson(Node body, char v, double lo, double hi)
    {
        if (!double.IsFinite(lo) || !double.IsFinite(hi)) return double.NaN;
        const int n = 200;
        double h = (hi - lo) / n, sum = 0;
        for (int i = 0; i <= n; i++) sum += At(body, v, lo + i * h) * (i is 0 or n ? 1 : i % 2 == 1 ? 4 : 2);
        return double.IsFinite(sum) ? sum * h / 3 : double.NaN;
    }

    private static StepValue Binary(char op, StepValue l, StepValue r)
    {
        switch (op)
        {
            case '+' or '-':
            {
                Dim? d = l.Dim ?? r.Dim;
                if (l.Dim is { } a && r.Dim is { } b && a != b)
                {
                    if (!a.IsNone && !b.IsNone) throw new UnitClashException();
                    return Nothing; // "3 m + 2": the unit was left out, so the size of the 2 isn't known
                }
                if (l.Dim is null != r.Dim is null && d is { IsNone: true }) d = null;
                return new(op == '+' ? l.Value + r.Value : l.Value - r.Value, d);
            }
            case '*': return new(l.Value * r.Value, l.Dim is { } x && r.Dim is { } y ? x * y : null);
            case '/': return new(r.Value == 0 ? double.NaN : l.Value / r.Value, l.Dim is { } p && r.Dim is { } q ? p / q : null);
            case '^':
            {
                double v = Math.Pow(l.Value, r.Value);
                if (l.Dim is not { } d) return new(v, null);
                if (d.IsNone) return new(v, Dim.None);
                double whole = Math.Round(r.Value), inverse = Math.Round(1 / r.Value);
                if (Math.Abs(r.Value - whole) < 1e-9 && Math.Abs(whole) < 12) return new(v, d.Pow((int)whole));
                return Math.Abs(1 / r.Value - inverse) < 1e-9 && d.Root((int)inverse) is { } root ? new(v, root) : Nothing;
            }
            default: return Nothing;
        }
    }

    private StepValue Call(Calculator.Call c)
    {
        string fn = c.Fn switch { "arcsin" => "asin", "arccos" => "acos", "arctan" => "atan", _ => c.Fn };
        if (c.Args.Length != 1 || !Calculator.Builtins.TryGetValue(fn, out var f)) return Nothing;
        var a = Eval(c.Args[0]);
        bool plain = a.Dim is null or { IsNone: true };
        if (fn == "abs") return a with { Value = Math.Abs(a.Value) };
        if (fn is "sqrt" or "cbrt" && !plain)
            return a.Dim!.Value.Root(fn == "sqrt" ? 2 : 3) is { } root ? new(f([a.Value]), root) : Nothing;
        if (!plain) return Nothing;
        double x = degrees && Trig.Contains(fn) ? a.Value * Math.PI / 180 : a.Value;
        double y = f([x]);
        if (Math.Abs(y) > 1e12) y = double.NaN; // tan 90
        return new(degrees && InverseTrig.Contains(fn) ? y * 180 / Math.PI : y, a.Dim is null ? null : Dim.None);
    }

    /// <summary>How far the value can be off because the decimals in it were rounded when they were written.</summary>
    public double Slack(Node n)
    {
        double at = Eval(n).Value, sum = 0;
        foreach (var k in All(n).OfType<Calculator.Num>().Distinct(ReferenceEqualityComparer.Instance).Cast<Calculator.Num>().Where(k => !IsWhole(k.Value)).Take(16))
        {
            (_bumped, _bump) = (k, HalfUnit(k.Value));
            double off = Math.Abs(Eval(n).Value - at);
            _bumped = null;
            if (double.IsFinite(off)) sum += off;
        }
        return sum;
    }

    /// <summary>Half of the last decimal place written: 0.05 for 10.7.</summary>
    public static double HalfUnit(double v)
    {
        string s = ((decimal)Math.Clamp(v, -1e15, 1e15)).ToString(CultureInfo.InvariantCulture);
        int dot = s.IndexOf('.');
        return dot < 0 ? 0 : 0.5 * Math.Pow(10, -(s.Length - dot - 1));
    }

    public static bool IsWhole(double v) => Math.Abs(v - Math.Round(v)) < 1e-9 * Math.Max(1, Math.Abs(v));

    // ------------------------------------------------------------------ trees

    public static IEnumerable<Node> Children(Node n) => n switch
    {
        Calculator.Unary u => [u.Arg],
        Calculator.Binary b => [b.Left, b.Right],
        Calculator.Call c => c.Args,
        DerivNode d => [d.Body],
        IntegralNode { Low: { } lo, High: { } hi } i => [i.Body, lo, hi],
        IntegralNode i => [i.Body],
        LimitsNode l => [l.Body, l.Low, l.High],
        _ => [],
    };

    public static IEnumerable<Node> All(Node n) => Children(n).SelectMany(All).Prepend(n);

    /// <summary>The names the value depends on. The variable of a definite integral isn't one.</summary>
    public static IEnumerable<char> Names(Node n) => n switch
    {
        Calculator.Name v => [v.Id[0]],
        DerivNode d => Names(d.Body).Append(d.Var),
        IntegralNode { Low: null } i => Names(i.Body).Append(i.Var),
        IntegralNode i => Names(i.Body).Where(c => c != i.Var).Concat(Names(i.Low!)).Concat(Names(i.High!)),
        LimitsNode l => Names(l.Body).Where(c => c != l.Var).Concat(Names(l.Low)).Concat(Names(l.High)),
        _ => Children(n).SelectMany(Names),
    };

    /// <summary>The same tree with some names replaced by what they stand for.</summary>
    public static Node Replace(Node n, IReadOnlyDictionary<char, Node> by) => by.Count == 0 ? n : n switch
    {
        Calculator.Name v => by.TryGetValue(v.Id[0], out var r) ? r : n,
        Calculator.Unary u => new Calculator.Unary(Replace(u.Arg, by)),
        Calculator.Binary b => new Calculator.Binary(b.Op, Replace(b.Left, by), Replace(b.Right, by)),
        Calculator.Call c => new Calculator.Call(c.Fn, c.Args.Select(a => Replace(a, by)).ToArray()),
        DerivNode d => new DerivNode(Replace(d.Body, by), d.Var),
        IntegralNode i => new IntegralNode(Replace(i.Body, by), i.Var, i.Low is null ? null : Replace(i.Low, by), i.High is null ? null : Replace(i.High, by)),
        LimitsNode l => new LimitsNode(Replace(l.Body, by), l.Var, Replace(l.Low, by), Replace(l.High, by)),
        _ => n,
    };

    /// <summary>Every tree with one term's sign flipped, or with one term left out.</summary>
    public static IEnumerable<Node> Slips(Node n, bool drop)
    {
        if (n is Calculator.Binary { Op: '+' or '-' } s)
        {
            if (drop) { yield return s.Left; yield return s.Op == '+' ? s.Right : new Calculator.Unary(s.Right); }
            else
            {
                yield return new Calculator.Binary(s.Op == '+' ? '-' : '+', s.Left, s.Right);
                if (s.Left is not Calculator.Binary { Op: '+' or '-' }) yield return new Calculator.Binary(s.Op, new Calculator.Unary(s.Left), s.Right);
            }
        }
        if (!drop && n is Calculator.Unary u) yield return u.Arg;
        switch (n)
        {
            case Calculator.Unary x:
                foreach (var a in Slips(x.Arg, drop)) yield return new Calculator.Unary(a);
                break;
            case Calculator.Binary b:
                foreach (var a in Slips(b.Left, drop)) yield return new Calculator.Binary(b.Op, a, b.Right);
                foreach (var a in Slips(b.Right, drop)) yield return new Calculator.Binary(b.Op, b.Left, a);
                break;
            case Calculator.Call c when c.Args.Length == 1:
                foreach (var a in Slips(c.Args[0], drop)) yield return new Calculator.Call(c.Fn, [a]);
                break;
            case DerivNode d:
                foreach (var a in Slips(d.Body, drop)) yield return d with { Body = a };
                break;
            case IntegralNode i:
                foreach (var a in Slips(i.Body, drop)) yield return i with { Body = a };
                break;
            case LimitsNode l:
                foreach (var a in Slips(l.Body, drop)) yield return l with { Body = a };
                break;
        }
    }
}
