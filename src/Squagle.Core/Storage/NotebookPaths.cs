namespace Squagle.Storage;

/// <summary>The Windows folders the notebook home is chosen from; tests pass their own.</summary>
public sealed record UserFolders(string Documents, string Profile, string LocalAppData)
{
    public static UserFolders Current() => new(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    /// <summary>Sync tools can corrupt an open database, so live notebooks never stay in a OneDrive Documents.</summary>
    public bool DocumentsSynced =>
        string.IsNullOrEmpty(Documents) || Documents.Contains("OneDrive", StringComparison.OrdinalIgnoreCase);

    public string DocumentsHome => string.IsNullOrEmpty(Documents) ? "" : Path.Combine(Documents, "Squagle", "Notebooks");

    /// <summary>
    /// %USERPROFILE%\Squagle\Notebooks, used when Documents is in OneDrive: not synced, and not in AppData, which
    /// Windows deletes when a Store app is uninstalled.
    /// </summary>
    public string ProfileHome => Path.Combine(Profile, "Squagle", "Notebooks");

    /// <summary>Where notebooks lived up to v0.17 when Documents was in OneDrive.</summary>
    public string OldAppDataHome => Path.Combine(LocalAppData, "Squagle", "Notebooks");
}

public static class NotebookPaths
{
    public const string Extension = ".sqn";
    public const string DefaultNotebookName = "My notebook";

    private static string? _folder;

    /// <summary>The folder of the live notebooks, decided once per run (see <see cref="Choose"/>).</summary>
    public static string DefaultFolder() =>
        _folder ??= Choose(UserFolders.Current(), AppSettings.Load(AppSettings.DefaultPath()).NotebookFolder);

    /// <summary>Decide again; called after <see cref="NotebookMove"/> has run.</summary>
    public static void Refresh() => _folder = null;

    /// <summary>
    /// The folder saved in the settings, else Documents\Squagle\Notebooks, or the profile folder when Documents is
    /// in OneDrive. Notebooks that couldn't be moved yet are used where they are, so they never seem to vanish.
    /// </summary>
    public static string Choose(UserFolders folders, string? custom)
    {
        if (!string.IsNullOrWhiteSpace(custom)) return custom;
        if (!folders.DocumentsSynced) return folders.DocumentsHome;
        if (HasNotebooks(folders.ProfileHome)) return folders.ProfileHome;
        return OldHome(folders) ?? folders.ProfileHome;
    }

    /// <summary>A former home that still holds notebooks: AppData, or a Documents that has since gone into OneDrive.</summary>
    public static string? OldHome(UserFolders folders) =>
        HasNotebooks(folders.OldAppDataHome) ? folders.OldAppDataHome
        : folders.DocumentsHome.Length > 0 && HasNotebooks(folders.DocumentsHome) ? folders.DocumentsHome
        : null;

    public static bool HasNotebooks(string folder) =>
        Directory.Exists(folder) && Directory.EnumerateFiles(folder, "*" + Extension, SearchOption.AllDirectories).Any();

    /// <summary>%LOCALAPPDATA%\Squagle\session.json: the open tabs.</summary>
    public static string SessionFile() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Squagle", "session.json");

    public static string DefaultNotebook() => Path.Combine(DefaultFolder(), DefaultNotebookName + Extension);
}
