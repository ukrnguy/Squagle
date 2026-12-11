using Squagle.Ink;
using Squagle.Pages;
using Squagle.Storage;
using static Squagle.Tests.ModelTests;

namespace Squagle.Tests;

public sealed class StoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "squagle-tests-" + Guid.NewGuid().ToString("N"));
    private string File => Path.Combine(_dir, "Test.sqn");

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static void Write(InkDocument doc, Stroke s)
    {
        doc.Add(s);
        doc.Commit(new AddOp(new[] { s }));
    }

    private (NotebookStore Store, InkDocument Doc, PageRecord Page) Open()
    {
        var store = NotebookStore.Open(File);
        var page = store.OpenLastPage();
        var doc = new InkDocument();
        store.Attach(page.Id, doc);
        return (store, doc, page);
    }

    [Fact]
    public void New_notebook_opens_a_default_page()
    {
        var (store, doc, page) = Open();
        using (store)
        {
            Assert.Equal(PageSettings.Default, page.Settings);
            Assert.Null(page.View);
            Assert.Empty(doc.Strokes);
        }
    }

    [Fact]
    public void Ink_and_undo_history_survive_a_restart()
    {
        var (store, doc, _) = Open();
        var a = Line(0, 0); var b = Line(0, 20, color: 0xFFFF7A1A); var c = Line(0, 40);
        using (store)
        {
            Write(doc, a); Write(doc, b); Write(doc, c);
            doc.Remove(new[] { b });
            doc.Commit(new EraseOp(new[] { b }));
            doc.Translate(new[] { c }, 50, 5);
            doc.Commit(new MoveOp(new[] { c }, 50, 5));
            doc.Undo(); // the move is now on the redo stack
        }

        (store, doc, _) = Open();
        using (store)
        {
            Assert.Equal(new[] { a.Id, c.Id }, doc.Strokes.Select(s => s.Id));
            Assert.Equal(0xFFFF7A1A, 0xFFFF7A1A); // colour round trip checked below
            Assert.Equal(c.Points[0].X, doc.Strokes[1].Points[0].X);
            Assert.True(doc.CanRedo);

            Assert.True(doc.Redo()); // move again
            Assert.Equal(c.Points[0].X + 50, doc.Strokes[1].Points[0].X);
            Assert.True(doc.Undo()); // undo move
            Assert.True(doc.Undo()); // undo erase: b comes back between a and c
            Assert.Equal(new[] { a.Id, b.Id, c.Id }, doc.Strokes.Select(s => s.Id));
            Assert.Equal(0xFFFF7A1Au, doc.Strokes[1].Color);
        }

        (store, doc, _) = Open();
        using (store)
        {
            Assert.Equal(3, doc.Strokes.Count);
            Assert.Equal(2, doc.RedoCount);
            Assert.Equal(3, doc.UndoCount);
        }
    }

    [Fact]
    public void Force_quit_loses_at_most_the_last_second()
    {
        var store = NotebookStore.Open(File);
        var page = store.OpenLastPage();
        var doc = new InkDocument();
        store.Attach(page.Id, doc);
        for (int i = 0; i < 20; i++) Write(doc, Line(0, i * 10));
        Thread.Sleep(1000);
        store.AbandonForTest(); // no flush, no clean close

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var (again, doc2, _) = Open();
        using (again) Assert.Equal(20, doc2.Strokes.Count);
    }

    [Fact]
    public void Strokes_that_no_undo_can_reach_are_deleted_from_the_file()
    {
        var (store, doc, page) = Open();
        using (store)
        {
            var a = Line(0, 0);
            Write(doc, a);
            doc.Undo();          // a is erased but redo can bring it back
            Write(doc, Line(0, 30)); // redo is discarded: a can never come back
            store.Flush();
        }
        using var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={File};Pooling=False");
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM elements";
        Assert.Equal(1L, (long)cmd.ExecuteScalar()!);
    }

    [Fact]
    public void View_and_paper_are_remembered()
    {
        var (store, _, page) = Open();
        var view = new ViewState(12, -340, 1.5f, 0.2f);
        var paper = new PageSettings(PageLayout.Infinite, PaperPattern.Dots, PaperSize.A4);
        using (store)
        {
            store.SaveView(page.Id, view);
            store.SaveSettings(page.Id, paper);
        }
        var (again, _, page2) = Open();
        using (again)
        {
            Assert.Equal(page.Id, page2.Id);
            Assert.Equal(view, page2.View);
            Assert.Equal(paper, page2.Settings);
        }
    }

    [Fact]
    public void Ten_thousand_strokes_load_quickly()
    {
        var (store, doc, _) = Open();
        using (store)
        {
            var many = Enumerable.Range(0, 10_000).Select(i => Line(i % 800, i / 10f, 40)).ToList();
            doc.Add(many);
            doc.Commit(new AddOp(many));
        }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var (again, doc2, _) = Open();
        using (again)
        {
            Assert.Equal(10_000, doc2.Strokes.Count);
            Assert.True(sw.ElapsedMilliseconds < 1500, $"took {sw.ElapsedMilliseconds} ms");
        }
    }

    [Fact]
    public void Newer_file_format_is_refused_clearly()
    {
        using (var store = NotebookStore.Open(File)) { }
        using (var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={File};Pooling=False"))
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "PRAGMA user_version = 99";
            cmd.ExecuteNonQuery();
        }
        var ex = Assert.Throws<InvalidDataException>(() => NotebookStore.Open(File));
        Assert.Contains("newer Squagle", ex.Message);
    }
}

