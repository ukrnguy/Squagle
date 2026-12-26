using System.Numerics;
using Squagle.Diagnostics;
using Squagle.Ink;
using Xunit.Abstractions;

namespace Squagle.Tests;

public class SampleTests(ITestOutputHelper output)
{
    [Fact]
    public void Samples_round_trip_through_their_file()
    {
        string folder = Path.Combine(Path.GetTempPath(), "squagle-samples-" + Guid.NewGuid().ToString("N"));
        try
        {
            var pts = ShapeTests.Ellipse(new(100, 100), 60, 60, 0, 0, MathF.Tau * 1.03f)
                .Select((p, i) => new InkPoint(p.X, p.Y, 0.5f, 3, -2, (ushort)(i * 8))).ToList();
            Assert.True(SampleFiles.Append(folder, new Sample { Kind = "shape", Label = "Circle", Strokes = [Sample.Pack(pts)], Version = "0.17.0" }));
            var cursive = Enumerable.Range(0, 140).Select(i => new InkPoint(i * 1.6f + 12 * MathF.Sin(i * 0.3f), 20 * MathF.Cos(i * 0.3f), 0.5f)).ToList();
            Assert.True(SampleFiles.Append(folder, new Sample { Kind = "shape", Label = "Writing", Strokes = [Sample.Pack(cursive)] }));
            File.AppendAllText(SampleFiles.FileFor(folder, "shape"), "not json\n");
            var back = SampleFiles.Read(SampleFiles.FileFor(folder, "shape"));
            Assert.Equal(2, back.Count);
            var restored = Sample.Unpack(back[0].Strokes[0]);
            Assert.Equal(pts.Count, restored.Count);
            Assert.Equal(pts[10].TiltX, restored[10].TiltX);
            Assert.Equal(pts[10].TimeMs, restored[10].TimeMs);
            var score = SampleFiles.ScoreShapes(back);
            Assert.Equal((1, 1), score["Circle"]);
            Assert.Equal((1, 1), score["Writing"]);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

    /// <summary>
    /// Vlad's recorded shapes (copied into tests/Squagle.Core.Tests/Samples from his Test reports folder), scored
    /// with today's recogniser. Each label must be recognised in at least 90% of its samples.
    /// </summary>
    [Fact]
    public void Recorded_shapes_score_at_least_90_percent()
    {
        string file = Path.Combine(AppContext.BaseDirectory, "Samples", "shape.jsonl");
        var samples = SampleFiles.Read(file);
        if (samples.Count == 0) { output.WriteLine("No recorded samples yet."); return; }
        var score = SampleFiles.ScoreShapes(samples);
        output.WriteLine(SampleFiles.Describe(score));
        Assert.All(score, s => Assert.True(s.Value.Hits >= 0.9 * s.Value.Total, $"{s.Key}: {s.Value.Hits}/{s.Value.Total}"));
    }

    /// <summary>
    /// Vlad's recorded working (steps.jsonl): at most 2 marks in 100 off and at least 60 lines in 100 marked. With fewer
    /// than 200 lines it only reports.
    /// </summary>
    [Fact]
    public void Recorded_working_is_marked_well_enough()
    {
        var samples = SampleFiles.Read(Path.Combine(AppContext.BaseDirectory, "Samples", "steps.jsonl"));
        if (samples.Count == 0) { output.WriteLine("No recorded working yet."); return; }
        var score = SampleFiles.ScoreSteps(samples);
        output.WriteLine(score.ToString());
        if (score.Lines < 200) return;
        Assert.True(score.Off <= 0.02 * score.Marked, score.ToString());
        Assert.True(score.Marked >= 0.6 * score.Lines, score.ToString());
    }

    [Fact]
    public void Working_is_scored_against_the_lines_asked_for()
    {
        Assert.All(SamplePrompts.Steps(), p => Assert.True(p.Label.Split('\n').Length > 1));
        var ink = new[] { 100f, 130f, 160f }.SelectMany(y => Enumerable.Range(0, 4).Select(i => (X: 60f + 15 * i, Y: y)))
            .Select(at => new List<InkPoint> { new(at.X, at.Y - 16, 0.5f), new(at.X + at.Y / 10, at.Y - 8, 0.5f), new(at.X, at.Y, 0.5f) }).ToList();
        var strokes = ink.Select(p => { var s = new Stroke(0xFFFFFFFF, 2, false); s.AddRange(p); return s; }).ToList();
        var signs = Squagle.Study.ProblemFinder.Find(strokes).Single().Lines.Select(l => l.Signature).ToList();
        Sample Said(params string[] latex) => new()
        {
            Kind = "steps", Label = "2x=4\nx=2\nx=3", Strokes = ink.Select(p => Sample.Pack(p)).ToList(), Seconds = 6,
            Reads = signs.Zip(latex).ToDictionary(p => p.First, p => Squagle.Study.LineRead.Typed(p.Second)),
        };
        string folder = Path.Combine(Path.GetTempPath(), "squagle-steps-" + Guid.NewGuid().ToString("N"));
        try
        {
            Assert.True(SampleFiles.Append(folder, Said("2x=4", "x=2", "x=3")));
            Assert.Equal(new StepScore(2, 2, 0, 2), SampleFiles.ScoreSteps(SampleFiles.Read(SampleFiles.FileFor(folder, "steps"))));
        }
        finally { Directory.Delete(folder, true); }
        Assert.True(SampleFiles.ScoreSteps([Said("2x=4", "x=7", "x=2")]).Off > 0);
    }
}
