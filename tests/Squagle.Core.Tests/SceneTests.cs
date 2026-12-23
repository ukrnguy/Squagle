using Squagle.Calc;
using Squagle.Ink;
using Squagle.Precision;

namespace Squagle.Tests;

public class SceneTests
{
    private static double Value(SceneResult s, string name) => s.Answers.Single(a => a.Name == name).Value!.Value.Value;
    private static string? Text(SceneResult s, string name) => s.Answers.Single(a => a.Name == name).Text;

    private const string BeamText = "L = 4 m\nP = 10 kN\na = 1.5 m\nE = 200 GPa\nI = 8.33e-6 m^4";

    [Fact]
    public void Beam_matches_the_textbook()
    {
        var s = Scenes.Work(SceneKind.Beam, BeamText);
        Assert.Null(s.Note);
        Assert.Equal("6.25 kN", Text(s, "RA"));
        Assert.Equal("3.75 kN", Text(s, "RB"));
        Assert.Equal("9.38 kN·m", Text(s, "M max"));
        // Pb(L²-b²)^1.5 / (9√3 L EI) with b = 1.5: 15000 x 50.99 / (62.354 x 1.666e6)
        Assert.Equal(7.363e-3, Value(s, "Bend max"), 5);
        Assert.Equal(60, s.Bend.Count);
        Assert.Equal(0, s.Bend[0], 12);
        Assert.Equal(0, s.Bend[^1], 12);
        // The highest of the drawn points agrees with the closed form.
        Assert.InRange(s.MaxBend / Value(s, "Bend max"), 0.999, 1.0000001);
    }

    [Fact]
    public void Beam_loaded_in_the_middle_bends_PL3_over_48EI()
    {
        var s = Scenes.Work(SceneKind.Beam, "L = 4\nP = 10000\na = 2\nE = 200e9\nI = 8.33e-6");
        Assert.Equal(10000 * 64 / (48 * 200e9 * 8.33e-6), Value(s, "Bend max"), 9);
        Assert.Equal(s.Bend[10], s.Bend[49], 12); // symmetric
        Assert.Equal("10 kN·m", Text(s, "M max")); // plain numbers are SI
    }

    [Fact]
    public void Beam_bends_the_same_seen_from_either_end()
    {
        var near = Scenes.Work(SceneKind.Beam, BeamText);
        var far = Scenes.Work(SceneKind.Beam, BeamText.Replace("a = 1.5", "a = 2.5"));
        Assert.Equal(Value(near, "Bend max"), Value(far, "Bend max"), 12);
        for (int i = 0; i < 60; i++) Assert.Equal(near.Bend[i], far.Bend[59 - i], 12);
    }

    [Fact]
    public void Cantilever_matches_the_textbook()
    {
        var s = Scenes.Work(SceneKind.Cantilever, "L = 1.5 m\nP = 2 kN\nE = 200 GPa\nI = 8.33e-6 m^4");
        Assert.Equal("2 kN", Text(s, "R"));
        Assert.Equal("3 kN·m", Text(s, "M wall"));
        Assert.Equal(2000 * 3.375 / (3 * 200e9 * 8.33e-6), Value(s, "Bend"), 9);
        Assert.Equal(Value(s, "Bend"), s.Bend[^1], 12);
    }

    [Fact]
    public void Spring_matches_the_textbook()
    {
        var s = Scenes.Work(SceneKind.Spring, "k = 200 N/m\nm = 2 kg");
        Assert.Equal(2 * 9.80665 / 200, Value(s, "Stretch"), 9);
        Assert.Equal(2 * Math.PI * 0.1, Value(s, "Period"), 9);
    }

    [Theory]
    [InlineData(SceneKind.Beam)]
    [InlineData(SceneKind.Cantilever)]
    [InlineData(SceneKind.Spring)]
    public void Every_starter_works_with_nothing_missing(SceneKind kind)
    {
        var s = Scenes.Work(kind, Scenes.Starter(kind));
        Assert.Null(s.Note);
        Assert.All(s.Answers, a => Assert.NotNull(a.Text));
        Assert.True(Scenes.Rows(kind, Scenes.Starter(kind)) >= s.Givens.Count);
    }

