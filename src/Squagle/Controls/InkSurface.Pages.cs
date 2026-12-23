using System.Numerics;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.Graphics.Canvas;
using Squagle.Ink;
using Squagle.Pages;
using Squagle.Rendering;
using Windows.Storage.Streams;

namespace Squagle.Controls;

/// <summary>M4: switching pages in place, jumping to a search hit, and tab thumbnails.</summary>
public sealed partial class InkSurface
{
    public const int ThumbWidth = 72, ThumbHeight = 92;

    /// <summary>
    /// Another page was loaded into <see cref="Document"/> (tab switch). Drops everything tied to the old
    /// page: open boxes, selection, cached tiles; then shows the new page where it was left.
    /// </summary>
    public void PageLoaded(PageSettings settings, ViewState? view)
    {
        CancelEdit();
        ForgetLive();
        Sleep3D(keep: false);
        _gesture = Gesture.None;
        _wet = null;
        _snapped = null;
        _scratch = null;
        _pendingRing = null;
        StopHold();
        HideChips();
        _lasso.Clear();
        _hidden = null;
        _selection = new List<Stroke>();
        _selectionSet = new HashSet<Stroke>();
        _settings = settings;
        DropTiles();
        InvalidateDry();
        if (view is { } v) View = v;
        else if (ActualWidth > 0) ResetView(keepPlace: false);
        else _viewInitialized = false;
        Render();
        SelectionChanged?.Invoke();
    }

    /// <summary>Scrolls so a part of the page (a search hit) is in the middle of the view, at the current zoom.</summary>
    public void ShowArea(RectF world)
    {
        if (world.IsEmpty) return;
        var centre = new Vector2(world.X + world.Width / 2, world.Y + world.Height / 2);
        var screenCentre = new Vector2((float)ActualWidth / 2, (float)ActualHeight / 3);
        var now = _view.ToScreen(centre);
        SetView(_view.WithOffset(_view.Offset + screenCentre - now), settled: true);
    }

    /// <summary>
    /// A small picture of the page for its tab: the sheet in the middle of the view in page mode, or what
    /// is on screen on the infinite canvas. PNG bytes, or null before the first frame.
    /// </summary>
    public async Task<byte[]?> RenderThumbnailAsync()
    {
        if (_swap is null || ActualWidth < 1) return null;
        RectF area;
        if (_settings.Layout == PageLayout.Pages)
        {
            var centre = _view.ToWorld(new Vector2((float)ActualWidth / 2, (float)ActualHeight / 2));
            var (_, h) = PageGeometry.SizeOf(_settings.Size);
            int index = Math.Clamp((int)MathF.Floor(centre.Y / (h + PageGeometry.PageGap)), 0, Math.Max(0, PageCount - 1));
            area = PageGeometry.PageRect(_settings.Size, index);
        }
        else
        {
            area = new RectF(0, 0, (float)ActualWidth, (float)ActualHeight).Transform(_view.ScreenToWorld);
        }

        float scale = MathF.Min(ThumbWidth / area.Width, ThumbHeight / area.Height);
        using var target = new CanvasRenderTarget(_device, ThumbWidth, ThumbHeight, 96);
        using (var ds = target.CreateDrawingSession())
        {
            ds.Clear(PaperRenderer.Paper);
            ds.Transform = Matrix3x2.CreateTranslation(-area.X, -area.Y) * Matrix3x2.CreateScale(scale)
                * Matrix3x2.CreateTranslation((ThumbWidth - area.Width * scale) / 2, (ThumbHeight - area.Height * scale) / 2);
            for (int pass = 0; pass < 2; pass++)
                foreach (var s in Document.Strokes)
                    if (s.IsBlock == (pass == 0) && s.Bounds.Intersects(area))
                        ds.DrawImage(InkRenderer.GetCache(_device, s));
        }
        using var stream = new InMemoryRandomAccessStream();
        await target.SaveAsync(stream, CanvasBitmapFileFormat.Png);
        var bytes = new byte[stream.Size];
        stream.Seek(0);
        await stream.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
        return bytes;
    }

    /// <summary>Adds a ready-made set of blocks (an imported PDF) as one undo step.</summary>
    public void AddBlocks(IReadOnlyList<Stroke> blocks)
    {
        if (blocks.Count == 0) return;
        Document.Add(blocks);
        Document.Commit(new AddOp(blocks));
    }

    /// <summary>Scrolls to an element (a search hit) and selects it. False if it isn't on this page.</summary>
    public bool Reveal(Guid id)
    {
        var s = Document.Strokes.FirstOrDefault(x => x.Id == id);
        if (s is null) return false;
        ShowArea(s.Bounds);
        Select(new[] { s });
        return true;
    }

    /// <summary>A PDF was dropped onto the page; the window imports it as a new page.</summary>
    public event Action<Windows.Storage.StorageFile>? PdfDropped;
}
