using Squagle.Ink;
using Squagle.Study;
using Xunit;

namespace Squagle.Core.Tests;

public class StudyTests
{
    [Fact]
    public void Cards_come_from_double_colons_QA_pairs_and_named_formulas()
    {
        var blocks = new BlockContent[]
        {
            new TextContent("Young's modulus :: stress / strain\nnot a card\nQ: Unit of torque?\nA: N·m", 18, 300, 80),
            new MathContent(@"\sigma = \frac{M y}{I}", 22, 100, 40),
            new MathContent(@"\int_0^1 x\,dx", 22, 100, 40),
        };
        var cards = Flashcards.FromBlocks("Beams", blocks);
        Assert.Equal(3, cards.Count);
        Assert.Equal(("Young's modulus", "stress / strain"), (cards[0].Front, cards[0].Back));
        Assert.Equal(("Unit of torque?", "N·m"), (cards[1].Front, cards[1].Back));
        Assert.Equal(@"\sigma = ?", cards[2].Front);
        Assert.True(cards[2].IsFormula);
    }

    [Fact]
    public void Leitner_boxes_space_out_known_cards_and_reset_missed_ones()
    {
        var now = new DateTime(2026, 12, 12, 9, 0, 0);
        var p = Flashcards.Review(null, true, now);
        Assert.Equal((1, now.Date.AddDays(1)), (p.Box, p.Due));
        p = Flashcards.Review(p, true, now);
        Assert.Equal(2, p.Box);
        p = Flashcards.Review(p, false, now);
        Assert.Equal((0, now.Date), (p.Box, p.Due));
    }

    [Fact]
    public void Sessions_put_due_cards_before_new_ones_and_skip_future_ones()
    {
        var now = new DateTime(2026, 12, 12);
        var a = new Card("a", "1", "p"); var b = new Card("b", "2", "p"); var c = new Card("c", "3", "p");
        var progress = new Dictionary<string, CardProgress>
        {
            [a.Key] = new(3, now.AddDays(5)),   // not due
            [b.Key] = new(1, now.AddDays(-1)),  // due
        };
        var session = Flashcards.Session([a, b, c], progress, now);
        Assert.Equal(new[] { "b", "c" }, session.Select(x => x.Front));
    }

    [Fact]
    public void Progress_is_saved_and_loaded()
    {
        var path = Path.Combine(Path.GetTempPath(), "sq-cards-" + Guid.NewGuid() + ".json");
        var p = new Dictionary<string, CardProgress> { ["k"] = new(2, new DateTime(2026, 12, 15)) };
        Flashcards.Save(path, p);
        Assert.Equal(p["k"], Flashcards.Load(path)["k"]);
        File.Delete(path);
    }

    [Fact]
    public void Formula_sheet_groups_by_page_and_drops_repeats()
    {
        var sheet = FormulaSheet.Collect([
            ("Statics", [new MathContent("F = ma", 22, 1, 1), new TextContent("x", 18, 1, 1)]),
            ("Dynamics", [new MathContent("F = ma", 22, 1, 1), new MathContent("p = mv", 22, 1, 1)]),
            ("Empty", []),
        ]);
        Assert.Equal(2, sheet.Count);
        Assert.Equal(new[] { "p = mv" }, sheet[1].Latex);
    }
}
