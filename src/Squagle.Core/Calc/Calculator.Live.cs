namespace Squagle.Calc;

/// <summary>What <see cref="LiveSheet"/> needs from the calculator: copies, and the names each line uses.</summary>
public sealed partial class Calculator
{
    /// <summary>
    /// Plots work in plain SI numbers: the x of a plot has no unit, so <c>P (L - x)</c> with L = 4 m must not
    /// fail for taking a plain number from metres.
    /// </summary>
    private bool _plain;

    /// <summary>A copy that can define names without changing this one.</summary>
    public Calculator Clone()
    {
        var c = new Calculator { _energy = _energy, _plain = _plain };
        foreach (var (k, v) in _vars) c._vars[k] = v;
        foreach (var (k, f) in _funcs) c._funcs[k] = f;
        return c;
    }

    /// <summary>The value of one expression with its units, with some names standing for something else in it.</summary>
    internal Quantity Measure(string expression, Dictionary<string, Quantity> locals) =>
        Eval(new Parser(expression).Expression(atEnd: true), locals);

    internal void SetValue(string name, Quantity value) => _vars[name] = value;
    internal void Forget(string name) => _vars.Remove(name);

    /// <summary>
    /// The line holding a calculation's final answer: the last one with a result, when it is worked out from other
    /// names or functions and isn't just a given number. -1 when there is none.
    /// </summary>
    public static int FinalLine(IReadOnlyList<CalcLine> lines)
    {
        int last = -1;
        for (int i = 0; i < lines.Count; i++) if (lines[i].Result is not null) last = i;
        if (last < 1) return -1;
        var above = lines.Take(last).Select(l => NamesOf(l.Input).Defines).ToHashSet();
        return NamesOf(lines[last].Input).Uses.Any(u => above.Contains(u) || !Units.All.ContainsKey(u) && !Constants.ContainsKey(u)) ? last : -1;
    }

    internal static Calculator ForPlot(Calculator? scope)
    {
        var c = scope?.Clone() ?? new Calculator();
        c._plain = true;
        return c;
    }

    /// <summary>The names a line reads and the one it defines. A line that can't be read has neither.</summary>
    internal sealed record LineNames(string? Defines, bool IsFunction, IReadOnlySet<string> Uses)
    {
        public static readonly LineNames None = new(null, false, new HashSet<string>());
    }

    internal static LineNames NamesOf(string line)
    {
        string text = line.Trim();
        if (text.Length == 0 || text.StartsWith('#')) return LineNames.None;
        var uses = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            if (ConvertTo.Match(text) is { Success: true } conv)
            {
                text = conv.Groups["expr"].Value.Trim();
                Collect(new Parser(conv.Groups["unit"].Value.Trim()).Expression(atEnd: true), uses);
            }
            switch (new Parser(text).Statement())
            {
                case Assign a:
                    Collect(a.Value, uses);
                    return new LineNames(a.Name, false, uses);
                case Define d:
                    Collect(d.Body, uses);
                    uses.ExceptWith(d.Params);
                    return new LineNames(d.Name, true, uses);
                case ExprStmt e:
                    Collect(e.Value, uses);
                    return new LineNames(null, false, uses);
            }
        }
        catch (CalcException) { }
        return LineNames.None;
    }

    private static void Collect(Node n, HashSet<string> into)
    {
        switch (n)
        {
            case Name v: into.Add(v.Id); break;
            case Unary u: Collect(u.Arg, into); break;
            case Binary b: Collect(b.Left, into); Collect(b.Right, into); break;
            case Call c:
                into.Add(c.Fn);
                foreach (var a in c.Args) Collect(a, into);
                break;
        }
    }

    /// <summary>Whether any of these names is changed, looking inside the functions defined so far.</summary>
    internal bool Touches(IEnumerable<string> uses, IReadOnlySet<string> changed)
    {
        if (changed.Count == 0) return false;
        HashSet<string>? seen = null;
        bool Hit(string name)
        {
            if (changed.Contains(name)) return true;
            if (!_funcs.TryGetValue(name, out var f) || !(seen ??= new(StringComparer.Ordinal)).Add(name)) return false;
            var inner = new HashSet<string>(StringComparer.Ordinal);
            Collect(f.Body, inner);
            inner.ExceptWith(f.Params);
            return inner.Any(Hit);
        }
        return uses.Any(Hit);
    }

    /// <summary>What one line left behind, so it can be put on another calculator without working it out again.</summary>
    internal readonly record struct Trace(string? Name, Quantity Value, (string[] Params, object Body)? Function, bool Energy);

    internal Trace TraceOf(LineNames names, CalcLine line)
    {
        if (names.Defines is null || line.Error is not null) return new Trace(null, default, null, _energy);
        if (!names.IsFunction) return new Trace(names.Defines, _vars[names.Defines], null, _energy);
        var f = _funcs[names.Defines];
        return new Trace(names.Defines, default, (f.Params, f.Body), _energy);
    }

    internal void Apply(Trace t)
    {
        _energy |= t.Energy;
        if (t.Name is null) return;
        if (t.Function is { } f) _funcs[t.Name] = (f.Params, (Node)f.Body);
        else _vars[t.Name] = t.Value;
    }
}