    [Fact]
    public void Missing_E_and_I_still_draws()
    {
        var s = Scenes.Work(SceneKind.Beam, "L = 4 m\nP = 10 kN\na = 1.5 m");
        Assert.Equal("needs E and I", s.Note);
        Assert.False(s.ToScale);
        Assert.Equal("6.25 kN", Text(s, "RA"));
        Assert.Null(Text(s, "Bend max"));
        Assert.True(s.MaxBend > 0);
        Assert.Equal("shape only", Scenes.ExaggerationText(s, 1));
        Assert.Equal(["E = ?", "I = ?"], s.Givens.Where(g => g.Missing).Select(g => g.Text));
        Assert.Equal("needs L, P, a, E and I", Scenes.Work(SceneKind.Beam, "").Note);
        Assert.Equal("needs m", Scenes.Work(SceneKind.Spring, "k = 5 N/m").Note);
    }

    [Theory]
    [InlineData("L = 0 m", "L should be more than 0")]
    [InlineData("L = -4 m", "L should be more than 0")]
    [InlineData("a = -1 m", "a should be between 0 and L")]
    [InlineData("a = 9 m", "a should be between 0 and L")]
    [InlineData("E = 0 GPa", "E should be more than 0")]
    [InlineData("I = -1 m^4", "I should be more than 0")]
    [InlineData("P = 3 m", "P should be a force, like 10 kN")]
    [InlineData("P = 1 / 0", null)]
    public void Values_that_cannot_be_used_are_explained_and_it_still_draws(string line, string? note)
    {
        var s = Scenes.Work(SceneKind.Beam, BeamText + "\n" + line);
        if (note is null) Assert.NotNull(s.Note); else Assert.Equal(note, s.Note);
        Assert.All(s.Bend, b => Assert.True(double.IsFinite(b)));
        double f = Scenes.Exaggeration(s, SceneLayout.Limit(s.Kind));
        Assert.True(double.IsFinite(f) && f > 0);
        Assert.All(SceneLayout.BeamLine(s, f), p => Assert.True(float.IsFinite(p.Y)));
        Assert.InRange(SceneLayout.LoadBox(s, f).X, 0, SceneLayout.Width);
    }

    [Theory]
    [InlineData("a = 0 m")]
    [InlineData("a = 4 m")]
    [InlineData("P = 0 kN")]
    public void A_load_at_a_support_or_no_load_bends_nothing(string line)
    {
        var s = Scenes.Work(SceneKind.Beam, BeamText + "\n" + line);
        Assert.Null(s.Note);
        Assert.All(s.Bend, b => Assert.Equal(0, b, 12));
        Assert.Equal(0, Value(s, "M max"), 9);
    }

    [Fact]
    public void A_negative_load_lifts_the_beam()
    {
        var s = Scenes.Work(SceneKind.Beam, BeamText.Replace("10 kN", "-10 kN"));
        Assert.True(s.LoadUp);
        Assert.Equal("−6.25 kN", Text(s, "RA"));
        Assert.All(s.Bend, b => Assert.True(b <= 0));
    }

    [Fact]
    public void Zero_mass_does_not_stretch_and_negative_mass_is_explained()
    {
        var s = Scenes.Work(SceneKind.Spring, "k = 200 N/m\nm = 0 kg");
        Assert.Equal(0, Value(s, "Stretch"));
        Assert.Equal(0, Value(s, "Period"));
        Assert.Equal("m can't be below 0", Scenes.Work(SceneKind.Spring, "k = 200 N/m\nm = -1 kg").Note);
        Assert.Equal("k should be more than 0", Scenes.Work(SceneKind.Spring, "k = 0 N/m\nm = 1 kg").Note);
    }

