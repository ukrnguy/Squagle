using Squagle.Diagnostics;
using Squagle.Recognition;

namespace Squagle.Study;

/// <summary>
/// What Squagle read in one written line. <see cref="Others"/> are close second readings; a line is only
/// <see cref="Sure"/> when none of them would mean something else.
/// </summary>
/// <param name="Raw">What the model read before remembered fixes, so a correction can be learned.</param>
public sealed record LineRead(string Latex, bool Sure, IReadOnlyList<string> Others, string Raw)
{
    /// <summary>How far ahead the first reading has to be. Raise it for more grey dots and fewer wrong marks.</summary>
    public const float SureGap = 0.4f;
    /// <summary>Readings this close to the first one are kept as possible.</summary>
    public const float CloseGap = 1.5f;

    public static readonly LineRead Unreadable = new("", false, [], "");

    public static LineRead Typed(string latex) => new(latex, true, [], latex);

    /// <summary>The student said what the line says.</summary>
    public LineRead Corrected(string latex) => new(latex.Trim(), true, [], Raw);

    public static LineRead From(IReadOnlyList<FormulaGuess> guesses, FormulaFixes? fixes = null)
    {
        var good = guesses.Where(g => LatexCheck.IsWellFormed(g.Latex)).OrderByDescending(g => g.Score).ToList();
        if (good.Count == 0) return Unreadable;
        string Fixed(string s) => fixes?.Apply(s) ?? s;
        string first = Fixed(good[0].Latex);
        var others = good.Skip(1).Select(g => (Latex: Fixed(g.Latex), Gap: good[0].Score - g.Score))
            .Where(g => g.Gap <= CloseGap && !MeansSame(first, g.Latex)).ToList();
        return new LineRead(first, others.All(o => o.Gap >= SureGap), others.Select(o => o.Latex).Distinct().ToList(), good[0].Latex);
    }

    /// <summary>The same formula, or one the checker finds equal both ways round.</summary>
    internal static bool MeansSame(string a, string b) => FormulaScore.Same(a, b) || Leads(a, b) && Leads(b, a);

    private static bool Leads(string a, string b) => StepChecker.Check([a, b])[1].Verdict == StepVerdict.Follows;
}
