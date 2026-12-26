using System.Globalization;
using Squagle.Ink;

namespace Squagle.Study;

/// <summary>The mark beside a line. A problem's first line has none: there is nothing above it to follow from.</summary>
public enum LineMark { None, Follows, LookAgain, CantTell }

public sealed record CheckedLine(WorkingLine Line, LineRead Read, LineMark Mark, StepReason? Reason = null, string? Note = null, string Before = "")
{
    /// <summary>The problem's first line can only be checked against itself: do its sides agree?</summary>
    public bool First { get; init; }

    /// <summary>One plain sentence for the person who tapped the mark.</summary>
    public string Why => Mark switch
    {
        LineMark.Follows when First => "Both sides agree. Squagle can't check your setup.",
        LineMark.LookAgain when First => Reason == StepReason.Units ? "The units on the two sides don't match." : "The two sides don't match.",
        LineMark.Follows => Note is null ? "Follows from the line above. Squagle can't check your setup." : $"Follows from the line above, but this step {Note}.",
        LineMark.LookAgain => Reason switch
        {
            StepReason.Sign => "A sign doesn't match the line above.",
            StepReason.Units => "The units don't match the line above.",
            StepReason.Arithmetic => "The numbers don't match the line above.",
            StepReason.DroppedTerm => "A term from the line above is missing.",
            _ => "This doesn't match the line above.",
        },
        LineMark.CantTell => Read.Sure ? "Can't tell if this follows from the line above." : "Couldn't read this line well enough to say.",
        _ => "",
    };
}

/// <summary>A problem and the marks beside its lines, once every line was read.</summary>
public sealed record CheckedProblem(WorkingProblem Problem, IReadOnlyList<CheckedLine> Lines)
{
    /// <summary>Every line after the first follows: the answer's box turns green.</summary>
    public bool Holds => Lines.Count > 1 && Lines.Count == Problem.Lines.Count && Lines.Skip(1).All(l => l.Mark == LineMark.Follows);
    public bool HasMarks => Lines.Any(l => l.Mark != LineMark.None);

    /// <summary>
    /// The marks that still stand after the page changed: those on lines that look the same, with everything above them
    /// the same too. Moved lines take their marks along.
    /// </summary>
    public CheckedProblem? StillTrueFor(WorkingProblem now)
    {
        int same = 0;
        while (same < now.Lines.Count && same < Lines.Count && now.Lines[same].Signature == Lines[same].Line.Signature) same++;
        return same < 2 ? null : new CheckedProblem(now, Lines.Take(same).Select((l, i) => l with { Line = now.Lines[i] }).ToList());
    }
}

/// <summary>Turns what was read into marks. When a reading is in doubt it says "can't tell", never "look again".</summary>
public static class WorkingCheck
{
    /// <param name="reads">What each line says, in order.</param>
    /// <param name="dismissed">Steps (line before, line after) the student said are fine.</param>
    public static CheckedProblem Check(WorkingProblem problem, IReadOnlyList<LineRead> reads, Func<string, string, bool>? dismissed = null)
    {
        var said = reads.Select(r => r.Sure ? r.Latex : "").ToList();
        var results = StepChecker.Check(said);
        var lines = new List<CheckedLine>();
        bool doubt = false;
        for (int i = 0; i < reads.Count; i++)
        {
            string before = i == 0 ? "" : reads[i - 1].Latex;
            var (mark, reason) = results[i].Verdict switch
            {
                StepVerdict.Follows => (LineMark.Follows, (StepReason?)null),
                StepVerdict.LookAgain when (i == 0 || reads[i - 1].Sure) && !MaybeMisread(said, reads, i) => (LineMark.LookAgain, results[i].Reason),
                _ => (LineMark.CantTell, null),
            };
            doubt |= i > 0 && mark == LineMark.CantTell && results[i].Verdict == StepVerdict.LookAgain;
            if (i == 0 && mark == LineMark.CantTell || mark == LineMark.LookAgain && dismissed?.Invoke(before, reads[i].Latex) == true) (mark, reason) = (LineMark.None, null);
            lines.Add(new CheckedLine(problem.Lines[i], reads[i], mark, reason, mark == LineMark.Follows ? results[i].Note : null, before) { First = i == 0 });
        }
        // Notes, headings and sketches: dots beside every line would only be noise.
        if (!doubt && lines.All(l => l.Mark is LineMark.None or LineMark.CantTell) && lines.All(l => l.Read.Sure || !l.Read.Latex.Contains('=')))
            lines = lines.Select(l => l with { Mark = LineMark.None }).ToList();
        return new CheckedProblem(problem, lines);
    }

