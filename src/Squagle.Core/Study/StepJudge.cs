using Squagle.Calc;
using Node = Squagle.Calc.Calculator.Node;

namespace Squagle.Study;

/// <summary>Goes down the lines of one problem and compares each with the ones above, for <see cref="StepChecker"/>.</summary>
internal sealed class StepJudge(StepSymbols symbols, IReadOnlyDictionary<char, (char Of, char? By)> derivatives, bool degrees)
{
    private enum Match { Unsure, Yes, YesWithNote, No, BadUnits }

    /// <summary>An equation, as Left - Right = 0, or an expression when Right is null.</summary>
    private sealed record Fact(Side Left, Side? Right)
    {
        public HashSet<char> Names { get; init; } = [];
        public char? Defines => Right is not null && Left.Node is Calculator.Name n && !StepMath.Names(Right.Node).Contains(n.Id[0]) ? n.Id[0] : null;
    }

    private const int Tries = 12, Enough = 6;
    private static readonly StepResult CantTell = new(StepVerdict.CantTell);

    private readonly StepMath _math = new(symbols, degrees);
    private readonly List<Fact[]?> _above = []; // one entry a line, null for a line that couldn't be read
    private readonly Dictionary<char, List<Node>> _known = new();

    public void Learn(StepLine? line)
    {
        if (line is null) return;
        _above.Add(Facts(line));
        Remember(line);
    }

    public StepResult Next(StepLine? line)
    {
        if (line is null) { _above.Add(null); return CantTell; }
        if (line.Continues) line = Continue(line);
        if (line is null) { _above.Add(null); return CantTell; }

        var facts = line.Alternatives.Select(a => ToFact(a[0], a.Length > 1 ? a[1] : null)).ToArray();
        var chain = Chain(line);
        var result = chain is Match.No or Match.BadUnits ? Slip(chain, line) : Compare(facts);
        if (result.Verdict == StepVerdict.CantTell && chain == Match.Yes) result = new StepResult(StepVerdict.Follows);
        _above.Add(Facts(line));
        Remember(line);
        return result;
    }

    /// <summary>"= 3x + 6" goes on from the last side of the line above.</summary>
    private StepLine? Continue(StepLine line)
    {
        if (_above.Count == 0 || _above[^1] is not { Length: >= 1 } above || line.Alternatives.Count != 1) return null;
        // The facts of a chain are (first, second) and (first, last).
        var last = above[^1];
        var sides = new List<Side>();
        if (last.Right is not null) sides.Add(last.Left);
        sides.Add(last.Right ?? last.Left);
        sides.AddRange(line.Alternatives[0]);
        // An expression is carried on as an unnamed value: nothing is on the left of the first "=".
        return line with { Continues = last.Right is null, Alternatives = [sides.ToArray()] };
    }

    private Fact ToFact(Side left, Side? right) => new(left, right)
    {
        Names = StepMath.Names(left.Node).Concat(right is null ? [] : StepMath.Names(right.Node)).Where(c => symbols.Fixed(c) is null).ToHashSet(),
    };

    private Fact[] Facts(StepLine line)
    {
        if (line.Alternatives.Count > 1) return line.Alternatives.Select(a => ToFact(a[0], a[^1])).ToArray();
        var s = line.Alternatives[0];
        if (line.Continues) return [ToFact(s[^1], null)];
        return s.Length > 2 ? [ToFact(s[0], s[1]), ToFact(s[0], s[^1])] : [ToFact(s[0], s.Length > 1 ? s[1] : null)];
    }

    private void Remember(StepLine line)
    {
        if (line.Alternatives.Count != 1 || line.Continues || line.Alternatives[0].Length < 2) return;
        var s = line.Alternatives[0];
        if (ToFact(s[0], s[^1]).Defines is not { } name) return;
        if (!_known.TryGetValue(name, out var values)) _known[name] = values = [];
        values.Add(s[^1].Node);
    }

    // ------------------------------------------------------------------ sides of one line

