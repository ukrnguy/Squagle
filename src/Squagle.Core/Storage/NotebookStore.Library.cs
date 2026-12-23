using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Squagle.Ink;
using Squagle.Calc;
using Squagle.Pages;

namespace Squagle.Storage;

public sealed record SectionRecord(string Id, string Title, double Sort);

public sealed record PageInfo(string Id, string SectionId, string Title, double Sort, string Tags, DateTime Modified);

/// <summary>One search result. <see cref="ElementId"/> is null when the page title or tags matched.</summary>
public sealed record SearchHit(string PageId, string PageTitle, string SectionTitle, string? ElementId, string Kind, string Snippet);

/// <summary>M4: sections and pages, tags, thumbnails, and full-text search.</summary>
public sealed partial class NotebookStore
{
    public const string HitStart = "\u0002", HitEnd = "\u0003";

    // ------------------------------------------------------------------ notebook

    public string NotebookTitle
    {
        get { lock (_dbLock) return Scalar(_db, null, "SELECT title FROM notebooks LIMIT 1") as string ?? Path.GetFileNameWithoutExtension(FilePath); }
    }

    /// <summary>0xAARRGGBB, or 0 for the default (orange).</summary>
    public uint NotebookColor
    {
        get { lock (_dbLock) return (uint)Convert.ToInt64(Scalar(_db, null, "SELECT color FROM notebooks LIMIT 1") ?? 0L); }
        set { lock (_dbLock) Exec(_db, null, "UPDATE notebooks SET color = $c", ("$c", (long)value)); }
    }

    public void RenameNotebook(string title)
    {
        lock (_dbLock) Exec(_db, null, "UPDATE notebooks SET title = $t", ("$t", title));
    }

    // ------------------------------------------------------------------ sections

    public List<SectionRecord> Sections()
    {
        EnsureNotebook();
        lock (_dbLock)
        {
            var list = new List<SectionRecord>();
            using var cmd = Command(_db, null, "SELECT id, title, sort FROM sections ORDER BY sort");
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(new SectionRecord(r.GetString(0), r.GetString(1), r.GetDouble(2)));
            return list;
        }
    }

    public SectionRecord CreateSection(string title)
    {
        EnsureNotebook();
        lock (_dbLock)
        {
            string id = NewId();
            double sort = Convert.ToDouble(Scalar(_db, null, "SELECT COALESCE(MAX(sort), 0) + 1 FROM sections") ?? 1.0);
            string nb = (string)Scalar(_db, null, "SELECT id FROM notebooks LIMIT 1")!;
            Exec(_db, null, "INSERT INTO sections(id, notebook_id, title, sort) VALUES ($id, $nb, $t, $s)",
                ("$id", id), ("$nb", nb), ("$t", title), ("$s", sort));
            return new SectionRecord(id, title, sort);
        }
    }

    public void RenameSection(string id, string title)
    {
        lock (_dbLock) Exec(_db, null, "UPDATE sections SET title = $t WHERE id = $id", ("$t", title), ("$id", id));
    }

    /// <summary>Moves a section one place up (-1) or down (+1).</summary>
    public void MoveSection(string id, int direction)
    {
        lock (_dbLock)
        {
            var list = Sections();
            int i = list.FindIndex(s => s.Id == id);
            int j = i + Math.Sign(direction);
            if (i < 0 || j < 0 || j >= list.Count) return;
            using var tx = _db.BeginTransaction();
            Exec(_db, tx, "UPDATE sections SET sort = $s WHERE id = $id", ("$s", list[j].Sort), ("$id", list[i].Id));
            Exec(_db, tx, "UPDATE sections SET sort = $s WHERE id = $id", ("$s", list[i].Sort), ("$id", list[j].Id));
            tx.Commit();
        }
    }

    /// <summary>Deletes a section and every page in it. The attached page must not be one of them.</summary>
    public void DeleteSection(string id)
    {
        foreach (var p in Pages(id)) DeletePage(p.Id);
        lock (_dbLock) Exec(_db, null, "DELETE FROM sections WHERE id = $id", ("$id", id));
    }

    // ------------------------------------------------------------------ pages

