using Microsoft.Data.Sqlite;
using Squagle.Calc;
using Squagle.Diagnostics;
using Squagle.Formulas;
using Squagle.Ink;
using Squagle.Pages;
using Squagle.Storage;
using Squagle.Study;

namespace Squagle.Tests;

public sealed class FirstRunTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "squagle-first-" + Guid.NewGuid().ToString("N"));
    private string Notebooks => Path.Combine(_dir, "Notebooks");
    private string Session => Path.Combine(_dir, "session.json");

    // About what Windows measures: wrapped lettering, and Consolas for the sums.
    private static readonly ExampleMeasure Measure = new(
        (text, size, width) => MathF.Ceiling(text.Length * size * 0.52f / width) * size * 1.35f,
        (source, size) => (400, source.Split('\n').Length * size * 1.45f));

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public void Example_builds_saves_and_opens_again_with_nothing_to_undo()
    {
        int count;
        string file;
        using (var library = new Library(Notebooks))
        {
            var store = ExampleNotebook.Create(library, Measure);
            Assert.Equal("Example", store.NotebookTitle);
            count = ExampleNotebook.Build(Measure).Count;
            file = store.FilePath;
        }
        using var again = NotebookStore.Open(file);
        var page = again.OpenLastPage();
        Assert.Equal(ExampleNotebook.PageTitle, page.Title);
        var doc = new InkDocument();
        again.Attach(page.Id, doc);
        Assert.Equal(count, doc.Strokes.Count);
        Assert.False(doc.CanUndo);
        Assert.Contains(doc.Strokes, s => s.Block is CalcContent);
        Assert.Contains(doc.Strokes, s => s.Block is PlotContent);
        Assert.NotEmpty(again.Search("reactions"));
    }

    [Fact]
    public void Example_sums_agree_with_the_worked_solution_and_the_plot()
    {
        var page = new Calculator();
        var lines = Calculator.Run(ExampleNotebook.CalcSource, page);
        Assert.All(lines, l => Assert.Null(l.Error));
        Assert.Equal(["6 kN", "12 kN·m", "80 MPa"], lines.TakeLast(3).Select(l => l.Result));
        var plot = PlotSpec.Parse(ExampleNotebook.PlotSource, page);
        Assert.Empty(plot.Errors);
        Assert.Equal((0d, 4d), (plot.XMin, plot.XMax));
        var moment = Assert.Single(plot.Curves);
        Assert.Equal(0, moment.F(0), 6);
        Assert.Equal(12000, moment.F(2), 6);
        Assert.Equal(6000, moment.F(3), 6);
        foreach (var m in ExampleNotebook.Build(Measure).Select(s => s.Block).OfType<MathContent>())
            Assert.True(MathLayout.Layout(m.Latex, m.FontSize).Ok, m.Latex);
    }

    [Fact]
    public void Example_fits_one_sheet_and_no_two_blocks_overlap()
    {
        var items = ExampleNotebook.Build(Measure);
        var sheet = PageGeometry.PageRect(PaperSize.Letter, 0);
        Assert.All(items, s => Assert.True(s.Bounds.X >= sheet.X && s.Bounds.Y >= sheet.Y && s.Bounds.Right <= sheet.Right && s.Bounds.Bottom <= sheet.Bottom,
            $"{s.Block} {s.Bounds}"));
        var blocks = items.Where(s => s.IsBlock).ToList();
        for (int i = 0; i < blocks.Count; i++)
            for (int j = i + 1; j < blocks.Count; j++)
            {
                RectF a = blocks[i].Bounds, b = blocks[j].Bounds;
                Assert.False(a.X < b.Right && b.X < a.Right && a.Y < b.Bottom && b.Y < a.Bottom, $"{blocks[i].Block} overlaps {blocks[j].Block}");
            }
    }

    [Fact]
    public void Example_is_only_for_a_first_start_with_no_notebooks()
    {
        Directory.CreateDirectory(Notebooks);
        var fresh = new AppSettings();
        Assert.True(ExampleNotebook.ShouldMake(fresh, Notebooks, Session));
        Assert.False(ExampleNotebook.ShouldMake(fresh with { ExampleNotebook = "" }, Notebooks, Session));
        Assert.False(ExampleNotebook.ShouldMake(fresh with { ExampleNotebook = "Example.sqn" }, Notebooks, Session));
        File.WriteAllText(Session, "{}");
        Assert.False(ExampleNotebook.ShouldMake(fresh, Notebooks, Session));
        File.Delete(Session);
        File.WriteAllText(Path.Combine(Notebooks, "Statics.sqn"), "");
        Assert.False(ExampleNotebook.ShouldMake(fresh, Notebooks, Session));
    }

    private const string Log = """
        [2026-12-23 10:00:00] open notebook C:\Users\dana.reyes\Squagle\Notebooks\Midterm answers.sqn: System.IO.IOException: The file 'C:\Users\dana.reyes\Squagle\Notebooks\Midterm answers.sqn' is in use by Dana.
        Second line of a message: my secret essay
           at Squagle.Storage.NotebookStore.Open(String path) in C:\Users\dana.reyes\src\NotebookStore.cs:line 71
           at C:\Users\dana.reyes\essay (draft)

        [2026-12-23 10:05:00] UI thread: System.FormatException: The input string 'my secret essay' was not in a correct format.
         ---> System.ArgumentException: my secret essay
           at System.Number.ThrowFormatException[TChar](ReadOnlySpan`1 value)
           --- End of inner exception stack trace ---

        [2026-12-23 10:09:00] previous run ended without closing (crash, kill or power off). Its trail: 
        started 2026-12-23 10:06:00 v0.18 pid 4242
        +120 ms  step: window XAML
        +300 ms  first-chance System.IO.FileNotFoundException: Could not find file '\\server\dana.reyes\Midterm answers.sqn'
        +350 ms  handwriting search: reading page Midterm answers (12 strokes)

        """;

    [Fact]
    public void Report_names_the_errors_but_no_user_path_file_or_page_words()
    {
        string report = ProblemReport.Build("0.18.1", "10.0.26100", "X64", Log);
        foreach (var secret in new[] { "dana", "reyes", "Users", "C:", "\\", "Midterm", ".sqn", "secret", "essay", "server" })
            Assert.DoesNotContain(secret, report, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Squagle 0.18.1", report);
        Assert.Contains("Windows 10.0.26100, X64", report);
        Assert.Contains("2026-12-23 10:00:00 open notebook: System.IO.IOException", report);
        Assert.Contains("at Squagle.Storage.NotebookStore.Open(String path) (NotebookStore.cs:71)", report);
        Assert.Contains("caused by System.ArgumentException", report);
        Assert.Contains("+120 ms window XAML", report);
        Assert.Contains("+300 ms error System.IO.FileNotFoundException", report);
    }

    [Fact]
    public void Report_keeps_the_newest_errors_and_stays_short()
    {
        string log = string.Concat(Enumerable.Range(10, 40).Select(i =>
            $"[2026-12-23 10:{i}:00] autosave: System.IO.IOException: x\n" + string.Concat(Enumerable.Repeat("   at Squagle.A.B()\n", 30))));
        string report = ProblemReport.Build("1", "10", "X64", log);
        Assert.Contains("10:49:00 autosave", report);
        Assert.DoesNotContain("10:10:00", report);
        Assert.InRange(report.Split('\n').Length, 10, ProblemReport.MaxLines + 20);
        Assert.Contains("No errors recorded", ProblemReport.Build("1", "10", "X64", ""));
    }

    [Fact]
    public void Privacy_and_licences_are_built_in()
    {
        Assert.Contains(AppDocs.Privacy(), l => l.Kind == DocLineKind.Heading && l.Text == "What can leave your PC");
        Assert.Contains(AppDocs.Privacy(), l => l.Text.Contains(ProblemReport.SupportAddress));
        Assert.Contains(AppDocs.Licences(), l => l.Text.Contains("MFR 1.5"));
        Assert.DoesNotContain(AppDocs.Licences(), l => l.Text.Contains("@@"));
        Assert.Contains("Apache License", AppDocs.LicenceTexts());
        var parsed = AppDocs.Parse("# A\n\none\ntwo\n\n- b\n  c\n- d");
        Assert.Equal(["A", "one two", "b c", "d"], parsed.Select(l => l.Text));
    }
}
