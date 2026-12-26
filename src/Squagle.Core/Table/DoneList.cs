using Squagle.Ink;

namespace Squagle.Table;

/// <summary>
/// What I finished at this table (build 10): answers boxed since I joined, counted on the pages I share. Only a page's
/// name and a number leave this class, never an answer or a line of working.
/// </summary>
public sealed class DoneList
{
    public const int MaxPages = 30, MaxName = 60, MaxCount = 999;

    private sealed class Sheet
    {
        public required List<AnswerBox> Before;
        public string Title = "";
        public int Done;
    }

    private readonly Dictionary<string, Sheet> _sheets = new();
    private readonly List<Sheet> _shared = new();

    /// <summary>The first look at a page: what is boxed by now was finished before.</summary>
    public void See(string page, IReadOnlyList<Stroke> strokes)
    {
        if (!_sheets.ContainsKey(page)) _sheets[page] = new Sheet { Before = AnswerBoxes.Find(strokes) };
    }

    /// <summary>Counts a shared page again. A box that was erased or undone no longer counts.</summary>
    public void Count(string page, string title, IReadOnlyList<Stroke> strokes)
    {
        See(page, strokes);
        var sheet = _sheets[page];
        if (!_shared.Contains(sheet)) _shared.Add(sheet);
        // An old answer that was edited, or got a new box, sits in the same place and is still an old one.
        (sheet.Title, sheet.Done) = (title, AnswerBoxes.Find(strokes).Count(b => !sheet.Before.Any(o => o.Box.Id == b.Box.Id || Same(o.Area, b.Area))));
    }

    /// <summary>Pages with something finished, in the order they were shared.</summary>
    public IReadOnlyList<DonePage> Pages => Clean(_shared.Where(s => s.Done > 0).Select(s => new DonePage(Name(s.Title), s.Done)));

    /// <summary>A page that named itself after a line of working keeps that line to itself.</summary>
    private static string Name(string title) => title.Contains('=') ? "" : title;

    private static bool Same(RectF a, RectF b) =>
        MathF.Min(a.Right, b.Right) - MathF.Max(a.X, b.X) > 0.5f * MathF.Min(a.Width, b.Width)
        && MathF.Min(a.Bottom, b.Bottom) - MathF.Max(a.Y, b.Y) > 0.5f * MathF.Min(a.Height, b.Height);

    /// <summary>Someone else's list, kept to a sensible size.</summary>
    public static IReadOnlyList<DonePage> Clean(IEnumerable<DonePage>? pages) => (pages ?? []).Where(p => p is { N: > 0 }).Take(MaxPages).Select(p =>
    {
        string name = string.Concat((p.P ?? "").Where(c => !char.IsControl(c))).Trim();
        return new DonePage(name.Length > MaxName ? name[..MaxName].TrimEnd() : name, Math.Min(p.N, MaxCount));
    }).ToList();

    // ------------------------------------------------------------ in words

    /// <summary>"3 done", or nothing at all when there is nothing yet.</summary>
    public static string Words(IReadOnlyList<DonePage> pages) => pages.Count == 0 ? "" : $"{pages.Sum(p => p.N)} done";

    public static string Words(DonePage page) =>
        page.P.Length == 0 ? $"{page.N} without a name" : page.N == 1 ? page.P : $"{page.P}, {page.N} problems";
}
