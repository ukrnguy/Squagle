using Microsoft.Data.Sqlite;

namespace Squagle.Study;

public sealed partial class StudyRecord
{
    /// <summary>A step on a page that needed another look, for the Claude connector.</summary>
    public sealed record PageMistake(string LineBefore, string LineAfter, StepReason Reason, MistakeState State);

    /// <summary>What was finished and what needed another look on one page. Never makes or changes the file.</summary>
    public static (int Problems, List<PageMistake> Mistakes) ReadPage(string path, string page)
    {
        var mistakes = new List<PageMistake>();
        if (!File.Exists(path)) return (0, mistakes);
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false, DefaultTimeout = 5 }.ToString());
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.Parameters.AddWithValue("$p", page);
        cmd.CommandText = "SELECT COUNT(*) FROM problems WHERE page = $p";
        int problems = Convert.ToInt32(cmd.ExecuteScalar());
        cmd.CommandText = """
            SELECT m.line_before, m.line_after, m.reason, m.state FROM mistakes m JOIN problems p ON p.id = m.problem
            WHERE p.page = $p AND m.state <> 'dismissed' ORDER BY m.id
            """;
        using var r = cmd.ExecuteReader();
        while (r.Read())
            if (Enum.TryParse<StepReason>(r.GetString(2), true, out var reason) && Enum.TryParse<MistakeState>(r.GetString(3), true, out var state))
                mistakes.Add(new PageMistake(r.GetString(0), r.GetString(1), reason, state));
        return (problems, mistakes);
    }

    /// <summary>A flagged step in any notebook, for the Claude connector. Day is when it was flagged, or fixed if it is fixed.</summary>
    public sealed record FlaggedLine(string Notebook, string Page, string Topic, string LineBefore, string LineAfter, StepReason Reason, MistakeState State, DateOnly Day);

    /// <summary>Every step that needed another look, newest first, without those the student called fine. Never makes or changes the file.</summary>
    public static List<FlaggedLine> ReadFlagged(string path)
    {
        var lines = new List<FlaggedLine>();
        if (!File.Exists(path)) return lines;
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false, DefaultTimeout = 5 }.ToString());
        db.Open();
        using var cmd = db.CreateCommand();
        // PageChecks.Record sets due to the day after a step was flagged or fixed. The problem's own date is when it was
        // first finished, which can be weeks before a slip in it.
        cmd.CommandText = """
            SELECT p.notebook, p.page, p.topic, m.line_before, m.line_after, m.reason, m.state, date(m.due, '-1 day')
            FROM mistakes m JOIN problems p ON p.id = m.problem WHERE m.state <> 'dismissed' ORDER BY m.due DESC, m.id DESC
            """;
        using var r = cmd.ExecuteReader();
        while (r.Read())
            if (Enum.TryParse<StepReason>(r.GetString(5), true, out var reason) && Enum.TryParse<MistakeState>(r.GetString(6), true, out var state)
                && !r.IsDBNull(7) && DateOnly.TryParseExact(r.GetString(7), "yyyy-MM-dd", out var day))
                lines.Add(new FlaggedLine(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), reason, state, day));
        return lines;
    }
}
