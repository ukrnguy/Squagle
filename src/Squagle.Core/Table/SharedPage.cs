using System.Numerics;
using Squagle.Ink;
using Squagle.Pages;

namespace Squagle.Table;

/// <summary>
/// The page someone is sharing, seen from its owner's side: what watchers have, and what to send so they catch up.
/// Pen strokes go as strokes. Everything else (paper, text, formulas, pictures, shapes) goes as one picture a sheet,
/// drawn by the app. Boxed answers go as covers; the ink under them is never put in a message.
/// </summary>
public sealed class SharedPage : IDisposable
{
    public const float CellWidth = 1600, CellHeight = 1200;
    private const int MaxSheets = 300;

    private readonly InkDocument _doc;
    private PageSettings _settings;
    private readonly HashSet<string> _sent = new();
    private readonly HashSet<string> _changed = new();
    private readonly HashSet<Guid> _shown = new();
    private readonly List<SheetInfo> _sheets = new();
    private List<AnswerBox> _boxes = [];
    private List<Cover> _covers = [];
    private List<SheetInfo> _sentSheets = [];
    private List<Cover> _sentCovers = [];
    private int _taken = -1;

    /// <param name="page">The page's own id, so it is known again when it is shared a second time. It is never sent.</param>
    public SharedPage(InkDocument doc, PageSettings settings, string title, string? page = null)
    {
        (_doc, _settings, Title, Page) = (doc, settings, title, page ?? Id);
        _doc.Changed += OnChanged;
        Refresh();
    }

    public string Id { get; } = Guid.NewGuid().ToString("N")[..8];
    public string Title { get; set; }
    internal string Page { get; }
    internal IReadOnlyList<Stroke> Strokes => _doc.Strokes;
    public int Rev { get; private set; }

    /// <summary>Counts every change, sent or not, so a small picture is only made again when needed.</summary>
    public int Edits { get; private set; }

    /// <summary>False until the whole page has gone out once; changes mean nothing before that.</summary>
    public bool Started { get; private set; }

    public IReadOnlyList<SheetInfo> Sheets => _sheets;

    /// <summary>Boxed answers watchers can't see yet, top to bottom.</summary>
    public IReadOnlyList<AnswerBox> Covered => _boxes;

    // ------------------------------------------------------------ what the owner does

    /// <summary>Uncovers one boxed answer for the people watching.</summary>
    public void Show(Guid box)
    {
        if (!_shown.Add(box)) return;
        Edits++;
        Refresh();
    }

    public void ShowAll()
    {
        foreach (var b in _boxes.ToList()) Show(b.Box.Id);
    }

    public PageSettings Settings
    {
        get => _settings;
        set
        {
            if (_settings == value) return;
            _settings = value;
            _sheets.Clear();
            Refresh();
            PicturesChanged();
        }
    }

    /// <summary>Something in the pictures looks different although no stroke changed (a photo finished loading).</summary>
    public void PicturesChanged()
    {
        Edits++;
        for (int i = 0; i < _sheets.Count; i++) Bump(i);
    }

    private void OnChanged(StrokeChange change)
    {
        Edits++;
        foreach (var s in change.Strokes) _changed.Add(Key(s));
        if (change.Strokes.Any(InPicture))
        {
            // Answers further down can depend on a changed number, so sheets with worked-out blocks are drawn again too.
            bool sums = change.Strokes.Any(s => s.Block is CalcContent or MathContent or TextContent);
            for (int i = 0; i < _sheets.Count; i++)
                if (change.Dirty.Intersects(Area(_sheets[i])) || sums && _doc.Strokes.Any(s => s.IsBlock && s.Block is not (ImageContent or PdfPageContent or TextContent) && s.Bounds.Intersects(Area(_sheets[i]))))
                    Bump(i);
        }
    }

    // ------------------------------------------------------------ what goes out

    /// <summary>The whole page as it is now. Call <see cref="TakeChanges"/> first, so earlier watchers aren't left behind.</summary>
    public PageMessage Snapshot()
    {
        Refresh();
        Started = true;
        _sent.Clear();
        _changed.Clear();
        var strokes = Visible().Select(Pack).ToList();
        foreach (var s in strokes) _sent.Add(s.Id);
        (_sentSheets, _sentCovers) = (_sheets.ToList(), _covers);
        return new PageMessage(Id, Title, Rev, _sentSheets, strokes, _sentCovers);
    }

    /// <summary>What changed since the last call, or null.</summary>
    public InkMessage? TakeChanges()
    {
        if (Edits == _taken) return null;
        _taken = Edits;
        Refresh();
        var add = new List<InkStroke>();
        var now = new HashSet<string>();
        foreach (var s in Visible())
        {
            string key = Key(s);
            now.Add(key);
            if (!_sent.Contains(key) || _changed.Contains(key)) add.Add(Pack(s));
        }
        var gone = _sent.Where(k => !now.Contains(k)).ToList();
        var sheets = _sheets.SequenceEqual(_sentSheets) ? null : _sheets.ToList();
        var covers = _covers.SequenceEqual(_sentCovers) ? null : _covers;
        _changed.Clear();
        if (add.Count == 0 && gone.Count == 0 && sheets is null && covers is null) return null;
        _sent.Clear();
        _sent.UnionWith(now);
        (_sentSheets, _sentCovers) = (sheets ?? _sentSheets, covers ?? _sentCovers);
        return new InkMessage(Id, ++Rev, add, gone, sheets, covers);
    }

