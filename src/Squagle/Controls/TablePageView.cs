using System.Numerics;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Squagle.Ink;
using Squagle.Rendering;
using Squagle.Table;
using Windows.Storage.Streams;
using Windows.System;

namespace Squagle.Controls;

/// <summary>
/// A friend's page at the study table, live. Fingers, mouse and keys move and zoom it; the pen draws with the marker
/// (TablePageView.Marker.cs). There is no notebook behind it.
/// </summary>
public sealed partial class TablePageView : UserControl
{
    private readonly CanvasControl _canvas = new() { CustomDevice = CanvasDevice.GetSharedDevice() };
    private readonly Dictionary<int, (int Version, CanvasBitmap Picture)> _pictures = new();
    private readonly HashSet<(int, int)> _decoding = new();
    private ViewState _view = new(0, 0, 1, 0);
    private bool _placed;
    private int _stamp = -1;
    private bool _errorLogged;

    public TablePageView()
    {
        Content = _canvas;
        IsTabStop = true;
        UseSystemFocusVisuals = true;
        ManipulationMode = ManipulationModes.TranslateX | ManipulationModes.TranslateY | ManipulationModes.Scale | ManipulationModes.TranslateInertia;
        _canvas.Draw += OnDraw;
        SizeChanged += (_, _) => { Place(); Moved(); };
        ManipulationDelta += (_, e) =>
        {
            if (_penMove) { e.Handled = true; return; }
            var at = new Vector2((float)e.Position.X, (float)e.Position.Y);
            if (e.Delta.Scale != 1) _view = _view.ZoomAround(at, e.Delta.Scale);
            _view = _view.WithOffset(_view.Offset + new Vector2((float)e.Delta.Translation.X, (float)e.Delta.Translation.Y));
            Moved();
            e.Handled = true;
        };
        PointerPressed += (_, _) => Focus(FocusState.Pointer);
        SetUpMarker();
        PointerWheelChanged += (_, e) =>
        {
            var p = e.GetCurrentPoint(this);
            float d = p.Properties.MouseWheelDelta;
            if (e.KeyModifiers.HasFlag(VirtualKeyModifiers.Control)) _view = _view.ZoomAround(new Vector2((float)p.Position.X, (float)p.Position.Y), MathF.Pow(1.0015f, d));
            else _view = _view.WithOffset(_view.Offset + (p.Properties.IsHorizontalMouseWheel || e.KeyModifiers.HasFlag(VirtualKeyModifiers.Shift) ? new Vector2(-d, 0) : new Vector2(0, d)) * 0.6f);
            Moved();
            e.Handled = true;
        };
        KeyDown += OnKey;
    }

    public WatchedPage? Page { get; private set; }
    public string OwnerName { get; private set; } = "";
    /// <summary>Sheets whose picture is on screen now, for the CI check.</summary>
    public int PicturesShown => _pictures.Count;

    /// <summary>Shows a page, or the newest state of the one that is open. Cheap when nothing changed.</summary>
    public void Show(WatchedPage? page, string owner)
    {
        if (!ReferenceEquals(page, Page))
        {
            Page = page;
            (_placed, _stamp) = (false, -1);
            foreach (var p in _pictures.Values) p.Picture.Dispose();
            _pictures.Clear();
        }
        OwnerName = owner;
        int stamp = page?.Stamp ?? 0;
        if (stamp == _stamp) return;
        _stamp = stamp;
        AutomationProperties.SetName(this, page is { Arrived: true } ? $"{owner}'s page {page.Title}, live, view only" : $"{owner}'s page");
        Place();
        if (page is not null)
        {
            page.Look(Visible());
            foreach (int gone in _pictures.Keys.Where(i => i >= page.Sheets.Count || page.Sheets[i].Picture is null).ToList())
            {
                _pictures[gone].Picture.Dispose();
                _pictures.Remove(gone);
            }
            for (int i = 0; i < page.Sheets.Count; i++)
                if (page.Sheets[i] is { Picture: { } picture } s && (!_pictures.TryGetValue(i, out var have) || have.Version != s.PictureVersion) && _decoding.Add((i, s.PictureVersion)))
                    _ = DecodeAsync(page, i, s.PictureVersion, picture);
        }
        _canvas.Invalidate();
    }

    private async Task DecodeAsync(WatchedPage page, int sheet, int version, TablePicture picture)
    {
        try
        {
            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(picture.Data.AsBuffer());
            stream.Seek(0);
            var bitmap = await CanvasBitmap.LoadAsync(_canvas.CustomDevice, stream, 96);
            if (!ReferenceEquals(page, Page) || _pictures.TryGetValue(sheet, out var old) && old.Version > version) { bitmap.Dispose(); return; }
            if (_pictures.Remove(sheet, out old)) old.Picture.Dispose();
            _pictures[sheet] = (version, bitmap);
            _canvas.Invalidate();
        }
        catch (Exception ex) { System.Diagnostics.Trace.WriteLine("Table picture failed: " + ex.Message); } // not a picture: the sheet stays plain
        finally { _decoding.Remove((sheet, version)); }
    }

