using System.Numerics;
using Microsoft.Graphics.Canvas;
using Squagle.Ink;
using Squagle.Table;

namespace Squagle.Controls;

/// <summary>
/// Build 14: friends' markers over my own page. They are drawn on top and never enter the document, unless I keep them.
/// </summary>
public sealed partial class InkSurface
{
    private bool _marksShown;

    /// <summary>The marks on this page now. Empty unless the page is shared.</summary>
    public Func<IReadOnlyList<TableMark>>? TableMarks { get; set; }

    private void DrawTableMarks(CanvasDrawingSession ds)
    {
        if (TableMarks?.Invoke() is not { Count: > 0 } marks) { _marksShown = false; return; }
        _marksShown = true;
        ds.Transform = _view.WorldToScreen;
        Rendering.TablePictures.DrawMarks(ds, marks, DateTime.UtcNow);
        ds.Transform = Matrix3x2.Identity;
    }

    /// <summary>Draws fading marks again. While the pen is down the ink's own frames do it.</summary>
    public void RefreshTableMarks()
    {
        if (!PenDown && (_marksShown || TableMarks?.Invoke().Count > 0)) Render();
    }

    /// <summary>Turns a friend's marks into normal ink, all of them in one undo step.</summary>
    public void KeepTableMarks(List<Stroke> marks)
    {
        if (marks.Count == 0) return;
        CommitEdit();
        Document.Add(marks);
        Document.Commit(new AddOp(marks));
        Render();
    }
}
