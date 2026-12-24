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

    /// <summary>
    /// For a table's shared goal: problems the app checked and problems marked by hand since a moment, and how many
    /// mistakes are fixed in all (the caller remembers how many were fixed before). Never makes or changes the file.
    /// </summary>
    public static (int Checked, int ByHand, int Fixed) Since(string path, DateTime since)
    {
        if (!File.Exists(path)) return default;
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false, DefaultTimeout = 1 }.ToString());
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.Parameters.AddWithValue("$t", Text(since));
        int Count(string sql)
        {
            cmd.CommandText = "SELECT COUNT(*) FROM " + sql;
            return Convert.ToInt32(cmd.ExecuteScalar());
        }
        return (Count("problems WHERE finished >= $t AND checked_by = 'app'"), Count("problems WHERE finished >= $t AND checked_by = 'self'"), Count("mistakes WHERE state = 'fixed'"));
    }
}