    /// <summary>Works the boxes and sheets out again. The app calls it right before it draws a picture, so covers are never late.</summary>
    public void Refresh()
    {
        _boxes = AnswerBoxes.Find(_doc.Strokes).Where(b => !_shown.Contains(b.Box.Id)).OrderBy(b => b.Area.Y).ToList();
        var covers = _boxes.Select(b => new Cover(Key(b.Box), b.Area.X, b.Area.Y, b.Area.Width, b.Area.Height)).ToList();
        FindSheets();
        foreach (var c in covers.Except(_covers).Concat(_covers.Except(covers)))
            for (int i = 0; i < _sheets.Count; i++)
                if (Area(_sheets[i]).Intersects(new RectF(c.X, c.Y, c.W, c.H))) Bump(i);
        _covers = covers;
    }

    /// <summary>The pen strokes watchers may see.</summary>
    public IEnumerable<Stroke> Visible() => _doc.Strokes.Where(s => !InPicture(s) && !_boxes.Any(b => b.Hides(s)));

    /// <summary>Shapes have hatching, arrowheads and labels only the app can draw, so they are in the picture.</summary>
    public static bool InPicture(Stroke s) => s.IsBlock || s.IsShape;

    private static string Key(Stroke s) => s.Id.ToString("N");

    private static RectF Area(SheetInfo s) => new(s.X, s.Y, s.W, s.H);

    private void Bump(int i) => _sheets[i] = _sheets[i] with { V = _sheets[i].V + 1 };

    private void FindSheets()
    {
        if (_settings.Layout == PageLayout.Pages)
        {
            int count = Math.Min(MaxSheets, PageGeometry.PageCount(_settings.Size, _doc.ContentBottom));
            if (_sheets.Count > count) _sheets.RemoveRange(count, _sheets.Count - count);
            for (int i = _sheets.Count; i < count; i++) Add(PageGeometry.PageRect(_settings.Size, i));
            return;
        }
        // The endless canvas goes in cells, but only the ones with something on them. Cells keep their number.
        var have = _sheets.Select(s => ((int)MathF.Round(s.X / CellWidth), (int)MathF.Round(s.Y / CellHeight))).ToHashSet();
        foreach (var s in _doc.Strokes)
        {
            var b = s.Bounds;
            if (b.IsEmpty) continue;
            for (int y = (int)MathF.Floor(b.Y / CellHeight); y <= (int)MathF.Floor(b.Bottom / CellHeight); y++)
                for (int x = (int)MathF.Floor(b.X / CellWidth); x <= (int)MathF.Floor(b.Right / CellWidth); x++)
                {
                    if (_sheets.Count >= MaxSheets) return;
                    if (have.Add((x, y))) Add(new RectF(x * CellWidth, y * CellHeight, CellWidth, CellHeight));
                }
        }
        if (_sheets.Count == 0) Add(new RectF(0, 0, CellWidth, CellHeight));
    }

    private void Add(RectF r) => _sheets.Add(new SheetInfo(r.X, r.Y, r.Width, r.Height, 1));

    private static InkStroke Pack(Stroke s) => new(Key(s), s.Seq, s.Color, MathF.Round(s.Width, 2), s.IsHighlighter, InkPoints.Pack(s.Points));

    public void Dispose() => _doc.Changed -= OnChanged;
}

/// <summary>Points as small whole numbers: tenths of a page unit, each as the step from the one before.</summary>
public static class InkPoints
{
    public static int[] Pack(IReadOnlyList<InkPoint> points)
    {
        var p = new int[points.Count * 3];
        int x = 0, y = 0, w = 0;
        for (int i = 0; i < points.Count; i++)
        {
            int nx = (int)MathF.Round(points[i].X * 10), ny = (int)MathF.Round(points[i].Y * 10), nw = (int)MathF.Round(Math.Clamp(points[i].Pressure, 0, 1) * 255);
            (p[i * 3], p[i * 3 + 1], p[i * 3 + 2]) = (nx - x, ny - y, nw - w);
            (x, y, w) = (nx, ny, nw);
        }
        return p;
    }

    public static IEnumerable<InkPoint> Unpack(int[] p)
    {
        int x = 0, y = 0, w = 0;
        for (int i = 0; i + 2 < p.Length; i += 3)
        {
            unchecked { x += p[i]; y += p[i + 1]; w += p[i + 2]; }
            yield return new InkPoint(x / 10f, y / 10f, Math.Clamp(w / 255f, 0f, 1f));
        }
    }
}