    /// <summary>Do the sides of "F = m a = 5 (9.81) = 49.05" agree? Unsure when nothing could be compared.</summary>
    private Match Chain(StepLine line)
    {
        var result = Match.Unsure;
        foreach (var sides in line.Alternatives)
        {
            bool firstCounts = line.Continues || !ToFact(sides[0], null).Names.Any();
            if (!firstCounts && sides[0].Node is not Calculator.Name) continue; // "3x = 6 = ..." isn't one value
            for (int i = firstCounts ? 1 : 2; i < sides.Length; i++)
            {
                var m = SameValue(sides[i - 1], sides[i]);
                if (m is Match.No && !firstCounts && ToFact(sides[i], null).Names.Contains(((Calculator.Name)sides[0].Node).Id[0])) return Match.Unsure;
                if (m is Match.No or Match.BadUnits) return m;
                if (m == Match.Yes) result = Match.Yes;
            }
        }
        return result;
    }

    private Match SameValue(Side a, Side b)
    {
        var fa = ToFact(a, null);
        var fb = ToFact(b, null);
        if (!Bridge(ref fa, ref fb, out bool sure)) return Match.Unsure;
        var m = SameExpression(fa.Left, fb.Left);
        return m == Match.No && !sure || m == Match.BadUnits && UnitsLeftOut(fa, fb) ? Match.Unsure : m;
    }

    // ------------------------------------------------------------------ a line and the lines above it

    private StepResult Compare(Fact[] facts)
    {
        Fact[]? against = null;
        var worst = Match.Unsure;
        bool blocked = false;
        for (int i = _above.Count - 1; i >= 0; i--)
        {
            if (_above[i] is not { } above) { blocked = true; continue; }
            var m = FollowsFrom(above, facts);
            if (m is Match.Yes or Match.YesWithNote) return new StepResult(StepVerdict.Follows, Note: m == Match.Yes ? null : StepResult.SolutionNote);
            // "F = k x" starts a new F, so what F was before proves nothing.
            if (m == Match.Unsure && facts[0].Defines is { } name && above[0].Defines == name) blocked = true;
            if (blocked || against is not null) continue;
            if (m is Match.No or Match.BadUnits)
            {
                // After an answer ("x = 4") a new equation in x starts something else.
                if ((Chained(above) ? IsAnswer(above[^1]) : above.All(IsAnswer)) && !(facts.All(IsAnswer) && Converts(above, facts))) blocked = !facts.All(IsAnswer);
                else (against, worst) = (above, m);
            }
        }
        if (against is null) return CantTell;
        return new StepResult(StepVerdict.LookAgain, worst == Match.BadUnits ? StepReason.Units : Reason(against, facts));
    }

    private static bool IsAnswer(Fact f) => f is { Defines: not null, Right.Written: not null };

    /// <summary>"d = 2.5 km" and then "d = 2500 m": the same thing in another unit, not a new value.</summary>
    private bool Converts(Fact[] above, Fact[] facts)
    {
        if (above.Length != 1 || facts.Length != 1 || above[0].Defines != facts[0].Defines) return false;
        return Scale(above[0].Right!) is { } a && Scale(facts[0].Right!) is { } b && Math.Abs(a / b - 1) > 1e-9;

        double? Scale(Side s)
        {
            try { return _math.Eval(s.Node) is { Dim: { IsNone: false } } q && s.Written is { } w && w != 0 ? q.Value / w : null; }
            catch (UnitClashException) { return null; }
        }
    }

    private StepReason Reason(Fact[] above, Fact[] facts)
    {
        foreach (bool drop in new[] { false, true })
            foreach (var slip in above.SelectMany(f => SlipsOf(f, drop)).Take(60))
                if (FollowsFrom([slip], facts) is Match.Yes or Match.YesWithNote) return drop ? StepReason.DroppedTerm : StepReason.Sign;
        return facts.All(f => f.Right is null ? f.Names.Count == 0 : f.Defines is not null && f.Names.Count == 1) || facts.All(f => f.Names.Count == 1 && Literals(f).Except(above.SelectMany(Literals)).Any())
            ? StepReason.Arithmetic : StepReason.Step;
    }

    private IEnumerable<Fact> SlipsOf(Fact f, bool drop) =>
        StepMath.Slips(f.Left.Node, drop).Select(n => ToFact(new Side(n), f.Right))
            .Concat(f.Right is null ? [] : StepMath.Slips(f.Right.Node, drop).Select(n => ToFact(f.Left, new Side(n))));

