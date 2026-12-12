using System.Numerics;

namespace Squagle.Ink;

public enum InkOpKind { Add = 1, Erase = 2, Move = 3, Transform = 4, Recolor = 5, Replace = 6 }

/// <summary>
/// An undoable action. Ops are applied first and committed afterwards, so live gestures
/// (erasing, writing) show their effect immediately and become one undo step when they end.
/// </summary>
public abstract class InkOp
{
    protected InkOp(IReadOnlyList<Stroke> strokes) => Strokes = strokes;

    /// <summary>Order in the page's history. Assigned on commit.</summary>
    public long Id { get; internal set; }
    public IReadOnlyList<Stroke> Strokes { get; }
    public abstract InkOpKind Kind { get; }
    public abstract void Undo(InkDocument doc);
    public abstract void Redo(InkDocument doc);
}

public sealed class AddOp(IReadOnlyList<Stroke> strokes) : InkOp(strokes)
{
    public override InkOpKind Kind => InkOpKind.Add;
    public override void Undo(InkDocument doc) => doc.Remove(Strokes);
    public override void Redo(InkDocument doc) => doc.Add(Strokes);
}

public sealed class EraseOp(IReadOnlyList<Stroke> strokes) : InkOp(strokes)
{
    public override InkOpKind Kind => InkOpKind.Erase;

    // Strokes keep their stacking number, so putting them back restores the exact order.
    public override void Undo(InkDocument doc) => doc.Add(Strokes);
    public override void Redo(InkDocument doc) => doc.Remove(Strokes);
}

public sealed class MoveOp(IReadOnlyList<Stroke> strokes, float dx, float dy) : InkOp(strokes)
{
    public float Dx { get; } = dx;
    public float Dy { get; } = dy;
    public override InkOpKind Kind => InkOpKind.Move;
    public override void Undo(InkDocument doc) => doc.Translate(Strokes, -Dx, -Dy);
    public override void Redo(InkDocument doc) => doc.Translate(Strokes, Dx, Dy);
}

/// <summary>Move, resize or rotate. Undo applies the inverse.</summary>
public sealed class TransformOp(IReadOnlyList<Stroke> strokes, Matrix3x2 matrix) : InkOp(strokes)
{
    public Matrix3x2 Matrix { get; } = matrix;
    public override InkOpKind Kind => InkOpKind.Transform;

    public override void Undo(InkDocument doc)
    {
        if (Matrix3x2.Invert(Matrix, out var inverse)) doc.Transform(Strokes, inverse);
    }

    public override void Redo(InkDocument doc) => doc.Transform(Strokes, Matrix);
}

/// <summary>New colour for every stroke; the old colours are kept for undo.</summary>
public sealed class RecolorOp(IReadOnlyList<Stroke> strokes, uint color, IReadOnlyList<uint> oldColors) : InkOp(strokes)
{
    public uint Color { get; } = color;
    public IReadOnlyList<uint> OldColors { get; } = oldColors;
    public override InkOpKind Kind => InkOpKind.Recolor;
    public override void Undo(InkDocument doc) => doc.Recolor(Strokes, OldColors);
    public override void Redo(InkDocument doc) => doc.Recolor(Strokes, Strokes.Select(_ => Color).ToList());
}

/// <summary>
/// Some strokes become others in one step: the pixel eraser cutting strokes into pieces, or a rough
/// stroke snapping into a clean shape. <see cref="InkOp.Strokes"/> holds the removed strokes, then the added ones.
/// </summary>
public sealed class ReplaceOp : InkOp
{
    public ReplaceOp(IReadOnlyList<Stroke> removed, IReadOnlyList<Stroke> added) : base(removed.Concat(added).ToList())
    {
        Removed = removed;
        Added = added;
    }

    public IReadOnlyList<Stroke> Removed { get; }
    public IReadOnlyList<Stroke> Added { get; }
    public override InkOpKind Kind => InkOpKind.Replace;

    public override void Undo(InkDocument doc)
    {
        doc.Remove(Added);
        doc.Add(Removed);
    }

    public override void Redo(InkDocument doc)
    {
        doc.Remove(Removed);
        doc.Add(Added);
    }
}

