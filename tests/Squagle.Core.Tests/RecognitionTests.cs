using Squagle.Recognition;
using Xunit;

namespace Squagle.Core.Tests;

public class RecognitionTests
{
    [Fact]
    public void Byte_level_tokens_decode_to_text_and_skip_special_tokens()
    {
        const string json = """
        {"added_tokens":[{"id":0,"content":"<pad>","special":true},{"id":1,"content":"<s>","special":true},{"id":2,"content":"</s>","special":true}],
         "decoder":{"type":"ByteLevel"},
         "model":{"type":"BPE","vocab":{"<pad>":0,"<s>":1,"</s>":2,"\\frac":3,"Ġ{":4,"Ġa":5,"Ġ}":6,"Ġ^":7,"Ġ2":8}}}
        """;
        var d = TokenDecoder.FromJson(json);
        Assert.Equal(@"\frac { a } ^ 2", d.Decode(new[] { 1, 3, 4, 5, 6, 7, 8, 2, 0 }));
    }

    [Fact]
    public void Sentencepiece_and_wordpiece_tokens_decode()
    {
        var sp = TokenDecoder.FromJson("""{"decoder":{"type":"Metaspace"},"model":{"vocab":{"▁x":0,"▁+":1,"▁y":2}}}""");
        Assert.Equal("x + y", sp.Decode(new[] { 0, 1, 2 }));
        var wp = TokenDecoder.FromJson("""{"decoder":{"type":"WordPiece"},"model":{"vocab":{"sin":0,"##h":1,"x":2}}}""");
        Assert.Equal("sinh x", wp.Decode(new[] { 0, 1, 2 }));
    }

    [Theory]
    [InlineData(@"\frac { a } { b }", @"\frac{a}{b}")]
    [InlineData(@"x ^ { 2 } + y _ { 1 } = 0", @"x^{2} + y_{1} = 0")]
    [InlineData(@"\alpha x", @"\alpha x")]
    [InlineData(@"f ( x ) = \sin x", @"f(x) = \sin x")]
    public void Latex_is_tidied(string raw, string clean) => Assert.Equal(clean, LatexCleanup.Clean(raw));

    [Fact]
    public void Picture_becomes_normalised_square_input()
    {
        // 4×2 picture: left half black, right half white.
        var gray = new byte[] { 0, 0, 255, 255, 0, 0, 255, 255 };
        var px = FormulaImage.ToPixelValues(gray, 4, 2, 8);
        Assert.Equal(3 * 64, px.Length);
        Assert.Equal(-1f, px[0], 3);            // top-left is ink
        Assert.Equal(1f, px[7], 3);             // top-right is paper
        Assert.Equal(px[5], px[64 + 5]);        // channels identical
        // Shrinking averages: a 4×4 checker of 0/255 becomes mid grey at 2×2... here 1×1.
        var avg = FormulaImage.Resize(new byte[] { 0, 255, 255, 0 }, 2, 2, 1, 1);
        Assert.Equal(127.5f, avg[0], 1);
    }

    [Fact]
    public void Model_urls_are_pinned_to_one_revision()
    {
        Assert.All(FormulaModel.Files, f => Assert.Contains(FormulaModel.Revision, FormulaModel.Url(f)));
        Assert.False(FormulaModel.IsInstalled(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString())));
    }
}
