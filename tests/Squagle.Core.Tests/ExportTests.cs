using System.Numerics;
using Microsoft.Data.Sqlite;
using Squagle.Export;
using Squagle.Ink;
using Squagle.Pages;
using Squagle.Storage;
using UglyToad.PdfPig;

namespace Squagle.Tests;

public sealed class ExportTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "squagle-export-" + Guid.NewGuid().ToString("N"));

    public ExportTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static Stroke Ink(params (float X, float Y)[] pts)
    {
        var s = new Stroke(Guid.NewGuid(), 0, 0xFFFFFFFF, 2, false, false);
        foreach (var (x, y) in pts) s.Add(new InkPoint(x, y, 0.5f));
        return s;
    }

    private NotebookStore NotebookWithInk(string name, int strokes)
    {
        var store = NotebookStore.Open(Path.Combine(_dir, name + NotebookPaths.Extension));
        var page = store.OpenLastPage();
        var doc = new InkDocument();
        store.Attach(page.Id, doc);
        for (int i = 0; i < strokes; i++)
        {
            var s = Ink((10, 10 + i), (100, 20 + i));
            doc.Add(s);
            doc.Commit(new AddOp(new[] { s }));
        }
        store.Detach();
        return store;
    }

    [Fact]
    public void Pdf_has_the_pages_sizes_and_vector_ink()
    {
        var pdf = new PdfWriter();
        var (w, h) = PageGeometry.SizeOf(PaperSize.Letter);
        var page = pdf.AddPage(w, h);
        var pixels = Enumerable.Repeat((byte)128, 4 * 4 * 4).ToArray();
        page.Image(PdfImage.FromBgra(pixels, 4, 4), 0, 0, w, h);
        int n = InkExport.WriteInk(page, new[] { Ink((10, 10), (200, 300), (400, 50)), Ink((5000, 5000), (5001, 5001)) }, new RectF(0, 0, w, h));
        Assert.Equal(1, n); // the far-away stroke is left out
        pdf.AddPage(w, h);
        var bytes = pdf.ToBytes();

        using var doc = PdfDocument.Open(bytes);
        Assert.Equal(2, doc.NumberOfPages);
        var p1 = doc.GetPage(1);
        Assert.Equal(612, p1.Width, 1); // Letter: 8.5 in x 72
        Assert.Equal(792, p1.Height, 1);
        Assert.Single(p1.GetImages());
        Assert.NotEmpty(p1.Paths); // the ink is vector paths, not a picture
    }

    [Fact]
    public void Print_colours_turn_white_ink_black_and_keep_hues()
    {
        Assert.Equal(0xFF000000u, InkExport.PrintColour(0xFFFFFFFF));
        Assert.Equal(0xFFFFFFFFu, InkExport.PrintColour(0xFF000000));
        uint orange = InkExport.PrintColour(0xFFFF7A1A);
        int r = (int)((orange >> 16) & 255), b = (int)(orange & 255);
        Assert.True(r > b, "orange stays warm");
    }

    [Fact]
    public void Backups_keep_14_days_and_8_weeks()
    {
        using var nb = NotebookWithInk("Course", 3);
        var backups = new Backups(Path.Combine(_dir, "Backups"));
        var start = new DateTime(2026, 9, 1, 9, 0, 0);
        for (int d = 0; d < 80; d++) backups.Run(new[] { nb }, start.AddDays(d));
        Assert.Equal(14, backups.List().Count);
        Assert.Equal(8, backups.List(weekly: true).Count);
        Assert.Equal(Backups.DayName(start.AddDays(79)), backups.List()[0].Name);

        // Same day again: nothing new is written.
        Assert.Empty(backups.Run(new[] { nb }, start.AddDays(79).AddHours(3)));

        // A backup is a complete notebook that opens on its own.
        string copy = Path.Combine(backups.List()[0].Path, "Course.sqn");
        using var restored = NotebookStore.Open(copy);
        var page = restored.OpenLastPage();
        var doc = new InkDocument();
        restored.Attach(page.Id, doc);
        Assert.Equal(3, doc.Strokes.Count);
        restored.Detach();
    }

    [Fact]
    public void Archive_round_trips_notebooks_without_overwriting()
    {
        using var a = NotebookWithInk("Statics", 2);
        using var b = NotebookWithInk("Circuits", 5);
        string file = Path.Combine(_dir, "term" + Archive.Extension);
        Archive.Export(new[] { a, b }, file, "0.5.0");

        string target = Path.Combine(_dir, "Other PC");
        var first = Archive.Import(file, target);
        Assert.Equal(new[] { "Circuits.sqn", "Statics.sqn" }, first.Select(Path.GetFileName).Order());
        var second = Archive.Import(file, target);
        Assert.Contains(second, p => Path.GetFileName(p) == "Statics (imported).sqn");

        using var circuits = NotebookStore.Open(first.Single(p => p.EndsWith("Circuits.sqn")));
        var doc = new InkDocument();
        circuits.Attach(circuits.OpenLastPage().Id, doc);
        Assert.Equal(5, doc.Strokes.Count);
        circuits.Detach();

        string bad = Path.Combine(_dir, "bad" + Archive.Extension);
        File.WriteAllText(bad, "not a zip");
        Assert.ThrowsAny<Exception>(() => Archive.Import(bad, target));
    }

    [Fact]
    public void Settings_round_trip_and_survive_damage()
    {
        string path = Path.Combine(_dir, "settings.json");
        Assert.Equal(PaperPattern.EngineeringGrid, AppSettings.Load(path).NewPagePattern);
        new AppSettings { NewPagePattern = PaperPattern.Dots, KeepDailyBackups = 30, ExportPrintColours = false }.Save(path);
        var s = AppSettings.Load(path);
        Assert.Equal(PaperPattern.Dots, s.NewPagePattern);
        Assert.Equal(30, s.KeepDailyBackups);
        Assert.False(s.ExportPrintColours);
        Assert.Contains("\"Dots\"", File.ReadAllText(path));
        File.WriteAllText(path, "{ broken");
        Assert.Equal(14, AppSettings.Load(path).KeepDailyBackups);
    }

    [Fact]
    public void Settings_from_before_the_study_table_was_removed_keep_everything_else()
    {
        string path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, """{ "StudyTable": true, "TableName": "Maya", "TableRulesSeen": true, "TableMarkers": false, "TableShowDone": false, "KeepDailyBackups": 30 }""");
        Assert.Equal(30, AppSettings.Load(path).KeepDailyBackups);
    }
}
