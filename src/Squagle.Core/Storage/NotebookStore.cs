using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Squagle.Ink;
using Squagle.Objects;
using Squagle.Pages;

namespace Squagle.Storage;

/// <summary>A page's row in the notebook: its title, paper and where it was last viewed.</summary>
public sealed record PageRecord(string Id, string Title, PageSettings Settings, ViewState? View);

/// <summary>
/// One notebook = one SQLite file (.sqn). Every change on the attached page is queued as it happens and
/// written by a background thread within <see cref="BatchDelayMs"/>, in one transaction, in write-ahead-log
/// mode. A crash or force-quit therefore loses at most the last fraction of a second, and the undo history
/// (the operation log) is saved with the ink so undo works after a restart.
/// </summary>
public sealed partial class NotebookStore : IDisposable, IAssetStore
{
    public const int SchemaVersion = 5;
    public const int BatchDelayMs = 250;

    private const int ElementStroke = 1;
    // Blocks: 1 + BlockKind (2 text, 3 formula, 4 picture).
    private const int FlagHighlighter = 1;
    private const int FlagShape = 2;
    // Schema 4: a shape with exact geometry; its smart object is JSON in the content column (type stays 1).
    private const int FlagSmart = 4;

    private readonly SqliteConnection _db;
    private readonly object _dbLock = new();
    private readonly object _queueLock = new();
    private readonly List<Action<SqliteTransaction>> _queue = new();
    private readonly Dictionary<string, ViewState> _pendingViews = new();
    private readonly AutoResetEvent _signal = new(false);
    private readonly Thread _writer;
    private readonly HashSet<Guid> _persisted = new();
    private volatile bool _disposed;

    private InkDocument? _doc;
    private string? _pageId;

    private NotebookStore(string path, SqliteConnection db)
    {
        FilePath = path;
        _db = db;
        _writer = new Thread(WriterLoop) { IsBackground = true, Name = "Squagle autosave", Priority = ThreadPriority.BelowNormal };
        _writer.Start();
    }

    public string FilePath { get; }

    /// <summary>When the last batch reached the disk (UTC), and how long writing it took.</summary>
    public DateTime LastSaved { get; private set; }
    public double LastSaveMs { get; private set; }
    public int SavesCompleted { get; private set; }

    public int Pending
    {
        get { lock (_queueLock) return _queue.Count + _pendingViews.Count; }
    }

    /// <summary>Raised on the writer thread when a batch could not be written. It is retried.</summary>
    public event Action<Exception>? SaveFailed;

    /// <summary>Raised when one change can never be written, so it was left out and the rest was saved.</summary>
    public event Action<Exception>? ChangeSkipped;

    // ------------------------------------------------------------------ opening

