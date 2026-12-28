using Squagle.Ink;
using Squagle.Recognition;
using Squagle.Storage;
using Squagle.Study;

namespace Squagle.Tests;

public sealed class CheckmarkTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "squagle-checks-" + Guid.NewGuid().ToString("N"));

    public CheckmarkTests() => Directory.CreateDirectory(_folder);
    public void Dispose() => Directory.Delete(_folder, true);

    // ------------------------------------------------------------------ made-up handwriting

    private static Stroke Pen(params (float X, float Y)[] points)
    {
        var s = new Stroke(0xFFFFFFFF, 2, false);
        foreach (var (x, y) in points) s.Add(new InkPoint(x, y, 0.5f));
        return s;
    }

    /// <summary>
    /// Letters 16 high standing on a line: "=" and "-" are flat strokes, "i" has a dot, "y" hangs below, "^" raises the
    /// next one. The hand wobbles a little, always the same way.
    /// </summary>
    private static List<Stroke> Write(string text, float x, float y, int seed = 1)
    {
        var random = new Random(seed);
        var ink = new List<Stroke>();
        bool raised = false;
        foreach (char c in text)
        {
            float w = (float)random.NextDouble() * 3 - 1.5f;
            if (c == ' ') { x += 12; continue; }
            if (c == '^') { raised = true; continue; }
            if (raised) { ink.Add(Pen((x, y - 21 + w), (x + 6, y - 15), (x, y - 11 + w))); x += 11; raised = false; continue; }
            switch (c)
            {
                case '=': ink.Add(Pen((x, y - 10 + w), (x + 11, y - 10))); ink.Add(Pen((x, y - 5 + w), (x + 11, y - 5))); break;
                case '-': ink.Add(Pen((x, y - 8 + w), (x + 10, y - 8))); break;
                case 'i': ink.Add(Pen((x + 3, y - 10), (x + 3, y + w))); ink.Add(Pen((x + 3, y - 16), (x + 4, y - 15))); break;
                case 'y': ink.Add(Pen((x, y - 11), (x + 5, y - 3 + w), (x + 9, y - 11), (x + 2, y + 6))); break;
                default: ink.Add(Pen((x, y - 16 + w), (x + 9, y - 8), (x, y + w), (x + 9, y))); break;
            }
            x += 15;
        }
        return ink;
    }

    private static Stroke Box(float x, float y, float w, float h) => Pen((x, y), (x + w, y + 1), (x + w, y + h), (x + 1, y + h), (x, y + 2));
    private static Stroke Typed(string latex, float x, float y, float h = 28) => Stroke.CreateBlock(new MathContent(latex, 22, 160, h), new(x, y), 0xFFFFFFFF);
    private static Stroke Heading(string text, float x, float y) => Stroke.CreateBlock(new TextContent(text, 18, 200, 24), new(x, y), 0xFFFFFFFF);

    private static int[] Sizes(params IEnumerable<Stroke>[] ink) => ProblemFinder.Find(ink.SelectMany(i => i).ToList()).Select(p => p.Lines.Count).ToArray();

    // ------------------------------------------------------------------ finding problems

    [Fact]
    public void Lines_under_each_other_are_one_problem_and_every_stroke_is_in_its_line()
    {
        var a = Write("2xi + 1 = 5", 60, 100);
        var b = Write("2y = 4", 80, 130, 2); // one 5 mm square apart, and a bit
        var c = Write("x^2 - y = 2", 80, 160, 3);
        var p = Assert.Single(ProblemFinder.Find([.. c, .. a, .. b]));
        Assert.Equal(3, p.Lines.Count);
        Assert.Equal([a.Count, b.Count, c.Count], p.Lines.Select(l => l.Ink.Count));
        Assert.False(p.Boxed);
    }

    [Fact]
    public void A_fraction_stays_in_one_line()
    {
        var top = Write("a + b", 100, 92);
        var bar = Pen((96, 100), (170, 101));
        var under = Write("2 c", 112, 122);
        var left = Write("x =", 60, 108);
        var next = Write("x = 7", 60, 156);
        var p = Assert.Single(ProblemFinder.Find([.. top, bar, .. under, .. left, .. next]));
        Assert.Equal([top.Count + 1 + under.Count + left.Count, next.Count], p.Lines.Select(l => l.Ink.Count));
    }

    [Fact]
    public void Limits_stay_with_a_tall_sign()
    {
        var sign = Pen((60, 70), (54, 95), (48, 112));
        List<Stroke> low = [Pen((46, 115), (52, 125)), Pen((52, 115), (46, 125))]; // smaller than the letters beside it
        var rest = Write("x = 4", 75, 100);
        Assert.Equal(1 + low.Count + rest.Count, Assert.Single(Assert.Single(ProblemFinder.Find([sign, .. low, .. rest])).Lines).Ink.Count);
    }

    [Fact]
    public void A_boxed_answer_ends_the_problem_even_when_only_the_end_of_the_line_is_boxed()
    {
        var found = ProblemFinder.Find([.. Write("2x = 4", 60, 100), .. Write("x = 4 = 2", 60, 130), Box(143, 108, 30, 26), .. Write("y = 3", 60, 170), .. Write("y = 4", 60, 200)]);
        Assert.Equal([2, 2], found.Select(p => p.Lines.Count));
        Assert.True(found[0].Boxed);
        Assert.False(found[1].Boxed);
        Assert.DoesNotContain(found.SelectMany(p => p.Lines).SelectMany(l => l.Ink), s => s.Bounds.Width < 40 && s.Bounds.Height > 24); // the box isn't read
    }

    [Fact]
    public void A_gap_a_heading_or_a_ruled_line_starts_a_new_problem()
    {
        var one = Write("2x = 4", 60, 100);
        Assert.Equal([1, 1], Sizes(one, Write("y = 3", 60, 210)));
        Assert.Equal([1, 1], Sizes(one, [Heading("Problem 2", 60, 104)], Write("y = 3", 60, 146)));
        Assert.Equal([1, 1], Sizes(one, [Pen((40, 116), (400, 118))], Write("y = 3", 60, 150)));
        Assert.Equal([2], Sizes(one, Write("y = 3", 60, 140)));
    }

    [Fact]
    public void Columns_are_kept_apart()
    {
        var found = ProblemFinder.Find([.. Write("2x = 4", 60, 100), .. Write("x = 2", 60, 130), .. Write("3y = 9", 400, 104), .. Write("y = 3", 400, 134)]);
        Assert.Equal([2, 2], found.Select(p => p.Lines.Count));
        Assert.All(found, p => Assert.True(p.Area.Width < 200));
    }

    [Fact]
    public void Shapes_highlighter_and_stray_marks_are_not_lines()
    {
        var shape = new Stroke(0xFFFFFFFF, 2, false, isShape: true);
        for (int i = 0; i < 9; i++) shape.Add(new InkPoint(60 + 10 * i, 60 + 10 * (i % 3), 0.5f));
        Assert.Empty(ProblemFinder.Find([shape, Pen((10, 10), (20, 30)), Pen((300, 10), (320, 30))]));
    }

    [Fact]
    public void Typed_rows_are_lines_and_a_typed_box_ends_the_problem()
    {
        var found = ProblemFinder.Find([Typed(@"\begin{aligned}2x &= 4 \\ x &= 2\end{aligned}", 60, 100, 60), Typed(@"\boxed{x = 2}", 60, 166), Typed("y = 1", 60, 200)]);
        Assert.Equal([3, 1], found.Select(p => p.Lines.Count));
        Assert.True(found[0].Boxed);
    }

    [Fact]
    public void A_full_page_is_sorted_out_quickly()
    {
        var ink = Enumerable.Range(0, 60).SelectMany(row => Write("ax^2 + bx - cy = d + e i", 60 + 420 * (row % 2), 60 + 30 * (row / 2), row)).ToList();
        ProblemFinder.Find(ink);
        var time = System.Diagnostics.Stopwatch.StartNew();
        var found = ProblemFinder.Find(ink);
        Assert.Equal([30, 30], found.Select(p => p.Lines.Count));
        Assert.True(time.ElapsedMilliseconds < 400, $"{time.ElapsedMilliseconds} ms for {ink.Count} strokes");
    }

    // ------------------------------------------------------------------ reading once

    [Fact]
    public void Moved_ink_is_found_again_and_changed_ink_is_not()
    {
        static string Sign(IEnumerable<Stroke> ink) => Assert.Single(Assert.Single(ProblemFinder.Find(ink.ToList())).Lines).Signature;
        string first = Sign(Write("2x = 4", 60, 100));
        Assert.Equal(first, Sign(Write("2x = 4", 260, 340)));
        Assert.Equal(first, Sign(Enumerable.Reverse(Write("2x = 4", 60, 100))));
        Assert.NotEqual(first, Sign(Write("2x = 47", 60, 100)));
    }

    [Fact]
    public void Readings_and_page_choices_are_saved_in_the_notebook()
    {
        string file = Path.Combine(_folder, "a.sqn");
        string page;
        var read = new LineRead("2x = 4", false, ["2x = 9"], "2x = 4");
        using (var store = NotebookStore.Open(file))
        {
            page = store.OpenLastPage().Id;
            Assert.Null(store.LineReadOf("abc"));
            Assert.Equal(CheckWhen.Button, store.ChecksOf(page).When);
            store.SaveLineRead("abc", read);
            var checks = new PageChecks { When = CheckWhen.AtEnd };
            checks.Take(Marks("2x = 4", "x = 3"));
            store.SaveChecks(page, checks);
        }
        using (var store = NotebookStore.Open(file))
        {
            var back = store.LineReadOf("abc")!;
            Assert.Equal((read.Latex, read.Sure, read.Raw), (back.Latex, back.Sure, back.Raw));
            Assert.Equal(read.Others, back.Others);
            var checks = store.ChecksOf(page);
            Assert.Equal(CheckWhen.AtEnd, checks.When);
            Assert.Equal("x = 3", Assert.Single(checks.Steps).After);
        }
    }

    // ------------------------------------------------------------------ how sure

    [Fact]
    public void Close_readings_that_mean_something_else_make_a_line_unsure()
    {
        Assert.False(LineRead.From([new("x = 5", -0.2f), new("x = 6", -0.4f)]).Sure);
        Assert.True(LineRead.From([new("x = 5", -0.2f), new("x = 6", -0.9f)]).Sure);
        Assert.Equal(["x = 6"], LineRead.From([new("x = 5", -0.2f), new("x = 6", -0.9f)]).Others);
        Assert.True(LineRead.From([new("x = 5", -0.2f), new("x=5", -0.25f), new("5 = x", -0.3f)]).Sure);
        Assert.Equal("x = 5", LineRead.From([new(@"x = \frac{5", -0.1f), new("x = 5", -0.2f)]).Latex);
        Assert.False(LineRead.From([]).Sure);
    }

    [Fact]
    public void Remembered_fixes_are_used_and_the_raw_reading_is_kept()
    {
        var fixes = new FormulaFixes();
        fixes.Learn("s = 3", "5 = 3");
        fixes.Learn("s = 4", "5 = 4");
        var read = LineRead.From([new("x = s", -0.2f)], fixes);
        Assert.Equal("x = 5", read.Latex.Trim());
        Assert.Equal("x = s", read.Raw);
    }

    // ------------------------------------------------------------------ marks

    private static CheckedProblem Marks(params string[] latex) => Marks(latex.Select(LineRead.Typed).ToArray());

    private static CheckedProblem Marks(LineRead[] reads, Func<string, string, bool>? dismissed = null)
    {
        var problem = Assert.Single(ProblemFinder.Find(reads.Select((r, i) => Typed(r.Latex.Length == 0 ? "?" : r.Latex, 60, 100 + 34 * i)).ToList()));
        return WorkingCheck.Check(problem, reads, dismissed);
    }

    private static LineMark[] Of(CheckedProblem p) => p.Lines.Select(l => l.Mark).ToArray();

    [Fact]
    public void Ticks_and_a_flag_and_nothing_beside_the_first_line()
    {
        var p = Marks("2x + 1 = 5", "2x = 4", "x = 2", "x = 3");
        Assert.Equal([LineMark.None, LineMark.Follows, LineMark.Follows, LineMark.LookAgain], Of(p));
        Assert.False(p.Holds);
        Assert.DoesNotContain("wrong", p.Lines[3].Why, StringComparison.OrdinalIgnoreCase);
        Assert.True(Marks("2x + 1 = 5", "2x = 4", "x = 2").Holds);
        var typed = ProblemFinder.Find([Typed("3y - 6 = 9", 60, 100), Typed("3y = 15", 60, 134), Typed(@"\boxed{y = 5}", 60, 168)])[0];
        Assert.True(typed.Boxed);
        Assert.True(WorkingCheck.Check(typed, typed.Lines.Select(l => LineRead.Typed(l.Typed!)).ToList()).Holds);
        // CI's sample page: typed lines with a box drawn round the last one.
        var drawn = ProblemFinder.Find([Typed("3y - 6 = 9", 60, 100), Typed("3y = 15", 60, 134), Typed("y = 5", 60, 168), Box(53, 161, 174, 42)])[0];
        Assert.True(drawn.Boxed);
        Assert.Equal(3, drawn.Lines.Count);
    }

    [Fact]
    public void An_unsure_line_gets_a_dot_and_so_does_what_only_looks_wrong_after_it()
    {
        var unsure = LineRead.Typed("2x = 9") with { Sure = false };
        Assert.Equal([LineMark.None, LineMark.CantTell, LineMark.CantTell], Of(Marks([LineRead.Typed("2x + 1 = 5"), unsure, LineRead.Typed("x = 3")])));
        Assert.Equal([LineMark.None, LineMark.CantTell, LineMark.Follows], Of(Marks([LineRead.Typed("2x + 1 = 5"), unsure, LineRead.Typed("x = 2")])));
    }

    [Fact]
    public void A_second_reading_that_fits_turns_a_flag_into_a_dot()
    {
        var maybe = LineRead.Typed("x = 3") with { Others = ["x = 2"] };
        Assert.Equal(LineMark.CantTell, Of(Marks([LineRead.Typed("2x = 4"), maybe]))[1]);
        var above = LineRead.Typed("2x = 4") with { Others = ["2x = 6"] };
        Assert.Equal(LineMark.CantTell, Of(Marks([above, LineRead.Typed("x = 3")]))[1]);
        Assert.Equal(LineMark.LookAgain, Of(Marks([LineRead.Typed("2x = 4"), LineRead.Typed("x = 3") with { Others = ["x = 8"] }]))[1]);
    }

    [Fact]
    public void Notes_get_no_marks_at_all() => Assert.False(Marks(@"\text{Read chapter 4}", @"\text{Ask about beams}").HasMarks);

    [Fact]
    public void Marks_stay_with_moved_lines_and_go_below_a_changed_one()
    {
        var p = Marks("2x + 1 = 5", "2x = 4", "x = 2");
        WorkingProblem Now(params string[] latex) => ProblemFinder.Find(latex.Select((l, i) => Typed(l, 200, 300 + 34 * i)).ToList())[0];
        var moved = p.StillTrueFor(Now("2x + 1 = 5", "2x = 4", "x = 2"))!;
        Assert.True(moved.Holds);
        Assert.Equal(200, moved.Lines[1].Line.Box.X, 1f);
        Assert.Equal(2, p.StillTrueFor(Now("2x + 1 = 5", "2x = 4", "x = 7"))!.Lines.Count);
        Assert.Null(p.StillTrueFor(Now("2x + 3 = 5", "2x = 4", "x = 2")));
    }

    // ------------------------------------------------------------------ slips and the study record

    [Fact]
    public void A_changed_line_that_follows_now_is_fixed()
    {
        var checks = new PageChecks();
        Assert.True(checks.Take(Marks("2x = 4", "x = 3")));
        Assert.False(checks.Take(Marks("2x = 4", "x = 3")));
        Assert.Equal(MistakeState.Open, Assert.Single(checks.Steps).State);
        Assert.True(checks.Take(Marks("2x = 4", "x = 2")));
        Assert.Equal(MistakeState.Fixed, Assert.Single(checks.Steps).State);
        checks.Take(Marks("2x = 4", "x = 3")); // undone: open again
        Assert.Equal(MistakeState.Open, Assert.Single(checks.Steps).State);
    }

    [Fact]
    public void Not_a_mistake_is_remembered_and_a_misread_line_leaves_nothing()
    {
        var checks = new PageChecks();
        var p = Marks("2x = 4", "x = 3");
        checks.Take(p);
        checks.Dismiss(p.Lines[1]);
        Assert.Equal(LineMark.None, Of(Marks([LineRead.Typed("2x = 4"), LineRead.Typed("x = 3")], checks.IsDismissed))[1]);
        checks.Forget(p.Lines[1]);
        Assert.Empty(checks.Steps);
    }

    [Fact]
    public void A_finished_problem_counts_once_with_its_slips()
    {
        using var record = new StudyRecord(Path.Combine(_folder, "study.db"));
        var now = new DateTime(2026, 12, 23, 10, 0, 0);
        var day = DateOnly.FromDateTime(now);
        var checks = new PageChecks();
        var slip = Marks("2x = 4", "x = 3");
        checks.Take(slip);
        checks.Record(record, slip, "n", "p", "Statics", now);
        checks.Record(record, slip, "n", "p", "Statics", now);
        Assert.Equal("Statics", Assert.Single(record.ProblemsInWeek(day)).Topic);
        Assert.Equal(MistakeState.Open, Assert.Single(record.MistakesInWeek(day)).State);

        var mended = Marks("2x = 4", "x = 2");
        checks.Take(mended);
        checks.Record(record, mended, "n", "p", "Statics", now.AddHours(1));
        Assert.Single(record.ProblemsInWeek(day));
        Assert.Equal(MistakeState.Fixed, Assert.Single(record.MistakesInWeek(day)).State);

        record.RemoveSlip("n", "p", "2x = 4", "x = 3");
        Assert.Empty(record.MistakesInWeek(day));
    }

    [Fact]
    public void A_first_line_is_checked_against_itself()
    {
        var p = Marks("M = 8 + 5 = 14", "N = 2");
        Assert.Equal(LineMark.LookAgain, p.Lines[0].Mark);
        Assert.Equal("The two sides don't match.", p.Lines[0].Why);
    }

    // ------------------------------------------------------------------ where marks and notes go

    [Fact]
    public void Marks_stand_in_one_column_and_never_on_ink()
    {
        var ink = Write("2x = 4", 100, 100).Concat(Write("x = 2", 120, 130)).ToList();
        var problem = Assert.Single(ProblemFinder.Find(ink));
        var done = WorkingCheck.Check(problem, [LineRead.Typed("2x = 4"), LineRead.Typed("x = 2")]);
        var free = MarkLayout.Spots(done, ink, 24);
        Assert.Equal(free[0].X, free[1].X);
        Assert.True(free[1].X + MarkLayout.Half < 100);

        var busy = ink.Append(Pen((free[1].X, 110), (free[1].X, 140))).ToList(); // a margin line where the tick would go
        var moved = MarkLayout.Spots(done, busy, 24);
        Assert.True(moved[1].X < free[1].X - 9);

        var right = MarkLayout.Spots(done, ink, 24, left: 90); // no margin on the paper
        Assert.True(right[1].X > problem.Lines[1].Box.Right);
    }

    [Fact]
    public void The_note_lies_on_the_grid_beside_the_line_or_below_it()
    {
        var line = new RectF(100, 100, 120, 20);
        var beside = MarkPanel.Layout(line, 13.2f, 1.4f, 2, 24, new(0, 0), 1, new RectF(0, 0, 1000, 800));
        Assert.True(beside.Frame.X > line.Right);
        Assert.All(new[] { beside.Frame.X, beside.Frame.Y, beside.Frame.Right, beside.Frame.Bottom }, v => Assert.Equal(0, v % 24, 2f));
        Assert.Equal(beside.Frame.Right, beside.Cells[^1].Right, 0.1f);
        var below = MarkPanel.Layout(line, 13.2f, 1.4f, 2, 24, new(0, 0), 1, new RectF(0, 0, 420, 800));
        Assert.True(below.Frame.Y >= line.Bottom);
        Assert.True(below.Frame.Right <= 420);
    }

    [Theory]
    [InlineData(1f, 1)]
    [InlineData(0.89f, 1)] // a Letter sheet fitted beside the tabs on a small laptop
    [InlineData(0.75f, 1)]
    [InlineData(0.5f, 2)]
    public void A_note_only_grows_when_its_cells_get_hard_to_tap(float zoom, int squares) =>
        Assert.Equal(squares * Squagle.Pages.PageGeometry.GridSpacing, Squagle.Study.MarkPanel.UnitFor(Squagle.Pages.PageGeometry.GridSpacing, zoom), 3);
}
