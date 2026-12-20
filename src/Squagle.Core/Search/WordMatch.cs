namespace Squagle.Search;

/// <summary>
/// The match rule shared by the command palette and the settings search: every typed word must appear somewhere
/// in the item's name or keywords (case ignored), in any order. "pen hold" finds "Hold time" under Pen.
/// </summary>
public static class WordMatch
{
    public static string[] Words(string query) =>
        query.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    public static bool All(string query, params string?[] fields)
    {
        var words = Words(query);
        if (words.Length == 0) return true;
        string hay = string.Join(' ', fields.Where(f => f is not null)).ToLowerInvariant();
        return words.All(w => hay.Contains(w, StringComparison.Ordinal));
    }
}

/// <summary>Where every command lives: the same five groups in the ribbons, the menus and the command palette.</summary>
public enum CommandGroup
{
    File,
    Insert,
    Draw,
    Precision,
    View,
}