    public List<PageInfo> Pages(string? sectionId = null)
    {
        lock (_dbLock)
        {
            var list = new List<PageInfo>();
            using var cmd = Command(_db, null, sectionId is null
                ? "SELECT p.id, p.section_id, p.title, p.sort, p.tags, p.modified FROM pages p JOIN sections s ON s.id = p.section_id ORDER BY s.sort, p.sort"
                : "SELECT id, section_id, title, sort, tags, modified FROM pages WHERE section_id = $s ORDER BY sort",
                sectionId is null ? Array.Empty<(string, object)>() : new (string, object)[] { ("$s", sectionId) });
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                DateTime.TryParse(r.GetString(5), null, System.Globalization.DateTimeStyles.RoundtripKind, out var modified);
                list.Add(new PageInfo(r.GetString(0), r.GetString(1), r.GetString(2), r.GetDouble(3), r.GetString(4), modified));
            }
            return list;
        }
    }

    public PageRecord? GetPage(string id)
    {
        lock (_dbLock) return LoadPageRecord(id);
    }

    /// <summary>
    /// Changes the paper of every page in a section (or the whole notebook when null), page by page, so only the
    /// changed part (pattern, layout, template or size) is applied and each page keeps the rest. Returns the count.
    /// </summary>
    public int ApplySettings(string? sectionId, Func<PageSettings, PageSettings> change)
    {
        int n = 0;
        foreach (var info in Pages(sectionId))
        {
            if (GetPage(info.Id) is not { } page) continue;
            var updated = change(page.Settings);
            if (updated == page.Settings) continue;
            SaveSettings(info.Id, updated);
            n++;
        }
        return n;
    }

    public PageInfo? GetPageInfo(string id) => Pages(SectionOf(id) ?? "").FirstOrDefault(p => p.Id == id);

    public string? SectionOf(string pageId)
    {
        lock (_dbLock) return Scalar(_db, null, "SELECT section_id FROM pages WHERE id = $id", ("$id", pageId)) as string;
    }

    /// <summary>A new page at the end of a section, or right after <paramref name="afterPageId"/>.</summary>
    public PageRecord CreatePage(string sectionId, string title, PageSettings settings, string? afterPageId = null)
    {
        Flush();
        lock (_dbLock)
        {
            double sort = NewSort(null, sectionId, afterPageId);
            string id = NewId(), now = Now();
            using var tx = _db.BeginTransaction();
            Exec(_db, tx, """
                INSERT INTO pages(id, section_id, title, sort, created, modified, layout, pattern, size, template)
                VALUES ($id, $s, $t, $o, $c, $c, $l, $p, $z, $tp)
                """, ("$id", id), ("$s", sectionId), ("$t", title), ("$o", sort), ("$c", now),
                ("$l", (int)settings.Layout), ("$p", (int)settings.Pattern), ("$z", (int)settings.Size), ("$tp", (int)settings.Template));
            IndexPageTitle(tx, id, title, "");
            tx.Commit();
            return new PageRecord(id, title, settings, null);
        }
    }

    /// <summary>Sort key placing a page after <paramref name="afterPageId"/> (or first when null and <paramref name="first"/>), else last.</summary>
    private double NewSort(SqliteTransaction? tx, string sectionId, string? afterPageId)
    {
        if (afterPageId is not null && Scalar(_db, tx, "SELECT sort FROM pages WHERE id = $id", ("$id", afterPageId)) is double after)
        {
            var next = Scalar(_db, tx, "SELECT MIN(sort) FROM pages WHERE section_id = $s AND sort > $o", ("$s", sectionId), ("$o", after));
            return next is double n ? (after + n) / 2 : after + 1;
        }
        return Convert.ToDouble(Scalar(_db, tx, "SELECT COALESCE(MAX(sort), 0) + 1 FROM pages WHERE section_id = $s", ("$s", sectionId)) ?? 1.0);
    }

    public void RenamePage(string id, string title)
    {
        lock (_dbLock)
        {
            using var tx = _db.BeginTransaction();
            Exec(_db, tx, "UPDATE pages SET title = $t WHERE id = $id", ("$t", title), ("$id", id));
            string tags = Scalar(_db, tx, "SELECT tags FROM pages WHERE id = $id", ("$id", id)) as string ?? "";
            IndexPageTitle(tx, id, title, tags);
            tx.Commit();
        }
    }

    /// <summary>Tags are free words separated by spaces or commas, for example "midterm ece240".</summary>
    public void SetTags(string id, string tags)
    {
        tags = string.Join(' ', tags.Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries).Select(t => t.TrimStart('#')).Distinct());
        lock (_dbLock)
        {
            using var tx = _db.BeginTransaction();
            Exec(_db, tx, "UPDATE pages SET tags = $g WHERE id = $id", ("$g", tags), ("$id", id));
            string title = Scalar(_db, tx, "SELECT title FROM pages WHERE id = $id", ("$id", id)) as string ?? "";
            IndexPageTitle(tx, id, title, tags);
            tx.Commit();
        }
    }

    /// <summary>Moves a page into a section, after another page there (or to the top when null).</summary>
    public void MovePage(string id, string sectionId, string? afterPageId)
    {
        lock (_dbLock)
        {
            double sort;
            if (afterPageId is null)
            {
                var min = Scalar(_db, null, "SELECT MIN(sort) FROM pages WHERE section_id = $s AND id <> $id", ("$s", sectionId), ("$id", id));
                sort = min is double m ? m - 1 : 1;
            }
            else
            {
                sort = NewSort(null, sectionId, afterPageId);
            }
            Exec(_db, null, "UPDATE pages SET section_id = $s, sort = $o WHERE id = $id", ("$s", sectionId), ("$o", sort), ("$id", id));
        }
    }

    /// <summary>Deletes a page with its ink, blocks and history. Detach it first if it is open.</summary>
    public void DeletePage(string id)
    {
        if (_pageId == id) throw new InvalidOperationException("Detach the page before deleting it.");
        Flush();
        lock (_dbLock)
        {
            using var tx = _db.BeginTransaction();
            foreach (var sql in new[]
            {
                "DELETE FROM search WHERE page_id = $id",
                "DELETE FROM oplog_elements WHERE page_id = $id",
                "DELETE FROM oplog WHERE page_id = $id",
                "DELETE FROM elements WHERE page_id = $id",
                "DELETE FROM pages WHERE id = $id",
                "DELETE FROM meta WHERE key = 'last_page' AND value = $id",
            })
                Exec(_db, tx, sql, ("$id", id));
            tx.Commit();
        }
    }

    // ------------------------------------------------------------------ thumbnails

    public void SaveThumbnail(string pageId, byte[] png) => Enqueue(tx =>
        Exec(_db, tx, "UPDATE pages SET thumb = $b WHERE id = $id", ("$b", png), ("$id", pageId)));

    public byte[]? LoadThumbnail(string pageId)
    {
        lock (_dbLock) return Scalar(_db, null, "SELECT thumb FROM pages WHERE id = $id", ("$id", pageId)) as byte[];
    }

    // ------------------------------------------------------------------ search

    internal static void CreateSearchIndex(SqliteConnection db, SqliteTransaction tx)
    {
        Exec(db, tx, """
            CREATE VIRTUAL TABLE search USING fts5(body, page_id UNINDEXED, element_id UNINDEXED, kind UNINDEXED,
                tokenize = 'unicode61 remove_diacritics 2', prefix = '2 3');
            """);
        // Index what earlier versions saved: page titles and every text and formula block.
        var titles = new List<(string Id, string Title)>();
        using (var cmd = Command(db, tx, "SELECT id, title FROM pages"))
        using (var r = cmd.ExecuteReader())
            while (r.Read()) titles.Add((r.GetString(0), r.GetString(1)));
        foreach (var (id, title) in titles)
            Exec(db, tx, "INSERT INTO search(body, page_id, element_id, kind) VALUES ($b, $p, NULL, 'page')", ("$b", title), ("$p", id));

        var blocks = new List<(string Id, string Page, byte[] Content)>();
        using (var cmd = Command(db, tx, "SELECT id, page_id, content FROM elements WHERE content IS NOT NULL"))
        using (var r = cmd.ExecuteReader())
            while (r.Read()) blocks.Add((r.GetString(0), r.GetString(1), (byte[])r.GetValue(2)));
        foreach (var (id, page, content) in blocks)
        {
            try
            {
                if (SearchText(BlockCodec.Decode(content)) is { } text)
                    Exec(db, tx, "INSERT INTO search(body, page_id, element_id, kind) VALUES ($b, $p, $e, 'block')", ("$b", text), ("$p", page), ("$e", id));
            }
            catch (InvalidDataException) { }
        }
    }

    /// <summary>The blocks on a page (text, formulas…), top to bottom, without opening it on screen.</summary>
    public List<BlockContent> BlocksOf(string pageId)
    {
        Flush();
        var list = new List<(float Y, float X, BlockContent C)>();
        lock (_dbLock)
        {
            using var cmd = Command(_db, null,
                "SELECT content, body FROM elements WHERE page_id = $p AND deleted = 0 AND type <> $t AND content IS NOT NULL",
                ("$p", pageId), ("$t", ElementStroke));
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                try
                {
                    var c = BlockCodec.Decode((byte[])r.GetValue(0));
                    var pts = StrokeCodec.Decode((byte[])r.GetValue(1));
                    list.Add((pts.Count > 0 ? pts[0].Y : 0, pts.Count > 0 ? pts[0].X : 0, c));
                }
                catch (Exception ex) when (ex is FormatException or InvalidDataException) { }
            }
        }
        return list.OrderBy(b => b.Y).ThenBy(b => b.X).Select(b => b.C).ToList();
    }

    /// <summary>What a block contributes to search: typed text and LaTeX source.</summary>
    internal static string? SearchText(BlockContent c) => c switch
    {
        TextContent t => t.Text,
        MathContent m => m.Latex,
        CalcContent k => k.Source,
        PlotContent pl => pl.Source,
        SceneContent sc => Scenes.Title(sc.Scene) + "\n" + sc.Source,
        Graph3DContent g => g.Source,
        CodeContent cd => cd.Source,
        _ => null,
    };

    private void IndexElement(SqliteTransaction tx, string page, string elementId, string text) =>
        Exec(_db, tx, "INSERT INTO search(body, page_id, element_id, kind) VALUES ($b, $p, $e, 'block')",
            ("$b", text), ("$p", page), ("$e", elementId));

    private void IndexPageTitle(SqliteTransaction tx, string page, string title, string tags)
    {
        Exec(_db, tx, "DELETE FROM search WHERE page_id = $p AND kind = 'page'", ("$p", page));
        Exec(_db, tx, "INSERT INTO search(body, page_id, element_id, kind) VALUES ($b, $p, NULL, 'page')",
            ("$b", tags.Length > 0 ? title + "\n" + tags : title), ("$p", page));
    }

    /// <summary>Adds the text of imported PDF pages to search, one row per page block. Written with the next batch.</summary>
    public void IndexPdfText(string pageId, IReadOnlyList<(Guid ElementId, string Text)> pages)
    {
        var rows = pages.Where(p => !string.IsNullOrWhiteSpace(p.Text)).Select(p => (Key(p.ElementId), p.Text)).ToList();
        if (rows.Count == 0) return;
        Enqueue(tx =>
        {
            using var cmd = Command(_db, tx, "INSERT INTO search(body, page_id, element_id, kind) VALUES ($b, $p, $e, 'pdf')", ("$p", pageId));
            var pb = Param(cmd, "$b"); var pe = Param(cmd, "$e");
            foreach (var (id, text) in rows) { pb.Value = text; pe.Value = id; cmd.ExecuteNonQuery(); }
        });
    }

    /// <summary>
    /// Finds pages whose title, tags, text, LaTeX or PDF text contain every word typed (prefixes count, so
    /// "defl" finds "deflection"). Matches in the snippet are wrapped in <see cref="HitStart"/> and <see cref="HitEnd"/>.
    /// </summary>
    public List<SearchHit> Search(string query, int limit = 50)
    {
        var words = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(w => new string(w.Where(c => char.IsLetterOrDigit(c) || c is '\\' or '_').ToArray()).Trim('\\'))
            .Where(w => w.Length > 0).ToList();
        var hits = new List<SearchHit>();
        if (words.Count == 0) return hits;
        string match = string.Join(" AND ", words.Select(w => "\"" + w.Replace("\"", "") + "\"*"));
        Flush(); // include what was written in the last quarter second
        lock (_dbLock)
        {
            using var cmd = Command(_db, null, $"""
                SELECT s.page_id, p.title, sec.title, s.element_id, s.kind, snippet(search, 0, '{HitStart}', '{HitEnd}', '…', 12)
                FROM search s
                JOIN pages p ON p.id = s.page_id
                JOIN sections sec ON sec.id = p.section_id
                LEFT JOIN elements e ON e.id = s.element_id
                WHERE search MATCH $q AND (s.element_id IS NULL OR s.kind = 'ink' OR e.deleted = 0)
                ORDER BY rank
                LIMIT $n
                """, ("$q", match), ("$n", limit));
            try
            {
                using var r = cmd.ExecuteReader();
                while (r.Read())
                    hits.Add(new SearchHit(r.GetString(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3), r.GetString(4), r.GetString(5)));
            }
            catch (SqliteException ex)
            {
                Trace.WriteLine($"Search failed for '{match}': {ex.Message}");
            }
        }
        return hits;
    }

    /// <summary>A notebook file always has its notebook row (older files got it with their first page).</summary>
    private void EnsureNotebook()
    {
        lock (_dbLock)
        {
            if (Scalar(_db, null, "SELECT id FROM notebooks LIMIT 1") is null) OpenLastPage();
        }
    }
}
