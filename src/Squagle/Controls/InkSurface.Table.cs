using System.Numerics;
using Squagle.Table;

namespace Squagle.Controls;

/// <summary>What the study table needs from the page on screen (build 13).</summary>
public sealed partial class InkSurface
{
    /// <summary>The pen is on the page right now. Hovering doesn't count.</summary>
    public bool PenDown => _gesture != Gesture.None;

    /// <summary>A sheet of this page as a picture for the table, or the small one (sheet -1) around what is on screen.</summary>
    public Task<TablePicture?> DrawForTableAsync(SharedPage page, int sheet) =>
        Rendering.TablePictures.DrawAsync(Document, page, sheet, _view.ToWorld(new Vector2((float)ActualWidth / 2, (float)ActualHeight / 2)));
}