    /// <summary>The reason for a side that doesn't equal the one before it.</summary>
    private StepResult Slip(Match m, StepLine line)
    {
        if (m == Match.BadUnits) return new StepResult(StepVerdict.LookAgain, StepReason.Units);
        foreach (var sides in line.Alternatives)
            for (int i = 1; i < sides.Length; i++)
            {
                if (SameValue(sides[i - 1], sides[i]) != Match.No) continue;
                foreach (bool drop in new[] { false, true })
                    foreach (var n in StepMath.Slips(sides[i - 1].Node, drop).Take(40))
                        if (SameValue(new Side(n), sides[i]) == Match.Yes) return new StepResult(StepVerdict.LookAgain, drop ? StepReason.DroppedTerm : StepReason.Sign);
                if (ToFact(sides[i], null).Names.Count > 0) return new StepResult(StepVerdict.LookAgain, StepReason.Step);
            }
        return new StepResult(StepVerdict.LookAgain, StepReason.Arithmetic);
    }

    private Match FollowsFrom(Fact[] above, Fact[] facts)
    {
        if (facts.Length == 1)
        {
            // A chain above gives two facts for the same line; "x = 2 or x = -3" gives two answers.
            var all = above.Select(a => FollowsFrom(a, facts[0])).ToList();
            return all.Contains(Match.Yes) ? Match.Yes : all.Contains(Match.YesWithNote) ? Match.YesWithNote
                : all.All(m => m is Match.No or Match.BadUnits) || Chained(above) && (all[^1] is Match.No or Match.BadUnits) ? all[^1] : Match.Unsure;
        }
        // Several answers: each has to fit the line above, and together they should be all of them.
        bool unsure = false;
        foreach (var f in facts)
        {
            var m = FollowsFrom(above, [f]);
            if (m is Match.No or Match.BadUnits) return m;
            unsure |= m == Match.Unsure;
        }
        return unsure ? Match.Unsure : Match.Yes;
    }

    private static bool Chained(Fact[] above) => above.Length == 2 && ReferenceEquals(above[0].Left, above[1].Left);

    private Match FollowsFrom(Fact above, Fact f)
    {
        if (above.Right is null != f.Right is null) return Match.Unsure;
        if (f.Right is null) return f.Names.Except(above.Names).Any(c => symbols.Key(c) is not ("C" or "c") || !HasOpenIntegral(above.Left.Node)) && !f.Names.Overlaps(above.Names)
            ? Match.Unsure : SameValue(above.Left, f.Left);
        if (f.Names.Count == 0) return Match.Unsure;

        if (ByCalculus(above, f) is { } done) return done;
        if (above.Defines is { } y && f.Defines == y && (HasOpenIntegral(above.Right!.Node) || HasOpenIntegral(f.Right.Node)))
            return SameValue(above.Right, f.Right);

        var (written, before) = (f, above);
        if (!Bridge(ref above, ref f, out bool sure)) return Match.Unsure;
        if (f.Names.Count == 0 || !f.Names.SetEquals(above.Names)) return Match.Unsure;
        var m = SameSolutions(above, f);
        if (m is Match.No or Match.BadUnits)
        {
            if (HasUnits(above) != HasUnits(f) && (Scaled(above) || Scaled(f))) m = Bare(above, f);
            else if (m == Match.BadUnits && UnitsLeftOut(above, f)) return Match.Unsure;
        }
        if (m != Match.No) return m;
        if (!sure) return Match.Unsure;
        // Two equations in the same two letters can be a pair to solve together. Only when the new one is made of the
        // old one's numbers is it surely a rearrangement.
        return f.Names.Count > 1 && Literals(written).Any(v => !Literals(before).Any(b => Math.Abs(v - b) <= 0.005 * Math.Abs(b))) ? Match.Unsure : Match.No;
    }

    // ------------------------------------------------------------------ units left out

    private static IEnumerable<Node> Parts(Fact f) => StepMath.All(f.Left.Node).Concat(f.Right is null ? [] : StepMath.All(f.Right.Node));
    private IEnumerable<char> UnitNames(Fact f) => Parts(f).OfType<Calculator.Name>().Select(n => n.Id[0]).Where(c => symbols.Fixed(c) is not null && symbols.IsUnit(c));
    private bool HasUnits(Fact f) => UnitNames(f).Any();
    private bool Scaled(Fact f) => UnitNames(f).Any(c => symbols.Fixed(c)!.Value.Value != 1);

