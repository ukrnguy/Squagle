using System.Text.Json;
using Squagle.Storage;

namespace Squagle.Connector;

/// <param name="Id">The notebook's own id. The connector checks it, so another file put at the same path isn't shared.</param>
public sealed record SharedNotebook(string Id, string Title, string Path);

/// <summary>
/// What Claude may read (build 9): connector.json, written only by the app and read again for every question, so a
/// change counts at once. Off is an empty list. A missing or damaged file shares nothing.
/// </summary>
public sealed record ConnectorList(IReadOnlyList<SharedNotebook> Notebooks, string? StudyRecord = null)
{
    public static readonly ConnectorList Nothing = new([]);

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>
    /// %USERPROFILE%\Squagle: not in AppData, because Windows gives a Store app its own private copy of that, which
    /// Claude could not see.
    /// </summary>
    public static string HomeFolder() => Path.Combine(UserFolders.Current().Profile, "Squagle");

    public static string DefaultPath() => Path.Combine(HomeFolder(), "connector.json");

    public static ConnectorList Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return Nothing;
            // Shared for deleting too, so the app can put a new list in place while this one is being read.
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var list = JsonSerializer.Deserialize<ConnectorList>(file, Options);
            if (list?.Notebooks is null) return Nothing;
            return list with { Notebooks = list.Notebooks.Where(n => n is { Id.Length: > 0, Path.Length: > 0, Title: not null }).ToList() };
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return Nothing;
        }
    }

    /// <summary>Writes the list in one step, so the connector never reads half of it. An unchanged list isn't written.</summary>
    public void Save(string path)
    {
        string json = JsonSerializer.Serialize(this, Options);
        if (File.Exists(path) ? File.ReadAllText(path) == json : Notebooks.Count == 0 && StudyRecord is null) return;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, json);
        for (int tries = 1; ; tries++)
        {
            try
            {
                File.Move(tmp, path, overwrite: true);
                return;
            }
            catch (Exception ex) when (tries < 5 && (ex is IOException or UnauthorizedAccessException))
            {
                Thread.Sleep(20); // the connector or a virus scanner has it open for a moment
            }
        }
    }

    /// <summary>The list for these settings: only notebooks that are ticked, and nothing at all while it is off.</summary>
    public static ConnectorList For(AppSettings settings, IEnumerable<NotebookStore> notebooks, string studyRecord)
    {
        if (!settings.ClaudeConnector) return Nothing;
        var ticked = settings.ClaudeNotebooks.ToHashSet(StringComparer.Ordinal);
        var shared = notebooks.Where(n => n.NotebookId is { } id && ticked.Contains(id))
            .Select(n => new SharedNotebook(n.NotebookId!, n.NotebookTitle, Path.GetFullPath(n.FilePath))).ToList();
        return new ConnectorList(shared, settings.ClaudeStudyRecord ? studyRecord : null);
    }
}
