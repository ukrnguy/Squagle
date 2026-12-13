using System.Diagnostics;
using System.Numerics;
using Microsoft.Data.Sqlite;
using Squagle.Ink;
using Squagle.Pages;
using Squagle.Pdf;
using Squagle.Storage;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using Xunit.Abstractions;

namespace Squagle.Tests;

public sealed class LibraryTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "squagle-library-" + Guid.NewGuid().ToString("N"));
    private string File => Path.Combine(_dir, "Test.sqn");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static Stroke AddText(InkDocument doc, string text, float y = 100)
    {
        var b = Stroke.CreateBlock(new TextContent(text, 18, 400, 24), new Vector2(50, y), 0xFFFFFFFF);
        doc.Add(b);
        doc.Commit(new AddOp(new[] { b }));
        return b;
    }

    [Fact]
    public void Paper_change_applies_to_a_section_and_keeps_each_pages_other_settings()
    {
        using var store = NotebookStore.Open(File);
        var first = store.OpenLastPage();
        var s = store.CreateSection("Statics");
        var a = store.CreatePage(s.Id, "A", PageSettings.Default with { Template = PageTemplate.Cornell });
        var b = store.CreatePage(s.Id, "B", PageSettings.Default with { Pattern = PaperPattern.Dots });
        int n = store.ApplySettings(s.Id, p => p with { Size = PaperSize.A4 });
        store.Flush();
        Assert.Equal(2, n);
        Assert.Equal(PaperSize.A4, store.GetPage(a.Id)!.Settings.Size);
        Assert.Equal(PageTemplate.Cornell, store.GetPage(a.Id)!.Settings.Template);
        Assert.Equal(PaperPattern.Dots, store.GetPage(b.Id)!.Settings.Pattern);
        Assert.NotEqual(PaperSize.A4, store.GetPage(first.Id)!.Settings.Size); // other section untouched
        Assert.Equal(3, store.ApplySettings(null, p => p with { Template = PageTemplate.ProblemSet }));
    }

    [Fact]
    public void Sections_and_pages_can_be_made_renamed_moved_and_deleted()
    {
        using var store = NotebookStore.Open(File);
        var first = store.OpenLastPage();
        var notes = store.Sections().Single();
        var statics = store.CreateSection("ENGG 130 Statics");
        Assert.Equal(new[] { "Notes", "ENGG 130 Statics" }, store.Sections().Select(s => s.Title));

        var a = store.CreatePage(statics.Id, "Lecture 1", PageSettings.Default with { Template = PageTemplate.Cornell });
        var c = store.CreatePage(statics.Id, "Lecture 3", PageSettings.Default);
        var b = store.CreatePage(statics.Id, "Lecture 2", PageSettings.Default, afterPageId: a.Id);
        Assert.Equal(new[] { "Lecture 1", "Lecture 2", "Lecture 3" }, store.Pages(statics.Id).Select(p => p.Title));
        Assert.Equal(PageTemplate.Cornell, store.GetPage(a.Id)!.Settings.Template);

        store.RenamePage(c.Id, "Lecture 3: trusses");
        store.SetTags(c.Id, "#midterm, trusses midterm");
        var info = store.GetPageInfo(c.Id)!;
        Assert.Equal("Lecture 3: trusses", info.Title);
        Assert.Equal("midterm trusses", info.Tags);

        store.MovePage(c.Id, statics.Id, null);
        Assert.Equal("Lecture 3: trusses", store.Pages(statics.Id)[0].Title);
        store.MovePage(first.Id, statics.Id, b.Id);
        Assert.Empty(store.Pages(notes.Id));
        Assert.Equal(first.Id, store.Pages(statics.Id)[^1].Id);

        store.MoveSection(statics.Id, -1);
        Assert.Equal("ENGG 130 Statics", store.Sections()[0].Title);

        var doc = new InkDocument();
        store.Attach(b.Id, doc);
        AddText(doc, "moment of inertia");
        Assert.Throws<InvalidOperationException>(() => store.DeletePage(b.Id));
        store.Detach();
        store.DeletePage(b.Id);
        Assert.Null(store.GetPage(b.Id));
        Assert.Empty(store.Search("inertia"));

        store.DeleteSection(notes.Id);
        Assert.Single(store.Sections());
    }

    [Fact]
    public void Search_finds_text_formulas_titles_and_tags()
    {
        using var store = NotebookStore.Open(File);
        var page = store.OpenLastPage();
        store.RenamePage(page.Id, "Beam bending");
        store.SetTags(page.Id, "midterm");
        var doc = new InkDocument();
        store.Attach(page.Id, doc);
        var text = AddText(doc, "The maximum deflection of a cantilever is at the free end.");
        var math = Stroke.CreateBlock(new MathContent(@"\delta = \frac{PL^3}{3EI}", 22, 120, 50), new Vector2(50, 200), 0xFFFF7A1A);
        doc.Add(math);
        doc.Commit(new AddOp(new[] { math }));

        var hit = Assert.Single(store.Search("defl canti"));
        Assert.Equal(page.Id, hit.PageId);
        Assert.Equal(text.Id.ToString("N"), hit.ElementId);
        Assert.Contains(NotebookStore.HitStart + "deflection" + NotebookStore.HitEnd, hit.Snippet);
        Assert.Equal(math.Id.ToString("N"), Assert.Single(store.Search(@"\frac")).ElementId);
        Assert.Equal("page", Assert.Single(store.Search("bending")).Kind);
        Assert.Single(store.Search("midterm"));
        Assert.Empty(store.Search("torsion"));
        Assert.Empty(store.Search("\"*)("));

        // Erased text stops matching; undo brings it back.
        doc.Remove(text);
        doc.Commit(new EraseOp(new[] { text }));
        Assert.Empty(store.Search("cantilever"));
        doc.Undo();
        Assert.Single(store.Search("cantilever"));

        // An edit replaces the old words.
        var edited = text.WithContent(new TextContent("Torsion of shafts", 18, 400, 24));
        doc.Remove(text);
        doc.Add(edited);
        doc.Commit(new ReplaceOp(new[] { text }, new[] { edited }));
        Assert.Empty(store.Search("cantilever"));
        Assert.Single(store.Search("torsion"));
    }

    /// <summary>M4 finish test: search over 1,000 pages answers in under 200 ms.</summary>
    [Fact]
    public void Search_over_1000_pages_is_fast()
    {
        string[] vocab = ["force", "moment", "beam", "truss", "stress", "strain", "torque", "shear", "load", "support",
                          "integral", "matrix", "vector", "circuit", "voltage", "current", "energy", "heat", "flow", "pressure"];
        var rng = new Random(7);
        using var store = NotebookStore.Open(File);
        store.OpenLastPage();
        var section = store.Sections()[0];
        var doc = new InkDocument();
        for (int i = 0; i < 1000; i++)
        {
            var page = store.CreatePage(section.Id, $"Page {i}", PageSettings.Default);
            store.Attach(page.Id, doc);
            for (int k = 0; k < 3; k++)
            {
                string text = string.Join(' ', Enumerable.Range(0, 60).Select(_ => vocab[rng.Next(vocab.Length)]));
                if (i == 777 && k == 1) text += " Castigliano";
                AddText(doc, text, 100 + k * 40);
            }
        }
        store.Detach();

        store.Search("warm up");
        var times = new List<double>();
        foreach (var q in new[] { "beam shear", "Castigliano", "vol", "matrix vector integral", "nothinglikethis", "stress" })
        {
            var sw = Stopwatch.StartNew();
            var hits = store.Search(q);
            times.Add(sw.Elapsed.TotalMilliseconds);
            if (q == "Castigliano") Assert.Equal("Page 777", Assert.Single(hits).PageTitle);
        }
        output.WriteLine($"Search over 1,000 pages: {string.Join(", ", times.Select(t => $"{t:0.0} ms"))}");
        Assert.True(times.Max() < 200, $"Slowest query took {times.Max():0} ms");
    }

    private static byte[] MakePdf(int pages)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        for (int i = 0; i < pages; i++)
        {
            var page = builder.AddPage(PageSize.Letter);
            page.AddText($"Chapter {i / 30 + 1} page {i + 1}", 14, new PdfPoint(72, 700), font);
            page.AddText(i == 249 ? "Mohr circle for plane stress" : "Equilibrium of rigid bodies", 11, new PdfPoint(72, 680), font);
        }
        return builder.Build();
    }

    /// <summary>M4 finish test (Core half): a 300-page PDF's sizes and text are read quickly, and its text is searchable.</summary>
    [Fact]
    public void A_300_page_pdf_is_read_and_searchable()
    {
        var pdf = MakePdf(300);
        var sw = Stopwatch.StartNew();
        var sizes = PdfText.PageSizes(pdf);
        double sizesMs = sw.Elapsed.TotalMilliseconds;
        sw.Restart();
        var texts = PdfText.PagesText(pdf).ToList();
        double textMs = sw.Elapsed.TotalMilliseconds;
        output.WriteLine($"300-page PDF: sizes {sizesMs:0} ms, text {textMs:0} ms");
        Assert.Equal(300, sizes.Count);
        Assert.Equal(612, sizes[0].Width, 1);
        Assert.Contains("Mohr circle", texts[249]);
        Assert.True(sizesMs + textMs < 10_000);

        using var store = NotebookStore.Open(File);
        var page = store.OpenLastPage();
        var doc = new InkDocument();
        store.Attach(page.Id, doc);
        string asset = store.Put(pdf, "application/pdf");
        var blocks = sizes.Select((s, i) => Stroke.CreateBlock(new PdfPageContent(asset, i, 816, 1056), new Vector2(0, i * 1080), 0xFFFFFFFF)).ToList();
        doc.Add(blocks);
        doc.Commit(new AddOp(blocks));
        store.IndexPdfText(page.Id, blocks.Select((b, i) => (b.Id, texts[i])).ToList());
        var hit = Assert.Single(store.Search("mohr"));
        Assert.Equal("pdf", hit.Kind);
        Assert.Equal(blocks[249].Id.ToString("N"), hit.ElementId);
        Assert.Equal(pdf, store.Load(asset));
    }

    [Fact]
    public void Format_2_notebooks_are_upgraded_and_indexed()
    {
        using (var store = NotebookStore.Open(File))
        {
            var doc = new InkDocument();
            store.Attach(store.OpenLastPage().Id, doc);
            AddText(doc, "Kirchhoff voltage law");
        }
        using (var db = new SqliteConnection($"Data Source={File};Pooling=False"))
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = """
                DROP TABLE search;
                ALTER TABLE pages DROP COLUMN template; ALTER TABLE pages DROP COLUMN tags; ALTER TABLE pages DROP COLUMN thumb;
                ALTER TABLE notebooks DROP COLUMN color;
                PRAGMA user_version = 2;
                """;
            cmd.ExecuteNonQuery();
        }
        using (var store = NotebookStore.Open(File))
        {
            Assert.Single(store.Search("kirchhoff"));
            Assert.Single(store.Search("untitled"));
            var page = store.OpenLastPage();
            Assert.Equal(PageTemplate.None, page.Settings.Template);
            store.SaveThumbnail(page.Id, [1, 2, 3]);
            store.Flush();
            Assert.Equal(new byte[] { 1, 2, 3 }, store.LoadThumbnail(page.Id));
        }
    }
}

