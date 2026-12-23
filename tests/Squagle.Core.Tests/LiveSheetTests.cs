using System.Diagnostics;
using Squagle.Calc;
using Squagle.Formulas;
using Squagle.Ink;
using Xunit;

namespace Squagle.Core.Tests;

public class LiveSheetTests
{
    private static LiveBlock Calc(int id, string s) => new(id, LiveKind.Calc, s);
    private static LiveBlock Formula(int id, string s) => new(id, LiveKind.Formula, s);
    private static LiveBlock Plot(int id, string s) => new(id, LiveKind.Plot, s);
    private static string[] Texts(string source) => NumberTokens.Find(source).Select(t => t.Text).ToArray();
    private static string[] LatexTexts(string latex) => NumberTokens.FindLatex(latex).Select(t => t.Text).ToArray();

    // ------------------------------------------------------------------ which numbers can be dragged

    [Theory]
    [InlineData("P = 6.5 kN", "6.5")]
    [InlineData("a = log10(50) + x1", "50")]
    [InlineData("w L^2/2 + P^(1/3) 4", "2 4")]
    [InlineData("s = 2.5e-3 m", "2.5e-3")]
    [InlineData("# load of 5 kN\nP = 7", "7")]
    [InlineData("x = -5 .. 5", "")]
    [InlineData("T = -3 + 8 - 2", "-3 8 2")]
    [InlineData("q = 4*-2", "4 -2")]
    [InlineData("c = 3*10^8", "3")]
    [InlineData("d = 1.2.3", "")]
    [InlineData("F -> kN", "")]
    public void Finds_the_numbers_in_a_calculation(string source, string expected) =>
        Assert.Equal(expected.Split(' ', StringSplitOptions.RemoveEmptyEntries), Texts(source));

    [Fact]
    public void A_token_knows_where_it_is_and_how_it_was_written()
    {
        const string src = "w = 2 kN/m\nP = 6.50 kN";
        var t = NumberTokens.Find(src);
        Assert.Equal("6.50", src.Substring(t[1].Start, t[1].Length));
        Assert.Equal((6.5, 2, "kN"), (t[1].Value, t[1].Decimals, t[1].Unit));
        Assert.Equal("kN/m", t[0].Unit);
    }

    [Theory]
    [InlineData(@"F = 3.5x^{2} + 4", "3.5 4")]
    [InlineData(@"\frac{12}{5}", "12 5")]
    [InlineData(@"\frac12 + 7", "7")]
    [InlineData(@"\sqrt[3]{8}", "8")]
    [InlineData(@"F_{1} = 5 \text{ kN}", "5")]
    [InlineData(@"3 \times 10^{4}", "3")]
    [InlineData(@"x2 + 9", "9")]
    [InlineData(@"a = -4", "-4")]
    public void Finds_the_numbers_in_a_formula(string latex, string expected) =>
        Assert.Equal(expected.Split(' '), LatexTexts(latex));

    // ------------------------------------------------------------------ sliding

    private static NumberDrag Drag(string source) => new(NumberTokens.Find(source)[0]);

    [Theory]
    [InlineData("a = 6", 8, "10")]
    [InlineData("a = 6.0", 8, "6.4")]
    [InlineData("a = 6.50", 8, "6.54")]
    [InlineData("a = 2.5e-3", 6, "2.8e-3")]
    [InlineData("a = 6", -6, "3")]
    public void Two_pixels_are_one_step_of_the_last_digit(string source, float px, string expected)
    {
        var d = Drag(source);
        d.Move(px, 4);
        Assert.Equal(expected, d.Text);
    }

    [Fact]
    public void A_slow_pen_moves_by_a_tenth_of_a_step()
    {
        var d = Drag("a = 6");
        for (int i = 0; i < 5; i++) d.Move(2, 200);
        Assert.Equal("6.5", d.Text);
    }

    [Fact]
    public void Small_moves_add_up()
    {
        var d = Drag("a = 6");
        for (int i = 0; i < 8; i++) d.Move(0.5f, 1);
        Assert.Equal("8", d.Text);
    }

    [Theory]
    [InlineData("a = 3", "0")]
    [InlineData("a = 0", "-10")]
    [InlineData("a = -3", "-13")]
    public void Only_a_number_that_was_negative_or_zero_goes_below_zero(string source, string expected)
    {
        var d = Drag(source);
        d.Move(-20, 5);
        Assert.Equal(expected, d.Text);
    }