    /// <summary>"4 B = 40" worked in kN and then "B = 10 kN": the number is right, the unit was only added at the end.</summary>
    private Match Bare(Fact above, Fact f)
    {
        if (f.Defines is null || f.Right!.Written is not { } w) return Match.Unsure;
        Match At(double by) => SameSolutions(above, ToFact(f.Left, f.Right with { Node = new Calculator.Num(w * by), Written = w * by }));
        if (!HasUnits(above) && At(1) is var plain && plain != Match.No) return plain == Match.Unsure ? Match.Unsure : Match.Yes;
        foreach (int power in new[] { -9, -6, -4, -3, -2, 2, 3, 4, 6, 9 })
            if (At(Math.Pow(10, power)) is Match.Yes or Match.YesWithNote) return Match.Unsure;
        return Match.No;
    }

    /// <summary>In "(5 kN)(3) = 15 kN m" the 3 is metres that nobody wrote, so the units prove nothing.</summary>
    private bool UnitsLeftOut(params Fact[] facts) => facts.Any(f => HasUnits(f) && Sides(f).Any(Loose));

    private static IEnumerable<Node> Sides(Fact f) => f.Right is null ? [f.Left.Node] : [f.Left.Node, f.Right.Node];

    private bool Loose(Node n) => n switch
    {
        Calculator.Num k => Math.Abs(k.Value) is not (0 or 1 or 2),
        Calculator.Binary { Op: '^' } b => Loose(b.Left),
        Calculator.Binary { Op: '*' or '/' } b when IsUnit(b.Right) => b.Left is not Calculator.Num && Loose(b.Left),
        _ => StepMath.Children(n).Any(Loose),
    };

    /// <summary>Only units, like the m/s^2 of 9.81 m/s^2.</summary>
    private bool IsUnit(Node n) => n is Calculator.Name v && symbols.Fixed(v.Id[0]) is not null && symbols.IsUnit(v.Id[0])
        || n is Calculator.Binary { Op: '^' } p && IsUnit(p.Left) || n is Calculator.Binary { Op: '*' or '/' } b && IsUnit(b.Left) && IsUnit(b.Right);

    private static IEnumerable<double> Literals(Fact f) =>
        StepMath.All(f.Left.Node).Concat(f.Right is null ? [] : StepMath.All(f.Right.Node)).OfType<Calculator.Num>().Select(n => n.Value).Where(v => v != 0).Distinct();

    private static bool MadeFrom(List<double> now, List<double> before)
    {
        bool Near(double a, double b) => Math.Abs(a - b) <= 0.005 * Math.Abs(b);
        return now.All(v => before.Any(b => Near(v, b)) || before.SelectMany((a, i) => before.Where((_, j) => j != i).SelectMany(b => new[] { a + b, a - b, a * b, a / b }))
            .Any(c => Near(v, c)));
    }

    /// <summary>
    /// Puts known values in for letters that only one of the two has, so "F = m a" can lead to "F = 5 (9.81)".
    /// False when a letter is missing with nothing known about it. Not sure when a letter had two values.
    /// </summary>
    private bool Bridge(ref Fact a, ref Fact b, out bool sure)
    {
        sure = true;
        for (int round = 0; round < 4; round++)
        {
            var missing = a.Names.Except(b.Names).Concat(b.Names.Except(a.Names)).ToList();
            if (HasOpenIntegral(a.Left.Node)) missing.RemoveAll(c => symbols.Key(c) is "C" or "c");
            if (missing.Count == 0) return true;
            var by = new Dictionary<char, Node>();
            foreach (char c in missing)
            {
                // "3x - 3x + 2" and "2": the letter may simply have cancelled.
                if (!_known.TryGetValue(c, out var values)) continue;
                by[c] = values[^1];
                if (values.Count > 1) sure = false;
            }
            if (by.Count == 0) return Cancelled(a, b, missing, ref sure);
            a = Put(a, by);
            b = Put(b, by);
        }
        return false;
    }

    /// <summary>A letter that makes no difference to an expression can go: x - x + 2 is 2.</summary>
    private bool Cancelled(Fact a, Fact b, List<char> missing, ref bool sure)
    {
        if (a.Right is not null || missing.Any(b.Names.Contains)) return false;
        var some = Put(a, missing.ToDictionary(c => c, _ => (Node)new Calculator.Num(0.77)));
        if (SameExpression(a.Left, some.Left) != Match.Yes) sure = false; // it does depend on the letter
        return true;
    }

