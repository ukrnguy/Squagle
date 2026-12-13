using System.Globalization;
using System.Text;

namespace Squagle.Diagnostics;

/// <summary>
/// Test reports the app writes on its own: Documents\Squagle\Test reports\{session}.txt, rewritten while the
/// app runs and on close, plus latest.txt. Nobody has to press "Copy report" or paste anything.
/// </summary>
public sealed class TestReports
{
    public const int Keep = 30;

    public string Folder { get; }
    public string SessionFile { get; }
    public string LatestFile => Path.Combine(Folder, "latest.txt");

    public TestReports(string folder, DateTime sessionStart, string version)
    {
        Folder = folder;
        string name = sessionStart.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture) + "_v" + version + ".txt";
        SessionFile = Path.Combine(folder, name);
    }

    public static string DefaultFolder()
    {
        string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrEmpty(docs)) docs = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(docs, "Squagle", "Test reports");
    }

    /// <summary>Writes this session's report and latest.txt, then trims old sessions. Never throws.</summary>
    public bool Write(string report)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            WriteAtomic(SessionFile, report);
            WriteAtomic(LatestFile, report);
            Trim();
            return true;
        }
        catch (Exception) { return false; }
    }

    public IReadOnlyList<string> Sessions() =>
        Directory.Exists(Folder)
            ? Directory.GetFiles(Folder, "????-??-??_*.txt").OrderBy(f => Path.GetFileName(f), StringComparer.Ordinal).ToList()
            : [];

    private void Trim()
    {
        var all = Sessions();
        for (int i = 0; i < all.Count - Keep; i++)
        {
            if (string.Equals(all[i], SessionFile, StringComparison.OrdinalIgnoreCase)) continue;
            try { File.Delete(all[i]); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static void WriteAtomic(string path, string text)
    {
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, text, new UTF8Encoding(false));
        File.Move(tmp, path, overwrite: true);
    }
}