/// <summary>
/// The strokes on one page, kept in stacking order, with undo and redo.
/// Every change goes through <see cref="Add"/>, <see cref="Remove"/> or <see cref="Translate"/>,
/// which raise <see cref="Changed"/>; the renderer and the notebook file both listen to it.
/// </summary>
public sealed class InkDocument
{
    /// <summary>How many undo steps a page keeps (they survive a restart).</summary>
    public const int MaxHistory = 2000;

    private readonly LinkedList<InkOp> _undo = new(); // last = most recent
    private readonly Stack<InkOp> _redo = new();
    private long _nextSeq = 1;
    private long _nextOpId = 1;

    public List<Stroke> Strokes { get; } = new();

    public event Action<StrokeChange>? Changed;
    public event Action<HistoryChange>? HistoryChanged;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public int UndoCount => _undo.Count;

    /// <summary>The step that <see cref="Undo"/> would undo next.</summary>
    public InkOp? LastOp => _undo.Last?.Value;

    /// <summary>The undo steps, oldest first, for the History panel.</summary>
    public IEnumerable<InkOp> UndoSteps => _undo;

    /// <summary>The redo steps, next to redo first.</summary>
    public IEnumerable<InkOp> RedoSteps => _redo;
    public int RedoCount => _redo.Count;

    /// <summary>Lowest point of the ink, for growing the page stack. Negative infinity when empty.</summary>
    public float ContentBottom { get; private set; } = float.NegativeInfinity;

    // ------------------------------------------------------------ changes

    /// <summary>Adds strokes. New strokes (Seq 0) go on top; returning strokes go back to their old place.</summary>
    public void Add(IReadOnlyList<Stroke> strokes)
    {
        if (strokes.Count == 0) return;
        bool onTop = true;
        long top = Strokes.Count > 0 ? Strokes[^1].Seq : 0;
        foreach (var s in strokes)
        {
            if (s.Seq == 0) s.Seq = _nextSeq++;
            else _nextSeq = Math.Max(_nextSeq, s.Seq + 1);

            if (s.Seq > top)
            {
                Strokes.Add(s);
                top = s.Seq;
            }
            else
            {
                Strokes.Insert(InsertIndex(s.Seq), s);
                onTop = false;
            }
            ContentBottom = MathF.Max(ContentBottom, s.Bounds.Bottom);
            if (s.IsBlock) onTop = false; // blocks are drawn under the ink, so the tiles are repainted
        }
        Changed?.Invoke(new StrokeChange(StrokeChangeKind.Added, strokes, Union(strokes), onTop));
    }

    public void Add(Stroke stroke) => Add(new[] { stroke });

    public void Remove(IReadOnlyList<Stroke> strokes)
    {
        if (strokes.Count == 0) return;
        var removed = new List<Stroke>(strokes.Count);
        if (strokes.Count > 8)
        {
            var set = new HashSet<Stroke>(strokes);
            Strokes.RemoveAll(s => set.Contains(s) && Track(removed, s));
        }
        else
        {
            foreach (var s in strokes)
            {
                int i = IndexOf(s);
                if (i >= 0) { Strokes.RemoveAt(i); removed.Add(s); }
            }
        }
        if (removed.Count == 0) return;
        RecomputeContentBottom();
        Changed?.Invoke(new StrokeChange(StrokeChangeKind.Removed, removed, Union(removed), false));
    }

    public void Remove(Stroke stroke) => Remove(new[] { stroke });

    public void Translate(IReadOnlyList<Stroke> strokes, float dx, float dy)
    {
        if (strokes.Count == 0) return;
        var before = Union(strokes);
        foreach (var s in strokes) s.Translate(dx, dy);
        RecomputeContentBottom();
        Changed?.Invoke(new StrokeChange(StrokeChangeKind.Moved, strokes, before.Union(Union(strokes)), false));
    }

    public void Transform(IReadOnlyList<Stroke> strokes, Matrix3x2 m)
    {
        if (strokes.Count == 0) return;
        var before = Union(strokes);
        foreach (var s in strokes) s.Transform(m);
        RecomputeContentBottom();
        Changed?.Invoke(new StrokeChange(StrokeChangeKind.Moved, strokes, before.Union(Union(strokes)), false));
    }

