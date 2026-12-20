using System.Numerics;
using Squagle.Ink;
using Squagle.Storage;
using Xunit;

namespace Squagle.Core.Tests;

public class InkSearchTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), "squagle-ink-" + Guid.NewGuid().ToString("N") + ".squagle");

    public void Dispose()
    {
        foreach (var f in new[] { _file, _file + "-wal", _file + "-shm" }) if (File.Exists(f)) File.Delete(f);
    }

    private static Stroke Ink(float x, float y)
    {
        var s = new Stroke(0xFFFFFFFF, 2, false);
        s.Add(new InkPoint(x, y, 0.5f));
        s.Add(new InkPoint(x + 30, y + 10, 0.5f));
        return s;
    }

    [Fact]
    public void HandwritingIsFoundWithAlternatesAndHighlightsTheWord()
    {
        using var store = NotebookStore.Open(_file);
        var page = store.OpenLastPage();
        var doc = new InkDocument();
        store.Attach(page.Id, doc);
        var strokes = new[] { Ink(10, 10), Ink(60, 12), Ink(10, 80) };
        doc.Add(strokes);
        doc.Commit(new AddOp(strokes));
        store.Flush();

        Assert.Contains(page.Id, store.PagesNeedingInkIndex());
        Assert.Equal(3, store.HandwritingOf(page.Id).Count);
        string sig = store.InkSignature(page.Id);
        store.IndexInk(page.Id,
        [
            new(new RectF(10, 10, 40, 20), "shear", ["sheer", "shea"]),
            new(new RectF(60, 12, 40, 20), "force", ["farce"]),
            new(new RectF(10, 80, 40, 20), "moment", []),
        ], sig);
        store.Flush();
        Assert.DoesNotContain(page.Id, store.PagesNeedingInkIndex());

        var hit = Assert.Single(store.Search("shear force"));
        Assert.Equal("ink", hit.Kind);
        Assert.Single(store.Search("sheer")); // an alternate reading
        var words = InkLines.Matching(hit.ElementId, "force");
        Assert.Equal("force", Assert.Single(words).Text);
        Assert.Equal(60, words[0].Box.X);
        Assert.Single(store.Search("moment"));

        // New ink makes the page stale again; re-indexing replaces the old rows.
        doc.Add(Ink(200, 200));
        doc.Commit(new AddOp(new[] { doc.Strokes[^1] }));
        store.Flush();
        Assert.Contains(page.Id, store.PagesNeedingInkIndex());
        store.IndexInk(page.Id, [new(new RectF(10, 10, 40, 20), "torque", [])], store.InkSignature(page.Id));
        store.Flush();
        Assert.Empty(store.Search("shear"));
        Assert.Single(store.Search("torque"));
    }

    [Fact]
    public void WordsGroupIntoLines()
    {
        var lines = InkLines.Group(
        [
            new(new RectF(100, 12, 40, 20), "b", []),
            new(new RectF(10, 10, 40, 20), "a", []),
            new(new RectF(10, 60, 40, 20), "c", []),
        ]);
        Assert.Equal(2, lines.Count);
        Assert.Equal(["a", "b"], lines[0].Select(w => w.Text));
        var round = InkLines.Decode(InkLines.Encode(lines[0]));
        Assert.Equal("b", round[1].Text);
        Assert.Equal(100, round[1].Box.X);
    }
}