    [Fact]
    public void A_mass_called_m_does_not_change_what_metres_are()
    {
        var s = Scenes.Work(SceneKind.Spring, "m = 2 kg\nk = 200 N/m");
        Assert.Null(s.Note);
        Assert.Equal(0.0980665, Value(s, "Stretch"), 9);
        var page = new Calculator();
        Calculator.Run("m = 2 kg\nN = 7 kN", page);
        Assert.Null(Scenes.Work(SceneKind.Beam, BeamText, page).Note);
    }

    [Fact]
    public void Names_come_from_the_page_and_the_scenes_own_line_wins()
    {
        var page = new Calculator();
        Calculator.Run("L = 6 m\nP = 4 kN\nE = 200 GPa\nI = 1e-5 m^4", page);
        Assert.Equal("a = L / 2", Scenes.Starter(SceneKind.Beam, page));
        var s = Scenes.Work(SceneKind.Beam, "a = L / 2\nP = 8 kN", page);
        Assert.Null(s.Note);
        Assert.Equal("4 kN", Text(s, "RA"));
        Assert.Contains(s.Givens, g => g.Text == "L = 6 m (page)");
        Assert.True(page.Variables["P"].Value == 4000); // the page itself is untouched
        // A line that can't be worked out must not quietly fall back to the page's value.
        Assert.Null(Text(Scenes.Work(SceneKind.Beam, "a = 1 m\nP = 8 zz", page), "RA"));
    }

    [Fact]
    public void Exaggeration_is_a_round_number_and_holds_while_a_load_slides()
    {
        double limit = SceneLayout.Limit(SceneKind.Beam);
        var ten = Scenes.Work(SceneKind.Beam, BeamText);
        double f = Scenes.Exaggeration(ten, limit);
        Assert.InRange(ten.MaxBend / ten.Length * f, limit / 5.1, limit / 2);
        var fifteen = Scenes.Work(SceneKind.Beam, BeamText.Replace("10 kN", "15 kN"));
        Assert.Equal(f, Scenes.Exaggeration(fifteen, limit, ten));
        Assert.True(SceneLayout.BeamLine(fifteen, f).Max(p => p.Y) > SceneLayout.BeamLine(ten, f).Max(p => p.Y));
        var huge = Scenes.Work(SceneKind.Beam, BeamText.Replace("10 kN", "900 kN"));
        Assert.True(Scenes.Exaggeration(huge, limit, ten) < f);
    }

    [Fact]
    public void A_scene_in_the_sheet_follows_the_page_and_its_own_numbers_drag()
    {
        var sheet = new LiveSheet([
            new LiveBlock(0, LiveKind.Calc, "P = 10 kN\nq = 3"),
            new LiveBlock(1, LiveKind.Scene, "L = 4 m\na = 2 m", SceneKind.Beam),
            new LiveBlock(2, LiveKind.Calc, "a"),
            new LiveBlock(3, LiveKind.Scene, "k = 200 N/m\nm = 2 kg", SceneKind.Spring),
        ]);
        Assert.Equal([1], sheet.Dependents(0, 0));
        Assert.Empty(sheet.Dependents(0, 1));
        Assert.Equal("6 kN", sheet.WithNumber(0, 0, "12").Results[1].Scene!.Answers[0].Text);
        Assert.Equal("5 kN", sheet.SceneOf(1).Answers[0].Text);
        // Its own names stay inside it.
        Assert.NotNull(sheet.Lines(2)[0].Error);
        var own = sheet.WithNumber(1, 1, "1");
        Assert.Equal("L = 4 m\na = 1 m", own.Source);
        Assert.Equal([1], own.Results.Keys);
        Assert.Equal("7.5 kN", own.Results[1].Scene!.Answers[0].Text);
    }