    /// <param name="colors">One colour per stroke.</param>
    public void Recolor(IReadOnlyList<Stroke> strokes, IReadOnlyList<uint> colors)
    {
        if (strokes.Count == 0) return;
        for (int i = 0; i < strokes.Count; i++)
        {
            strokes[i].Color = colors[i];
            strokes[i].InvalidateCache();
        }
        Changed?.Invoke(new StrokeChange(StrokeChangeKind.Restyled, strokes, Union(strokes), false));
    }

    private static bool Track(List<Stroke> list, Stroke s) { list.Add(s); return true; }

    private int IndexOf(Stroke s)
    {
        int i = InsertIndex(s.Seq) - 1;
        if (i >= 0 && i < Strokes.Count && ReferenceEquals(Strokes[i], s)) return i;
        return Strokes.IndexOf(s);
    }

    /// <summary>First index whose Seq is greater than <paramref name="seq"/>.</summary>
    private int InsertIndex(long seq)
    {
        int lo = 0, hi = Strokes.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            if (Strokes[mid].Seq <= seq) lo = mid + 1; else hi = mid;
        }
        return lo;
    }

    private void RecomputeContentBottom()
    {
        float b = float.NegativeInfinity;
        foreach (var s in Strokes) b = MathF.Max(b, s.Bounds.Bottom);
        ContentBottom = b;
    }

    public static RectF Union(IEnumerable<Stroke> strokes)
    {
        var r = RectF.Empty;
        foreach (var s in strokes) r = r.Union(s.Bounds);
        return r;
    }

    // ------------------------------------------------------------ history

    /// <summary>Records an op that has already been applied.</summary>
    public void Commit(InkOp op)
    {
        op.Id = _nextOpId++;
        var discarded = new List<InkOp>(_redo);
        _redo.Clear();
        _undo.AddLast(op);
        while (_undo.Count > MaxHistory)
        {
            discarded.Add(_undo.First!.Value);
            _undo.RemoveFirst();
        }
        HistoryChanged?.Invoke(new HistoryChange(HistoryChangeKind.Committed, op, discarded));
    }

    public bool Undo()
    {
        if (_undo.Count == 0) return false;
        var op = _undo.Last!.Value;
        _undo.RemoveLast();
        op.Undo(this);
        _redo.Push(op);
        HistoryChanged?.Invoke(new HistoryChange(HistoryChangeKind.Undone, op, Array.Empty<InkOp>()));
        return true;
    }

    public bool Redo()
    {
        if (_redo.Count == 0) return false;
        var op = _redo.Pop();
        op.Redo(this);
        _undo.AddLast(op);
        HistoryChanged?.Invoke(new HistoryChange(HistoryChangeKind.Redone, op, Array.Empty<InkOp>()));
        return true;
    }

    /// <summary>Erases everything as one undoable step.</summary>
    public void Clear()
    {
        if (Strokes.Count == 0) return;
        var all = Strokes.ToList();
        Remove(all);
        Commit(new EraseOp(all));
    }

    /// <summary>
    /// Replaces the whole page with what was saved: strokes in any order, the undo history oldest first,
    /// and the redo history with the next op to redo first. Raises no events.
    /// </summary>
    public void Restore(IEnumerable<Stroke> strokes, IEnumerable<InkOp> undo, IEnumerable<InkOp> redo, long nextOpId)
    {
        Strokes.Clear();
        Strokes.AddRange(strokes.OrderBy(s => s.Seq));
        _nextSeq = Strokes.Count > 0 ? Strokes[^1].Seq + 1 : 1;
        _undo.Clear();
        foreach (var op in undo) _undo.AddLast(op);
        _redo.Clear();
        foreach (var op in redo.Reverse()) _redo.Push(op);
        foreach (var op in _undo.Concat(_redo))
            foreach (var s in op.Strokes)
                _nextSeq = Math.Max(_nextSeq, s.Seq + 1);
        _nextOpId = nextOpId;
        RecomputeContentBottom();
    }
}