    /// <summary>First look: the sheet's full width, from the top.</summary>
    private void Place()
    {
        if (_placed || ActualWidth < 10 || Page is not { Arrived: true, Sheets.Count: > 0 } page) return;
        _placed = true;
        var first = page.Sheets[0].Area;
        float scale = Math.Clamp(MathF.Min(1f, ((float)ActualWidth - 48) / first.Width), ViewState.MinScale, 1f);
        _view = new ViewState(((float)ActualWidth - first.Width * scale) / 2 - first.X * scale, 24 - first.Y * scale, scale, 0);
    }

    private RectF Visible() => new RectF(0, 0, (float)Math.Max(1, ActualWidth), (float)Math.Max(1, ActualHeight)).Transform(_view.ScreenToWorld);

    private void Moved()
    {
        Page?.Look(Visible());
        _canvas.Invalidate();
    }

    private void OnKey(object sender, KeyRoutedEventArgs e)
    {
        var centre = new Vector2((float)ActualWidth / 2, (float)ActualHeight / 2);
        switch (e.Key)
        {
            case VirtualKey.Left: _view = _view.WithOffset(_view.Offset + new Vector2(80, 0)); break;
            case VirtualKey.Right: _view = _view.WithOffset(_view.Offset - new Vector2(80, 0)); break;
            case VirtualKey.Up: _view = _view.WithOffset(_view.Offset + new Vector2(0, 80)); break;
            case VirtualKey.Down: _view = _view.WithOffset(_view.Offset - new Vector2(0, 80)); break;
            case VirtualKey.PageUp: _view = _view.WithOffset(_view.Offset + new Vector2(0, (float)ActualHeight * 0.9f)); break;
            case VirtualKey.PageDown: _view = _view.WithOffset(_view.Offset - new Vector2(0, (float)ActualHeight * 0.9f)); break;
            case VirtualKey.Add or (VirtualKey)187: _view = _view.ZoomAround(centre, 1.2f); break;
            case VirtualKey.Subtract or (VirtualKey)189: _view = _view.ZoomAround(centre, 1 / 1.2f); break;
            case VirtualKey.Home: _placed = false; Place(); break;
            default: return;
        }
        e.Handled = true;
        Moved();
    }

    private void OnDraw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        var ds = args.DrawingSession;
        try
        {
            ds.Clear(PaperRenderer.Window);
            if (Page is not { Arrived: true } page)
            {
                SheetFont.Draw(ds, Page is null ? $"{OwnerName} isn't sharing a page right now" : $"Getting {OwnerName}'s page", new Vector2((float)ActualWidth / 2, (float)ActualHeight / 2),
                    Microsoft.UI.ColorHelper.FromArgb(255, 0x9C, 0x98, 0x90), 18, centred: true);
                return;
            }
            ds.Transform = _view.WorldToScreen;
            var visible = Visible();
            for (int i = 0; i < page.Sheets.Count; i++)
            {
                var a = page.Sheets[i].Area;
                if (!a.Intersects(visible)) continue;
                var dest = new Windows.Foundation.Rect(a.X, a.Y, a.Width, a.Height);
                if (_pictures.TryGetValue(i, out var p)) ds.DrawImage(p.Picture, dest, p.Picture.Bounds, 1, CanvasImageInterpolation.HighQualityCubic);
                else ds.FillRectangle(dest, PaperRenderer.Paper);
            }
            foreach (var s in page.Strokes)
                if (s.Bounds.Intersects(visible)) ds.DrawImage(InkRenderer.GetCache(sender.Device, s));
            foreach (var c in page.Covers)
                TablePictures.DrawCover(ds, new RectF(c.X, c.Y, c.W, c.H), $"Covered until {OwnerName} shows it", _view.Scale);
            DrawMarker(ds);
        }
        catch (Exception ex) when (sender.Device.IsDeviceLost(ex.HResult))
        {
            _pictures.Clear();
            _stamp = -1; // the next beat decodes the pictures again
            DispatcherQueue.TryEnqueue(() => _canvas.CustomDevice = CanvasDevice.GetSharedDevice());
        }
        catch (Exception ex)
        {
            if (!_errorLogged) { _errorLogged = true; App.LogCrash("drawing a frame at the table", ex); }
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed partial class Peer(TablePageView owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Document;
        protected override string GetClassNameCore() => nameof(TablePageView);
    }
}
