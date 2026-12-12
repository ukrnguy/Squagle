using System.IO.Compression;
using System.Text.Json;

namespace Squagle.Storage;

/// <summary>
/// A .squagle file: a zip holding manifest.json and one or more notebooks (.sqn). For moving notebooks to
/// another PC, sending one to a classmate, or keeping a copy anywhere you like.
/// </summary>
public static class Archive
{
    public const string Extension = ".squagle";
    public const int Format = 1;

    public sealed record Manifest(int Format, string App, DateTime Created, List<string> Notebooks);

    public static void Export(IReadOnlyList<NotebookStore> notebooks, string path, string appVersion)
    {
        string work = Path.Combine(Path.GetTempPath(), "squagle-export-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            var names = new List<string>();
            foreach (var nb in notebooks)
            {
                string name = Path.GetFileName(nb.FilePath);
                nb.BackupTo(Path.Combine(work, name));
                names.Add(name);
            }
            string tmp = path + ".tmp";
            if (File.Exists(tmp)) File.Delete(tmp);
            using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
            {
                var manifest = new Manifest(Format, appVersion, DateTime.UtcNow, names);
                var entry = zip.CreateEntry("manifest.json");
                using (var s = entry.Open()) JsonSerializer.Serialize(s, manifest, new JsonSerializerOptions { WriteIndented = true });
                foreach (var name in names) zip.CreateEntryFromFile(Path.Combine(work, name), "notebooks/" + name, CompressionLevel.Optimal);
            }
            File.Move(tmp, path, overwrite: true);
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); } catch (IOException) { }
        }
    }

    /// <summary>
    /// Copies the archive's notebooks into <paramref name="folder"/>. A name already taken gets " (imported)"
    /// (then a number). Each file is opened once to check it before it is kept. Returns the new paths.
    /// </summary>
    public static List<string> Import(string path, string folder)
    {
        Directory.CreateDirectory(folder);
        var result = new List<string>();
        using var zip = ZipFile.OpenRead(path);
        var manifestEntry = zip.GetEntry("manifest.json") ?? throw new InvalidDataException("This isn't a Squagle archive (no manifest).");
        Manifest manifest;
        using (var s = manifestEntry.Open())
            manifest = JsonSerializer.Deserialize<Manifest>(s) ?? throw new InvalidDataException("The archive's manifest is damaged.");
        if (manifest.Format > Format) throw new InvalidDataException("This archive was made by a newer Squagle. Update Squagle to open it.");

        foreach (var entry in zip.Entries.Where(e => e.FullName.StartsWith("notebooks/", StringComparison.Ordinal)
                     && e.Name.EndsWith(NotebookPaths.Extension, StringComparison.OrdinalIgnoreCase)))
        {
            string stem = Path.GetFileNameWithoutExtension(entry.Name);
            if (stem.Length == 0 || stem.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || stem.IndexOfAny(['/', '\\', ':']) >= 0) continue;
            string target = Path.Combine(folder, stem + NotebookPaths.Extension);
            for (int i = 1; File.Exists(target); i++)
                target = Path.Combine(folder, $"{stem} (imported{(i > 1 ? " " + i : "")}){NotebookPaths.Extension}");
            string tmp = target + ".tmp";
            entry.ExtractToFile(tmp, overwrite: true);
            try
            {
                using (var check = NotebookStore.Open(tmp)) { _ = check.Sections(); }
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                foreach (var side in new[] { "-wal", "-shm" }) if (File.Exists(tmp + side)) File.Delete(tmp + side);
                File.Move(tmp, target);
                result.Add(target);
            }
            catch
            {
                try { File.Delete(tmp); } catch (IOException) { }
                throw;
            }
        }
        return result;
    }
}
