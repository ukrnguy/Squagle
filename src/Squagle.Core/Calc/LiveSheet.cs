namespace Squagle.Calc;

public enum LiveKind : byte { Calc, Formula, Plot, Scene, Graph3D, Scene3D }

/// <summary>A block of the page as the live engine sees it: an id the caller picks, and its text.</summary>
public readonly record struct LiveBlock(int Id, LiveKind Kind, string Source, SceneKind Scene = default);

/// <summary>What a block shows after a change: answers for a calculation, curves for a plot, a scene, a surface, a 3D picture, or none for a formula.</summary>
public sealed record LiveResult(IReadOnlyList<CalcLine>? Lines, PlotSpec? Plot, SceneResult? Scene = null, SurfaceSpec? Surface = null, Scene3D? Space = null);

/// <summary>A number tried out: the changed block's new text, and what it and every block that depends on it show.</summary>
public sealed record LiveChange(string Source, IReadOnlyDictionary<int, LiveResult> Results);

/// <summary>
/// The page as one calculation (build 3): blocks run top to bottom, each seeing the names defined above it, so a
/// changed number reaches exactly the lines that use it. Nothing can depend on itself, because names only flow
/// down. A sheet never changes; trying a value gives new results and leaves the sheet as it was.
/// </summary>
public sealed class LiveSheet
{
    private sealed class Entry
    {
        public required LiveBlock Block;
        public required Calculator Before;
        public string[] Text = [];
        public Calculator.LineNames[] Names = [];
        public Calculator.Trace[] Traces = [];
        public CalcLine[] Lines = [];
        public IReadOnlyList<NumberToken>? Tokens;
        public PlotSpec? Plot;
        public SceneResult? Scene;
        public SurfaceSpec? Surface;
        public Scene3D? Space;
        /// <summary>Plots and scenes read the page's names but give none back.</summary>
        public bool OnlyReads => Block.Kind is LiveKind.Plot or LiveKind.Scene or LiveKind.Graph3D or LiveKind.Scene3D;
    }

    private readonly List<Entry> _entries = new();
    private readonly Dictionary<int, int> _index = new();
    private readonly Calculator _end;

    /// <param name="blocks">The page's calculations, formulas, plots and scenes, top to bottom.</param>
    public LiveSheet(IEnumerable<LiveBlock> blocks)
    {
        var calc = new Calculator();
        foreach (var b in blocks)
        {
            var e = new Entry { Block = b, Before = calc.Clone(), Text = LinesOf(b.Kind, b.Source) };
            e.Names = e.Text.Select(t => b.Kind switch
            {
                LiveKind.Plot => PlotSpec.NamesOf(t),
                LiveKind.Graph3D => SurfaceSpec.NamesOf(t),
                LiveKind.Scene3D => Scene3D.NamesOf(t),
                _ => Calculator.NamesOf(t),
            }).ToArray();
            // A scene also takes the names it doesn't write itself.
            if (b.Kind == LiveKind.Scene)
                e.Names = [.. e.Names, new Calculator.LineNames(null, false, Scenes.Names(b.Scene).ToHashSet())];
            if (!e.OnlyReads)
            {
                e.Lines = new CalcLine[e.Text.Length];
                e.Traces = new Calculator.Trace[e.Text.Length];
                for (int i = 0; i < e.Text.Length; i++)
                {
                    e.Lines[i] = calc.RunLine(e.Text[i]);
                    e.Traces[i] = calc.TraceOf(e.Names[i], e.Lines[i]);
                }
            }
            _index[b.Id] = _entries.Count;
            _entries.Add(e);
        }
        _end = calc;
    }

    private static string[] LinesOf(LiveKind kind, string source) => kind == LiveKind.Formula
        ? LatexToCalc.Convert(source) is { } s ? [s] : []
        : source.Replace("\r\n", "\n").Split('\n');

    private Entry At(int id) => _entries[_index[id]];

    public bool Contains(int id) => _index.ContainsKey(id);

    /// <summary>A calculator holding everything defined above a block; the caller may add to it.</summary>
    public Calculator Scope(int id) => At(id).Before.Clone();

    /// <summary>A calculator holding everything the page defines, for a block below all others.</summary>
    public Calculator ScopeBelow() => _end.Clone();

    /// <summary>A calculation's answers as the page stands.</summary>
    public IReadOnlyList<CalcLine> Lines(int id) => At(id).Lines;

    /// <summary>A plot as the page stands.</summary>
    public PlotSpec PlotOf(int id) => At(id) is var e ? e.Plot ??= PlotSpec.Parse(e.Block.Source, e.Before) : null!;

    /// <summary>A scene as the page stands.</summary>
    public SceneResult SceneOf(int id) => At(id) is var e ? e.Scene ??= Scenes.Work(e.Block.Scene, e.Block.Source, e.Before) : null!;