    private Fact Put(Fact f, Dictionary<char, Node> by) =>
        ToFact(f.Left with { Node = StepMath.Replace(f.Left.Node, by) }, f.Right is null ? null : f.Right with { Node = StepMath.Replace(f.Right.Node, by) });

    // ------------------------------------------------------------------ calculus between lines

    private static bool HasOpenIntegral(Node n) => StepMath.All(n).Any(x => x is IntegralNode { Low: null });

    /// <summary>"y = x^2" to "y' = 2x", and "y' = 2x" to "y = x^2 + C". Null when the lines aren't that.</summary>
    private Match? ByCalculus(Fact above, Fact f)
    {
        if (f.Defines is { } d && derivatives.TryGetValue(d, out var of) && above.Defines == of.Of && Variable(of.By, above.Right!.Node) is { } x)
            return SameExpression(new Side(new DerivNode(above.Right.Node, x)), f.Right!);
        if (above.Defines is { } e && derivatives.TryGetValue(e, out var up) && f.Defines == up.Of && Variable(up.By, f.Right!.Node) is { } t)
            return SameExpression(new Side(new DerivNode(f.Right.Node, t)), above.Right!);
        return null;
    }

    private char? Variable(char? named, Node body)
    {
        if (named is not null) return named;
        var names = StepMath.Names(body).Where(c => symbols.Fixed(c) is null).Distinct().ToList();
        return names.Count == 1 ? names[0] : names.Where(c => symbols.Key(c) is "x" or "t").Cast<char?>().FirstOrDefault();
    }

    /// <summary>True when shifting an open integral by a constant only shifts the whole by a constant.</summary>
    private static bool ShiftsOnly(Node n) => n switch
    {
        IntegralNode { Low: null } i => !HasOpenIntegral(i.Body),
        Calculator.Unary u => ShiftsOnly(u.Arg),
        Calculator.Binary { Op: '+' or '-' } b => ShiftsOnly(b.Left) && ShiftsOnly(b.Right),
        Calculator.Binary { Op: '*' } b => !HasOpenIntegral(b.Left) && ShiftsOnly(b.Right) && Still(b.Left, b.Right) || !HasOpenIntegral(b.Right) && ShiftsOnly(b.Left) && Still(b.Right, b.Left),
        Calculator.Binary { Op: '/' } b => !HasOpenIntegral(b.Right) && ShiftsOnly(b.Left) && Still(b.Right, b.Left),
        _ => !HasOpenIntegral(n),
    };

    private static bool Still(Node factor, Node whole) =>
        !StepMath.All(whole).OfType<IntegralNode>().Where(i => i.Low is null).Any(i => StepMath.Names(factor).Contains(i.Var));

    // ------------------------------------------------------------------ trying numbers

    /// <summary>Values between about 0.3 and 3 of both signs, then positive ones, then small positive ones.</summary>
    private static double Sample(Random random, int region)
    {
        double v = region == 2 ? 0.05 + 0.65 * random.NextDouble() : 0.3 + 2.7 * random.NextDouble();
        return region == 0 && random.Next(2) == 0 ? -v : v;
    }

    private static bool HasDecimals(params Node?[] nodes) =>
        nodes.Any(n => n is not null && StepMath.All(n).Any(x => x is Calculator.Num k && !StepMath.IsWhole(k.Value)));

    private Match SameExpression(Side a, Side b)
    {
        bool open = HasOpenIntegral(a.Node) || HasOpenIntegral(b.Node);
        if (open && !(ShiftsOnly(a.Node) && ShiftsOnly(b.Node))) return Match.Unsure;
        var names = StepMath.Names(a.Node).Concat(StepMath.Names(b.Node)).Where(c => symbols.Fixed(c) is null).Distinct().Order().ToList();
        if (names.Count == 0 && !open) return SameNumber(a, b);

        double tolerance = HasDecimals(a.Node, b.Node) ? 0.005 : StepMath.All(a.Node).Concat(StepMath.All(b.Node)).Any(n => n is DerivNode or IntegralNode) ? 1e-4 : 1e-7;
        var result = Match.Unsure;
        for (int region = 0; region < 3; region++)
        {
            var random = new Random(7 + region);
            int same = 0, different = 0;
            for (int t = 0; t < Tries * 3 && same + different < Tries; t++)
            {
                foreach (char c in names) _math.Values[c] = Sample(random, region);
                try
                {
                    bool? ok = open ? SameShape(a.Node, b.Node, tolerance) : Near(a.Node, b.Node, tolerance);
                    if (ok == true) same++;
                    else if (ok == false) different++;
                }
                catch (UnitClashException) { return Match.BadUnits; }
            }
            if (same + different < Enough) continue;
            if (different == 0) return Match.Yes;
            result = Match.No;
        }
        return result;
    }

