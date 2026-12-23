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

    /// <summary>All notebook files: loose ones, then each shelf's, by name. Creates the default notebook when there are none.</summary>
    public List<string> NotebookFiles()
    {
        static IEnumerable<string> In(string dir) => Directory.GetFiles(dir, "*" + NotebookPaths.Extension)
            .OrderBy(f => Path.GetFileNameWithoutExtension(f), StringComparer.CurrentCultureIgnoreCase);
        var files = In(Folder).ToList();
        foreach (var shelf in Shelves()) files.AddRange(In(ShelfPath(shelf.Name)));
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
    public NotebookStore CreateNotebook(string title, string? shelf = null)
    {
        string name = new string(title.Select(c => c < ' ' || "<>:\"/\\|?*".Contains(c) ? '-' : c).ToArray()).Trim().TrimEnd('.');
        if (name.Length == 0) name = "Notebook";
        string path = UniquePath(shelf is null ? Folder : ShelfPath(shelf), name);
        var store = Open(path) ?? throw new IOException($"Could not create {path}");
        store.OpenLastPage();
        store.RenameNotebook(title);
        return store;
    }

    // ------------------------------------------------------------------ shelves (v0.16)

    private string ShelfMetaPath => Path.Combine(Folder, "shelves.json");

    /// <summary>The folder of a shelf. Shelves are real subfolders, so they show in File Explorer and backups.</summary>
    public string ShelfPath(string shelf) => Path.Combine(Folder, shelf);

    /// <summary>Shelves in their saved order (new folders made in File Explorer come last, by name).</summary>
    public List<ShelfInfo> Shelves()
    {
        var meta = LoadShelfMeta();
        var dirs = Directory.GetDirectories(Folder).Select(Path.GetFileName).OfType<string>()
            .Where(d => !d.StartsWith('.')).ToList();
        var result = new List<ShelfInfo>();
        foreach (var m in meta)
            if (dirs.Contains(m.Name, StringComparer.OrdinalIgnoreCase) && !result.Any(r => string.Equals(r.Name, m.Name, StringComparison.OrdinalIgnoreCase))) result.Add(m);
        foreach (var d in dirs.OrderBy(d => d, StringComparer.CurrentCultureIgnoreCase))
            if (!result.Any(r => string.Equals(r.Name, d, StringComparison.OrdinalIgnoreCase))) result.Add(new ShelfInfo(d, ShelfInfo.DefaultColor, false));
        return result;
    }

    /// <summary>The shelf a notebook sits on, or null for one that isn't on a shelf.</summary>
    public string? ShelfOf(string notebookPath)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(notebookPath));
        if (dir is null || string.Equals(dir.TrimEnd(Path.DirectorySeparatorChar), Path.GetFullPath(Folder).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)) return null;
        return Path.GetFileName(dir);
    }

    /// <summary>A new shelf (an empty folder) at the end. Returns its name, made safe for a folder and unique.</summary>
    public string CreateShelf(string name, uint color = ShelfInfo.DefaultColor)
    {
        string safe = SafeName(name, "Shelf");
        string unique = safe;
        for (int i = 2; Directory.Exists(ShelfPath(unique)) || File.Exists(ShelfPath(unique)); i++) unique = $"{safe} {i}";
        var meta = Shelves();
        Directory.CreateDirectory(ShelfPath(unique));
        meta.Add(new ShelfInfo(unique, color, false));
        SaveShelfMeta(meta);
        return unique;
    }

    /// <summary>Colour, collapsed state, or position (index in the list) of a shelf.</summary>
    public void UpdateShelf(ShelfInfo shelf, int? moveTo = null)
    {
        var list = Shelves();
        int i = list.FindIndex(s => string.Equals(s.Name, shelf.Name, StringComparison.OrdinalIgnoreCase));
        if (i < 0) return;
        list.RemoveAt(i);
        list.Insert(Math.Clamp(moveTo ?? i, 0, list.Count), shelf);
        SaveShelfMeta(list);
    }

    /// <summary>
    /// Renames a shelf's folder. Its notebooks are closed first and reopen on next use; the map gives each old
    /// notebook path its new path, so open tabs can follow.
    /// </summary>
    public Dictionary<string, string> RenameShelf(string shelf, string newName)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string safe = SafeName(newName, shelf);
        if (string.Equals(safe, shelf, StringComparison.Ordinal) || Directory.Exists(ShelfPath(safe)) && !string.Equals(safe, shelf, StringComparison.OrdinalIgnoreCase)) return map;
        string from = ShelfPath(shelf), to = ShelfPath(safe);
        foreach (var f in Directory.GetFiles(from, "*" + NotebookPaths.Extension)) { Close(f); map[Path.GetFullPath(f)] = Path.GetFullPath(Path.Combine(to, Path.GetFileName(f))); }
        if (string.Equals(safe, shelf, StringComparison.OrdinalIgnoreCase))
        {
            // Only the letter case changes: Windows needs a step through another name.
            string tmp = from + ".renaming";
            Directory.Move(from, tmp);
            Directory.Move(tmp, to);
        }
        else Directory.Move(from, to);
        var list = Shelves().Select(s => string.Equals(s.Name, shelf, StringComparison.OrdinalIgnoreCase) || string.Equals(s.Name, safe, StringComparison.OrdinalIgnoreCase) ? s with { Name = safe } : s)
            .DistinctBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
        SaveShelfMeta(list);
        return map;
    }

    /// <summary>Removes a shelf: its notebooks move off the shelf (nothing is deleted). Returns the path map.</summary>
    public Dictionary<string, string> RemoveShelf(string shelf)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string dir = ShelfPath(shelf);
        if (!Directory.Exists(dir)) return map;
        foreach (var f in Directory.GetFiles(dir, "*" + NotebookPaths.Extension))
        {
            Close(f); // an open notebook keeps its file locked on Windows
            map[Path.GetFullPath(f)] = MoveFile(f, Folder);
        }
        try { if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); } catch (IOException) { }
        SaveShelfMeta(Shelves());
        return map;
    }

    /// <summary>
    /// Puts a notebook on a shelf (null = off every shelf): the store is closed, its file moved, and it is opened
    /// again from the new place. Returns the reopened store (the same one if it was already there).
    /// </summary>
    public NotebookStore MoveNotebook(NotebookStore notebook, string? shelf)
    {
        if (string.Equals(ShelfOf(notebook.FilePath), shelf, StringComparison.OrdinalIgnoreCase)) return notebook;
        string target = shelf is null ? Folder : ShelfPath(shelf);
        Directory.CreateDirectory(target);
        string old = notebook.FilePath;
        Close(old);
        string moved = MoveFile(old, target);
        return Open(moved) ?? throw new IOException($"Could not reopen {moved}");
    }

    /// <summary>Closes a notebook so its file can go to the Recycle Bin; it isn't deleted here.</summary>
    public string Release(NotebookStore notebook)
    {
        string path = Path.GetFullPath(notebook.FilePath);
        Close(path);
        return path;
    }

    private void Close(string path)
    {
        path = Path.GetFullPath(path);
        if (_open.Remove(path, out var store)) store.Dispose();
    }

    /// <summary>Moves a closed notebook file (and any -wal/-shm beside it) into a folder, keeping its name unique.</summary>
    private string MoveFile(string file, string folder)
    {
        string dest = UniquePath(folder, Path.GetFileNameWithoutExtension(file), except: file);
        File.Move(file, dest);
        foreach (var side in new[] { "-wal", "-shm" })
            if (File.Exists(file + side)) File.Move(file + side, dest + side, overwrite: true);
        return Path.GetFullPath(dest);
    }

    /// <summary>A file name no other notebook uses, on any shelf, so backups and archives (by file name) never collide.</summary>
    private string UniquePath(string folder, string name, string? except = null)
    {
        var taken = Directory.GetFiles(Folder, "*" + NotebookPaths.Extension, SearchOption.AllDirectories)
            .Where(f => except is null || !string.Equals(Path.GetFullPath(f), Path.GetFullPath(except), StringComparison.OrdinalIgnoreCase))
            .Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string file = name + NotebookPaths.Extension;
        for (int i = 2; taken.Contains(file); i++) file = $"{name} {i}{NotebookPaths.Extension}";
        return Path.Combine(folder, file);
    }

    private static string SafeName(string title, string fallback)
    {
        string name = new string(title.Select(c => c < ' ' || "<>:\"/\\|?*".Contains(c) ? '-' : c).ToArray()).Trim().TrimEnd('.');
        return name.Length == 0 ? fallback : name;
    }

    private List<ShelfInfo> LoadShelfMeta()
    {
        try
        {
            if (!File.Exists(ShelfMetaPath)) return new();
            return JsonSerializer.Deserialize<List<ShelfInfo>>(File.ReadAllText(ShelfMetaPath)) ?? new();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return new();
        }
    }

    private void SaveShelfMeta(List<ShelfInfo> shelves)
    {
        try
        {
            string tmp = ShelfMetaPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(shelves, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, ShelfMetaPath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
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

/// <summary>A shelf on Home: a folder of notebooks with a colour (0xAARRGGBB), shown open or collapsed.</summary>
public sealed record ShelfInfo(string Name, uint Color, bool Collapsed)
{
    public const uint DefaultColor = 0xFF8A857D;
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