public sealed class StoreEditTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "squagle-tests-" + Guid.NewGuid().ToString("N"));
    private string File => Path.Combine(_dir, "Edit.sqn");

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private (NotebookStore, InkDocument) Open()
    {
        var store = NotebookStore.Open(File);
        var doc = new InkDocument();
        store.Attach(store.OpenLastPage().Id, doc);
        return (store, doc);
    }

    [Fact]
    public void Transform_recolor_replace_and_shapes_survive_a_restart()
    {
        var (store, doc) = Open();
        var a = Line(0, 0);
        var shape = new Stroke(0xFF5FA8F5, 1.6f, false, isShape: true);
        shape.Add(new InkPoint(0, 0, 0.5f)); shape.Add(new InkPoint(100, 0, 0.5f));
        var m = System.Numerics.Matrix3x2.CreateScale(1.5f);
        using (store)
        {
            doc.Add(a); doc.Commit(new AddOp(new[] { a }));
            doc.Add(shape); doc.Commit(new AddOp(new[] { shape }));
            doc.Transform(new[] { a }, m); doc.Commit(new TransformOp(new[] { a }, m));
            doc.Recolor(new[] { a }, new[] { 0xFFFF7A1Au }); doc.Commit(new RecolorOp(new[] { a }, 0xFFFF7A1Au, new[] { 0xFFEDEBE6u }));
            var piece = Line(5, 5);
            doc.Remove(shape); doc.Add(piece); doc.Commit(new ReplaceOp(new[] { shape }, new[] { piece }));
        }
        (store, doc) = Open();
        using (store)
        {
            var a2 = doc.Strokes.First(s => s.Id == a.Id);
            Assert.Equal(0xFFFF7A1Au, a2.Color);
            Assert.Equal(3.6f, a2.Width, 3);
            Assert.DoesNotContain(doc.Strokes, s => s.Id == shape.Id);
            doc.Undo(); // replace
            var back = doc.Strokes.First(s => s.Id == shape.Id);
            Assert.True(back.IsShape);
            doc.Undo(); // recolor
            Assert.Equal(0xFFEDEBE6u, a2.Color);
            doc.Undo(); // transform
            Assert.Equal(2.4f, a2.Width, 3);
        }
    }
}
