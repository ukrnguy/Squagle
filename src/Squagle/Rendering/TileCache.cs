using System.Numerics;
using Microsoft.Graphics.Canvas;
using Squagle.Ink;
using Windows.UI;

namespace Squagle.Rendering;

/// <summary>
/// Finished ink, pre-drawn into square bitmaps ("tiles") at one zoom and rotation (the cache's basis).
/// Panning then only copies tiles to the screen, so a page with 10,000 strokes pans as fast as an empty one.
/// While zooming or rotating, the tiles are stretched; once the fingers lift, a new cache is built at the
/// new zoom and filled in a few tiles per frame, with the old one shown underneath until it is complete.
/// </summary>
internal sealed class TileCache : IDisposable
{
    /// <summary>Tile edge in DIPs (320 pixels at 125% display scale).</summary>
    public const float Size = 256f;

    private readonly Dictionary<(int X, int Y), Tile> _tiles = new();
    private long _clock;

    public sealed class Tile
    {
        /// <summary>Null when the tile has no ink: nothing to draw, no memory used.</summary>
        public CanvasRenderTarget? Target;
        public bool Dirty;
        public long LastUsed;
    }

    public TileCache(float scale, float rotation, float dpi)
    {
        Scale = scale;
        Rotation = rotation;
        Dpi = dpi;
        Basis = Matrix3x2.CreateScale(scale) * Matrix3x2.CreateRotation(rotation);
        Matrix3x2.Invert(Basis, out var inv);
        InverseBasis = inv;
    }

    public float Scale { get; }
    public float Rotation { get; }
    public float Dpi { get; }

    /// <summary>World to tile space (no translation).</summary>
    public Matrix3x2 Basis { get; }
    public Matrix3x2 InverseBasis { get; }
    public int Count => _tiles.Count;
    public int Allocated => _tiles.Values.Count(t => t.Target is not null);

    public bool Matches(ViewState v) => MathF.Abs(v.Scale - Scale) < 1e-4f && MathF.Abs(v.Rotation - Rotation) < 1e-5f;

    /// <summary>Tile space to screen for the current view: a plain translation when the view matches the basis.</summary>
    public Matrix3x2 ToScreen(ViewState v) => InverseBasis * v.WorldToScreen;

    public (int X0, int Y0, int X1, int Y1) RangeForTileSpace(RectF r) =>
        ((int)MathF.Floor(r.X / Size), (int)MathF.Floor(r.Y / Size), (int)MathF.Floor(r.Right / Size), (int)MathF.Floor(r.Bottom / Size));

    public (int X0, int Y0, int X1, int Y1) RangeForWorld(RectF world) => RangeForTileSpace(world.Transform(Basis));

    public (int X0, int Y0, int X1, int Y1) RangeForScreen(ViewState v, float width, float height) =>
        RangeForTileSpace(new RectF(0, 0, width, height).Transform(v.ScreenToWorld * Basis));

    public RectF WorldBounds((int X, int Y) key) => new RectF(key.X * Size, key.Y * Size, Size, Size).Transform(InverseBasis);

    public bool TryGet((int X, int Y) key, out Tile tile)
    {
        if (_tiles.TryGetValue(key, out tile!))
        {
            tile.LastUsed = ++_clock;
            return true;
        }
        return false;
    }

    /// <summary>Draws the tile's ink from scratch (new tile, or one whose ink changed).</summary>
    public Tile Paint(CanvasDevice device, (int X, int Y) key, IReadOnlyList<Stroke> strokes, HashSet<Stroke>? hidden)
    {
        if (!_tiles.TryGetValue(key, out var tile)) _tiles[key] = tile = new Tile();
        tile.LastUsed = ++_clock;
        tile.Dirty = false;

        var area = WorldBounds(key);
        CanvasDrawingSession? ds = null;
        try
        {
            // Text, formulas and pictures sit under the ink, so handwriting on a picture stays visible.
            for (int pass = 0; pass < 2; pass++)
            {
                bool blocks = pass == 0;
                foreach (var s in strokes)
                {
                    if (s.IsBlock != blocks || !s.Bounds.Intersects(area) || (hidden is not null && hidden.Contains(s))) continue;
                    ds ??= Begin(device, key, tile, clear: true);
                    ds.DrawImage(InkRenderer.GetCache(device, s));
                }
            }
            if (ds is null && tile.Target is not null)
            {
                tile.Target.Dispose();
                tile.Target = null;
            }
        }
        finally
        {
            ds?.Dispose();
        }
        return tile;
    }

    /// <summary>A new stroke on top of everything: draw it onto the tiles that already exist.</summary>
    public void DrawOnTop(CanvasDevice device, Stroke s)
    {
        var (x0, y0, x1, y1) = RangeForWorld(s.Bounds);
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                if (!_tiles.TryGetValue((x, y), out var tile) || tile.Dirty) continue;
                if (!s.Bounds.Intersects(WorldBounds((x, y)))) continue;
                using var ds = Begin(device, (x, y), tile, clear: tile.Target is null);
                ds.DrawImage(InkRenderer.GetCache(device, s));
            }
    }

    private CanvasDrawingSession Begin(CanvasDevice device, (int X, int Y) key, Tile tile, bool clear)
    {
        tile.Target ??= new CanvasRenderTarget(device, Size, Size, Dpi);
        var ds = tile.Target.CreateDrawingSession();
        if (clear) ds.Clear(Color.FromArgb(0, 0, 0, 0));
        ds.Transform = Basis * Matrix3x2.CreateTranslation(-key.X * Size, -key.Y * Size);
        return ds;
    }

    /// <summary>Marks tiles whose ink changed inside a world rectangle; they are redrawn before they are shown.</summary>
    public void Invalidate(RectF world)
    {
        if (world.IsEmpty) return;
        var (x0, y0, x1, y1) = RangeForWorld(world);
        if ((long)(x1 - x0 + 1) * (y1 - y0 + 1) > _tiles.Count)
        {
            foreach (var (key, tile) in _tiles)
                if (key.X >= x0 && key.X <= x1 && key.Y >= y0 && key.Y <= y1) tile.Dirty = true;
            return;
        }
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
                if (_tiles.TryGetValue((x, y), out var tile)) tile.Dirty = true;
    }

    /// <summary>Frees the least recently shown tiles beyond <paramref name="max"/>, and dirty tiles off screen.</summary>
    public void Trim(HashSet<(int, int)> visible, int max)
    {
        List<(int, int)>? drop = null;
        foreach (var (key, tile) in _tiles)
            if (tile.Dirty && !visible.Contains(key)) (drop ??= new()).Add(key);
        if (drop is not null) foreach (var key in drop) Remove(key);

        if (_tiles.Count <= max) return;
        foreach (var key in _tiles.Where(kv => !visible.Contains(kv.Key)).OrderBy(kv => kv.Value.LastUsed)
                     .Take(_tiles.Count - max).Select(kv => kv.Key).ToList())
            Remove(key);
    }

    private void Remove((int, int) key)
    {
        if (_tiles.Remove(key, out var tile)) tile.Target?.Dispose();
    }

    public void Dispose()
    {
        foreach (var tile in _tiles.Values) tile.Target?.Dispose();
        _tiles.Clear();
    }
}
