using System.Numerics;
using Squagle.Formulas;
using Squagle.Ink;
using Squagle.Objects;
using Squagle.Pages;
using Squagle.Precision;
using Squagle.Storage;

namespace Squagle.Study;

/// <summary>Block sizes only the app can measure (Windows draws the lettering); tests pass estimates.</summary>
public sealed record ExampleMeasure(Func<string, float, float, float> TextHeight, Func<string, float, (float Width, float Height)> Calc);

/// <summary>
/// The "Example" notebook a new student starts on: a solved beam problem, a live calculation, its plot, and three
/// tips in the margin. Built from code, so it always matches the app. Made once, on a first start with no notebooks.
/// </summary>
public static class ExampleNotebook
{
    public const string Title = "Example";
    public const string PageTitle = "Beam with a centre load";
    public const string CalcSource =
        "# Live sums: change a number, the rest follows\nP = 12 kN\nL = 4 m\nS = 150 cm^3\nR = P / 2\nM = P L / 4\nsigma = M / S";
    public const string PlotSource = "y = 12 - 6 abs(x - 2)\nx = 0 .. 4\ny = 0 .. 14";

    private const uint Ink = 0xFFEDEBE6, Muted = 0xFF9C9890;
    private const float G = PageGeometry.GridSpacing;

    /// <summary>
    /// A first start: the choice was never made, no tabs were ever saved, and there is no notebook. Everyone else,
    /// including someone who deleted every notebook, never sees the example.
    /// </summary>
    public static bool ShouldMake(AppSettings settings, string notebookFolder, string sessionFile) =>
        settings.ExampleNotebook is null && !File.Exists(sessionFile) && !NotebookPaths.HasNotebooks(notebookFolder);

    /// <summary>Creates the notebook in <paramref name="library"/> with its page filled in and saved.</summary>
    public static NotebookStore Create(Library library, ExampleMeasure measure)
    {
        var store = library.CreateNotebook(Title);
        var page = store.OpenLastPage();
        store.RenameSection(store.Sections()[0].Id, "Statics");
        store.RenamePage(page.Id, PageTitle);
        store.SaveSettings(page.Id, PageSettings.Default);
        var doc = new InkDocument();
        store.Attach(page.Id, doc);
        doc.Add(Build(measure)); // no undo step: Ctrl+Z on the example never empties it
        store.Flush();
        store.Detach();
        return store;
    }

    /// <summary>Everything on the page, placed on the 5 mm grid of one Letter sheet.</summary>
    public static List<Stroke> Build(ExampleMeasure measure)
    {
        var items = new List<Stroke>();
        void Text(string text, float x, float y, float width, float size, uint color) =>
            items.Add(Stroke.CreateBlock(new TextContent(text, size, width * G, measure.TextHeight(text, size, width * G)), new Vector2(x, y) * G, color));
        void Math(string latex, float x, float y, float size = 18)
        {
            var fig = MathLayout.Layout(latex, size);
            items.Add(Stroke.CreateBlock(new MathContent(latex, size, fig.Width, fig.Height), new Vector2(x, y) * G, Ink));
        }
        void Shape(ShapeKind kind, float width, uint color, SmartStyle? style, params Vector2[] at) =>
            items.Add(Stroke.ForSmart(SmartObject.For(new ShapeFit(kind, at.Select(p => p * G).ToList())) with { Style = style ?? SmartStyle.Default }, color, width));

        Text("Beam with a centre load", 2, 1.5f, 27, 22, Ink);
        Text("A 4 m steel beam carries 12 kN at mid-span. Find the support reactions, the largest bending moment and the bending stress.",
            2, 4, 27, 15, Ink);

        // The figure: beam on a pin and a roller, the load, and the span.
        Shape(ShapeKind.Rectangle, 2.4f, Ink, null, new(4, 12), new(26, 12), new(26, 13), new(4, 13));
        items.Add(Stroke.CreateBlock(new SymbolContent("pin", 44, 40), new Vector2(4 * G - 22, 13 * G - 1), Ink));
        items.Add(Stroke.CreateBlock(new SymbolContent("roller", 44, 44), new Vector2(26 * G - 22, 13 * G - 1), Ink));
        Shape(ShapeKind.Arrow, 2.4f, Ink, null, new(15, 9), new(15, 12));
        Math(@"P = 12\ \text{kN}", 15.6f, 9);
        Math("A", 3.6f, 10.4f);
        Math("B", 25.6f, 10.4f);
        Shape(ShapeKind.Line, 1.2f, Muted, new SmartStyle(ArrowStart: true, ArrowEnd: true), new(4, 17), new(26, 17));
        Math(@"L = 4\ \text{m}", 13.6f, 17.4f);

        // The solution, one line per question.
        Text("Reactions", 2, 20.4f, 7, 14, Muted);
        Math(@"R_A = R_B = \frac{P}{2} = 6\ \text{kN}", 10, 19.6f);
        Text("Largest moment", 2, 23.7f, 7, 14, Muted);
        Math(@"M = \frac{P L}{4} = 12\ \text{kN} \cdot \text{m}", 10, 22.9f);
        Text("Bending stress", 2, 27f, 7, 14, Muted);
        Math(@"\sigma = \frac{M}{S} = 80\ \text{MPa}", 10, 26.2f);

        var (cw, ch) = measure.Calc(CalcSource, CalcContent.DefaultFontSize);
        items.Add(Stroke.CreateBlock(new CalcContent(CalcSource, CalcContent.DefaultFontSize, cw, ch), new Vector2(2, 30) * G, Ink));

        Text("Bending moment along the beam (kN·m, x in m)", 2, 40.5f, 27, 14, Muted);
        items.Add(Stroke.CreateBlock(new PlotContent(PlotSource, 24 * G, 11 * G), new Vector2(2, 42) * G, Ink));

        // Three tips in the margin; a leader line points at what each one is about.
        Text("Draw it rough. Hold the pen still at the end of a shape and it snaps clean.", 31, 11.5f, 11, 13, Muted);
        Shape(ShapeKind.Line, 1f, Muted, null, new(30.6f, 12.5f), new(28.4f, 12.5f));
        Text("Change a number. Press T, tap the sums and edit P. Every answer follows.", 31, 30.8f, 11, 13, Muted);
        float pRow = 30 + 1.5f * 1.45f * CalcContent.DefaultFontSize / G;
        Shape(ShapeKind.Line, 1f, Muted, null, new(30.6f, pRow), new(2.6f + cw / G, pRow));
        Text("Done here? Open Home, hold or right-click the Example cover and delete it. It won't come back.", 31, 42, 11, 13, Muted);
        return items;
    }
}
