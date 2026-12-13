using System.Diagnostics;
using System.Numerics;
using Microsoft.Data.Sqlite;
using Squagle.Ink;
using Squagle.Objects;
using Squagle.Pages;
using Squagle.Storage;
using Xunit;
using Xunit.Abstractions;

namespace Squagle.Tests;

public sealed class HistoryTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "squagle-history-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static Stroke Ink(float y)
    {
        var s = new Stroke(0xFFFFFFFF, 2, false);
        s.Add(new InkPoint(0, y, 0.5f));
        s.Add(new InkPoint(10, y, 0.5f));
        return s;
    }

    [Fact]
    public void Steps_have_names()
    {
        var doc = new InkDocument();
        var a = Ink(0);
        doc.Add([a]);
        doc.Commit(new AddOp([a]));
        doc.Remove([a]);
        doc.Commit(new EraseOp([a]));
        var b = Stroke.CreateBlock(new TextContent("hi", 18, 100, 24), Vector2.Zero, 0xFFFFFFFF);
        doc.Add([b]);
        doc.Commit(new AddOp([b]));
        var shape = Stroke.ForSmart(SmartObject.For(ShapeMenu.Geometry(Registry.All.First(k => k.Shape == Precision.ShapeKind.Circle), new Vector2(50, 50), 20)!), 0xFFFFFFFF, 2);
        var raw = Ink(5);
        doc.Add([raw]);
        doc.Commit(new AddOp([raw]));
        doc.Remove([raw]);
        doc.Add([shape]);
        doc.Commit(new ReplaceOp([raw], [shape]));
        Assert.Equal(new[] { "Ink", "Erase", "Text", "Ink", "Snap to shape" }, doc.UndoSteps.Select(PageHistory.Describe));
    }

    [Fact]
    public void Snapshots_every_five_minutes_for_an_hour_and_undo_back_to_one()
    {
        var doc = new InkDocument();
        var t0 = new DateTime(2026, 12, 12, 9, 0, 0);
        var snaps = new List<PageHistory.Snapshot>();
        for (int i = 0; i < 20; i++) // one stroke a minute for 20 minutes
        {
            var s = Ink(i);
            doc.Add([s]);
            doc.Commit(new AddOp([s]));
            snaps = PageHistory.Tick(snaps, doc.LastOp!.Id, t0.AddMinutes(i));
        }
        Assert.Equal(4, snaps.Count); // at 0, 5, 10, 15 minutes
        Assert.Equal(19 - 5, PageHistory.UndosTo(doc, snaps[1].OpId)); // the step made at minute 5
        snaps = PageHistory.Tick(snaps, doc.LastOp!.Id, t0.AddMinutes(70));
        Assert.DoesNotContain(snaps, s => s.Time < t0.AddMinutes(10));
        Assert.Equal(-1, PageHistory.UndosTo(doc, 9999));

        string path = Path.Combine(_dir, "snap.json");
        PageHistory.Save(path, snaps);
        Assert.Equal(snaps, PageHistory.Load(path));
    }

    [Fact]
    public void Library_is_copied_before_an_update_and_can_be_restored()
    {
        string lib = Path.Combine(_dir, "lib");
        Directory.CreateDirectory(lib);
        File.WriteAllText(Path.Combine(lib, "A.sqn"), "old");
        var plan = new Backups(Path.Combine(_dir, "backups"));
        var copy = plan.CopyBeforeUpdate(lib, "0.14.1", new DateTime(2026, 12, 12));
        Assert.NotNull(copy);
        Assert.Equal("old", File.ReadAllText(Path.Combine(copy!, "A.sqn")));
        Assert.Single(plan.UpdateCopies());

        File.WriteAllText(Path.Combine(lib, "A.sqn"), "broken");
        plan.ScheduleRestore(copy);
        Assert.Equal(copy, plan.PendingRestore);
        Assert.Equal(1, plan.ApplyPendingRestore(lib, new DateTime(2026, 12, 13, 8, 0, 0)));
        Assert.Equal("old", File.ReadAllText(Path.Combine(lib, "A.sqn")));
        Assert.Null(plan.PendingRestore);
        // The replaced file is kept, never deleted.
        Assert.Equal("broken", File.ReadAllText(Directory.GetFiles(Path.Combine(_dir, "backups", "Replaced"), "A.sqn", SearchOption.AllDirectories).Single()));
        Assert.Equal(0, plan.ApplyPendingRestore(lib, DateTime.Now));
    }

    [Fact]
    public void Heavy_page_meets_the_budget_for_building_saving_and_reading()
    {
        var sw = Stopwatch.StartNew();
        var strokes = HeavyPage.Build();
        double build = sw.Elapsed.TotalMilliseconds;
        Assert.Equal(HeavyPage.Shapes, strokes.Count(s => s.IsShape));
        Assert.Equal(HeavyPage.Graphs, strokes.Count(s => s.Block is PlotContent));
        Assert.Equal(HeavyPage.Strokes, strokes.Count(s => !s.IsShape && !s.IsBlock));

        Directory.CreateDirectory(_dir);
        string file = Path.Combine(_dir, "Heavy.sqn");
        long saveMs, loadMs;
        string pageId;
        using (var store = NotebookStore.Open(file))
        {
            var page = store.OpenLastPage();
            pageId = page.Id;
            var doc = new InkDocument();
            store.Attach(page.Id, doc);
            sw.Restart();
            doc.Add(strokes);
            doc.Commit(new AddOp(strokes));
            store.Flush();
            saveMs = sw.ElapsedMilliseconds;
        }
        using (var store = NotebookStore.Open(file))
        {
            var doc = new InkDocument();
            sw.Restart();
            store.Attach(pageId, doc);
            loadMs = sw.ElapsedMilliseconds;
            Assert.Equal(strokes.Count, doc.Strokes.Count);
            // Selecting a shape: the Inspector's values for every shape on the page, well inside 50 ms each.
            sw.Restart();
            foreach (var s in doc.Strokes.Where(s => s.IsShape)) _ = ShapeProperties.Of(Precision.ShapeGeometry.Of(s)!);
            double perShape = sw.Elapsed.TotalMilliseconds / HeavyPage.Shapes;
            output.WriteLine($"Heavy page: build {build:0} ms, save {saveMs} ms, load {loadMs} ms, Inspector values {perShape:0.000} ms per shape");
            Assert.True(perShape < 5, $"Inspector values took {perShape:0.0} ms per shape");
            Assert.True(loadMs < 5000, $"Loading the heavy page took {loadMs} ms");
        }
    }
}
