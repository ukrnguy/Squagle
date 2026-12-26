using System.Globalization;
using Squagle.Study;

namespace Squagle.Storage;

/// <summary>
/// Daily and weekly copies of every notebook: Backups\Daily\2026-12-12\*.sqn and Backups\Weekly\2026-W50\*.sqn.
/// The newest <see cref="KeepDaily"/> days and <see cref="KeepWeekly"/> weeks are kept; older folders are removed.
/// Run at start-up and then every hour; a day or week that already has a copy is left alone.
/// </summary>
public sealed class Backups(string folder, int keepDaily = 14, int keepWeekly = 8)
{
    public string Folder { get; } = folder;
    public int KeepDaily { get; } = keepDaily;
    public int KeepWeekly { get; } = keepWeekly;

    public string DailyFolder => Path.Combine(Folder, "Daily");
    public string WeeklyFolder => Path.Combine(Folder, "Weekly");

    /// <summary>Documents\Squagle\Backups (outside any OneDrive redirection: backups are closed files, safe to sync).</summary>
    public static string DefaultFolder()
    {
        string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrEmpty(docs)) docs = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(docs, "Squagle", "Backups");
    }

    public static string DayName(DateTime local) => local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string WeekName(DateTime local) =>
        $"{ISOWeek.GetYear(local)}-W{ISOWeek.GetWeekOfYear(local):00}";

    /// <summary>
    /// Backs up each notebook that has no copy for today (and this week), and the study record when there is one, then
    /// prunes. Returns the files written.
    /// </summary>
    public List<string> Run(IEnumerable<NotebookStore> notebooks, DateTime local, bool force = false, string? studyRecord = null)
    {
        var written = new List<string>();
        string day = Path.Combine(DailyFolder, DayName(local));
        string week = Path.Combine(WeeklyFolder, WeekName(local));
        foreach (var nb in notebooks) Copy(Path.GetFileName(nb.FilePath), nb.BackupTo);
        if (File.Exists(studyRecord)) Copy(StudyRecord.FileName, to => StudyRecord.Copy(studyRecord, to));
        Prune(DailyFolder, KeepDaily);
        Prune(WeeklyFolder, KeepWeekly);
        return written;

        void Copy(string name, Action<string> backup)
        {
            string daily = Path.Combine(day, name);
            if (force || !File.Exists(daily))
            {
                backup(daily);
                written.Add(daily);
            }
            string weekly = Path.Combine(week, name);
            if (!File.Exists(weekly))
            {
                Directory.CreateDirectory(week);
                File.Copy(daily, weekly, overwrite: true);
                written.Add(weekly);
            }
        }
    }

    /// <summary>Backup folders, newest first: (name, folder path).</summary>
    public List<(string Name, string Path)> List(bool weekly = false)
    {
        string root = weekly ? WeeklyFolder : DailyFolder;
        if (!Directory.Exists(root)) return new();
        return Directory.GetDirectories(root).Select(d => (System.IO.Path.GetFileName(d), d))
            .OrderByDescending(x => x.Item1, StringComparer.Ordinal).ToList();
    }

    private static void Prune(string root, int keep)
    {
        if (!Directory.Exists(root)) return;
        // Folder names sort by date (yyyy-MM-dd and yyyy-Www), so ordinal order is age order.
        foreach (var old in Directory.GetDirectories(root).OrderByDescending(d => Path.GetFileName(d), StringComparer.Ordinal).Skip(keep))
        {
            try { Directory.Delete(old, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    // ---------------------------------------------------------------- before an update (v0.14 file safety)

    public string UpdatesFolder => Path.Combine(Folder, "Before updates");
    private string PendingRestoreFile => Path.Combine(Folder, "restore-pending.txt");

    /// <summary>
    /// Before the first launch of a new version: copies every notebook file (closed, so a plain copy is safe) to
    /// "Before updates\2026-12-12 before 0.14.97". Keeps the newest 5. Returns the folder, or null when there
    /// were no notebooks.
    /// </summary>
    public string? CopyBeforeUpdate(string libraryFolder, string version, DateTime local)
    {
        if (!Directory.Exists(libraryFolder)) return null;
        // Shelves (v0.16) are subfolders; the copy keeps them.
        var files = Directory.GetFiles(libraryFolder, "*.sqn", SearchOption.AllDirectories);
        if (files.Length == 0) return null;
        string target = Path.Combine(UpdatesFolder, $"{DayName(local)} before {version}");
        Directory.CreateDirectory(target);
        foreach (var f in files)
        {
            string dest = Path.Combine(target, Path.GetRelativePath(libraryFolder, f));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(f, dest, overwrite: true);
            foreach (var side in new[] { "-wal", "-shm" })
                if (File.Exists(f + side)) File.Copy(f + side, dest + side, overwrite: true);
        }
        var shelves = Path.Combine(libraryFolder, "shelves.json");
        if (File.Exists(shelves)) File.Copy(shelves, Path.Combine(target, "shelves.json"), overwrite: true);
        StudyRecord.Copy(StudyRecord.PathFor(libraryFolder), Path.Combine(target, StudyRecord.FileName));
        Prune(UpdatesFolder, 5);
        return target;
    }

    /// <summary>Copies made before updates, newest first.</summary>
    public List<(string Name, string Path)> UpdateCopies()
    {
        if (!Directory.Exists(UpdatesFolder)) return new();
        return Directory.GetDirectories(UpdatesFolder).Select(d => (System.IO.Path.GetFileName(d), d))
            .OrderByDescending(x => Directory.GetCreationTimeUtc(x.Item2)).ToList();
    }

    /// <summary>Restore happens at the next start, before any notebook is open.</summary>
    public void ScheduleRestore(string backupFolder)
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(PendingRestoreFile, backupFolder);
    }

    public string? PendingRestore => File.Exists(PendingRestoreFile) ? File.ReadAllText(PendingRestoreFile).Trim() : null;

    public void CancelRestore()
    {
        if (File.Exists(PendingRestoreFile)) File.Delete(PendingRestoreFile);
    }

    /// <summary>
    /// Runs a scheduled restore: the current notebooks move to "Replaced\yyyy-MM-dd HHmmss" (nothing is deleted),
    /// then the backup's notebooks are copied in. Returns how many notebooks were restored (0 when none was pending).
    /// If a file can't be moved or copied, everything goes back to how it was and the error is thrown.
    /// </summary>
    public int ApplyPendingRestore(string libraryFolder, DateTime local)
    {
        if (PendingRestore is not { } source) return 0;
        CancelRestore();
        if (!Directory.Exists(source)) return 0;
        var backups = Directory.GetFiles(source, "*.sqn", SearchOption.AllDirectories);
        if (backups.Length == 0) return 0;
        Directory.CreateDirectory(libraryFolder);
        string replaced = Path.Combine(Folder, "Replaced", local.ToString("yyyy-MM-dd HHmmss", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(replaced);
        var moved = new List<(string From, string To)>();
        var copied = new List<string>();
        void MoveAway(string file, string dest)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Move(file, dest);
            moved.Add((file, dest));
        }
        void CopyIn(string file, string dest)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            if (File.Exists(dest)) throw new IOException($"{Path.GetFileName(dest)} is in the way"); // not ours to replace
            copied.Add(dest); // before the copy, so a half-made one is cleared too
            File.Copy(file, dest);
        }
        try
        {
            foreach (var f in Directory.GetFiles(libraryFolder, "*.sqn*", SearchOption.AllDirectories))
                MoveAway(f, Path.Combine(replaced, Path.GetRelativePath(libraryFolder, f)));
            string shelves = Path.Combine(source, "shelves.json"), shelvesNow = Path.Combine(libraryFolder, "shelves.json");
            if (File.Exists(shelves) && File.Exists(shelvesNow)) MoveAway(shelvesNow, Path.Combine(replaced, "shelves.json"));
            foreach (var f in Directory.GetFiles(source, "*.sqn*", SearchOption.AllDirectories).Append(shelves).Where(File.Exists))
                CopyIn(f, Path.Combine(libraryFolder, Path.GetRelativePath(source, f)));
            string study = StudyRecord.PathFor(libraryFolder), studyCopy = Path.Combine(source, StudyRecord.FileName);
            if (File.Exists(studyCopy))
            {
                if (File.Exists(study)) MoveAway(study, Path.Combine(replaced, StudyRecord.FileName));
                CopyIn(studyCopy, study);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Half a restore would look like lost notes: take our copies out and put every notebook back.
            foreach (var f in copied) Try(() => File.Delete(f));
            foreach (var (from, to) in Enumerable.Reverse(moved)) Try(() => File.Move(to, from));
            throw;

            static void Try(Action undo) // one stuck file must not keep the others from going back
            {
                try { undo(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
        return backups.Length;
    }
}