public sealed class LibraryFolderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "squagle-folder-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public void Notebooks_are_found_created_and_searched_together()
    {
        using (var lib = new Library(_dir))
        {
            Assert.Equal("My notebook", Path.GetFileNameWithoutExtension(Assert.Single(lib.NotebookFiles())));
            var statics = lib.CreateNotebook("ENGG 130: Statics");
            Assert.Equal("ENGG 130: Statics", statics.NotebookTitle);
            Assert.Equal("ENGG 130- Statics.sqn", Path.GetFileName(statics.FilePath));
            Assert.NotSame(statics, lib.CreateNotebook("ENGG 130: Statics"));
            Assert.Equal(3, lib.Notebooks().Count);

            statics.RenamePage(statics.OpenLastPage().Id, "Trusses");
            var mine = lib.Notebooks().Single(n => n.NotebookTitle == "My notebook");
            mine.RenamePage(mine.OpenLastPage().Id, "Truss lab");
            Assert.Equal(2, lib.Search("truss").Count);
        }
        using (var lib = new Library(_dir)) Assert.Equal(3, lib.NotebookFiles().Count);
    }

    [Fact]
    public void Session_round_trips_and_survives_damage()
    {
        string path = Path.Combine(_dir, "session.json");
        var s = new SessionState(new List<TabState> { new("a.sqn", "p1"), new("b.sqn", "p2") }, 1, true);
        s.Save(path);
        var back = SessionState.Load(path);
        Assert.Equal(s.Tabs, back.Tabs);
        Assert.Equal(1, back.Active);
        Assert.True(back.RailCollapsed);
        System.IO.File.WriteAllText(path, "{ not json");
        Assert.Empty(SessionState.Load(path).Tabs);
    }
}
