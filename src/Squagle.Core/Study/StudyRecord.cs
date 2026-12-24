using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Squagle.Study;

public enum CheckedBy { App, Self }

public enum MistakeState { Open, Fixed, Dismissed }

/// <summary>One finished problem. Finished is the student's own clock; Box is where it sits on the page.</summary>
public sealed record StudyProblem(string Notebook, string Page, string Box, string Topic, DateTime Finished, CheckedBy CheckedBy, string Latex)
{
    public long Id { get; init; }
}

/// <summary>A step that needed another look. Due is the day it comes back in a quiz.</summary>
public sealed record StudyMistake(long Problem, string LineBefore, string LineAfter, StepReason Reason, string Box, DateOnly Due)
{
    public long Id { get; init; }
    public MistakeState State { get; init; }
}

public sealed record FocusSession(DateTime Start, int Minutes, string Kind)
{
    public long Id { get; init; }
}

/// <summary>
/// What was finished, what needed another look and how long was spent (build 7). It stays on this computer, in
/// study.db beside the notebooks folder, and goes into the backups. Everything in it can be removed.
/// </summary>
public sealed partial class StudyRecord : IDisposable
{
    public const string FileName = "study.db";

    private readonly SqliteConnection _db;
    private readonly object _lock = new();

    /// <summary>study.db next to the folder the notebooks are in, so no notebook list ever shows it.</summary>
    public static string PathFor(string notebookFolder) =>
        Path.Combine(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(notebookFolder))) ?? notebookFolder, FileName);

    /// <summary>Opens the record, or starts one. A file that can't be read is kept under another name, never deleted.</summary>
    public StudyRecord(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        try { _db = Open(path); }
        catch (SqliteException ex) when (ex.SqliteErrorCode is 11 or 26) // damaged, or not a database
        {
            string kept = path + ".damaged";
            for (int i = 2; File.Exists(kept); i++) kept = $"{path}.damaged {i}";
            File.Move(path, kept);
            _db = Open(path);
        }
    }

    private static SqliteConnection Open(string path)
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        try
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master"; // a damaged file shows itself on the first read
            cmd.ExecuteScalar();
            cmd.CommandText = """
                PRAGMA foreign_keys = ON;
                PRAGMA secure_delete = ON;
                CREATE TABLE IF NOT EXISTS problems(id INTEGER PRIMARY KEY, notebook TEXT NOT NULL, page TEXT NOT NULL, box TEXT NOT NULL,
                    topic TEXT NOT NULL, finished TEXT NOT NULL, checked_by TEXT NOT NULL, latex TEXT NOT NULL, first_line TEXT NOT NULL,
                    UNIQUE(notebook, page, first_line));
                CREATE INDEX IF NOT EXISTS problems_finished ON problems(finished);
                CREATE TABLE IF NOT EXISTS mistakes(id INTEGER PRIMARY KEY, problem INTEGER NOT NULL REFERENCES problems(id) ON DELETE CASCADE,
                    line_before TEXT NOT NULL, line_after TEXT NOT NULL, reason TEXT NOT NULL, state TEXT NOT NULL, box TEXT NOT NULL, due TEXT NOT NULL,
                    UNIQUE(problem, line_before, line_after));
                CREATE TABLE IF NOT EXISTS focus(id INTEGER PRIMARY KEY, start TEXT NOT NULL, minutes INTEGER NOT NULL, kind TEXT NOT NULL);
                """;
            cmd.ExecuteNonQuery();
            return db;
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    // ------------------------------------------------------------------ problems

    /// <summary>
    /// Adds a finished problem and returns its id. Doing the same problem again (same first line, same page) updates
    /// it and keeps the day it was first finished, so it counts once.
    /// </summary>
    public long AddProblem(StudyProblem p) => Number("""
        INSERT INTO problems(notebook, page, box, topic, finished, checked_by, latex, first_line) VALUES($n, $p, $b, $t, $f, $c, $l, $first)
        ON CONFLICT(notebook, page, first_line) DO UPDATE SET box = $b, topic = $t, checked_by = $c, latex = $l
        RETURNING id
        """, ("$n", p.Notebook), ("$p", p.Page), ("$b", p.Box), ("$t", p.Topic), ("$f", Text(p.Finished)), ("$c", Word(p.CheckedBy)), ("$l", p.Latex), ("$first", FirstLine(p.Latex)));

    /// <summary>Removes one problem and its mistakes.</summary>
    public void RemoveProblem(long id) => Run("DELETE FROM problems WHERE id = $id", ("$id", id));

    /// <summary>Problems first finished in the week (Monday to Sunday) that holds this day, oldest first.</summary>
    public List<StudyProblem> ProblemsInWeek(DateOnly day)
    {
        var (from, to) = Week(day);
        return Read("SELECT id, notebook, page, box, topic, finished, checked_by, latex FROM problems WHERE finished >= $from AND finished < $to ORDER BY finished, id",
            r => new StudyProblem(r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), Time(r.GetString(5)), Enum.Parse<CheckedBy>(r.GetString(6), true), r.GetString(7)) { Id = r.GetInt64(0) },
            ("$from", from), ("$to", to));
    }

    private static string FirstLine(string latex)
    {
        string first = latex.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
        return string.Concat(first.Where(c => !char.IsWhiteSpace(c)));
    }

    // ------------------------------------------------------------------ mistakes

    /// <summary>Adds a mistake to a problem. The same step twice is one mistake, and keeps its state.</summary>
    public long AddMistake(StudyMistake m) => Number("""
        INSERT INTO mistakes(problem, line_before, line_after, reason, state, box, due) VALUES($p, $a, $b, $r, $s, $x, $d)
        ON CONFLICT(problem, line_before, line_after) DO UPDATE SET reason = $r, box = $x
        RETURNING id
        """, ("$p", m.Problem), ("$a", m.LineBefore), ("$b", m.LineAfter), ("$r", Word(m.Reason)), ("$s", Word(m.State)), ("$x", m.Box), ("$d", Text(m.Due)));

    public void SetMistake(long id, MistakeState state, DateOnly due) =>
        Run("UPDATE mistakes SET state = $s, due = $d WHERE id = $id", ("$s", Word(state)), ("$d", Text(due)), ("$id", id));

    public void RemoveMistake(long id) => Run("DELETE FROM mistakes WHERE id = $id", ("$id", id));

    /// <summary>Mistakes made on problems finished in the week that holds this day.</summary>
    public List<StudyMistake> MistakesInWeek(DateOnly day)
    {
        var (from, to) = Week(day);
        return Mistakes("JOIN problems p ON p.id = m.problem WHERE p.finished >= $from AND p.finished < $to ORDER BY m.id", ("$from", from), ("$to", to));
    }

    /// <summary>Open mistakes that should come back by this day, the longest waiting first.</summary>
    public List<StudyMistake> MistakesDue(DateOnly day) => Mistakes("WHERE m.state = 'open' AND m.due <= $d ORDER BY m.due, m.id", ("$d", Text(day)));

    private List<StudyMistake> Mistakes(string rest, params (string, object)[] args) =>
        Read("SELECT m.id, m.problem, m.line_before, m.line_after, m.reason, m.state, m.box, m.due FROM mistakes m " + rest,
            r => new StudyMistake(r.GetInt64(1), r.GetString(2), r.GetString(3), Enum.Parse<StepReason>(r.GetString(4), true), r.GetString(6), DateOnly.ParseExact(r.GetString(7), "yyyy-MM-dd", CultureInfo.InvariantCulture))
                { Id = r.GetInt64(0), State = Enum.Parse<MistakeState>(r.GetString(5), true) }, args);

    // ------------------------------------------------------------------ focus time

    public long AddFocus(FocusSession f) =>
        Number("INSERT INTO focus(start, minutes, kind) VALUES($s, $m, $k) RETURNING id", ("$s", Text(f.Start)), ("$m", f.Minutes), ("$k", f.Kind));

    public void RemoveFocus(long id) => Run("DELETE FROM focus WHERE id = $id", ("$id", id));

    public List<FocusSession> FocusInWeek(DateOnly day)
    {
        var (from, to) = Week(day);
        return Read("SELECT id, start, minutes, kind FROM focus WHERE start >= $from AND start < $to ORDER BY start, id",
            r => new FocusSession(Time(r.GetString(1)), r.GetInt32(2), r.GetString(3)) { Id = r.GetInt64(0) }, ("$from", from), ("$to", to));
    }

    // ------------------------------------------------------------------ whole file

    /// <summary>Empties the record. Copies already in the backups folder stay until they age out.</summary>
    public void EraseAll()
    {
        Run("DELETE FROM mistakes; DELETE FROM problems; DELETE FROM focus;");
        Run("VACUUM");
    }

    /// <summary>A safe copy of a record that may be in use. Does nothing when there is no record yet.</summary>
    public static bool Copy(string from, string to)
    {
        if (!File.Exists(from)) return false;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(to))!);
        string tmp = to + ".tmp";
        if (File.Exists(tmp)) File.Delete(tmp);
        try
        {
            using (var source = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = from, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()))
            using (var dest = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = tmp, Pooling = false }.ToString()))
            {
                source.Open();
                dest.Open();
                source.BackupDatabase(dest);
            }
        }
        catch (SqliteException)
        {
            File.Copy(from, tmp, overwrite: true); // damaged: keep it as it is, and never hold up a notebook backup
        }
        File.Move(tmp, to, overwrite: true);
        return true;
    }

    public void Dispose() => _db.Dispose();

    // ------------------------------------------------------------------ helpers

    private static (string From, string To) Week(DateOnly day)
    {
        var monday = day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
        return (Text(monday), Text(monday.AddDays(7)));
    }

    // Dates are text that sorts by time; "2026-12-21" sorts before any time on that day.
    private static string Text(DateTime t) => t.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
    private static string Text(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static DateTime Time(string s) => DateTime.ParseExact(s, "yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
    private static string Word<T>(T value) where T : struct, Enum => value.ToString().ToLowerInvariant();

    private T Use<T>(string sql, (string, object)[] args, Func<SqliteCommand, T> run)
    {
        lock (_lock)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = sql;
            foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value);
            return run(cmd);
        }
    }

    private void Run(string sql, params (string, object)[] args) => Use(sql, args, c => c.ExecuteNonQuery());
    private long Number(string sql, params (string, object)[] args) => Use(sql, args, c => (long)c.ExecuteScalar()!);

    private List<T> Read<T>(string sql, Func<SqliteDataReader, T> row, params (string, object)[] args) => Use(sql, args, c =>
    {
        var rows = new List<T>();
        using var r = c.ExecuteReader();
        while (r.Read()) rows.Add(row(r));
        return rows;
    });
}
