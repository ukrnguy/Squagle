using Squagle.Calc;
using Node = Squagle.Calc.Calculator.Node;

namespace Squagle.Study;

public enum StepVerdict { Follows, LookAgain, CantTell }

/// <summary>What a line that doesn't follow looks like. <see cref="Step"/> means "this step".</summary>
public enum StepReason { Sign, Units, Arithmetic, DroppedTerm, Step }

/// <summary>What the checker says about one line. A reason only comes with <see cref="StepVerdict.LookAgain"/>.</summary>
public sealed record StepResult(StepVerdict Verdict, StepReason? Reason = null, string? Note = null)
{
    public const string SolutionNote = "may add or lose a solution";
}

/// <summary>
/// Says which lines of working follow from a line above (build 7). It tries numbers in place of the letters, always
/// the same ones, so the answer never changes between runs. It is made to stay quiet: a line is only marked "worth
/// another look" when every sensible reading of it fails.
/// </summary>
public static class StepChecker
{
    public static string Words(StepReason reason) => reason switch
    {
        StepReason.Sign => "sign", StepReason.Units => "units", StepReason.Arithmetic => "arithmetic",
        StepReason.DroppedTerm => "dropped term", _ => "this step",
    };

    /// <param name="lines">Lines of working from top to bottom, as LaTeX or typed.</param>
    /// <param name="given">What the problem states, such as "m = 5 kg". These lines aren't checked.</param>
    public static IReadOnlyList<StepResult> Check(IReadOnlyList<string> lines, IReadOnlyList<string>? given = null)
    {
        given ??= [];
        var readings = new List<StepResult[]>();
        var first = new Reading(lines, given, null, looseSlash: false);
        // A letter after a number is a unit, unless the same letter is also used on its own as a name.
        var letters = first.Reader.AmbiguousUnits.Where(first.Symbols.Knows).ToHashSet();
        foreach (bool names in letters.Count > 0 ? new[] { false, true } : [false])
            foreach (bool loose in first.Reader.AmbiguousSlash ? new[] { false, true } : [false])
            {
                var r = names || loose ? new Reading(lines, given, names ? letters : null, loose) : first;
                readings.Add(r.Check(degrees: false));
                if (r.HasTrig) readings.Add(r.Check(degrees: true)); // sin 30 is nearly always 30 degrees
            }
        return Enumerable.Range(0, lines.Count).Select(i =>
        {
            var all = readings.Select(r => r[i]).ToList();
            return all.FirstOrDefault(r => r.Verdict == StepVerdict.Follows)
                ?? (all.All(r => r.Verdict == StepVerdict.LookAgain) ? all[0] : new StepResult(StepVerdict.CantTell));
        }).ToList();
    }

    /// <summary>All the lines read in one way.</summary>
    private sealed class Reading
    {
        public StepSymbols Symbols { get; } = new();
        public StepReader Reader { get; }
        public bool HasTrig { get; }
        private readonly List<StepLine?> _given, _lines;

        public Reading(IReadOnlyList<string> lines, IReadOnlyList<string> given, IReadOnlySet<string>? letterNames, bool looseSlash)
        {
            Reader = new StepReader(Symbols, letterNames, looseSlash);
            _given = given.Select(Reader.Read).ToList();
            _lines = lines.Select(Reader.Read).ToList();
            var sides = _given.Concat(_lines).OfType<StepLine>().SelectMany(l => l.Alternatives).ToList();
            HasTrig = sides.SelectMany(a => a).SelectMany(s => StepMath.All(s.Node)).OfType<Calculator.Call>()
                .Any(c => c.Fn.Contains("sin") || c.Fn.Contains("cos") || c.Fn.Contains("tan"));
            // "e = 0.5" makes e a name, not 2.718; the lines that use it are left alone.
            if (sides.Any(a => a.Length > 1 && a.Any(s => s.Node is Calculator.Name n && Symbols.Key(n.Id[0]) == "e")))
                for (int i = 0; i < _lines.Count; i++)
                    if (_lines[i] is { } l && l.Alternatives.SelectMany(a => a).SelectMany(s => StepMath.Names(s.Node)).Any(c => Symbols.Key(c) == "e")) _lines[i] = null;
        }

        public StepResult[] Check(bool degrees)
        {
            var judge = new StepJudge(Symbols, Reader.Derivatives, degrees);
            foreach (var g in _given) judge.Learn(g);
            return _lines.Select(judge.Next).ToArray();
        }
    }
}
