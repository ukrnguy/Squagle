using System.Numerics;
using Microsoft.Data.Sqlite;
using Squagle.Formulas;
using Squagle.Ink;
using Squagle.Storage;

namespace Squagle.Tests;

public sealed class BlockTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "squagle-blocks-" + Guid.NewGuid().ToString("N"));
    private string File => Path.Combine(_dir, "Test.sqn");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public void Formulas_lay_out_from_several_threads()
    {
        var bad = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.For(0, 1000, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
        {
            string latex = Formulas[i % Formulas.Length];
            if (MathLayout.Layout(latex, 24) is { Ok: false } f) bad.Add(latex + ": " + f.Error);
        });
        Assert.Empty(bad);
    }

    /// <summary>M3 finish test: 50 formulas an engineering student writes, all laid out without error.</summary>
    public static readonly string[] Formulas =
    [
        @"E = mc^2",
        @"F = ma",
        @"\frac{a}{b}",
        @"x = \frac{-b \pm \sqrt{b^2 - 4ac}}{2a}",
        @"\sqrt[3]{x^2 + 1}",
        @"\int_0^1 x^2 \, dx = \frac{1}{3}",
        @"\int_{-\infty}^{\infty} e^{-x^2} dx = \sqrt{\pi}",
        @"\sum_{n=1}^{\infty} \frac{1}{n^2} = \frac{\pi^2}{6}",
        @"\prod_{i=1}^{n} i = n!",
        @"\lim_{x \to 0} \frac{\sin x}{x} = 1",
        @"\frac{d}{dx} \left( x^n \right) = n x^{n-1}",
        @"\frac{\partial f}{\partial x}",
        @"\nabla \cdot \vec{E} = \frac{\rho}{\varepsilon_0}",
        @"\nabla \times \vec{B} = \mu_0 \vec{J} + \mu_0 \varepsilon_0 \frac{\partial \vec{E}}{\partial t}",
        @"\oint_C \vec{F} \cdot d\vec{r}",
        @"\vec{F} = q \left( \vec{E} + \vec{v} \times \vec{B} \right)",
        @"\sigma = \frac{F}{A}",
        @"\varepsilon = \frac{\Delta L}{L_0}",
        @"\tau = \frac{T r}{J}",
        @"M = \int_A y \, \sigma \, dA",
        @"\delta = \frac{P L^3}{48 E I}",
        @"V = I R",
        @"P = V I \cos \phi",
        @"Z = R + j \omega L - \frac{j}{\omega C}",
        @"\omega_n = \sqrt{\frac{k}{m}}",
        @"m \ddot{x} + c \dot{x} + k x = F(t)",
        @"x(t) = A e^{-\zeta \omega_n t} \cos(\omega_d t + \phi)",
        @"\Delta U = Q - W",
        @"\eta = 1 - \frac{T_C}{T_H}",
        @"PV = nRT",
        @"Re = \frac{\rho v D}{\mu}",
        @"\dot{m} = \rho A v",
        @"p_1 + \frac{1}{2}\rho v_1^2 + \rho g h_1 = p_2 + \frac{1}{2}\rho v_2^2 + \rho g h_2",
        @"\begin{bmatrix} a & b \\ c & d \end{bmatrix}",
        @"\det(A) = ad - bc",
        @"A^{-1} = \frac{1}{\det A} \begin{pmatrix} d & -b \\ -c & a \end{pmatrix}",
        @"\mathbf{A}\mathbf{x} = \mathbf{b}",
        @"\lambda_{1,2} = \frac{\operatorname{tr} A \pm \sqrt{(\operatorname{tr} A)^2 - 4\det A}}{2}",
        @"f(x) = \begin{cases} x^2 & x \ge 0 \\ -x & x < 0 \end{cases}",
        @"\mathcal{L}\{f(t)\} = \int_0^\infty f(t) e^{-st} dt",
        @"e^{i\theta} = \cos\theta + i\sin\theta",
        @"\binom{n}{k} = \frac{n!}{k!(n-k)!}",
        @"\overline{x} = \frac{1}{n}\sum_{i=1}^n x_i",
        @"s = \sqrt{\frac{1}{n-1}\sum_{i=1}^{n} (x_i - \bar{x})^2}",
        @"\alpha + \beta + \gamma = 180^\circ",
        @"a^2 + b^2 = c^2",
        @"\log_{10} 1000 = 3",
        @"\ln(e) = 1",
        @"y = mx + b",
        @"\theta = \tan^{-1}\left(\frac{y}{x}\right)",
    ];

    [Fact]
    public void Fifty_formulas_lay_out()
    {
        Assert.Equal(50, Formulas.Length);
        var failures = new List<string>();
        foreach (var f in Formulas)
        {
            var fig = MathLayout.Layout(f, MathContent.DefaultFontSize);
            if (!fig.Ok || fig.Shapes.Count == 0 || fig.Width <= 2 * MathLayout.Padding || fig.Height <= 2 * MathLayout.Padding || fig.Width > 2000 || fig.Height > 400)
                failures.Add($"{f}: {fig.Error ?? $"{fig.Shapes.Count} shapes, {fig.Width}x{fig.Height}"}");
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    [Fact]
    public void Formula_ink_starts_at_the_padding()
    {
        var fig = MathLayout.Layout(@"\frac{a}{b}", 20);
        var pts = fig.Shapes.SelectMany(s => s.IsLine ? new[] { s.LineFrom, s.LineTo } : s.Path.Where(g => g.Kind != MathSegmentKind.Close).Select(g => g.P)).ToList();
        Assert.InRange(pts.Min(p => p.Y), MathLayout.Padding - 0.01f, MathLayout.Padding + 3);
        Assert.InRange(pts.Max(p => p.Y), fig.Height - MathLayout.Padding - 3, fig.Height);
        // A fraction stacks: taller than a plain letter.
        Assert.True(fig.Height > MathLayout.Layout("a", 20).Height * 1.5f);
    }

    [Theory]
    [InlineData(@"\frac{a")]
    [InlineData(@"\notacommand x")]
    [InlineData(@"\left( x")]
    public void Broken_formulas_report_an_error(string latex)
    {
        var fig = MathLayout.Layout(latex, 20);
        Assert.False(fig.Ok);
        Assert.False(string.IsNullOrWhiteSpace(fig.Error));
    }

    [Fact]
    public void Content_round_trips()
    {
        BlockContent[] all =
        [
            new TextContent("Hello\nwörld ✓", 18, 400, 48),
            new MathContent(@"\frac{1}{2}", 22, 30, 50),
            new ImageContent("abc123", 1920, 1080, 480, 270),
        ];
        foreach (var c in all) Assert.Equal(c, BlockCodec.Decode(BlockCodec.Encode(c)));
        Assert.Throws<InvalidDataException>(() => BlockCodec.Decode(BlockCodec.Encode(all[0])[..12]));
    }

    [Fact]
    public void Block_frame_follows_moves_resizes_and_rotations()
    {
        var doc = new InkDocument();
        var b = Stroke.CreateBlock(new TextContent("hi", 18, 200, 40), new Vector2(100, 100), 0xFFFFFFFF);
        doc.Add(b);
        Assert.Equal(new RectF(99, 99, 202, 42), b.Bounds);

        var m = Matrix3x2.CreateScale(2, new Vector2(100, 100)) * Matrix3x2.CreateRotation(MathF.PI / 2, new Vector2(100, 100));
        doc.Transform(new[] { b }, m);
        var c = b.BlockCorners();
        Assert.Equal(100, c[0].X, 3);
        Assert.Equal(500, c[1].Y, 3);   // x axis now points down, twice as long
        Assert.Equal(20, c[3].X, 3);    // y axis now points left
        var local = Vector2.Transform(new Vector2(200, 40), b.BlockToWorld);
        Assert.Equal(c[2].X, local.X, 3);
        Assert.Equal(c[2].Y, local.Y, 3);
    }

    [Fact]
    public void Editing_a_block_keeps_its_place_and_grows_along_its_axes()
    {
        var doc = new InkDocument();
        var ink = new Stroke(0xFFFFFFFF, 2, false);
        ink.Add(new InkPoint(0, 0, 0.5f));
        var b = Stroke.CreateBlock(new TextContent("one line", 18, 200, 24), new Vector2(10, 10), 0xFFFFFFFF);
        doc.Add(b);
        doc.Add(ink);
        var edited = b.WithContent(new TextContent("one line\ntwo lines", 18, 200, 48));
        doc.Remove(b);
        doc.Add(edited);
        doc.Commit(new ReplaceOp(new[] { b }, new[] { edited }));
        Assert.Same(edited, doc.Strokes[0]); // still under the ink
        Assert.Equal(58, edited.BlockCorners()[3].Y, 3);
        doc.Undo();
        Assert.Same(b, doc.Strokes[0]);
    }

    [Fact]
    public void Lasso_and_hit_test_see_the_whole_block()
    {
        var b = Stroke.CreateBlock(new ImageContent("x", 10, 10, 100, 100), new Vector2(0, 0), 0xFFFFFFFF);
        Assert.True(InkGeometry.HitStroke(b, new Vector2(50, 50), 1));
        Assert.False(InkGeometry.HitStroke(b, new Vector2(150, 50), 1));
        Vector2[] around = [new(-10, -10), new(110, -10), new(110, 110), new(-10, 110)];
        Vector2[] half = [new(-10, -10), new(50, -10), new(50, 110), new(-10, 110)];
        Assert.True(InkGeometry.IsLassoed(b, around));
        Assert.False(InkGeometry.IsLassoed(b, half));
    }

    [Fact]
    public void Blocks_and_pictures_survive_a_restart()
    {
        var png = Enumerable.Range(0, 5000).Select(i => (byte)(i * 7)).ToArray();
        string assetId;
        Guid textId, imageId;
        using (var store = NotebookStore.Open(File))
        {
            var page = store.OpenLastPage();
            var doc = new InkDocument();
            store.Attach(page.Id, doc);
            assetId = store.Put(png, "image/png");
            Assert.Equal(assetId, store.Put(png, "image/png"));
            var text = Stroke.CreateBlock(new TextContent("Beam deflection", 18, 300, 24), new Vector2(50, 60), 0xFFEDEBE6);
            var math = Stroke.CreateBlock(new MathContent(@"\delta = \frac{PL^3}{48EI}", 22, 120, 50), new Vector2(50, 100), 0xFFFF7A1A);
            var image = Stroke.CreateBlock(new ImageContent(assetId, 100, 50, 200, 100), new Vector2(50, 200), 0xFFFFFFFF);
            doc.Add(new[] { text, math, image });
            doc.Commit(new AddOp(new[] { text, math, image }));
            var edited = text.WithContent(new TextContent("Beam deflection (simply supported)", 18, 300, 24));
            doc.Remove(text);
            doc.Add(edited);
            doc.Commit(new ReplaceOp(new[] { text }, new[] { edited }));
            textId = edited.Id;
            imageId = image.Id;
        }
        using (var store = NotebookStore.Open(File))
        {
            var page = store.OpenLastPage();
            var doc = new InkDocument();
            store.Attach(page.Id, doc);
            Assert.Equal(3, doc.Strokes.Count);
            var text = doc.Strokes.Single(s => s.Id == textId);
            Assert.Equal("Beam deflection (simply supported)", ((TextContent)text.Block!).Text);
            Assert.Equal(0xFFEDEBE6, text.Color);
            var image = (ImageContent)doc.Strokes.Single(s => s.Id == imageId).Block!;
            Assert.Equal(png, store.Load(image.AssetId));
            Assert.Null(store.Load("missing"));
            // A page's blocks can be read without opening it: top to bottom, edits applied.
            var blocks = store.BlocksOf(page.Id);
            Assert.Equal(3, blocks.Count);
            Assert.Equal("Beam deflection (simply supported)", ((TextContent)blocks[0]).Text);
            Assert.IsType<MathContent>(blocks[1]);
            Assert.True(doc.Undo()); // the edit's undo step was saved too
            Assert.Equal("Beam deflection", ((TextContent)doc.Strokes.Single(s => s.IsBlock && s.Block is TextContent).Block!).Text);
        }
    }

    [Fact]
    public void Format_1_notebooks_are_upgraded()
    {
        using (var store = NotebookStore.Open(File)) store.OpenLastPage();
        using (var db = new SqliteConnection($"Data Source={File};Pooling=False"))
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = """
                DROP TABLE assets; ALTER TABLE elements DROP COLUMN content;
                DROP TABLE search; ALTER TABLE pages DROP COLUMN template; ALTER TABLE pages DROP COLUMN tags;
                ALTER TABLE pages DROP COLUMN thumb; ALTER TABLE notebooks DROP COLUMN color;
                PRAGMA user_version = 1;
                """;
            cmd.ExecuteNonQuery();
        }
        using (var store = NotebookStore.Open(File))
        {
            var page = store.OpenLastPage();
            var doc = new InkDocument();
            store.Attach(page.Id, doc);
            string id = store.Put(new byte[] { 1, 2, 3 }, "image/png");
            var b = Stroke.CreateBlock(new ImageContent(id, 1, 1, 10, 10), Vector2.Zero, 0xFFFFFFFF);
            doc.Add(b);
            doc.Commit(new AddOp(new[] { b }));
        }
        using (var store = NotebookStore.Open(File))
        {
            var doc = new InkDocument();
            store.Attach(store.OpenLastPage().Id, doc);
            Assert.Single(doc.Strokes);
        }
    }
}
