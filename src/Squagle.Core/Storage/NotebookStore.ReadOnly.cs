using Microsoft.Data.Sqlite;
using Squagle.Ink;
using Squagle.Objects;

namespace Squagle.Storage;

/// <summary>
/// Reading a notebook without ever changing it, also while Squagle has it open and is writing. Used by the Claude
/// connector (build 9), which opens a notebook for one answer and lets go of it, so files can still be moved.
/// </summary>
public sealed partial class NotebookStore
{
    private const string StrokeSql = "SELECT id, z, color, width, flags, body, deleted, type, content, grp FROM elements WHERE page_id = $p";

    private bool _readOnly;

    /// <summary>
    /// Opens an existing notebook so that SQLite itself refuses every write. A notebook from an older or a newer
    /// Squagle isn't upgraded here: it throws <see cref="InvalidDataException"/>.
    /// </summary>
    public static NotebookStore OpenReadOnly(string path)
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
            DefaultTimeout = 5,
        }.ToString());
        try
        {
            db.Open();
            Exec(db, null, "PRAGMA query_only = ON");
            int version = Convert.ToInt32(Scalar(db, null, "PRAGMA user_version") ?? 0);
            if (version != SchemaVersion)
                throw new InvalidDataException(version < SchemaVersion
                    ? "This notebook was saved by an older Squagle. Open it in Squagle once first."
                    : "This notebook was saved by a newer Squagle. Install the connector again from Squagle's settings.");
            return new NotebookStore(path, db) { _readOnly = true };
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    /// <summary>The notebook's own id. It stays the same when the file is renamed or moved.</summary>
    public string? NotebookId
    {
        get { lock (_dbLock) return Scalar(_db, null, "SELECT id FROM notebooks LIMIT 1") as string; }
    }

    /// <summary>Everything on a page now (ink, shapes and blocks), without its undo history. Damaged strokes are left out.</summary>
    public List<Stroke> StrokesOf(string pageId)
    {
        var list = new List<Stroke>();
        lock (_dbLock)
        {
            using var cmd = Command(_db, null, StrokeSql + " AND deleted = 0 ORDER BY z", ("$p", pageId));
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                try
                {
                    if (ReadStroke(r) is { } s) list.Add(s);
                }
                catch (Exception ex) when (ex is FormatException or InvalidDataException) { }
            }
        }
        return list;
    }

    /// <summary>The page's handwriting as it was last read, line by line, and whether the ink has changed since.</summary>
    public (List<List<InkWord>> Lines, bool Current) HandwritingWords(string pageId)
    {
        var lines = new List<List<InkWord>>();
        lock (_dbLock)
        {
            using (var cmd = Command(_db, null, "SELECT element_id FROM search WHERE page_id = $p AND kind = 'ink' ORDER BY rowid", ("$p", pageId)))
            using (var r = cmd.ExecuteReader())
                while (r.Read())
                    if (!r.IsDBNull(0) && InkLines.Decode(r.GetString(0)) is { Count: > 0 } line) lines.Add(line);
            string now = InkSignature(pageId);
            // The table is made when Squagle opens the notebook; a file from another PC may not have it yet.
            bool known = Convert.ToInt64(Scalar(_db, null, "SELECT COUNT(*) FROM sqlite_master WHERE name = 'ink_index'") ?? 0L) > 0;
            string? read = known ? Scalar(_db, null, "SELECT signature FROM ink_index WHERE page_id = $p", ("$p", pageId)) as string : null;
            return (lines, read == now || read is null && now.StartsWith("0:"));
        }
    }

    /// <summary>The text of an imported PDF page, as search keeps it.</summary>
    public string? PdfTextOf(Guid element)
    {
        lock (_dbLock) return Scalar(_db, null, "SELECT body FROM search WHERE element_id = $e AND kind = 'pdf' LIMIT 1", ("$e", Key(element))) as string;
    }

    /// <summary>One row of <see cref="StrokeSql"/>, or null when there is nothing in it to show.</summary>
    private static Stroke? ReadStroke(SqliteDataReader r)
    {
        long flags = r.GetInt64(4);
        int type = r.GetInt32(7);
        BlockContent? block = null;
        if (type != ElementStroke)
        {
            if (r.IsDBNull(8)) return null;
            block = BlockCodec.Decode((byte[])r.GetValue(8));
        }
        var s = new Stroke(Guid.Parse(r.GetString(0)), r.GetInt64(1), (uint)r.GetInt64(2), r.GetFloat(3),
            (flags & FlagHighlighter) != 0, (flags & FlagShape) != 0, block);
        if ((flags & FlagSmart) != 0 && type == ElementStroke && !r.IsDBNull(8))
            s.Smart = SmartCodec.Decode((byte[])r.GetValue(8));
        if (!r.IsDBNull(9) && Guid.TryParse(r.GetString(9), out var grp)) s.GroupId = grp;
        s.AddRange(StrokeCodec.Decode((byte[])r.GetValue(5)));
        return s.Points.Count == 0 ? null : s;
    }
}