    [Fact]
    public void Holding_the_load_finds_its_number()
    {
        Assert.Equal(1, Scenes.LoadToken(SceneKind.Beam, BeamText));
        Assert.Equal(1, Scenes.LoadToken(SceneKind.Spring, "k = 200 N/m\nm = 2 kg"));
        Assert.Equal(-1, Scenes.LoadToken(SceneKind.Beam, "L = 4 m")); // the load comes from the page
        Assert.Equal(-1, Scenes.LoadToken(SceneKind.Beam, "P = w\nL = 4 m"));
    }

    [Fact]
    public void Scene_survives_the_codec()
    {
        var c = SceneContent.Of(SceneKind.Cantilever, "L = 2 m\nP = 3 kN");
        Assert.Equal(c, BlockCodec.Decode(BlockCodec.Encode(c)));
        var bytes = BlockCodec.Encode(c);
        bytes[10] = 99; // a scene from a later version
        Assert.Throws<InvalidDataException>(() => BlockCodec.Decode(bytes));
    }

    [Fact]
    public void Scene_size_does_not_depend_on_the_page()
    {
        Assert.Equal(5, Scenes.Rows(SceneKind.Beam, ""));
        Assert.Equal(5, Scenes.Rows(SceneKind.Beam, BeamText));
        Assert.Equal(6, Scenes.Rows(SceneKind.Beam, "w = 2 m\nL = 2 w"));
    }

    // ------------------------------------------------------------------ motion

    [Fact]
    public void Motion_eases_out_and_ends_after_120_ms()
    {
        double now = 0;
        var clock = new MotionClock(() => now);
        Assert.False(clock.Moving);
        var run = clock.Start();
        Assert.Equal(0, clock.At(run));
        now = 60;
        Assert.InRange(clock.At(run), 0.8f, 0.9f);
        Assert.True(clock.Moving);
        now = 120;
        Assert.Equal(1, clock.At(run));
        Assert.False(clock.Moving);
    }

    [Fact]
    public void Motion_stops_at_once_and_a_new_one_still_runs()
    {
        double now = 0;
        var clock = new MotionClock(() => now);
        var run = clock.Start();
        clock.Stop();
        Assert.Equal(1, clock.At(run));
        Assert.False(clock.Moving);
        Assert.Equal(0, clock.At(clock.Start()));
        clock.Enabled = false;
        Assert.Equal(1, clock.At(clock.Start()));
        Assert.Equal(1, clock.At(default));
    }

    [Theory]
    [InlineData(null, "24 kN·m", 0.5, "12 kN·m")]
    [InlineData("20 kN·m", "24 kN·m", 0.5, "22 kN·m")]
    [InlineData("20 N", "24 kN·m", 0.5, "12 kN·m")]
    [InlineData(null, "6.25 kN", 0, "0.00 kN")]
    [InlineData(null, "−6.25 kN", 1, "−6.25 kN")]
    [InlineData(null, "1.2e+7", 0.5, "1.2e+7")]
    [InlineData(null, "∞", 0.5, "∞")]
    public void Answers_count_up(string? from, string to, double t, string shown) => Assert.Equal(shown, CountUp.At(from, to, t));

    [Theory]
    [InlineData("P = 10 kN\nL = 4 m\nM = P L", 2)]
    [InlineData("P = 10 kN\nL = 4 m", -1)]
    [InlineData("P = 10 kN\nM = P * 2 m\n# done", 1)]
    [InlineData("a = 30 deg\nb = sin(a)\nzz", 1)]
    [InlineData("2 + 2", -1)]
    public void The_final_answer_is_the_last_one_worked_out(string source, int line) =>
        Assert.Equal(line, Calculator.FinalLine(Calculator.Run(source)));

    [Fact]
    public void Tick_is_a_short_quiet_wav()
    {
        var wav = TickSound.Wav();
        Assert.Equal("RIFF"u8.ToArray(), wav[..4]);
        Assert.Equal(wav.Length - 8, BitConverter.ToInt32(wav, 4));
        Assert.True(wav.Length < 2000);
    }
}
