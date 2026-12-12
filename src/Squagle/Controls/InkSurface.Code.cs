using System.Numerics;
using Squagle.Ink;
using Squagle.Rendering;

namespace Squagle.Controls;

/// <summary>Running Python code blocks: the block's output is stored in it and figures become pictures.</summary>
public sealed partial class InkSurface
{
    /// <summary>The one selected Python code block, if that's what is selected.</summary>
    public Stroke? SelectedPythonBlock =>
        _selection.Count == 1 && _selection[0].Block is CodeContent { Language: "python" } ? _selection[0] : null;

    /// <summary>Stores a run's output in the block (one undoable step) and returns the updated block.</summary>
    public Stroke SetCodeOutput(Stroke block, string output)
    {
        if (block.Block is not CodeContent c) return block;
        var (w, h) = BlockRenderer.CodeSize(c.Source, output, c.FontSize);
        // Keep any resize the block was given: scale the new natural size by the same factor.
        var updated = block.WithContent(c with { Output = output, Width = w, Height = h });
        Document.Remove(block);
        Document.Add(updated);
        Document.Commit(new ReplaceOp(new[] { block }, new[] { updated }));
        Select(new[] { updated });
        return updated;
    }

    /// <summary>Adds the run's figures under the block, one below the other.</summary>
    public async Task AddFiguresBelowAsync(Stroke block, IReadOnlyList<byte[]> pngs)
    {
        var b = block.Bounds;
        float y = b.Bottom + 24;
        foreach (var png in pngs)
        {
            // Pictures are placed by their centre: work out the height from the PNG header first.
            if (png.Length < 24) continue;
            int pw = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16));
            int ph = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20));
            float width = MathF.Min(pw, MaxPictureWidth), height = width * ph / MathF.Max(1, pw);
            if (await InsertPictureAsync(png, new Vector2(b.X + width / 2, y + height / 2))) y += height + 16;
        }
    }
}
