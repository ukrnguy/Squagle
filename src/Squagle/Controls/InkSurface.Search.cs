using System.Numerics;
using Microsoft.Graphics.Canvas;
using Squagle.Ink;
using Squagle.Storage;
using Windows.UI;
using WinInk = Windows.UI.Input.Inking;

namespace Squagle.Controls;

/// <summary>
/// Handwriting search (v0.17 part F), surface side: reading strokes into words with Windows' English recogniser,
/// and highlighting the words a search result matched.
/// </summary>
public sealed partial class InkSurface
{
    /// <summary>The pen is writing or hovering: background work waits.</summary>
    public bool PenBusy => _gesture != Gesture.None || _penInRange;

    private List<RectF>? _searchMarks;
    private long _searchMarksAt;

    /// <summary>
    /// Every word Windows reads in these strokes, with its box (in the strokes' own coordinates) and the other
    /// readings it offered. English only; an empty list when no English handwriting pack is installed. The strokes
    /// are cleaned first (no taps, repeats or broken points) and read in small batches, because the recogniser runs
    /// inside the app and a crash in it closes Squagle.
    /// </summary>
    public static async Task<List<InkWord>> RecognizeWordsAsync(IReadOnlyList<IReadOnlyList<InkPoint>> strokes)
    {
        var words = new List<InkWord>();
        var clean = InkReading.Clean(strokes);
        if (clean.Count == 0) return words;
        var recognizers = new WinInk.InkRecognizerContainer();
        var english = recognizers.GetRecognizers().FirstOrDefault(r => r.Name.Contains("English", StringComparison.OrdinalIgnoreCase));
        if (english is null) return words;
        recognizers.SetDefaultRecognizer(english);
        var builder = new WinInk.InkStrokeBuilder();
        foreach (var batch in InkReading.Batches(clean))
        {
            var container = new WinInk.InkStrokeContainer();
            foreach (var s in batch)
            {
                var pts = s.Select(p => new WinInk.InkPoint(new Windows.Foundation.Point(p.X, p.Y), p.Pressure)).ToList();
                container.AddStroke(builder.CreateStrokeFromInkPoints(pts, Matrix3x2.Identity));
            }
            if (container.GetStrokes().Count == 0) continue;
            var results = await recognizers.RecognizeAsync(container, WinInk.InkRecognitionTarget.All);
            foreach (var r in results)
            {
                var candidates = r.GetTextCandidates().Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim()).Distinct().ToList();
                if (candidates.Count == 0) continue;
                var b = r.BoundingRect;
                words.Add(new InkWord(new RectF((float)b.X, (float)b.Y, (float)b.Width, (float)b.Height), candidates[0], candidates.Skip(1).Take(4).ToList()));
            }
        }
        return words;
    }

    /// <summary>Scrolls to handwritten words a search found and marks them for a few seconds.</summary>
    public void RevealWords(IReadOnlyList<RectF> boxes)
    {
        if (boxes.Count == 0) return;
        var area = boxes[0];
        foreach (var b in boxes.Skip(1)) area = area.Union(b);
        ShowArea(area.Inflate(40));
        _searchMarks = boxes.ToList();
        _searchMarksAt = Now;
        var timer = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(4);
        timer.IsRepeating = false;
        timer.Tick += (_, _) => { _searchMarks = null; Render(); };
        timer.Start();
        Render();
    }

    private void DrawSearchMarks(CanvasDrawingSession ds)
    {
        if (_searchMarks is null || MsSince(_searchMarksAt) > 4000) return;
        var fill = Color.FromArgb(0x55, 0xFF, 0xC8, 0x3D);
        var edge = Color.FromArgb(0xFF, 0xFF, 0xC8, 0x3D);
        foreach (var b in _searchMarks)
        {
            var a = _view.ToScreen(new Vector2(b.X, b.Y));
            var c = _view.ToScreen(new Vector2(b.X + b.Width, b.Y + b.Height));
            float x = MathF.Min(a.X, c.X) - 4, y = MathF.Min(a.Y, c.Y) - 3, w = MathF.Abs(c.X - a.X) + 8, h = MathF.Abs(c.Y - a.Y) + 6;
            ds.FillRoundedRectangle(x, y, w, h, 4, 4, fill);
            ds.DrawRoundedRectangle(x, y, w, h, 4, 4, edge, 1.5f);
        }
    }
}
