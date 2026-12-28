using System.Reflection;
using Microsoft.Data.Sqlite;
using Squagle.Ink;
using Squagle.Pages;
using Squagle.Storage;
using static Squagle.Tests.ModelTests;

namespace Squagle.Tests;

/// <summary>What happens to notes when a save, a restore or a page goes badly.</summary>
public sealed class SaveSafetyTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "squagle-tests-" + Guid.NewGuid().ToString("N"));
    private string Notebook => Path.Combine(_dir, "Test.sqn");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static void Write(InkDocument doc, Stroke s)
    {
        doc.Add(s);
        doc.Commit(new AddOp(new[] { s }));
    }

    private static void Sql(NotebookStore store, string sql)
    {
        var db = (SqliteConnection)typeof(NotebookStore).GetField("_db", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(store)!;
        using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private void SqlFromOutside(string sql)
    {
        using var db = new SqliteConnection($"Data Source={Notebook};Pooling=False");
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    [Fact]
    public void Leaving_a_page_that_cannot_be_saved_keeps_it_attached()
    {
        using var store = NotebookStore.Open(Notebook);
        var page = store.OpenLastPage();
        var doc = new InkDocument();
        store.Attach(page.Id, doc);
        Sql(store, "PRAGMA query_only = ON"); // every write fails, as on a full disk
        Write(doc, Line(0, 0));
        Assert.Throws<SqliteException>(store.Detach);
        Assert.Equal(page.Id, store.AttachedPage);

        Write(doc, Line(0, 20)); // still listened to
        Sql(store, "PRAGMA query_only = OFF");
        store.Detach();
        Assert.Null(store.AttachedPage);
        var again = new InkDocument();
        store.Attach(page.Id, again);
        Assert.Equal(2, again.Strokes.Count);
    }

    [Fact]
    public void One_change_the_file_refuses_does_not_block_the_others()
    {
        using var store = NotebookStore.Open(Notebook);
        var first = store.OpenLastPage();
        var section = store.Sections()[0].Id;
        var ghost = store.CreatePage(section, "Ghost", PageSettings.Default);
        var doc = new InkDocument();
        store.Attach(ghost.Id, doc);
        SqlFromOutside($"PRAGMA foreign_keys = OFF; DELETE FROM pages WHERE id = '{ghost.Id}'");
        var skipped = new List<Exception>();
        store.ChangeSkipped += e => { lock (skipped) skipped.Add(e); };

        Write(doc, Line(0, 0)); // its page is gone, so the notebook refuses it
        store.SaveSettings(first.Id, PageSettings.Default with { Size = PaperSize.A4 });
        store.Flush();
        SpinWait.SpinUntil(() => { lock (skipped) return skipped.Count > 0; }, 5000);

        Assert.Single(skipped);
        Assert.Equal(0, store.Pending);
        Assert.Equal(PaperSize.A4, store.GetPage(first.Id)!.Settings.Size);
    }

    [Fact]
    public void A_damaged_item_is_skipped_and_the_page_still_opens()
    {
        string pageId;
        using (var store = NotebookStore.Open(Notebook))
        {
            pageId = store.OpenLastPage().Id;
            var doc = new InkDocument();
            store.Attach(pageId, doc);
            Write(doc, Line(0, 0));
            Write(doc, Stroke.CreateBlock(new CalcContent("P = 6 kN", 14, 100, 40), default, 0xFFFFFFFF));
        }
        // A string length that can't be right, inside an otherwise fine block.
        SqlFromOutside("UPDATE elements SET content = substr(content, 1, 10) || x'0000604100FFFFFFFF7F' WHERE content IS NOT NULL");
        using (var store = NotebookStore.Open(Notebook))
        {
            var doc = new InkDocument();
            store.Attach(pageId, doc);
            Assert.Single(doc.Strokes);
        }
    }

    [Fact]
    public void A_restore_that_fails_puts_every_notebook_back()
    {
        string lib = Path.Combine(_dir, "lib"), source = Path.Combine(_dir, "source");
        Directory.CreateDirectory(lib);
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(lib, "A.sqn"), "mine");
        File.WriteAllText(Path.Combine(lib, "B.sqn"), "also mine");
        Directory.CreateDirectory(Path.Combine(lib, "C.sqn")); // a folder where the copy has to go
        File.WriteAllText(Path.Combine(source, "A.sqn"), "older");
        File.WriteAllText(Path.Combine(source, "C.sqn"), "older");
        var plan = new Backups(Path.Combine(_dir, "backups"));
        plan.ScheduleRestore(source);

        Assert.ThrowsAny<Exception>(() => plan.ApplyPendingRestore(lib, new DateTime(2026, 12, 26)));

        Assert.Equal("mine", File.ReadAllText(Path.Combine(lib, "A.sqn")));
        Assert.Equal("also mine", File.ReadAllText(Path.Combine(lib, "B.sqn")));
        Assert.Null(plan.PendingRestore); // it doesn't fail again at every start
    }

    [Fact]
    public void An_export_leaves_out_the_empty_sheet_at_the_end()
    {
        var second = PageGeometry.PageRect(PaperSize.Letter, 1);
        Assert.Equal(1, PageGeometry.WrittenPageCount(PaperSize.Letter, float.NegativeInfinity));
        Assert.Equal(1, PageGeometry.WrittenPageCount(PaperSize.Letter, 500));
        Assert.Equal(2, PageGeometry.WrittenPageCount(PaperSize.Letter, second.Y + 10));
        // Ink in the gap below a sheet still belongs to that sheet.
        Assert.Equal(1, PageGeometry.WrittenPageCount(PaperSize.Letter, second.Y - 1));
    }
}
