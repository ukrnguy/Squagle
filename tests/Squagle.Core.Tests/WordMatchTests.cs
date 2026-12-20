using Squagle.Search;

public class WordMatchTests
{
    [Theory]
    [InlineData("hold", true)]
    [InlineData("pen hold", true)]
    [InlineData("HOLD Pen", true)]
    [InlineData("", true)]
    [InlineData("  ", true)]
    [InlineData("hold eraser", false)]
    public void EveryWordMustAppear(string q, bool expected) =>
        Assert.Equal(expected, WordMatch.All(q, "Hold time", "pen gestures snap", null));
}
