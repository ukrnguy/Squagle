namespace Squagle.Storage;

public static class NotebookPaths
{
    public const string Extension = ".sqn";
    public const string DefaultNotebookName = "My notebook";

    /// <summary>
    /// Documents\Squagle\Notebooks. If Documents is inside OneDrive, the live notebooks go to
    /// %LOCALAPPDATA%\Squagle\Notebooks instead, because sync tools can corrupt an open database.
    /// </summary>
    public static string DefaultFolder()
    {
        string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        bool synced = docs.Contains("OneDrive", StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(docs);
        string root = synced
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Squagle")
            : Path.Combine(docs, "Squagle");
        return Path.Combine(root, "Notebooks");
    }

    /// <summary>%LOCALAPPDATA%\Squagle\session.json: the open tabs.</summary>
    public static string SessionFile() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Squagle", "session.json");

    public static string DefaultNotebook() => Path.Combine(DefaultFolder(), DefaultNotebookName + Extension);
}
