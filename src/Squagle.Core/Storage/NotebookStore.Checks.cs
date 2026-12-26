using System.Text.Json;
using Microsoft.Data.Sqlite;
using Squagle.Study;

namespace Squagle.Storage;

/// <summary>
/// Checkmarks (build 8): what each written line was read as, found again by how the ink looks, and what is remembered
/// about checking a page. Two extra tables; older apps leave them alone.
/// </summary>
public sealed partial class NotebookStore
{
    private const int MaxLineReads = 5000;

    private static void EnsureChecks(SqliteConnection db) => Exec(db, null, """
        CREATE TABLE IF NOT EXISTS line_reads(signature TEXT PRIMARY KEY, body TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS page_checks(page_id TEXT PRIMARY KEY, body TEXT NOT NULL);
        """);

    /// <summary>What a line with this ink was read as, or null when it wasn't read yet.</summary>
    public LineRead? LineReadOf(string signature) => FromJson<LineRead>("line_reads", "signature", signature);

    public void SaveLineRead(string signature, LineRead read)
    {
        string body = JsonSerializer.Serialize(read);
        Enqueue(tx =>
        {
            // Replaced rows get a new rowid, so the oldest readings are the ones that go.
            Exec(_db, tx, "INSERT OR REPLACE INTO line_reads(signature, body) VALUES ($s, $b)", ("$s", signature), ("$b", body));
            Exec(_db, tx, $"DELETE FROM line_reads WHERE rowid <= (SELECT MAX(rowid) FROM line_reads) - {MaxLineReads}");
        });
    }

    public PageChecks ChecksOf(string pageId)
    {
        Flush();
        return FromJson<PageChecks>("page_checks", "page_id", pageId) ?? new PageChecks();
    }

    public void SaveChecks(string pageId, PageChecks checks)
    {
        string body = JsonSerializer.Serialize(checks);
        Enqueue(tx => Exec(_db, tx, "INSERT OR REPLACE INTO page_checks(page_id, body) VALUES ($p, $b)", ("$p", pageId), ("$b", body)));
    }

    private T? FromJson<T>(string table, string key, string value) where T : class
    {
        lock (_dbLock)
        {
            try { return Scalar(_db, null, $"SELECT body FROM {table} WHERE {key} = $k", ("$k", value)) is string s ? JsonSerializer.Deserialize<T>(s) : null; }
            catch (JsonException) { return null; }
            catch (SqliteException) when (_readOnly) { return null; } // the tables are made when Squagle opens the notebook
        }
    }
}
