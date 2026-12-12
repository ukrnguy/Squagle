using System.Globalization;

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

    /// <summary>Backs up each notebook that has no copy for today (and this week), then prunes. Returns the files written.</summary>
    public List<string> Run(IEnumerable<NotebookStore> notebooks, DateTime local, bool force = false)
    {
        var written = new List<string>();
        string day = Path.Combine(DailyFolder, DayName(local));
        string week = Path.Combine(WeeklyFolder, WeekName(local));
        foreach (var nb in notebooks)
        {
            string name = Path.GetFileName(nb.FilePath);
            string daily = Path.Combine(day, name);
            if (force || !File.Exists(daily))
            {
                nb.BackupTo(daily);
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
        Prune(DailyFolder, KeepDaily);
        Prune(WeeklyFolder, KeepWeekly);
        return written;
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
}