    private bool? Near(Node a, Node b, double tolerance)
    {
        double x = _math.Eval(a).Value, y = _math.Eval(b).Value;
        if (!double.IsFinite(x) || !double.IsFinite(y)) return null;
        double off = Math.Abs(x - y);
        // The size of the parts matters, not the total: 1e8 - 1e8 is never exactly 0.
        double size = Math.Max(Size(a), Size(b));
        return off <= tolerance * Math.Max(Math.Abs(x), Math.Abs(y)) + 1e-9 * size || tolerance >= 0.005 && off <= _math.Slack(a) + _math.Slack(b);
    }

    private double Size(Node n) => n is Calculator.Binary { Op: '+' or '-' } b ? Size(b.Left) + Size(b.Right)
        : n is Calculator.Unary u ? Size(u.Arg) : _math.Eval(n).Value is var v && double.IsFinite(v) ? Math.Abs(v) : 0;

    /// <summary>Antiderivatives agree when they differ by a constant, so only their change over a short way counts.</summary>
    private bool? SameShape(Node a, Node b, double tolerance)
    {
        char v = StepMath.All(a).Concat(StepMath.All(b)).OfType<IntegralNode>().First(i => i.Low is null).Var;
        double x = _math.Values[v];
        _math.Starts[v] = x;
        double a0 = _math.Eval(a).Value, b0 = _math.Eval(b).Value;
        _math.Values[v] = x * 1.1;
        double da = _math.Eval(a).Value - a0, db = _math.Eval(b).Value - b0;
        if (!double.IsFinite(da) || !double.IsFinite(db)) return null;
        return Math.Abs(da - db) <= tolerance * Math.Max(Math.Abs(da), Math.Abs(db)) + 1e-9 * (Math.Abs(a0) + Math.Abs(b0));
    }

    /// <summary>Two numbers, with or without units.</summary>
    private Match SameNumber(Side a, Side b)
    {
        StepValue x, y;
        try { (x, y) = (_math.Eval(a.Node), _math.Eval(b.Node)); }
        catch (UnitClashException) { return Match.BadUnits; }
        if (!double.IsFinite(x.Value) || !double.IsFinite(y.Value)) return Match.Unsure;
        if (x.Dim is { } p && y.Dim is { } q && p != q)
        {
            if (!p.IsNone && !q.IsNone) return Match.BadUnits;
            // Units left out on one side: "5 (9.81) = 49.05 N" is fine, and so is "10 (3) = 30 kN".
            var (bare, side, full) = p.IsNone ? (x.Value, b, y.Value) : (y.Value, a, x.Value);
            if (Close(bare, full, side) || side.Written is { } w && Close(bare, w, side)) return Match.Yes;
            double shift = Math.Log10(Math.Abs(bare / (side.Written ?? full)));
            return side.Written is null || Math.Abs(shift - Math.Round(shift)) < 0.003 ? Match.Unsure : Match.No;
        }
        double slack = _math.Slack(a.Node) + _math.Slack(b.Node);
        if (Math.Abs(x.Value - y.Value) <= slack) return Match.Yes;
        bool whole = !HasDecimals(a.Node, b.Node) && a.Written is null && b.Written is not null && (x.Dim ?? Dim.None).IsNone;
        if (whole && StepMath.IsWhole(x.Value) && StepMath.IsWhole(y.Value) && y.Value % 10 != 0)
            return Math.Abs(x.Value - y.Value) < 1e-6 ? Match.Yes : Match.No;
        return Close(x.Value, y.Value, b) ? Match.Yes : RoundedHard(x.Value, y.Value, b) ? Match.Unsure : Match.No;
    }

    private static bool Close(double exact, double written, Side side)
    {
        double relative = 0.005;
        if (side is { Written: { } w, Decimals: > 0 } && w != 0) relative = Math.Max(relative, 0.5 * Math.Pow(10, -side.Decimals) / Math.Abs(w) * 1.0001);
        return Math.Abs(exact - written) <= relative * Math.Max(Math.Abs(exact), Math.Abs(written)) + 1e-12;
    }

