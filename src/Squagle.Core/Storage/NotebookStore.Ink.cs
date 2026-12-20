using System.Globalization;
using Microsoft.Data.Sqlite;
using Squagle.Ink;

namespace Squagle.Storage;

/// <summary>One handwritten word as Windows read it, with the other readings it offered.</summary>
public sealed record InkWord(RectF Box, string Text, IReadOnlyList<string> Alternates);

/// <summary>
/// Handwriting search (v0.17 part F): Windows' handwriting recogniser (English) reads each page in the background,
/// and the words, with their alternates, go into the same search index as typed text. One row per written line, so
/// several words match together; the row remembers each word's box, so opening a result highlights the word.
/// </summary>
public sealed partial class NotebookStore
{
    private static void EnsureInkIndex(SqliteConnection db) =>
        Exec(db, null, "CREATE TABLE IF NOT EXISTS ink_index(page_id TEXT PRIMARY KEY, signature TEXT NOT NULL)");

    private const string InkSignatureSql = """
        SELECT COUNT(*) || ':' || IFNULL(MAX(z), 0) || ':' || CAST(IFNULL(SUM(min_x + 3 * min_y + 7 * max_x + 11 * max_y), 0) AS INTEGER)
        FROM elements WHERE page_id = $p AND deleted = 0 AND type = 1 AND (flags & 7) = 0
        """;

    /// <summary>What the page's handwriting looks like now; the index is redone when it changes.</summary>
    public string InkSignature(string pageId)
    {
        lock (_dbLock)
        {
            return Convert.ToString(Scalar(_db, null, InkSignatureSql, ("$p", pageId)), CultureInfo.InvariantCulture) ?? "";
        }
    }

    /// <summary>Pages whose handwriting changed since it was last read (or was never read).</summary>
    public List<string> PagesNeedingInkIndex(int limit = 50)
    {
        Flush();
        var result = new List<string>();
        lock (_dbLock)
        {
            var pages = new List<string>();
            using (var cmd = Command(_db, null, "SELECT id FROM pages ORDER BY modified DESC"))
            using (var r = cmd.ExecuteReader())
                while (r.Read()) pages.Add(r.GetString(0));
            foreach (var id in pages)
            {
                string now = Convert.ToString(Scalar(_db, null, InkSignatureSql, ("$p", id)), CultureInfo.InvariantCulture) ?? "";
                string? was = Scalar(_db, null, "SELECT signature FROM ink_index WHERE page_id = $p", ("$p", id)) as string;
                if (now == was || was is null && now.StartsWith("0:")) continue;
                result.Add(id);
                if (result.Count >= limit) break;
            }
        }
        return result;
    }

    /// <summary>The plain handwriting on a page (no shapes, highlighter or blocks), for reading in the background.</summary>
    public List<List<InkPoint>> HandwritingOf(string pageId)
    {
        Flush();
        var list = new List<List<InkPoint>>();
        lock (_dbLock)
        {
            using var cmd = Command(_db, null,
                "SELECT body FROM elements WHERE page_id = $p AND deleted = 0 AND type = 1 AND (flags & 7) = 0 ORDER BY z", ("$p", pageId));
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                try { list.Add(StrokeCodec.Decode((byte[])r.GetValue(0)).ToList()); }
                catch (Exception ex) when (ex is FormatException or InvalidDataException) { }
            }
        }
        return list;
    }

    /// <summary>Replaces a page's handwriting rows in the search index. Written with the next batch.</summary>
    public void IndexInk(string pageId, IReadOnlyList<InkWord> words, string signature)
    {
        var lines = InkLines.Group(words);
        Enqueue(tx =>
        {
            Exec(_db, tx, "DELETE FROM search WHERE page_id = $p AND kind = 'ink'", ("$p", pageId));
            foreach (var line in lines)
            {
                var body = string.Join(" ", line.Select(w => w.Text))
                    + " " + string.Join(" ", line.SelectMany(w => w.Alternates).Distinct(StringComparer.OrdinalIgnoreCase));
                Exec(_db, tx, "INSERT INTO search(body, page_id, element_id, kind) VALUES ($b, $p, $e, 'ink')",
                    ("$b", body.Trim()), ("$p", pageId), ("$e", InkLines.Encode(line)));
            }
            Exec(_db, tx, "INSERT INTO ink_index(page_id, signature) VALUES ($p, $s) ON CONFLICT(page_id) DO UPDATE SET signature = $s",
                ("$p", pageId), ("$s", signature));
        });
    }
}

/// <summary>Groups recognised words into written lines and packs their boxes into the search row.</summary>
public static class InkLines
{
    public const string Prefix = "ink:";

    /// <summary>Words whose middles sit within about half a line height of each other share a line, left to right.</summary>
    public static List<List<InkWord>> Group(IReadOnlyList<InkWord> words)
    {
        var lines = new List<List<InkWord>>();
        foreach (var w in words.Where(w => w.Text.Trim().Length > 0).OrderBy(w => w.Box.Y + w.Box.Height / 2))
        {
            float mid = w.Box.Y + w.Box.Height / 2;
            var line = lines.LastOrDefault();
            if (line is not null)
            {
                float lineMid = line.Average(x => x.Box.Y + x.Box.Height / 2);
                float h = MathF.Max(line.Average(x => x.Box.Height), w.Box.Height);
                if (MathF.Abs(mid - lineMid) < 0.6f * h) { line.Add(w); continue; }
            }
            lines.Add([w]);
        }
        foreach (var l in lines) l.Sort((a, b) => a.Box.X.CompareTo(b.Box.X));
        return lines;
    }

    /// <summary>"ink:" then each word as x,y,w,h=word/alternate/... separated by |.</summary>
    public static string Encode(IEnumerable<InkWord> line) => Prefix + string.Join("|", line.Select(w =>
        string.Create(CultureInfo.InvariantCulture, $"{w.Box.X:0},{w.Box.Y:0},{w.Box.Width:0},{w.Box.Height:0}=")
        + string.Join("/", new[] { w.Text }.Concat(w.Alternates).Select(t => t.Replace("|", "").Replace("/", "")))));

    public static List<InkWord> Decode(string? elementId)
    {
        var list = new List<InkWord>();
        if (elementId is null || !elementId.StartsWith(Prefix)) return list;
        foreach (var part in elementId[Prefix.Length..].Split('|'))
        {
            int eq = part.IndexOf('=');
            if (eq < 0) continue;
            var n = part[..eq].Split(',').Select(v => float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : float.NaN).ToArray();
            if (n.Length != 4 || n.Any(float.IsNaN)) continue;
            var texts = part[(eq + 1)..].Split('/');
            list.Add(new InkWord(new RectF(n[0], n[1], n[2], n[3]), texts[0], texts.Skip(1).ToList()));
        }
        return list;
    }

    /// <summary>The words of a hit that a search matched: any reading starts with any word typed.</summary>
    public static List<InkWord> Matching(string? elementId, string query)
    {
        var typed = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(q => new string(q.Where(char.IsLetterOrDigit).ToArray())).Where(q => q.Length > 0).ToList();
        return Decode(elementId).Where(w => new[] { w.Text }.Concat(w.Alternates)
            .Any(t => typed.Any(q => t.StartsWith(q, StringComparison.OrdinalIgnoreCase)))).ToList();
    }
}
