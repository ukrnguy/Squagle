using Squagle.Code;
using Xunit;

namespace Squagle.Core.Tests;

public class CodeTests
{
    private static List<(string Text, TokenKind Kind)> Tokens(string lang, string line) =>
        CodeHighlighter.Tokenize(lang, line)[0].Select(t => (line.Substring(t.Start, t.Length), t.Kind)).ToList();

    [Fact]
    public void Python_is_coloured()
    {
        var t = Tokens("python", "def f(x): return 2.5e3 * x  # load");
        Assert.Contains(("def", TokenKind.Keyword), t);
        Assert.Contains(("f", TokenKind.Function), t);
        Assert.Contains(("return", TokenKind.Keyword), t);
        Assert.Contains(("2.5e3", TokenKind.Number), t);
        Assert.Contains(("# load", TokenKind.Comment), t);
        Assert.Contains(("'hi'", TokenKind.String), Tokens("python", "s = 'hi' + \"there\""));
        Assert.Contains(("\"there\"", TokenKind.String), Tokens("python", "s = 'hi' + \"there\""));
    }

    [Fact]
    public void Matlab_transpose_is_not_a_string_and_block_comments_span_lines()
    {
        var t = Tokens("matlab", "B = A' * x; % note");
        Assert.DoesNotContain(t, x => x.Kind == TokenKind.String);
        Assert.Contains(("% note", TokenKind.Comment), t);
        Assert.Contains(("'hi'", TokenKind.String), Tokens("matlab", "disp('hi')"));
        var lines = CodeHighlighter.Tokenize("matlab", "%{\nanything here\n%}\nx = 1");
        Assert.All(lines[1], tok => Assert.Equal(TokenKind.Comment, tok.Kind));
        Assert.Contains(lines[3], tok => tok.Kind == TokenKind.Number);
    }

    [Fact]
    public void C_preprocessor_comments_and_chars()
    {
        var lines = CodeHighlighter.Tokenize("c", "#include <stdio.h>\nint main(void) { /* hi\n there */ char c = 'a'; return 0; }");
        Assert.Equal(TokenKind.Keyword, lines[0][0].Kind);
        Assert.Contains(lines[1], tok => tok.Kind == TokenKind.Comment);
        Assert.Equal(TokenKind.Comment, lines[2][0].Kind);
        Assert.Contains(lines[2], tok => tok.Kind == TokenKind.String);
    }

    [Theory]
    [InlineData("import numpy as np\nprint(np.pi)", "python")]
    [InlineData("#include <stdio.h>\nint main() {}", "c")]
    [InlineData("x = linspace(0, 1);\ny = x.^2;\nplot(x, y)", "matlab")]
    public void Language_is_guessed(string code, string lang) => Assert.Equal(lang, CodeHighlighter.Guess(code));

    [Fact]
    public async Task Python_cells_run_print_and_report_errors()
    {
        var python = await PythonRunner.FindAsync();
        if (python is null) return; // no Python on this machine
        var root = Path.Combine(Path.GetTempPath(), "sq-py-" + Guid.NewGuid());
        var ok = await PythonRunner.RunAsync(python, "for i in range(3):\n    print(i * i)", root, TimeSpan.FromSeconds(20));
        Assert.Equal("0\n1\n4", ok.Output.Replace("\r\n", "\n"));
        Assert.Equal(0, ok.ExitCode);

        var bad = await PythonRunner.RunAsync(python, "x = 1\nprint(y)", root, TimeSpan.FromSeconds(20));
        Assert.NotEqual(0, bad.ExitCode);
        Assert.Contains("NameError", bad.Output);
        Assert.Contains("line 2", bad.Output);
        Assert.DoesNotContain("run_cell", bad.Output);

        var slow = await PythonRunner.RunAsync(python, "import time\nprint('start', flush=True)\ntime.sleep(30)", root, TimeSpan.FromSeconds(2));
        Assert.True(slow.TimedOut);
        Assert.Contains("start", slow.Output);
        Directory.Delete(root, true);
    }

    [Fact]
    public void Code_blocks_round_trip()
    {
        var c = new Squagle.Ink.CodeContent("python", "print(1)", "1", 13, 300, 80);
        Assert.Equal(c, Squagle.Ink.BlockCodec.Decode(Squagle.Ink.BlockCodec.Encode(c)));
    }
}