    /// <summary>17.3 written as 17: more rounding than most people do, but not a slip.</summary>
    private static bool RoundedHard(double exact, double written, Side side) =>
        side is { Written: { } w, Decimals: 0 } && w != 0 && !StepMath.IsWhole(exact / written * w) && Math.Abs(exact / written * w - w) <= 0.5;

    // ------------------------------------------------------------------ equations

    /// <summary>Do the solutions of the new equation fit the old one, or the other way round?</summary>
    private Match SameSolutions(Fact above, Fact f)
    {
        char pivot = f.Defines ?? above.Defines ?? f.Names.Order().First();
        var others = f.Names.Where(c => c != pivot).Order().ToList();
        double tolerance = HasDecimals(above.Left.Node, above.Right!.Node, f.Left.Node, f.Right!.Node) || f.Right.Written is not null && f.Defines is not null ? 0.005 : 1e-6;
        if (f.Right is { Written: { } w, Decimals: > 0 } && w != 0) tolerance = Math.Max(tolerance, 0.5 * Math.Pow(10, -f.Right.Decimals) / Math.Abs(w) * 1.0001);
        bool periodic = StepMath.All(above.Left.Node).Concat(StepMath.All(above.Right.Node)).Any(n => n is Calculator.Call { Fn: not ("sqrt" or "abs") });

        var result = Match.Unsure;
        for (int region = 0; region < (others.Count == 0 ? 1 : 3); region++)
        {
            var random = new Random(7 + region);
            int yes = 0, back = 0, no = 0, extra = 0, used = 0, tries = others.Count == 0 ? 1 : Tries;
            for (int t = 0; t < tries * 2 && used < tries; t++)
            {
                foreach (char c in others) _math.Values[c] = Sample(random, region);
                try
                {
                    if (UnitsClash(above, f, pivot)) return Match.BadUnits;
                    if (Identity(above, pivot) || Identity(f, pivot)) return Match.Unsure;
                    var now = Roots(f, pivot);
                    if (now.Count == 0)
                    {
                        // No solution at all, such as sin x = 2, while the line above has one.
                        if (Roots(above, pivot) is { Count: > 0 } had && !had.Any(x => Fits(f, pivot, x, tolerance))) { used++; no++; }
                        continue;
                    }
                    used++;
                    if (now.All(x => Fits(above, pivot, x, tolerance)))
                    {
                        yes++;
                        if (!periodic && Roots(above, pivot).Any(x => !now.Any(n => Math.Abs(n - x) <= 0.01 * Math.Abs(x) + 1e-6))) extra++;
                        continue;
                    }
                    var before = Roots(above, pivot);
                    if (before.Count > 0 && before.All(x => Fits(f, pivot, x, tolerance))) { back++; continue; }
                    if (before.Count == 0) { used--; continue; }
                    // Rounded much harder than usual, "x = 17" for 17.3: say nothing.
                    if (f.Right.Written is not null && before.Any(x => RoundedHard(x, now[0], f.Right))) return Match.Unsure;
                    no++;
                }
                catch (UnitClashException) { return Match.BadUnits; }
            }
            if (used < (others.Count == 0 ? 1 : Enough)) continue;
            if (no == 0) return back > 0 || extra > 0 ? Match.YesWithNote : Match.Yes;
            result = Match.No;
        }
        return result;
    }

    /// <summary>"F = 5 kN" can't be the answer to an equation that needs metres.</summary>
    private bool UnitsClash(Fact above, Fact f, char pivot)
    {
        _math.Values[pivot] = 1;
        foreach (var side in new[] { above.Left, above.Right!, f.Left, f.Right! }) _math.Eval(side.Node);
        if (Dims(above) || Dims(f)) return true;
        if (above.Defines != pivot || f.Defines != pivot) return false;
        return _math.Eval(above.Right!.Node).Dim is { IsNone: false } a && _math.Eval(f.Right!.Node).Dim is { IsNone: false } b && a != b;

        bool Dims(Fact e) => _math.Eval(e.Left.Node).Dim is { IsNone: false } l && _math.Eval(e.Right!.Node).Dim is { IsNone: false } r && l != r;
    }

    private double Gap(Fact e, char pivot, double x)
    {
        _math.Values[pivot] = x;
        return _math.Eval(e.Left.Node).Value - _math.Eval(e.Right!.Node).Value;
    }

