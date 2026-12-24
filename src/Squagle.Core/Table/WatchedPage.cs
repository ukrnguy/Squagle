using Squagle.Ink;

namespace Squagle.Table;

public sealed class WatchedSheet(RectF area, int version)
{
    public RectF Area { get; internal set; } = area;
    /// <summary>The version the owner has. The picture may still be an older one.</summary>
    public int Version { get; internal set; } = version;
    public TablePicture? Picture { get; internal set; }
    public int PictureVersion { get; internal set; }
    internal DateTime Asked { get; set; }
}

/// <summary>A friend's page as a watcher has it. It is only ever drawn: nothing here can reach the friend's notebook.</summary>
public sealed class WatchedPage(string owner, string share)
{
    private readonly Dictionary<string, Stroke> _strokes = new();
    private readonly SortedDictionary<int, InkMessage> _early = new();
    private List<Stroke>? _ordered;
    private RectF _look = RectF.Empty;

    public string Owner { get; } = owner;
    public string Share { get; } = share;
    public string Title { get; private set; } = "";
    public bool Arrived { get; private set; }
    public int Rev { get; private set; }
    /// <summary>Goes up with every visible change.</summary>
    public int Stamp { get; private set; }

    public IReadOnlyList<Stroke> Strokes => _ordered ??= _strokes.Values.OrderBy(s => s.Seq).ToList();
    public List<WatchedSheet> Sheets { get; } = new();
    public IReadOnlyList<Cover> Covers { get; private set; } = [];

    /// <summary>The part of the page on screen; pictures are asked for only there.</summary>
    public void Look(RectF area) => _look = area;

    internal bool Missing => _early.Count > 0;

    internal void Apply(PageMessage m)
    {
        if (Arrived && m.Rev < Rev) return;
        _strokes.Clear();
        foreach (var s in m.Strokes) Put(s);
        (Title, Rev, Arrived) = (m.Title, m.Rev, true);
        SetSheets(m.Sheets);
        Covers = m.Covers.Where(Fits).ToList();
        foreach (int old in _early.Keys.Where(r => r <= Rev).ToList()) _early.Remove(old);
        CatchUp();
        Changed();
    }

    internal void Apply(InkMessage m)
    {
        if (Arrived && m.Rev <= Rev) return;
        if (_early.Count < 200) _early[m.Rev] = m;
        if (Arrived) CatchUp();
    }

    internal void Apply(SheetMessage m)
    {
        if (m.Index < 0 || m.Index >= Sheets.Count) return;
        var s = Sheets[m.Index];
        if (s.Picture is not null && m.Version < s.PictureVersion) return;
        (s.Picture, s.PictureVersion) = (new TablePicture(m.Type, m.Data), m.Version);
        Changed();
    }

    /// <summary>Sheets on screen whose picture is missing or old, and that weren't asked for in the last few seconds.</summary>
    internal List<int> TakeWanted(DateTime now)
    {
        var want = new List<int>();
        if (!Arrived || _look.IsEmpty) return want;
        for (int i = 0; i < Sheets.Count && want.Count < 4; i++)
        {
            var s = Sheets[i];
            if (!s.Area.Intersects(_look) || s.Picture is not null && s.PictureVersion >= s.Version || now - s.Asked < TimeSpan.FromSeconds(5)) continue;
            s.Asked = now;
            want.Add(i);
        }
        return want;
    }

    private void CatchUp()
    {
        bool any = false;
        while (_early.Remove(Rev + 1, out var m))
        {
            foreach (var id in m.Gone) _strokes.Remove(id);
            foreach (var s in m.Add) Put(s);
            if (m.Sheets is not null) SetSheets(m.Sheets);
            if (m.Covers is not null) Covers = m.Covers.Where(Fits).ToList();
            Rev = m.Rev;
            any = true;
        }
        if (any) Changed();
    }

    private void SetSheets(IReadOnlyList<SheetInfo> sheets)
    {
        var good = sheets.Where(s => Fits(s.X, s.Y, s.W, s.H)).Take(400).ToList();
        if (Sheets.Count > good.Count) Sheets.RemoveRange(good.Count, Sheets.Count - good.Count);
        for (int i = 0; i < good.Count; i++)
        {
            var area = new RectF(good[i].X, good[i].Y, good[i].W, good[i].H);
            if (i >= Sheets.Count) { Sheets.Add(new WatchedSheet(area, good[i].V)); continue; }
            var s = Sheets[i];
            if (s.Version != good[i].V) s.Asked = default; // a newer picture may be asked for right away
            if (s.Area != area) (s.Picture, s.PictureVersion) = (null, 0);
            (s.Area, s.Version) = (area, good[i].V);
        }
    }

    private void Put(InkStroke s)
    {
        if (!Guid.TryParseExact(s.Id, "N", out var id) || s.P is not { Length: >= 3 and < 600_000 } || !(s.W is > 0 and < 500)) return;
        var stroke = new Stroke(id, s.Q, s.C, s.W, s.H);
        stroke.AddRange(InkPoints.Unpack(s.P));
        if (_strokes.Remove(s.Id, out var old)) old.InvalidateCache();
        _strokes[s.Id] = stroke;
    }

    private void Changed()
    {
        _ordered = null;
        Stamp++;
    }

    private static bool Fits(Cover c) => Fits(c.X, c.Y, c.W, c.H);
    private static bool Fits(float x, float y, float w, float h) =>
        float.IsFinite(x) && float.IsFinite(y) && MathF.Abs(x) < 1e7f && MathF.Abs(y) < 1e7f && w is > 0 and < 5000 && h is > 0 and < 5000;
}