    /// <summary>Would a close second reading of this line, or of the one above, make the step right?</summary>
    private static bool MaybeMisread(List<string> said, IReadOnlyList<LineRead> reads, int i)
    {
        foreach (int at in i == 0 ? [0] : new[] { i, i - 1 })
            foreach (var other in reads[at].Others)
            {
                var tried = said.ToList();
                tried[at] = other;
                if (StepChecker.Check(tried)[i].Verdict == StepVerdict.Follows) return true;
            }
        return false;
    }
}

/// <summary>When marks appear, chosen for each page.</summary>
public enum CheckWhen { Button, EachLine, AtEnd }

/// <summary>A step that was flagged on a page, and what became of it.</summary>
public sealed record FlaggedStep(float X, float Y, float W, float H, string Before, string After, StepReason Reason, string Signature)
{
    public MistakeState State { get; init; }
    public RectF Box() => new(X, Y, W, H);
}

/// <summary>What is remembered about checking one page. Kept in the notebook beside the page, not in it.</summary>
public sealed class PageChecks
{
    public CheckWhen When { get; set; }
    public List<FlaggedStep> Steps { get; set; } = [];

    public bool IsDismissed(string before, string after) => Steps.Any(s => s.State == MistakeState.Dismissed && s.Before == before && s.After == after);

    /// <summary>
    /// Takes in a newly checked problem: new flags are added, and a flagged line whose ink changed and that follows now
    /// was fixed. Returns true when something changed.
    /// </summary>
    public bool Take(CheckedProblem problem)
    {
        bool changed = false;
        foreach (var l in problem.Lines.Where(l => l.Mark == LineMark.LookAgain))
        {
            var b = l.Line.Box;
            int at = Steps.FindIndex(s => s.Before == l.Before && s.After == l.Read.Latex);
            var step = new FlaggedStep(b.X, b.Y, b.Width, b.Height, l.Before, l.Read.Latex, l.Reason ?? StepReason.Step, l.Line.Signature);
            if (at < 0) Steps.Add(step);
            else if (Steps[at] == step) continue;
            else Steps[at] = step;
            changed = true;
        }
        for (int i = 0; i < Steps.Count; i++)
        {
            var step = Steps[i];
            if (step.State != MistakeState.Open) continue;
            var now = problem.Lines.FirstOrDefault(l => SamePlace(step.Box(), l.Line.Box));
            if (now is not { Mark: LineMark.Follows } || now.Line.Signature == step.Signature) continue;
            Steps[i] = step with { State = MistakeState.Fixed };
            changed = true;
        }
        return changed;
    }

    /// <summary>"Not a mistake".</summary>
    public void Dismiss(CheckedLine line)
    {
        for (int i = 0; i < Steps.Count; i++)
            if (Steps[i].Before == line.Before && Steps[i].After == line.Read.Latex) Steps[i] = Steps[i] with { State = MistakeState.Dismissed };
    }

    /// <summary>The line was misread, so the flag never was one.</summary>
    public void Forget(CheckedLine line) => Steps.RemoveAll(s => s.Before == line.Before && s.After == line.Read.Latex || s.Before == line.Read.Latex);

    private static bool SamePlace(RectF a, RectF b)
    {
        float down = MathF.Min(a.Bottom, b.Bottom) - MathF.Max(a.Y, b.Y);
        return down > 0.5f * MathF.Min(a.Height, b.Height) && a.X < b.Right && b.X < a.Right;
    }

    /// <summary>Writes a finished problem and its slips to the study record. The same problem again counts once.</summary>
    public void Record(StudyRecord record, CheckedProblem p, string notebook, string page, string topic, DateTime now)
    {
        var area = p.Problem.Area;
        long id = record.AddProblem(new StudyProblem(notebook, page, Text(area), topic, now, CheckedBy.App, string.Join('\n', p.Lines.Select(l => l.Read.Latex))));
        var due = DateOnly.FromDateTime(now).AddDays(1);
        foreach (var s in Steps.Where(s => s.Box().Intersects(area)))
        {
            long mistake = record.AddMistake(new StudyMistake(id, s.Before, s.After, s.Reason, Text(s.Box()), due) { State = s.State });
            // Adding it again keeps the old state; only then does this change anything.
            record.MoveMistake(mistake, s.State, due);
        }
    }

    private static string Text(RectF b) => string.Create(CultureInfo.InvariantCulture, $"{b.X:0},{b.Y:0},{b.Width:0},{b.Height:0}");
}
