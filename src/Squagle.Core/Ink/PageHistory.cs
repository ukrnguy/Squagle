using System.Text.Json;

namespace Squagle.Ink;

/// <summary>
/// Undo you can trust (v0.14): names for each step in the History panel, and page snapshots. A snapshot is a
/// marker every 5 minutes for the last hour: the id of the newest undo step at that time. The undo history is
/// saved with the page, so going back to a snapshot (undoing to that step) works after closing the app too.
/// </summary>
public static class PageHistory
{
    public static readonly TimeSpan SnapshotEvery = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan SnapshotsKept = TimeSpan.FromHours(1);

    /// <summary>A short name for one step: "Ink", "Erase 3", "Snap to shape", "Text", "Move".</summary>
    public static string Describe(InkOp op)
    {
        int n = op.Strokes.Count;
        string Count(string what) => n == 1 ? what : $"{what} ({n})";
        switch (op)
        {
            case AddOp:
                if (op.Strokes.All(s => s.IsBlock)) return n == 1 ? BlockName(op.Strokes[0].Block) : $"Blocks ({n})";
                if (op.Strokes.All(s => s.IsShape)) return Count("Shape");
                if (op.Strokes.All(s => s.IsHighlighter)) return Count("Highlight");
                return n == 1 ? "Ink" : $"Paste or duplicate ({n})";
            case EraseOp: return n == 1 ? "Erase" : $"Erase ({n})";
            case MoveOp: return Count("Move");
            case TransformOp: return Count("Resize or rotate");
            case RecolorOp: return Count("Colour");
            case ReplaceOp r:
                if (r.Added.Count > 0 && r.Added.All(s => s.IsShape) && r.Removed.All(s => !s.IsShape)) return "Snap to shape";
                if (r.Added.Count > 0 && r.Added.All(s => s.IsBlock) && r.Removed.All(s => !s.IsBlock)) return "Convert handwriting";
                if (r.Added.Count > 0 && r.Removed.All(s => s.IsShape) && r.Added.All(s => s.IsShape)) return "Edit shape";
                if (r.Added.Count > 0 && r.Removed.All(s => s.IsBlock) && r.Added.All(s => s.IsBlock)) return "Edit " + BlockName(r.Added[0].Block).ToLowerInvariant();
                return r.Added.Count == 0 ? "Erase" : "Erase part";
            default: return op.Kind.ToString();
        }
    }

    private static string BlockName(BlockContent? b) => b switch
    {
        TextContent => "Text",
        MathContent => "Formula",
        ImageContent => "Picture",
        CalcContent => "Calculation",
        PlotContent => "Graph",
        SceneContent => "Moving scene",
        Graph3DContent => "3D graph",
        Scene3DContent => "3D picture",
        _ => "Block",
    };

    public sealed record Snapshot(DateTime Time, long OpId);

    /// <summary>
    /// Adds a snapshot when the last one is 5 minutes old (or there is none) and the page changed since, and drops
    /// those older than an hour. Returns the new list (the same list when nothing changed).
    /// </summary>
    public static List<Snapshot> Tick(List<Snapshot> snapshots, long lastOpId, DateTime now)
    {
        var kept = snapshots.Where(s => now - s.Time <= SnapshotsKept).ToList();
        var last = kept.LastOrDefault();
        if (lastOpId > 0 && (last is null || (now - last.Time >= SnapshotEvery && last.OpId != lastOpId)))
            kept.Add(new Snapshot(now, lastOpId));
        return kept.Count == snapshots.Count && kept.SequenceEqual(snapshots) ? snapshots : kept;
    }

    /// <summary>How many undos return the page to <paramref name="opId"/>, or -1 when that step is no longer in the history.</summary>
    public static int UndosTo(InkDocument doc, long opId)
    {
        var steps = doc.UndoSteps.ToList();
        int at = steps.FindLastIndex(o => o.Id == opId);
        return at < 0 ? -1 : steps.Count - 1 - at;
    }

    public static List<Snapshot> Load(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<List<Snapshot>>(File.ReadAllText(path)) ?? new() : new(); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    public static void Save(string path, List<Snapshot> snapshots)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(snapshots));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