    public static NotebookStore Open(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString());
        db.Open();
        Exec(db, null, "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA foreign_keys=ON;");
        Migrate(db);
        EnsureInkIndex(db);
        EnsureChecks(db);
        return new NotebookStore(path, db);
    }

    private static void Migrate(SqliteConnection db)
    {
        int version = Convert.ToInt32(Scalar(db, null, "PRAGMA user_version") ?? 0);
        if (version > SchemaVersion)
            throw new InvalidDataException($"This notebook was saved by a newer Squagle (format {version}). Update Squagle to open it.");
        if (version == SchemaVersion) return;

        using var tx = db.BeginTransaction();
        if (version < 1)
        {
            Exec(db, tx, """
                CREATE TABLE meta(key TEXT PRIMARY KEY, value TEXT NOT NULL);
                CREATE TABLE notebooks(id TEXT PRIMARY KEY, title TEXT NOT NULL, created TEXT NOT NULL);
                CREATE TABLE sections(id TEXT PRIMARY KEY, notebook_id TEXT NOT NULL REFERENCES notebooks(id),
                    title TEXT NOT NULL, sort REAL NOT NULL, color INTEGER NOT NULL DEFAULT 0);
                CREATE TABLE pages(id TEXT PRIMARY KEY, section_id TEXT NOT NULL REFERENCES sections(id),
                    title TEXT NOT NULL, sort REAL NOT NULL, created TEXT NOT NULL, modified TEXT NOT NULL,
                    layout INTEGER NOT NULL, pattern INTEGER NOT NULL, size INTEGER NOT NULL,
                    view_x REAL, view_y REAL, view_scale REAL, view_rotation REAL);
                CREATE TABLE elements(id TEXT PRIMARY KEY, page_id TEXT NOT NULL REFERENCES pages(id),
                    type INTEGER NOT NULL, z INTEGER NOT NULL, color INTEGER NOT NULL, width REAL NOT NULL,
                    flags INTEGER NOT NULL, min_x REAL, min_y REAL, max_x REAL, max_y REAL,
                    body BLOB NOT NULL, deleted INTEGER NOT NULL DEFAULT 0);
                CREATE INDEX elements_page ON elements(page_id, deleted, z);
                CREATE TABLE oplog(page_id TEXT NOT NULL, seq INTEGER NOT NULL, kind INTEGER NOT NULL,
                    undone INTEGER NOT NULL DEFAULT 0, data BLOB, created TEXT NOT NULL, PRIMARY KEY(page_id, seq));
                CREATE TABLE oplog_elements(page_id TEXT NOT NULL, op_seq INTEGER NOT NULL, ord INTEGER NOT NULL,
                    element_id TEXT NOT NULL, PRIMARY KEY(page_id, op_seq, ord));
                CREATE INDEX oplog_elements_element ON oplog_elements(element_id);
                """);
            string now = Now();
            Exec(db, tx, "INSERT INTO meta(key, value) VALUES ('created', $now), ('app', 'Squagle')", ("$now", now));
        }
        if (version < 2)
        {
            // M3: text, formula and picture blocks keep their content beside their corner points,
            // and pictures are stored once per notebook by their SHA-256.
            Exec(db, tx, """
                ALTER TABLE elements ADD COLUMN content BLOB;
                CREATE TABLE assets(id TEXT PRIMARY KEY, mime TEXT NOT NULL, bytes BLOB NOT NULL, created TEXT NOT NULL);
                """);
        }
        if (version < 3)
        {
            // M4: page templates, tags and tab thumbnails, notebook colours, and the full-text search index.
            Exec(db, tx, """
                ALTER TABLE pages ADD COLUMN template INTEGER NOT NULL DEFAULT 0;
                ALTER TABLE pages ADD COLUMN tags TEXT NOT NULL DEFAULT '';
                ALTER TABLE pages ADD COLUMN thumb BLOB;
                ALTER TABLE notebooks ADD COLUMN color INTEGER NOT NULL DEFAULT 0;
                """);
            CreateSearchIndex(db, tx);
        }
        if (version < 4)
        {
            // v0.13: smart objects keep exact geometry and constraints as JSON in elements.content (flag 4), so old
            // shapes need no migration: they are rebuilt from their outline when first edited. Page variables (F8).
            Exec(db, tx, """
                CREATE TABLE IF NOT EXISTS variables(page_id TEXT NOT NULL, name TEXT NOT NULL, value REAL, unit TEXT,
                    source_id TEXT, PRIMARY KEY(page_id, name));
                """);
        }
        if (version < 5)
        {
            // v0.15: groups. Strokes that share a group id move and select as one.
            if (Convert.ToInt32(Scalar(db, tx, "SELECT COUNT(*) FROM pragma_table_info('elements') WHERE name = 'grp'") ?? 0) == 0)
                Exec(db, tx, "ALTER TABLE elements ADD COLUMN grp TEXT");
        }
        Exec(db, tx, $"PRAGMA user_version = {SchemaVersion}");
        tx.Commit();
    }

    // ------------------------------------------------------------------ pages

    /// <summary>The page to open: the last one viewed, or a new first page in a new notebook.</summary>
    public PageRecord OpenLastPage()
    {
        lock (_dbLock)
        {
            string? last = Scalar(_db, null, "SELECT value FROM meta WHERE key = 'last_page'") as string;
            if (last is not null && LoadPageRecord(last) is { } rec) return rec;

            string? first = Scalar(_db, null, "SELECT id FROM pages ORDER BY sort LIMIT 1") as string;
            if (first is not null && LoadPageRecord(first) is { } firstRec) return firstRec;

            return CreateFirstPage();
        }
    }

    private PageRecord CreateFirstPage()
    {
        string now = Now();
        string nb = NewId(), section = NewId(), page = NewId();
        var s = PageSettings.Default;
        using var tx = _db.BeginTransaction();
        Exec(_db, tx, "INSERT INTO notebooks(id, title, created) VALUES ($id, $t, $c)",
            ("$id", nb), ("$t", Path.GetFileNameWithoutExtension(FilePath)), ("$c", now));
        Exec(_db, tx, "INSERT INTO sections(id, notebook_id, title, sort) VALUES ($id, $nb, 'Notes', 1)",
            ("$id", section), ("$nb", nb));
        Exec(_db, tx, """
            INSERT INTO pages(id, section_id, title, sort, created, modified, layout, pattern, size)
            VALUES ($id, $s, 'Untitled page', 1, $c, $c, $l, $p, $z)
            """, ("$id", page), ("$s", section), ("$c", now), ("$l", (int)s.Layout), ("$p", (int)s.Pattern), ("$z", (int)s.Size));
        Exec(_db, tx, "INSERT OR REPLACE INTO meta(key, value) VALUES ('last_page', $id)", ("$id", page));
        IndexPageTitle(tx, page, "Untitled page", "");
        tx.Commit();
        return new PageRecord(page, "Untitled page", s, null);
    }

    private PageRecord? LoadPageRecord(string id)
    {
        using var cmd = Command(_db, null,
            "SELECT title, layout, pattern, size, view_x, view_y, view_scale, view_rotation, template FROM pages WHERE id = $id", ("$id", id));
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        var settings = new PageSettings(
            Enum.IsDefined((PageLayout)r.GetInt32(1)) ? (PageLayout)r.GetInt32(1) : PageLayout.Pages,
            Enum.IsDefined((PaperPattern)r.GetInt32(2)) ? (PaperPattern)r.GetInt32(2) : PaperPattern.EngineeringGrid,
            Enum.IsDefined((PaperSize)r.GetInt32(3)) ? (PaperSize)r.GetInt32(3) : PaperSize.Letter,
            Enum.IsDefined((PageTemplate)r.GetInt32(8)) ? (PageTemplate)r.GetInt32(8) : PageTemplate.None);
        ViewState? view = null;
        if (!r.IsDBNull(6) && r.GetFloat(6) > 0)
        {
            view = new ViewState(r.GetFloat(4), r.GetFloat(5),
                Math.Clamp(r.GetFloat(6), ViewState.MinScale, ViewState.MaxScale), r.GetFloat(7));
        }
        return new PageRecord(id, r.GetString(0), settings, view);
    }

    public void SaveSettings(string pageId, PageSettings s) => Enqueue(tx =>
        Exec(_db, tx, "UPDATE pages SET layout = $l, pattern = $p, size = $z, template = $t, modified = $m WHERE id = $id",
            ("$l", (int)s.Layout), ("$p", (int)s.Pattern), ("$z", (int)s.Size), ("$t", (int)s.Template), ("$m", Now()), ("$id", pageId)));

    /// <summary>Remembers where the page is scrolled to. Only the latest position is written.</summary>
    public void SaveView(string pageId, ViewState view)
    {
        lock (_queueLock) _pendingViews[pageId] = view;
        _signal.Set();
    }

    // ------------------------------------------------------------------ ink

    /// <summary>Loads a page's ink and undo history into <paramref name="doc"/>, then saves every later change.</summary>
    public void Attach(string pageId, InkDocument doc)
    {
        Detach();
        var sw = Stopwatch.StartNew();
        lock (_dbLock)
        {
            PurgeUnreferenced(null, pageId);
            var all = new Dictionary<string, (Stroke Stroke, bool Deleted)>();
            using (var cmd = Command(_db, null,
                StrokeSql,
                ("$p", pageId)))
            using (var r = cmd.ExecuteReader())
            {
                while (r.Read())
                {
                    string id = r.GetString(0);
                    try
                    {
                        if (ReadStroke(r) is not { } s) continue;
                        all[id] = (s, r.GetInt64(6) != 0);
                    }
                    catch (Exception ex) when (IsDamage(ex))
                    {
                        // One damaged stroke must not stop the page from opening.
                        Trace.WriteLine($"Skipped damaged stroke {id}: {ex.Message}");
                    }
                }
            }

            var refs = new Dictionary<long, List<Stroke>>();
            bool missing = false;
            using (var cmd = Command(_db, null,
                "SELECT op_seq, element_id FROM oplog_elements WHERE page_id = $p ORDER BY op_seq, ord", ("$p", pageId)))
            using (var r = cmd.ExecuteReader())
            {
                while (r.Read())
                {
                    long seq = r.GetInt64(0);
                    if (!refs.TryGetValue(seq, out var list)) refs[seq] = list = new List<Stroke>();
                    if (all.TryGetValue(r.GetString(1), out var e)) list.Add(e.Stroke);
                    else missing = true;
                }
            }

            var undo = new List<InkOp>();
            var redo = new List<InkOp>();
            long nextOp = 1;
            using (var cmd = Command(_db, null,
                "SELECT seq, kind, undone, data FROM oplog WHERE page_id = $p ORDER BY seq", ("$p", pageId)))
            using (var r = cmd.ExecuteReader())
            {
                while (r.Read())
                {
                    long seq = r.GetInt64(0);
                    nextOp = Math.Max(nextOp, seq + 1);
                    if (!refs.TryGetValue(seq, out var strokes) || strokes.Count == 0) continue;
                    byte[] data = r.IsDBNull(3) ? Array.Empty<byte>() : (byte[])r.GetValue(3);
                    InkOp? op = (InkOpKind)r.GetInt32(1) switch
                    {
                        InkOpKind.Add => new AddOp(strokes),
                        InkOpKind.Erase => new EraseOp(strokes),
                        InkOpKind.Move => DecodeMove(strokes, data),
                        InkOpKind.Transform => OpCodec.DecodeTransform(strokes, data),
                        InkOpKind.Recolor => OpCodec.DecodeRecolor(strokes, data),
                        InkOpKind.Replace => OpCodec.DecodeReplace(strokes, data),
                        _ => null,
                    };
                    if (op is null) continue;
                    op.Id = seq;
                    (r.GetInt64(2) != 0 ? redo : undo).Add(op);
                }
            }
            if (missing) Trace.WriteLine("Some undo steps referred to missing strokes and were trimmed.");

            // Redo entries only make sense after every undo entry; anything else is left from a crash mid-write.
            if (redo.Count > 0 && undo.Count > 0 && redo[0].Id < undo[^1].Id) redo.Clear();

            doc.Restore(all.Values.Where(e => !e.Deleted).Select(e => e.Stroke), undo, redo, nextOp);
            _persisted.Clear();
            foreach (var id in all.Keys) _persisted.Add(Guid.Parse(id));
            Exec(_db, null, "INSERT OR REPLACE INTO meta(key, value) VALUES ('last_page', $id)", ("$id", pageId));
        }
        LastLoadMs = sw.Elapsed.TotalMilliseconds;

        _doc = doc;
        _pageId = pageId;
        doc.Changed += OnChanged;
        doc.HistoryChanged += OnHistoryChanged;
    }

    public double LastLoadMs { get; private set; }

    /// <summary>The page whose changes are being saved, or null.</summary>
    public string? AttachedPage => _doc is null ? null : _pageId;

    /// <summary>Saves what is left and lets go of the page. If saving fails the page stays attached, so later ink still counts.</summary>
    public void Detach()
    {
        if (_doc is null) return;
        Flush();
        _doc.Changed -= OnChanged;
        _doc.HistoryChanged -= OnHistoryChanged;
        _doc = null;
        _pageId = null;
    }

    private static MoveOp? DecodeMove(IReadOnlyList<Stroke> strokes, byte[] data)
    {
        if (data.Length < 8) return null;
        return new MoveOp(strokes, BinaryPrimitives.ReadSingleLittleEndian(data), BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(4)));
    }

    private void OnChanged(StrokeChange change)
    {
        string page = _pageId!;
        switch (change.Kind)
        {
            case StrokeChangeKind.Added:
            {
                var inserts = new List<(string Id, long Z, uint Color, float Width, int Flags, RectF B, byte[] Body, int Type, byte[]? Content, string? Group)>();
                var restores = new List<(string Id, long Z)>();
                foreach (var s in change.Strokes)
                {
                    if (_persisted.Add(s.Id))
                        inserts.Add((Key(s.Id), s.Seq, s.Color, s.Width,
                            (s.IsHighlighter ? FlagHighlighter : 0) | (s.IsShape ? FlagShape : 0) | (s.Smart is not null && s.Block is null ? FlagSmart : 0),
                            s.Bounds, StrokeCodec.Encode(s.Points),
                            s.Block is { } b ? 1 + (int)b.Kind : ElementStroke,
                            s.Block is { } c ? BlockCodec.Encode(c) : s.Smart is { } so ? SmartCodec.Encode(so) : null,
                            s.GroupId is { } g ? Key(g) : null));
                    else
                        restores.Add((Key(s.Id), s.Seq));
                }
                Enqueue(tx =>
                {
                    if (inserts.Count > 0)
                    {
                        using var cmd = Command(_db, tx, """
                            INSERT INTO elements(id, page_id, type, z, color, width, flags, min_x, min_y, max_x, max_y, body, deleted, content, grp)
                            VALUES ($id, $p, $t, $z, $c, $w, $f, $x0, $y0, $x1, $y1, $b, 0, $ct, $g)
                            ON CONFLICT(id) DO UPDATE SET deleted = 0, z = excluded.z, body = excluded.body,
                                min_x = excluded.min_x, min_y = excluded.min_y, max_x = excluded.max_x, max_y = excluded.max_y
                            """);
                        var pid = Param(cmd, "$id"); var pz = Param(cmd, "$z"); var pc = Param(cmd, "$c"); var pw = Param(cmd, "$w");
                        var pf = Param(cmd, "$f"); var x0 = Param(cmd, "$x0"); var y0 = Param(cmd, "$y0"); var x1 = Param(cmd, "$x1");
                        var y1 = Param(cmd, "$y1"); var pb = Param(cmd, "$b"); var pt = Param(cmd, "$t"); var pct = Param(cmd, "$ct");
                        var pg = Param(cmd, "$g");
                        cmd.Parameters.AddWithValue("$p", page);
                        foreach (var e in inserts)
                        {
                            pt.Value = e.Type; pct.Value = (object?)e.Content ?? DBNull.Value; pg.Value = (object?)e.Group ?? DBNull.Value;
                            pid.Value = e.Id; pz.Value = e.Z; pc.Value = (long)e.Color; pw.Value = e.Width; pf.Value = e.Flags;
                            x0.Value = e.B.X; y0.Value = e.B.Y; x1.Value = e.B.Right; y1.Value = e.B.Bottom; pb.Value = e.Body;
                            cmd.ExecuteNonQuery();
                        }
                    }
                    foreach (var e in inserts)
                        if (e.Type != ElementStroke && e.Content is { } content && SearchText(BlockCodec.Decode(content)) is { } text)
                            IndexElement(tx, page, e.Id, text);
                    if (restores.Count > 0)
                    {
                        using var cmd = Command(_db, tx, "UPDATE elements SET deleted = 0, z = $z WHERE id = $id");
                        var pid = Param(cmd, "$id"); var pz = Param(cmd, "$z");
                        foreach (var e in restores) { pid.Value = e.Id; pz.Value = e.Z; cmd.ExecuteNonQuery(); }
                    }
                    Touch(tx, page);
                });
                break;
            }
            case StrokeChangeKind.Removed:
            {
                var ids = change.Strokes.Select(s => Key(s.Id)).ToList();
                Enqueue(tx =>
                {
                    using var cmd = Command(_db, tx, "UPDATE elements SET deleted = 1 WHERE id = $id");
                    var pid = Param(cmd, "$id");
                    foreach (var id in ids) { pid.Value = id; cmd.ExecuteNonQuery(); }
                    Touch(tx, page);
                });
                break;
            }
            case StrokeChangeKind.Restyled:
            {
                var rows = change.Strokes.Select(s => (Id: Key(s.Id), Color: (long)s.Color)).ToList();
                Enqueue(tx =>
                {
                    using var cmd = Command(_db, tx, "UPDATE elements SET color = $c WHERE id = $id");
                    var pid = Param(cmd, "$id"); var pc = Param(cmd, "$c");
                    foreach (var e in rows) { pid.Value = e.Id; pc.Value = e.Color; cmd.ExecuteNonQuery(); }
                    Touch(tx, page);
                });
                break;
            }
            case StrokeChangeKind.Moved:
            {
                var rows = change.Strokes.Select(s => (Id: Key(s.Id), B: s.Bounds, W: s.Width, Body: StrokeCodec.Encode(s.Points),
                    Smart: s.Block is null && s.Smart is { } so ? SmartCodec.Encode(so) : null)).ToList();
                Enqueue(tx =>
                {
                    using var cmd = Command(_db, tx,
                        "UPDATE elements SET body = $b, width = $w, min_x = $x0, min_y = $y0, max_x = $x1, max_y = $y1 WHERE id = $id");
                    var pid = Param(cmd, "$id"); var pb = Param(cmd, "$b"); var pw = Param(cmd, "$w"); var x0 = Param(cmd, "$x0");
                    var y0 = Param(cmd, "$y0"); var x1 = Param(cmd, "$x1"); var y1 = Param(cmd, "$y1");
                    using var smart = Command(_db, tx, "UPDATE elements SET content = $ct WHERE id = $id");
                    var sid = Param(smart, "$id"); var sct = Param(smart, "$ct");
                    foreach (var e in rows)
                    {
                        pid.Value = e.Id; pb.Value = e.Body; pw.Value = e.W; x0.Value = e.B.X; y0.Value = e.B.Y; x1.Value = e.B.Right; y1.Value = e.B.Bottom;
                        cmd.ExecuteNonQuery();
                        if (e.Smart is { } json) { sid.Value = e.Id; sct.Value = json; smart.ExecuteNonQuery(); }
                    }
                    Touch(tx, page);
                });
                break;
            }
        }
    }

    private void OnHistoryChanged(HistoryChange change)
    {
        string page = _pageId!;
        long seq = change.Op.Id;
        switch (change.Kind)
        {
            case HistoryChangeKind.Committed:
            {
                var discarded = change.Discarded.Select(o => o.Id).ToList();
                var ids = change.Op.Strokes.Select(s => Key(s.Id)).ToList();
                int kind = (int)change.Op.Kind;
                byte[]? data = OpCodec.Encode(change.Op);
                Enqueue(tx =>
                {
                    foreach (var d in discarded)
                    {
                        Exec(_db, tx, "DELETE FROM oplog WHERE page_id = $p AND seq = $s", ("$p", page), ("$s", d));
                        Exec(_db, tx, "DELETE FROM oplog_elements WHERE page_id = $p AND op_seq = $s", ("$p", page), ("$s", d));
                    }
                    Exec(_db, tx, "INSERT OR REPLACE INTO oplog(page_id, seq, kind, undone, data, created) VALUES ($p, $s, $k, 0, $d, $c)",
                        ("$p", page), ("$s", seq), ("$k", kind), ("$d", (object?)data ?? DBNull.Value), ("$c", Now()));
                    using (var cmd = Command(_db, tx, "INSERT OR REPLACE INTO oplog_elements(page_id, op_seq, ord, element_id) VALUES ($p, $s, $o, $e)",
                        ("$p", page), ("$s", seq)))
                    {
                        var po = Param(cmd, "$o"); var pe = Param(cmd, "$e");
                        for (int i = 0; i < ids.Count; i++) { po.Value = i; pe.Value = ids[i]; cmd.ExecuteNonQuery(); }
                    }
                    if (discarded.Count > 0) PurgeUnreferenced(tx, page);
                });
                break;
            }
            case HistoryChangeKind.Undone:
            case HistoryChangeKind.Redone:
            {
                int undone = change.Kind == HistoryChangeKind.Undone ? 1 : 0;
                Enqueue(tx => Exec(_db, tx, "UPDATE oplog SET undone = $u WHERE page_id = $p AND seq = $s",
                    ("$u", undone), ("$p", page), ("$s", seq)));
                break;
            }
        }
    }

    /// <summary>Deletes erased strokes that no undo step can bring back.</summary>
    private void PurgeUnreferenced(SqliteTransaction? tx, string page)
    {
        var gone = new List<string>();
        using (var cmd = Command(_db, tx, """
            SELECT id FROM elements WHERE page_id = $p AND deleted = 1
              AND id NOT IN (SELECT element_id FROM oplog_elements WHERE page_id = $p)
            """, ("$p", page)))
        using (var r = cmd.ExecuteReader())
            while (r.Read()) gone.Add(r.GetString(0));
        if (gone.Count == 0) return;
        using var del = Command(_db, tx, "DELETE FROM elements WHERE id = $id");
        var pid = Param(del, "$id");
        using var unindex = Command(_db, tx, "DELETE FROM search WHERE element_id = $id");
        var uid = Param(unindex, "$id");
        foreach (var id in gone)
        {
            pid.Value = id;
            del.ExecuteNonQuery();
            uid.Value = id;
            unindex.ExecuteNonQuery();
        }
        // _persisted is only touched on the UI thread; a purged id would at worst be re-inserted with its body.
        lock (_purgedLock) foreach (var id in gone) _purged.Add(Guid.Parse(id));
    }

    private readonly object _purgedLock = new();
    private readonly List<Guid> _purged = new();

    private void Touch(SqliteTransaction tx, string page) =>
        Exec(_db, tx, "UPDATE pages SET modified = $m WHERE id = $id", ("$m", Now()), ("$id", page));

    // ------------------------------------------------------------------ pictures

    private readonly Dictionary<string, byte[]> _assetCache = new();
    private readonly object _assetLock = new();

    /// <summary>Stores a picture once per notebook (by SHA-256) and returns its id. Written with the next batch.</summary>
    public string Put(byte[] bytes, string mime)
    {
        string id = MemoryAssetStore.AssetId(bytes);
        lock (_assetLock)
        {
            if (_assetCache.ContainsKey(id)) return id;
            _assetCache[id] = bytes;
        }
        Enqueue(tx => Exec(_db, tx, "INSERT OR IGNORE INTO assets(id, mime, bytes, created) VALUES ($id, $m, $b, $c)",
            ("$id", id), ("$m", mime), ("$b", bytes), ("$c", Now())));
        return id;
    }

    /// <summary>A picture's bytes, or null if the notebook has no such picture.</summary>
    public byte[]? Load(string id)
    {
        lock (_assetLock)
            if (_assetCache.TryGetValue(id, out var cached)) return cached;
        byte[]? bytes;
        lock (_dbLock)
            bytes = Scalar(_db, null, "SELECT bytes FROM assets WHERE id = $id", ("$id", id)) as byte[];
        if (bytes is not null)
            lock (_assetLock) _assetCache[id] = bytes;
        return bytes;
    }

    // ------------------------------------------------------------------ writing

    private void Enqueue(Action<SqliteTransaction> write)
    {
        // Ids purged on the writer thread can be inserted again later; forget them here, on the UI thread.
        lock (_purgedLock)
        {
            if (_purged.Count > 0)
            {
                foreach (var id in _purged) _persisted.Remove(id);
                _purged.Clear();
            }
        }
        lock (_queueLock) _queue.Add(write);
        _signal.Set();
    }

    private void WriterLoop()
    {
        while (!_disposed)
        {
            _signal.WaitOne();
            if (_disposed) break;
            Thread.Sleep(BatchDelayMs); // gather a stroke's worth of changes into one transaction
            try
            {
                WritePending();
            }
            catch (Exception ex)
            {
                SaveFailed?.Invoke(ex);
                Thread.Sleep(1000);
                _signal.Set();
            }
        }
    }

    /// <summary>Writes everything queued so far, now, on the calling thread.</summary>
    public void Flush()
    {
        if (_disposed) return;
        WritePending();
    }

    private void WritePending()
    {
        var skipped = new List<Exception>();
        WriteBatch(skipped);
        foreach (var ex in skipped) ChangeSkipped?.Invoke(ex);
    }

    private void WriteBatch(List<Exception> skipped)
    {
        lock (_dbLock)
        {
            List<Action<SqliteTransaction>> batch;
            List<KeyValuePair<string, ViewState>> views;
            lock (_queueLock)
            {
                if (_queue.Count == 0 && _pendingViews.Count == 0) return;
                batch = new List<Action<SqliteTransaction>>(_queue);
                _queue.Clear();
                views = _pendingViews.ToList();
                _pendingViews.Clear();
            }

            var sw = Stopwatch.StartNew();
            foreach (var (page, v) in views)
            {
                batch.Add(tx => Exec(_db, tx, "UPDATE pages SET view_x = $x, view_y = $y, view_scale = $s, view_rotation = $r WHERE id = $id",
                    ("$x", v.OffsetX), ("$y", v.OffsetY), ("$s", v.Scale), ("$r", v.Rotation), ("$id", page)));
            }
            try
            {
                try
                {
                    using var tx = _db.BeginTransaction();
                    foreach (var write in batch) write(tx);
                    tx.Commit();
                }
                catch (Exception ex) when (IsRefused(ex))
                {
                    WriteOneByOne(batch, skipped);
                }
            }
            catch
            {
                // Put the batch back in front so nothing is lost; it is retried.
                skipped.Clear();
                lock (_queueLock)
                {
                    _queue.InsertRange(0, batch.Take(batch.Count - views.Count));
                    foreach (var (page, v) in views) _pendingViews.TryAdd(page, v);
                }
                throw;
            }
            LastSaveMs = sw.Elapsed.TotalMilliseconds;
            LastSaved = DateTime.UtcNow;
            SavesCompleted++;
        }
    }

    /// <summary>
    /// The batch holds a change the file will never take. Retrying it whole would block every later save, so each change
    /// is tried on its own and only the refused ones are left out.
    /// </summary>
    private void WriteOneByOne(List<Action<SqliteTransaction>> batch, List<Exception> skipped)
    {
        using var tx = _db.BeginTransaction();
        foreach (var write in batch)
        {
            tx.Save("change");
            try
            {
                write(tx);
            }
            catch (Exception ex) when (IsRefused(ex))
            {
                tx.Rollback("change");
                skipped.Add(ex);
            }
            tx.Release("change");
        }
        tx.Commit();
    }

    /// <summary>
    /// True when trying again can't help: the change itself is bad (SQLite's error, too big, constraint and mismatch
    /// codes, or a bug in our own code). A full disk, a busy file and the like are worth a retry.
    /// </summary>
    private static bool IsRefused(Exception ex) =>
        ex is SqliteException s ? s.SqliteErrorCode is 1 or 18 or 19 or 20 : ex is not (IOException or OutOfMemoryException or ObjectDisposedException);

    /// <summary>One damaged item must not stop a page from opening, however it is damaged. Trouble with the file itself still does.</summary>
    private static bool IsDamage(Exception ex) => ex is not (SqliteException or OutOfMemoryException);

    public void Dispose()
    {
        if (_disposed) return;
        try { Detach(); Flush(); } catch (Exception ex) { SaveFailed?.Invoke(ex); }
        _disposed = true;
        _signal.Set();
        _writer.Join(2000);
        lock (_dbLock)
        {
            if (!_readOnly) try { Exec(_db, null, "PRAGMA wal_checkpoint(TRUNCATE)"); } catch (SqliteException) { }
            _db.Dispose();
        }
        _signal.Dispose();
    }

    // ------------------------------------------------------------------ helpers

    private static string Key(Guid id) => id.ToString("N");
    private static string NewId() => Guid.NewGuid().ToString("N");
    private static string Now() => DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);

    private static SqliteCommand Command(SqliteConnection db, SqliteTransaction? tx, string sql, params (string Name, object Value)[] args)
    {
        var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value);
        return cmd;
    }

    private static SqliteParameter Param(SqliteCommand cmd, string name)
    {
        var p = cmd.CreateParameter();
        p.ParameterName = name;
        cmd.Parameters.Add(p);
        return p;
    }

    private static void Exec(SqliteConnection db, SqliteTransaction? tx, string sql, params (string Name, object Value)[] args)
    {
        using var cmd = Command(db, tx, sql, args);
        cmd.ExecuteNonQuery();
    }

    private static object? Scalar(SqliteConnection db, SqliteTransaction? tx, string sql, params (string Name, object Value)[] args)
    {
        using var cmd = Command(db, tx, sql, args);
        var v = cmd.ExecuteScalar();
        return v is DBNull ? null : v;
    }

    /// <summary>For tests: simulates a crash by dropping the connection without flushing the queue.</summary>
    internal void AbandonForTest()
    {
        _disposed = true;
        _signal.Set();
        _writer.Join(2000);
        lock (_dbLock) _db.Dispose();
    }
}
