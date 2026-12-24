using Squagle.Storage;
using Squagle.Study;
using Xunit;

namespace Squagle.Core.Tests;

public sealed class StudyRecordTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "squagle-study-" + Guid.NewGuid().ToString("N"));
    private string Notebooks => Path.Combine(_dir, "Notebooks");
    private string File1 => StudyRecord.PathFor(Notebooks);

    public StudyRecordTests() => Directory.CreateDirectory(Notebooks);
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static readonly DateTime Thursday = new(2026, 12, 24, 23, 59, 30);
    private static readonly DateOnly Day = DateOnly.FromDateTime(Thursday);

    private static StudyProblem Problem(string latex, DateTime? at = null, string page = "p1") =>
        new("Statics.sqn", page, "10,20,300,200", "Beams", at ?? Thursday, CheckedBy.App, latex);

    private static StudyMistake Mistake(long problem) => new(problem, "2x+3=11", "2x=14", StepReason.DroppedTerm, "1,2,3,4", Day.AddDays(1));

    [Fact]
    public void The_file_sits_beside_the_notebooks_folder()
    {
        Assert.Equal(Path.Combine(_dir, "study.db"), File1);
        Assert.Equal(File1, StudyRecord.PathFor(Notebooks + Path.DirectorySeparatorChar));
    }

    [Fact]
    public void Problems_come_back_as_they_went_in_after_reopening()
    {
        long id;
        using (var r = new StudyRecord(File1)) id = r.AddProblem(Problem("2x+3=11\nx=4"));
        using var again = new StudyRecord(File1);
        Assert.Equal(Problem("2x+3=11\nx=4") with { Id = id }, Assert.Single(again.ProblemsInWeek(Day)));
    }

    [Fact]
    public void The_same_first_line_on_a_page_counts_once()
    {
        using var r = new StudyRecord(File1);
        long a = r.AddProblem(Problem("2x + 3 = 11\nx=4", Thursday.AddDays(-7)));
        long b = r.AddProblem(Problem("\n2x+3=11\n2x=8\nx=4"));
        Assert.Equal(a, b);
        Assert.Empty(r.ProblemsInWeek(Day));
        Assert.Equal("\n2x+3=11\n2x=8\nx=4", Assert.Single(r.ProblemsInWeek(Day.AddDays(-7))).Latex);
        Assert.NotEqual(a, r.AddProblem(Problem("2x+3=11", page: "p2")));
    }

    [Fact]
    public void A_week_runs_from_monday_to_sunday()
    {
        using var r = new StudyRecord(File1);
        r.AddProblem(Problem("a", new(2026, 12, 20, 23, 59, 59)));
        r.AddProblem(Problem("b", new(2026, 12, 21, 0, 0, 0)));
        r.AddProblem(Problem("c", new(2026, 12, 27, 23, 59, 59)));
        r.AddProblem(Problem("d", new(2026, 12, 28, 0, 0, 0)));
        foreach (int d in new[] { 21, 24, 27 })
            Assert.Equal(["b", "c"], r.ProblemsInWeek(new(2026, 12, d)).Select(p => p.Latex));
    }

    [Fact]
    public void Mistakes_are_kept_once_change_state_and_go_with_their_problem()
    {
        using var r = new StudyRecord(File1);
        long p = r.AddProblem(Problem("2x+3=11"));
        long m = r.AddMistake(Mistake(p));
        Assert.Equal(Mistake(p) with { Id = m }, Assert.Single(r.MistakesInWeek(Day)));
        Assert.Empty(r.MistakesDue(Day));
        Assert.Single(r.MistakesDue(Day.AddDays(1)));
        r.SetMistake(m, MistakeState.Dismissed, Day);
        Assert.Equal(m, r.AddMistake(Mistake(p)));
        Assert.Empty(r.MistakesDue(Day.AddDays(9)));
        Assert.Equal(MistakeState.Dismissed, Assert.Single(r.MistakesInWeek(Day)).State);
        r.RemoveProblem(p);
        Assert.Empty(r.MistakesInWeek(Day));
        Assert.Empty(r.ProblemsInWeek(Day));
    }

    [Fact]
    public void Focus_time_can_be_added_removed_and_everything_erased()
    {
        using var r = new StudyRecord(File1);
        long a = r.AddFocus(new(Thursday, 25, "focus"));
        r.AddFocus(new(Thursday, 50, "focus"));
        r.RemoveFocus(a);
        Assert.Equal(50, Assert.Single(r.FocusInWeek(Day)).Minutes);
        long p = r.AddProblem(Problem("a very particular line"));
        r.RemoveMistake(r.AddMistake(Mistake(p)));
        Assert.Empty(r.MistakesInWeek(Day));
        r.EraseAll();
        Assert.Empty(r.ProblemsInWeek(Day));
        Assert.Empty(r.FocusInWeek(Day));
        Assert.DoesNotContain("a very particular line", System.Text.Encoding.UTF8.GetString(ReadShared(File1)));
    }

    private static byte[] ReadShared(string path)
    {
        using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var bytes = new byte[f.Length];
        f.ReadExactly(bytes);
        return bytes;
    }

    [Fact]
    public void A_damaged_file_is_kept_and_a_new_one_started()
    {
        File.WriteAllText(File1, new string('x', 5000));
        Assert.True(StudyRecord.Copy(File1, Path.Combine(_dir, "copy.db"))); // doesn't stop a backup
        using var r = new StudyRecord(File1);
        r.AddProblem(Problem("a"));
        Assert.StartsWith("xxx", File.ReadAllText(File1 + ".damaged"));
    }

    [Fact]
    public void Backups_and_restore_include_the_record()
    {
        var backups = new Backups(Path.Combine(_dir, "Backups"));
        File.WriteAllText(Path.Combine(Notebooks, "a.sqn"), "notebook");
        using (var r = new StudyRecord(File1))
        {
            r.AddProblem(Problem("first"));
            Assert.Equal(2, backups.Run([], Thursday, studyRecord: File1).Count); // while it is open
            Assert.Empty(backups.Run([], Thursday, studyRecord: File1));
        }
        string copy = backups.CopyBeforeUpdate(Notebooks, "1.0", Thursday)!;
        using (var r = new StudyRecord(File1)) r.AddProblem(Problem("second"));
        backups.ScheduleRestore(copy);
        backups.ApplyPendingRestore(Notebooks, Thursday);
        using (var r = new StudyRecord(File1)) Assert.Equal("first", Assert.Single(r.ProblemsInWeek(Day)).Latex);
        using var old = new StudyRecord(Directory.GetFiles(Path.Combine(_dir, "Backups", "Replaced"), "study.db", SearchOption.AllDirectories).Single());
        Assert.Equal(2, old.ProblemsInWeek(Day).Count);
    }

    [Fact]
    public void Backups_without_a_record_are_as_before() =>
        Assert.Empty(new Backups(Path.Combine(_dir, "Backups")).Run([], Thursday, studyRecord: File1));

    [Fact]
    public void The_table_counts_problems_since_a_moment_and_every_fixed_mistake()
    {
        Assert.Equal((0, 0, 0), StudyRecord.Since(File1, Thursday)); // no file, and none is made
        Assert.False(File.Exists(File1));
        using var r = new StudyRecord(File1);
        r.AddProblem(Problem("a=1", Thursday.AddHours(-3)));
        long p = r.AddProblem(Problem("b=1", Thursday.AddMinutes(-1)));
        r.AddProblem(Problem("c=1") with { CheckedBy = CheckedBy.Self });
        long m = r.AddMistake(Mistake(p));
        Assert.Equal((1, 1, 0), StudyRecord.Since(File1, Thursday.AddHours(-1)));
        r.SetMistake(m, MistakeState.Fixed, Day);
        Assert.Equal((1, 1, 1), StudyRecord.Since(File1, Thursday.AddHours(-1)));
    }
}
