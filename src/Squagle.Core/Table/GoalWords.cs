namespace Squagle.Table;

/// <summary>The shared goal in words, the same in the panel, the notice and on the card.</summary>
public static class GoalWords
{
    private static readonly string[] Few = ["none", "one", "two", "three", "four", "five"];

    public static string Problems(int n) => n == 1 ? "1 problem" : $"{n} problems";

    public static string Title(GoalInfo g) => Problems(g.Target) + (g.Each ? " each" : " between us");

    public static string Met(GoalInfo g, int people) =>
        people < 2 ? $"{Problems(g.Target)}, finished."
        : $"{Problems(g.Target)}{(g.Each ? " each, finished by" : ", finished between")} {(people < Few.Length ? Few[people] : people)} of us.";

    /// <summary>What got done, and a goal the table would have met. Nothing about falling short.</summary>
    public static string Missed(GoalProgress p) => $"{p.Done} of {p.Target} done. Try {p.NextTime} next time?";

    public static string Added(GoalProgress p) => $"{p.Added} of {p.People} {(p.People == 1 ? "person" : "people")} added something.";
}