    [Fact]
    public void Coming_back_from_the_zero_stop_answers_at_once()
    {
        var d = Drag("a = 3");
        d.Move(-200, 5);
        d.Move(4, 1);
        Assert.Equal("2", d.Text);
    }

    [Fact]
    public void Keys_step_and_return_to_the_written_number()
    {
        var d = Drag("a = 6.50");
        d.Step(2, fine: false);
        d.Step(1, fine: true);
        Assert.Equal("6.521", d.Text);
        d.Step(-1, fine: true);
        d.Step(-2, fine: false);
        Assert.Equal("6.50", d.Text);
        Assert.False(d.Changed);
    }

    // ------------------------------------------------------------------ what depends on what

    [Fact]
    public void A_change_follows_the_chain_and_leaves_the_rest()
    {
        var sheet = new LiveSheet([
            Calc(1, "w = 2 kN/m\nP = 6 kN\nL = 4 m"), Calc(2, "Ay = w L + P"), Calc(3, "q = w L"), Calc(4, "2 Ay")]);
        var change = sheet.WithNumber(1, 1, "6.5");
        Assert.Equal("w = 2 kN/m\nP = 6.5 kN\nL = 4 m", change.Source);
        Assert.Equal([1, 2, 4], change.Results.Keys.Order());
        Assert.Equal("14.5 kN", change.Results[2].Lines![0].Result);
        Assert.Equal("29 kN", change.Results[4].Lines![0].Result);
        Assert.Equal("14 kN", sheet.Lines(2)[0].Result);
        Assert.Equal([2, 4], sheet.Dependents(1, 1).Order());
        Assert.Equal([2, 3, 4], sheet.Dependents(1).Order());
    }

    [Fact]
    public void A_name_given_again_cuts_the_chain()
    {
        var sheet = new LiveSheet([Calc(1, "P = 6"), Calc(2, "P = 9"), Calc(3, "P + 1")]);
        Assert.Empty(sheet.Dependents(1, 0));
        Assert.Equal("10", sheet.WithNumber(2, 0, "9").Results[3].Lines![0].Result);
    }

    [Fact]
    public void A_clean_line_keeps_the_value_it_had_when_a_name_is_reused_in_one_block()
    {
        var sheet = new LiveSheet([Calc(1, "P = 6"), Calc(2, "a = 1\nb = a P\na = 2\nc = a"), Calc(3, "b + c")]);
        Assert.Equal("9", sheet.WithNumber(1, 0, "7").Results[3].Lines![0].Result);
    }

    [Fact]
    public void Functions_pass_a_change_on()
    {
        var sheet = new LiveSheet([Calc(1, "k = 3"), Calc(2, "f(x) = k x"), Calc(3, "f(2)"), Calc(4, "g2(k) = k\ng2(5)")]);
        var r = sheet.WithNumber(1, 0, "4").Results;
        Assert.Equal("8", r[3].Lines![0].Result);
        Assert.False(r.ContainsKey(4));
    }

    [Fact]
    public void A_formula_defines_names_too()
    {
        var sheet = new LiveSheet([Formula(1, @"F_{1} = 5 \text{ kN}"), Calc(2, "2 F1")]);
        Assert.Equal("10 kN", sheet.Lines(2)[0].Result);
        var change = sheet.WithNumber(1, 0, "6");
        Assert.Equal(@"F_{1} = 6 \text{ kN}", change.Source);
        Assert.Equal("12 kN", change.Results[2].Lines![0].Result);
    }

    [Fact]
    public void A_formula_the_calculator_cannot_read_has_nothing_to_drag()
    {
        var sheet = new LiveSheet([Formula(1, @"\sum_{i=1}^{3} 5"), Formula(2, "a = 2")]);
        Assert.Empty(sheet.Tokens(1));
        Assert.Single(sheet.Tokens(2));
    }

    [Fact]
    public void Scope_holds_only_what_is_above()
    {
        var sheet = new LiveSheet([Calc(1, "a = 1"), Calc(2, "b = 2"), Calc(3, "c = 3")]);
        var scope = sheet.Scope(2);
        Assert.True(scope.IsDefined("a"));
        Assert.False(scope.IsDefined("b"));
        Calculator.Run("a = 50", scope);
        Assert.Equal("1", sheet.Lines(1)[0].Result);
        Assert.Equal(1, sheet.Scope(2).Value("a"));
        Assert.Equal(3, sheet.ScopeBelow().Value("c"));
    }

    // ------------------------------------------------------------------ plots