    /// <summary>Always true, so it says nothing: "2x = 2x".</summary>
    private bool Identity(Fact e, char pivot)
    {
        foreach (double x in new[] { 0.7312, 1.9173, 2.5871 })
        {
            double gap = Gap(e, pivot, x);
            if (!double.IsFinite(gap) || Math.Abs(gap) > 1e-9 * Math.Max(1, Size(e.Left.Node) + Size(e.Right!.Node))) return false;
        }
        return true;
    }

    private bool Fits(Fact e, char pivot, double x, double tolerance)
    {
        double at = Gap(e, pivot, x);
        if (!double.IsFinite(at)) return false;
        double step = tolerance * Math.Abs(x) + 1e-9;
        double low = Gap(e, pivot, x - step), high = Gap(e, pivot, x + step);
        if (double.IsFinite(low) && double.IsFinite(high) && low * high <= 0 && Math.Abs(at) <= Math.Max(Math.Abs(low), Math.Abs(high)) * 1.0001) return true;
        double wide = Math.Max(Math.Abs(Finite(Gap(e, pivot, x * 0.9 - 0.01))), Math.Abs(Finite(Gap(e, pivot, x * 1.1 + 0.01))));
        if (Math.Abs(at) <= 1e-5 * wide) return true;
        _math.Values[pivot] = x;
        return tolerance >= 0.005 && Math.Abs(at) <= _math.Slack(e.Left.Node) + _math.Slack(e.Right!.Node);
    }

    private static double Finite(double v) => double.IsFinite(v) ? v : 0;

    /// <summary>Even steps from -20 to 20, and growing ones out to a billion for newtons and pascals.</summary>
    private static readonly double[] Grid = Enumerable.Range(-115, 231).Select(i => i * 0.1739)
        .Concat(Enumerable.Range(0, 160).SelectMany(i => new[] { 1e-6 * Math.Pow(10, i * 0.1), -1e-6 * Math.Pow(10, i * 0.1) }).Where(v => Math.Abs(v) is < 0.1739 or > 20 and < 1.1e9))
        .Order().ToArray();

    private List<double> Roots(Fact e, char pivot)
    {
        if (e.Defines == pivot) return _math.Eval(e.Right!.Node).Value is var v && double.IsFinite(v) ? [v] : [];
        var roots = new List<double>();
        void Add(double x) { if (!roots.Any(r => Math.Abs(r - x) <= 1e-6 * Math.Max(1e-3, Math.Abs(x)))) roots.Add(x); }
        var y = Grid.Select(x => Gap(e, pivot, x)).ToArray();
        for (int i = 0; i < Grid.Length; i++)
        {
            if (y[i] == 0) { Add(Grid[i]); continue; }
            if (i + 1 < Grid.Length && y[i] * y[i + 1] < 0)
            {
                double lo = Grid[i], hi = Grid[i + 1], ylo = y[i];
                for (int k = 0; k < 80; k++)
                {
                    double mid = (lo + hi) / 2, ym = Gap(e, pivot, mid);
                    if (!double.IsFinite(ym)) break;
                    if (ym * ylo > 0) (lo, ylo) = (mid, ym); else hi = mid;
                }
                // At a pole the value blows up instead of going to zero.
                if (Math.Abs(ylo) <= 1e-3 * Math.Max(Math.Abs(y[i]), Math.Abs(y[i + 1]))) Add((lo + hi) / 2);
            }
            else if (i > 0 && i + 1 < Grid.Length && double.IsFinite(y[i - 1] + y[i + 1]) && Math.Abs(y[i]) <= Math.Abs(y[i - 1]) && Math.Abs(y[i]) <= Math.Abs(y[i + 1]))
            {
                // It may only touch zero, like (x - 3)^2 = 0.
                double lo = Grid[i - 1], hi = Grid[i + 1];
                for (int k = 0; k < 100; k++)
                {
                    double a = lo + (hi - lo) / 3, b = hi - (hi - lo) / 3;
                    if (Math.Abs(Gap(e, pivot, a)) < Math.Abs(Gap(e, pivot, b))) hi = b; else lo = a;
                }
                double x = (lo + hi) / 2;
                if (Math.Abs(Gap(e, pivot, x)) <= 1e-10 * Math.Max(Math.Abs(y[i - 1]), Math.Abs(y[i + 1]))) Add(x);
            }
        }
        return roots;
    }
}
