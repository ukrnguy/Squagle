using System.Numerics;
using Squagle.Diagrams;
using Squagle.Ink;
using Squagle.Precision;

namespace Squagle.Controls;

/// <summary>
/// Engineering symbols (supports, springs, resistors…) and sticky connectors: a line or arrow whose end
/// was snapped to a symbol's port moves with the symbol when the symbol is moved, turned or resized.
/// </summary>
public sealed partial class InkSurface
{
    /// <summary>Adds a symbol in the middle of the view, selected so it can be moved straight away.</summary>
    public void InsertSymbol(string id, Vector2? screen = null)
    {
        if (Symbols.Find(id) is not { } sym) return;
        CommitEdit();
        var centre = _view.ToWorld(screen ?? new Vector2((float)ActualWidth / 2, (float)ActualHeight / 2));
        var block = Stroke.CreateBlock(new SymbolContent(id, sym.Width, sym.Height), centre - new Vector2(sym.Width, sym.Height) / 2, Pen.Color);
        Document.Add(block);
        Document.Commit(new AddOp(new[] { block }));
        Select(new[] { block });
        Diagnostics.Log("Added symbol: " + sym.Name);
    }

    private static IEnumerable<Vector2> PortsOf(Stroke s) =>
        s.Block is SymbolContent c && Symbols.Find(c.SymbolId) is { } sym ? Symbols.Ports(sym, c.Width, c.Height, s.BlockToWorld) : [];

    /// <summary>Symbol ports near an area, for binding new lines.</summary>
    private List<Vector2> NearbyPorts(RectF area)
    {
        var near = area.Inflate(BindTolerance * 2);
        var list = new List<Vector2>();
        foreach (var s in Document.Strokes)
            if (s.Block is SymbolContent && s.Bounds.Intersects(near)) list.AddRange(PortsOf(s));
        return list;
    }

    /// <summary>
    /// The selection was moved by <paramref name="m"/>. Lines and arrows (not in the selection) whose ends sit
    /// on a moved symbol's port are re-drawn to follow it. Returns null when nothing is attached.
    /// </summary>
    private (List<Stroke> Old, List<Stroke> New)? FollowConnectors(IReadOnlyList<Stroke> moved, Matrix3x2 m)
    {
        var ports = moved.SelectMany(PortsOf).ToList();
        if (ports.Count == 0) return null;
        float tol = 1.5f / _view.Scale + 0.5f;
        var movedSet = new HashSet<Stroke>(moved);
        var oldList = new List<Stroke>();
        var newList = new List<Stroke>();
        foreach (var s in Document.Strokes)
        {
            if (!s.IsShape || movedSet.Contains(s) || ShapeOf(s) is not { } fit) continue;
            if (fit.Kind is not (ShapeKind.Line or ShapeKind.Arrow or ShapeKind.Polyline) || fit.Vertices.Count < 2) continue;
            var v = fit.Vertices.ToList();
            bool changed = false;
            foreach (int end in new[] { 0, v.Count - 1 })
            {
                foreach (var p in ports)
                {
                    if (Vector2.Distance(v[end], p) > tol) continue;
                    v[end] = Vector2.Transform(p, m);
                    changed = true;
                    break;
                }
            }
            if (!changed) continue;
            var refit = fit with { Vertices = v };
            oldList.Add(s);
            newList.Add(BuildShape(s, refit, keepWidth: true));
        }
        return oldList.Count == 0 ? null : (oldList, newList);
    }
}