    [Fact]
    public void A_plot_sees_the_names_above_it()
    {
        var sheet = new LiveSheet([Calc(1, "P = 6 kN\nL = 4 m"), Plot(2, "y = P (L - x)\nx = 0 .. L")]);
        var before = sheet.PlotOf(2);
        Assert.Empty(before.Errors);
        Assert.Equal((0, 4), (before.XMin, before.XMax));
        Assert.Equal(24000, before.Curves[0].F(0), 6);
        Assert.Equal(28000, sheet.WithNumber(1, 0, "7").Results[2].Plot!.Curves[0].F(0), 6);
        Assert.Equal(5, sheet.WithNumber(1, 1, "5").Results[2].Plot!.XMax);
    }

    [Fact]
    public void A_plots_own_names_win_and_stay_in_the_plot()
    {
        var sheet = new LiveSheet([Calc(1, "k = 3"), Plot(2, "k = 5\ny = k x"), Calc(3, "k")]);
        Assert.Equal(5, sheet.PlotOf(2).Curves[0].F(1));
        Assert.Equal("3", sheet.Lines(3)[0].Result);
        Assert.Equal([3], sheet.Dependents(1, 0));
    }

    [Fact]
    public void A_plot_of_a_function_the_page_already_has_still_draws()
    {
        var sheet = new LiveSheet([Formula(1, "f(x) = 2x"), Plot(2, "f(x) = 2x")]);
        Assert.Single(sheet.PlotOf(2).Curves);
    }

    [Fact]
    public void A_page_variable_called_x_does_not_flatten_a_plot()
    {
        var sheet = new LiveSheet([Calc(1, "x = 3"), Plot(2, "y = x^2")]);
        Assert.Equal(4, sheet.PlotOf(2).Curves[0].F(2));
        Assert.Empty(sheet.Dependents(1, 0));
    }

    // ------------------------------------------------------------------ speed, boxes, panel

    [Fact]
    public void One_change_on_a_60_block_page_takes_under_5_ms()
    {
        var blocks = new List<LiveBlock> { Calc(0, "P = 6 kN\nL = 4 m") };
        for (int i = 1; i < 60; i++)
            blocks.Add(Calc(i, i % 2 == 0 ? $"a{i} = P L + {i} kN m\nb{i} = a{i} / 2\nsqrt(b{i}^2)" : $"c{i} = {i} mm\nd{i} = c{i}^2\nd{i} * 3"));
        var sheet = new LiveSheet(blocks);
        var ms = new List<double>();
        for (int i = 0; i < 60; i++)
        {
            long t = Stopwatch.GetTimestamp();
            Assert.Equal(30, sheet.WithNumber(0, 0, (6 + i * 0.1).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)).Results.Count);
            ms.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds);
        }
        ms.Sort();
        Assert.True(ms[30] < 5, $"median {ms[30]:0.00} ms");
    }

    [Fact]
    public void A_formulas_numbers_have_boxes_in_reading_order()
    {
        const string latex = @"F = 3.5x^{2} + 42";
        var fig = MathLayout.Layout(latex, 24);
        var boxes = MathLayout.NumberBoxes(latex, 24);
        Assert.Equal(2, boxes.Count);
        Assert.True(boxes[0].X > fig.Width * 0.1f && boxes[0].Right < boxes[1].X);
        Assert.InRange(boxes[1].Right, fig.Width - 8, fig.Width);
        Assert.InRange(boxes[1].Height, 8, 30);
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(0.3f)]
    public void The_panel_sits_on_the_grid_with_buttons_big_enough_for_a_pen(float scale)
    {
        const float g = 20;
        var number = new RectF(83, 105, 30, 18);
        var p = NumberPanel.Layout(number, new RectF(47, 100, 160, 92), 126, g, new(0, 0), scale);
        foreach (var e in new[] { p.Frame.X, p.Frame.Y, p.Frame.Right, p.Frame.Bottom, p.Keep.X, p.PutBack.X, p.Keep.Y })
            Assert.Equal(0, MathF.Abs(e / g - MathF.Round(e / g)), 3);
        Assert.True(p.Frame.Y >= 126 && p.Frame.X <= 47 && p.Frame.Right >= 207);
        Assert.True(p.Keep.Height * scale >= 36 && p.Keep.Width * scale >= 72);
        Assert.Equal(number.Center.X, p.Ruler.Center.X, 3);
        Assert.False(p.Ruler.Intersects(p.Keep));
        Assert.Equal(p.Keep.Right, p.PutBack.X);
    }
}
