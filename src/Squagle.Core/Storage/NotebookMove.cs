using Microsoft.Data.Sqlite;
using Squagle.Study;

namespace Squagle.Storage;

public enum MoveResult
{
    /// <summary>Nothing to move, or already moved.</summary>
    NotNeeded,
    Moved,
    /// <summary>Another Squagle has a notebook open; tried again at the next start.</summary>
    InUse,
    /// <summary>The old folder stays in use, untouched. Tried again after the next update.</summary>
    Failed,
}

/// <summary>
/// The one-time move of live notebooks to <see cref="UserFolders.ProfileHome"/> when Documents is in OneDrive. Runs
/// at start, before any notebook opens. Nothing is deleted: the old folder is copied, the copies are checked, and
/// only then is the old folder renamed to "Notebooks-moved".
/// </summary>
public sealed class NotebookMove(UserFolders folders, string settingsPath, string sessionPath, string version)
{
    /// <summary>Copies one file; tests replace it to fail half-way.</summary>
    public Action<string, string> CopyFile { get; init; } = (from, to) => File.Copy(from, to);

    /// <summary>What went wrong, for the log.</summary>
    public Exception? Error { get; private set; }

    /// <param name="safetyCopy">Copies the old folder into the backups first; if it throws, nothing is moved.</param>
    public MoveResult Run(Action<string> safetyCopy)
    {
        var settings = AppSettings.Load(settingsPath);
        if (!string.IsNullOrWhiteSpace(settings.NotebookFolder) || !folders.DocumentsSynced) return MoveResult.NotNeeded;
        string home = folders.ProfileHome;
        // The checked copy arrives in one rename, so notebooks in the new home mean the copy finished.
        if (NotebookPaths.HasNotebooks(home))
        {
            if (settings.MoveFrom is { } earlier) Switch(settings, earlier, home);
            return MoveResult.NotNeeded;
        }
        if (NotebookPaths.OldHome(folders) is not { } old || settings.MoveFailedIn == version) return MoveResult.NotNeeded;

        string staging = home + ".moving";
        try
        {
            if (InUse(old)) return MoveResult.InUse;
            safetyCopy(old);
            settings = settings with { MoveFrom = old };
            settings.Save(settingsPath);
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); // our own half-made copy
            CopyAll(old, staging);
            foreach (var copy in Directory.GetFiles(staging, "*" + NotebookPaths.Extension, SearchOption.AllDirectories)) Check(copy);
            if (Directory.Exists(home)) Directory.Delete(home); // only ever succeeds on an empty folder
            Directory.Move(staging, home);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException or InvalidDataException)
        {
            Error = ex;
            try
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
                (settings with { MoveFrom = null, MoveFailedIn = version }).Save(settingsPath);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return MoveResult.Failed;
        }
        Switch(settings, old, home);
        return MoveResult.Moved;
    }

    /// <summary>Points the open tabs and the settings at the new home, then renames the old folder. Safe to repeat.</summary>
    private void Switch(AppSettings settings, string old, string home)
    {
        try
        {
            var session = SessionState.Load(sessionPath);
            if (session.Tabs.Count > 0)
                (session with { Tabs = session.Tabs.Select(t => t with { Notebook = Rebase(t.Notebook, old, home) }).ToList() }).Save(sessionPath);
            // The study record lives beside the notebooks, so it comes along.
            string study = StudyRecord.PathFor(old), studyHome = StudyRecord.PathFor(home);
            if (File.Exists(study) && !File.Exists(studyHome)) StudyRecord.Copy(study, studyHome);
            (settings with { NotebookFolder = home, MoveFrom = null, MoveFailedIn = null }).Save(settingsPath);
            string kept = old + "-moved";
            for (int i = 2; Directory.Exists(kept); i++) kept = $"{old}-moved {i}";
            if (Directory.Exists(old)) Directory.Move(old, kept);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error = ex; // the new home is complete and wins from now on, whatever is left over
        }
    }

    private static string Rebase(string path, string old, string home) =>
        path.StartsWith(old + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(home, path[(old.Length + 1)..]) : path;

    private static bool InUse(string folder)
    {
        foreach (var f in Directory.GetFiles(folder, "*" + NotebookPaths.Extension, SearchOption.AllDirectories))
        {
            try { using var _ = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.None); }
            catch (IOException) { return true; }
        }
        return false;
    }

    private void CopyAll(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var dir in Directory.GetDirectories(from, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, dir)));
        foreach (var f in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            // -shm is only an index over -wal; SQLite builds a new one when the copy opens.
            if (f.EndsWith(NotebookPaths.Extension + "-shm", StringComparison.OrdinalIgnoreCase)) continue;
            CopyFile(f, Path.Combine(to, Path.GetRelativePath(from, f)));
        }
    }

    /// <summary>Opens the copy (which folds in its -wal) and has SQLite read all of it.</summary>
    private static void Check(string path)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, Mode = SqliteOpenMode.ReadWrite, Pooling = false,
        }.ToString());
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "PRAGMA integrity_check";
        if (cmd.ExecuteScalar() as string != "ok") throw new InvalidDataException($"The copy of {Path.GetFileName(path)} didn't pass its check");
    }
}
