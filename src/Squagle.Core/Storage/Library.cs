using System.Text.Json;

namespace Squagle.Storage;

/// <summary>
/// Every notebook (.sqn file) in the notebooks folder. Notebooks are opened on first use and stay open, so
/// switching tabs between courses and searching everything is instant.
/// </summary>
public sealed class Library : IDisposable
{
    private readonly Dictionary<string, NotebookStore> _open = new(StringComparer.OrdinalIgnoreCase);

    public Library(string folder)
    {
        Folder = folder;
        Directory.CreateDirectory(folder);
    }

    public string Folder { get; }

    /// <summary>Raised when a notebook can't be opened (damaged or from a newer Squagle); it is skipped.</summary>
    public event Action<string, Exception>? OpenFailed;

    /// <summary>All notebook files, by name. Creates the default notebook when there are none.</summary>
    public List<string> NotebookFiles()
    {
        var files = Directory.GetFiles(Folder, "*" + NotebookPaths.Extension)
            .OrderBy(f => Path.GetFileNameWithoutExtension(f), StringComparer.CurrentCultureIgnoreCase).ToList();
        if (files.Count == 0)
        {
            string path = Path.Combine(Folder, NotebookPaths.DefaultNotebookName + NotebookPaths.Extension);
            Open(path)?.OpenLastPage();
            files.Add(path);
        }
        return files;
    }

    /// <summary>The open notebooks, in name order. Files that fail to open are left out.</summary>
    public List<NotebookStore> Notebooks() => NotebookFiles().Select(Open).OfType<NotebookStore>().ToList();

    public NotebookStore? Open(string path)
    {
        path = Path.GetFullPath(path);
        if (_open.TryGetValue(path, out var store)) return store;
        try
        {
            store = NotebookStore.Open(path);
            _open[path] = store;
            return store;
        }
        catch (Exception ex) when (ex is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException)
        {
            OpenFailed?.Invoke(path, ex);
            return null;
        }
    }

    /// <summary>A new notebook file named after <paramref name="title"/>, with one section and one page.</summary>
    public NotebookStore CreateNotebook(string title)
    {
        string name = new string(title.Select(c => c < ' ' || "<>:\"/\\|?*".Contains(c) ? '-' : c).ToArray()).Trim().TrimEnd('.');
        if (name.Length == 0) name = "Notebook";
        string path = Path.Combine(Folder, name + NotebookPaths.Extension);
        for (int i = 2; File.Exists(path); i++) path = Path.Combine(Folder, $"{name} {i}{NotebookPaths.Extension}");
        var store = Open(path) ?? throw new IOException($"Could not create {path}");
        store.OpenLastPage();
        store.RenameNotebook(title);
        return store;
    }

    /// <summary>Searches every notebook; best matches of each notebook first, notebooks in name order.</summary>
    public List<(NotebookStore Notebook, SearchHit Hit)> Search(string query, int limit = 60)
    {
        var all = new List<(NotebookStore, SearchHit)>();
        foreach (var nb in Notebooks())
        {
            foreach (var hit in nb.Search(query, limit)) all.Add((nb, hit));
            if (all.Count >= limit) break;
        }
        return all.Take(limit).ToList();
    }

    public void Dispose()
    {
        foreach (var store in _open.Values)
        {
            try { store.Dispose(); } catch (Exception) { }
        }
        _open.Clear();
    }
}

/// <summary>An open tab: which notebook file and which page.</summary>
public sealed record TabState(string Notebook, string Page);

/// <summary>The tabs that were open, which one was active, and whether the tab rail was narrow. Saved as JSON.</summary>
public sealed record SessionState(List<TabState> Tabs, int Active, bool RailCollapsed)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static SessionState Empty => new(new List<TabState>(), 0, false);

    public static SessionState Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return Empty;
            return JsonSerializer.Deserialize<SessionState>(File.ReadAllText(path)) is { Tabs: not null } s ? s : Empty;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return Empty;
        }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Options));
        File.Move(tmp, path, overwrite: true);
    }
}