    /// <summary>A 3D graph as the page stands.</summary>
    public SurfaceSpec SurfaceOf(int id) => At(id) is var e ? e.Surface ??= SurfaceSpec.Parse(e.Block.Source, e.Before) : null!;

    /// <summary>Vectors and solids as the page stands.</summary>
    public Scene3D SpaceOf(int id) => At(id) is var e ? e.Space ??= Scene3D.Parse(e.Block.Source, e.Before) : null!;

    /// <summary>The numbers of a block that can be dragged. None for plots, or a formula the calculator can't read.</summary>
    public IReadOnlyList<NumberToken> Tokens(int id)
    {
        var e = At(id);
        return e.Tokens ??= e.Block.Kind switch
        {
            LiveKind.Calc or LiveKind.Scene => NumberTokens.Find(e.Block.Source),
            LiveKind.Formula when e.Text.Length > 0 => NumberTokens.FindLatex(e.Block.Source),
            _ => [],
        };
    }

    /// <summary>The blocks below that change with a block, or with one number of it.</summary>
    public IReadOnlySet<int> Dependents(int id, int? token = null)
    {
        var results = Walk(id, token is { } t ? LineOf(At(id), Tokens(id)[t]) : null, null);
        return results.Keys.Where(k => k != id).ToHashSet();
    }

    /// <summary>Tries another value for one number; only the lines that depend on it are worked out again.</summary>
    public LiveChange WithNumber(int id, int token, string written)
    {
        var e = At(id);
        var number = Tokens(id)[token];
        string source = NumberTokens.Write(e.Block.Source, number, written);
        return new LiveChange(source, Walk(id, LineOf(e, number), source));
    }

    private static int LineOf(Entry e, NumberToken t) =>
        e.Block.Kind == LiveKind.Calc ? e.Block.Source.AsSpan(0, t.Start).Count('\n') : 0;

    /// <summary>
    /// Goes down the page from a block, carrying the set of names that changed. Lines that use none of them keep
    /// their old answer; a name defined again by such a line stops being changed. With no new text nothing is
    /// worked out, and the result only says which blocks are reached.
    /// </summary>
    private Dictionary<int, LiveResult> Walk(int id, int? changedLine, string? newSource)
    {
        var results = new Dictionary<int, LiveResult>();
        int first = _index[id];
        var calc = _entries[first].Before.Clone();
        var changed = new HashSet<string>(StringComparer.Ordinal);
        for (int n = first; n < _entries.Count; n++)
        {
            var e = _entries[n];
            if (e.OnlyReads)
            {
                if (n > first ? Reached(e, calc, changed) : e.Block.Kind == LiveKind.Scene)
                    results[e.Block.Id] = newSource is null ? new LiveResult(null, null)
                        : e.Block.Kind == LiveKind.Plot ? new LiveResult(null, PlotSpec.Parse(e.Block.Source, calc))
                        : e.Block.Kind == LiveKind.Graph3D ? new LiveResult(null, null, Surface: SurfaceSpec.Parse(e.Block.Source, calc))
                        : e.Block.Kind == LiveKind.Scene3D ? new LiveResult(null, null, Space: Scene3D.Parse(e.Block.Source, calc))
                        : new LiveResult(null, null, Scenes.Work(e.Block.Scene, n == first ? newSource : e.Block.Source, calc));
                continue;
            }
            var text = n == first && newSource is not null ? LinesOf(e.Block.Kind, newSource) : e.Text;
            var lines = new CalcLine[text.Length];
            bool touched = n == first;
            for (int i = 0; i < text.Length; i++)
            {
                var names = e.Names[i];
                bool source = n == first && (changedLine is null || changedLine == i);
                bool dirty = source || calc.Touches(names.Uses, changed);
                if (!dirty || newSource is null)
                {
                    calc.Apply(e.Traces[i]);
                    lines[i] = e.Lines[i];
                }
                else lines[i] = calc.RunLine(text[i]);
                touched |= dirty;
                if (names.Defines is not { } name) continue;
                // A function whose body reads a changed name is found through its callers.
                if (dirty && (source || !names.IsFunction)) changed.Add(name);
                else if (e.Lines[i].Error is null) changed.Remove(name);
            }
            if (touched) results[e.Block.Id] = new LiveResult(e.Block.Kind == LiveKind.Calc ? lines : null, null);
        }
        return results;
    }

    private static bool Reached(Entry e, Calculator calc, HashSet<string> changed)
    {
        if (changed.Count == 0) return false;
        var left = new HashSet<string>(changed, StringComparer.Ordinal);
        foreach (var names in e.Names)
        {
            if (calc.Touches(names.Uses, left)) return true;
            if (names.Defines is { } own) left.Remove(own);
        }
        return false;
    }
}
