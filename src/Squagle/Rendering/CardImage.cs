using System.Numerics;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.Graphics.Canvas;
using Windows.Storage.Streams;
using Windows.UI;

namespace Squagle.Rendering;

/// <summary>What a card says: a title, a line under it, the day, and the people in the title block.</summary>
internal sealed record StudyCard(string Title, string Topic, string Day, IReadOnlyList<string> People);

/// <summary>
/// Pictures to keep or send, drawn like a corner of the sheet: 5 mm grid, a ruled frame and a title block. Nothing
/// draws one since the table's goal went (build 10); the study cards of build 12 start from it.
/// </summary>
internal static class CardImage
{
    private const float W = 1200, H = 800, Edge = 40, Cell = 40, Block = 120;
    private static readonly Color Grid = Color.FromArgb(255, 0x23, 0x21, 0x1E), Line = Color.FromArgb(255, 0x6B, 0x67, 0x60),
        Quiet = Color.FromArgb(255, 0xB5, 0xB0, 0xA7), Text = Color.FromArgb(255, 0xE8, 0xE6, 0xE1), Green = Color.FromArgb(255, 0x3E, 0x9A, 0x57);

    public static async Task<byte[]> DrawAsync(StudyCard card)
    {
        using var target = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), W, H, 96);
        using (var ds = target.CreateDrawingSession())
        {
            ds.Clear(PaperRenderer.Paper);
            for (float x = Edge; x <= W - Edge; x += Cell) ds.DrawLine(x, Edge, x, H - Edge, Grid);
            for (float y = Edge; y <= H - Edge; y += Cell) ds.DrawLine(Edge, y, W - Edge, y, Grid);
            ds.DrawRectangle(Edge, Edge, W - 2 * Edge, H - 2 * Edge, Line, 2);

            const float left = Edge + Cell, wide = W - 2 * left;
            SheetFont.Draw(ds, card.Day, new Vector2(left, Edge + 60), Quiet, 26);
            float y0 = 250;
            foreach (var line in Lines(card.Title, 64, wide)) { SheetFont.Draw(ds, line, new Vector2(left, y0), Text, 64); y0 += 84; }
            if (card.Topic.Length > 0) SheetFont.Draw(ds, card.Topic, new Vector2(left, y0 + 20), Quiet, Fit(card.Topic, 32, wide));
            ds.FillRectangle(left, H - Edge - Block - 60, wide, 20, Green);

            // The title block: one cell a person.
            float top = H - Edge - Block, w = (W - 2 * Edge) / Math.Max(1, card.People.Count);
            ds.DrawLine(Edge, top, W - Edge, top, Line, 2);
            for (int i = 0; i < card.People.Count; i++)
            {
                float x = Edge + i * w;
                if (i > 0) ds.DrawLine(x, top, x, H - Edge, Line, 2);
                SheetFont.Draw(ds, card.People[i], new Vector2(x + 18, top + 42), Text, Fit(card.People[i], 30, w - 36));
                SheetFont.Draw(ds, "was here", new Vector2(x + 18, top + 84), Quiet, 22);
            }
        }
        using var stream = new InMemoryRandomAccessStream();
        await target.SaveAsync(stream, CanvasBitmapFileFormat.Png);
        var bytes = new byte[stream.Size];
        stream.Seek(0);
        await stream.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
        return bytes;
    }

    private static float Fit(string text, float size, float width) => MathF.Min(size, size * width / MathF.Max(1, SheetFont.Width(text, size)));

    private static IEnumerable<string> Lines(string text, float size, float width)
    {
        string line = "";
        foreach (var word in text.Split(' '))
        {
            string longer = line.Length == 0 ? word : line + " " + word;
            if (line.Length > 0 && SheetFont.Width(longer, size) > width) { yield return line; line = word; }
            else line = longer;
        }
        if (line.Length > 0) yield return line;
    }
}
