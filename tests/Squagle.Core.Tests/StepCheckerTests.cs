using System.Text.Json;
using Squagle.Study;
using Xunit;
using Xunit.Abstractions;

namespace Squagle.Core.Tests;

public class StepCheckerTests(ITestOutputHelper output)
{
    private sealed record Pair(string Topic, string[]? Given, string Above, string Line, string Expect);

    private static StepResult Second(string above, string line, params string[] given) => StepChecker.Check([above, line], given)[1];

    [Theory]
    [InlineData("step-pairs.json")]
    [InlineData("step-pairs-2.json")]
    public void RightLinesAreNeverFlaggedAndSlipsAreCaught(string file)
    {
        var pairs = JsonSerializer.Deserialize<Pair[]>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Study", file)),
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        int right = 0, seen = 0, flagged = 0, wrong = 0, caught = 0, quiet = 0, talked = 0;
        foreach (var p in pairs)
        {
            var r = Second(p.Above, p.Line, p.Given ?? []);
            bool miss = false;
            switch (p.Expect)
            {
                case "follows":
                    right++;
                    if (r.Verdict == StepVerdict.LookAgain) flagged++;
                    if (r.Verdict == StepVerdict.Follows) seen++; else miss = true;
                    break;
                case "look again":
                    wrong++;
                    if (r.Verdict == StepVerdict.LookAgain) caught++; else miss = true;
                    break;
                default:
                    quiet++;
                    if (r.Verdict != StepVerdict.CantTell) { talked++; miss = true; }
                    break;
            }
            if (miss) output.WriteLine($"{p.Expect}, got {r.Verdict} {r.Reason}: {string.Join("; ", p.Given ?? [])} | {p.Above} | {p.Line}");
        }
        output.WriteLine($"right {seen}/{right}, flagged {flagged}; slips caught {caught}/{wrong}; can't tell {quiet - talked}/{quiet}");
        Assert.Equal(0, flagged);
        Assert.Equal(0, talked);
        Assert.True(caught >= 0.9 * wrong, $"{caught} of {wrong} slips caught");
        Assert.True(seen >= 0.9 * right, $"{seen} of {right} right lines recognised");
    }

    private sealed record Solution(string Name, string[]? Given, string[] Lines);

    /// <summary>Whole correct solutions, the way they are written on paper.</summary>
    [Fact]
    public void WholeCorrectSolutionsAreNeverFlagged()
    {
        var all = JsonSerializer.Deserialize<Solution[]>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Study", "solutions.json")),
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        int flagged = 0, follows = 0, lines = 0;
        foreach (var s in all)
        {
            var r = StepChecker.Check(s.Lines, s.Given);
            for (int i = 0; i < r.Count; i++)
            {
                lines++;
                if (r[i].Verdict == StepVerdict.Follows) follows++;
                if (r[i].Verdict == StepVerdict.LookAgain) flagged++;
                output.WriteLine($"CASE {s.Name} {i}: {r[i].Verdict} {r[i].Reason} {r[i].Note} | {s.Lines[i]}");
            }
        }
        output.WriteLine($"CASE total: {follows} of {lines} follow, {flagged} flagged");
        Assert.Equal(0, flagged);
        Assert.True(follows >= 0.5 * lines, $"{follows} of {lines}");
    }

    [Theory]
    [InlineData("2x+3=11", "2x=14", StepReason.Sign)]
    [InlineData("N-mg+F=0", "N=mg+F", StepReason.Sign)]
    [InlineData("4B-10(1)-5(3)=0", "4B=10", StepReason.DroppedTerm)]
    [InlineData("y=x^2+3x+2", "y=x^2+3x", StepReason.DroppedTerm)]
    [InlineData("2x=8", "x=3", StepReason.Arithmetic)]
    [InlineData("R=6(14)", "R=74", StepReason.Arithmetic)]
    [InlineData("M=(3 kN)(2.5 m)", "M=7.5 kN", StepReason.Units)]
    [InlineData("V=IR", "I=VR", StepReason.Step)]
    public void SaysWhatKindOfSlipItLooksLike(string above, string line, StepReason reason)
    {
        var r = Second(above, line);
        Assert.Equal((StepVerdict.LookAgain, reason), (r.Verdict, r.Reason));
    }

    [Theory]
    [InlineData("x^{2}=16", "x=4")]
    [InlineData("x=5", "x^{2}=25")]
    [InlineData("x(x-3)=2x", "x-3=2")]
    [InlineData("\\sqrt{x+2}=x", "x+2=x^{2}")]
    public void NotesThatASolutionMayBeAddedOrLost(string above, string line)
    {
        var r = Second(above, line);
        Assert.Equal((StepVerdict.Follows, StepResult.SolutionNote), (r.Verdict, r.Note));
    }

    [Fact]
    public void AfterASlipTheLinesBuiltOnItAreNotMarkedAgain()
    {
        var r = StepChecker.Check(["3(x+2)=15", "3x+2=15", "3x=13", "x=4.33"]);
        Assert.Equal([StepVerdict.CantTell, StepVerdict.LookAgain, StepVerdict.Follows, StepVerdict.Follows], r.Select(x => x.Verdict));
    }

    [Fact]
    public void GivesTheSameAnswerEveryTimeAndTakesNonsense()
    {
        string[] lines = ["3(x+2)=15", "x=", "", "{{", "\\frac{1}", "=", "= =", "x==3", "1/0=2", "\\int", "f(x)", "3x=9", "((((((x", "x^{x^{x^{99}}}=1"];
        var a = StepChecker.Check(lines);
        Assert.Equal(a, StepChecker.Check(lines));
        Assert.Equal(StepVerdict.Follows, a[11].Verdict);
        Assert.Empty(StepChecker.Check([]));
    }
}
