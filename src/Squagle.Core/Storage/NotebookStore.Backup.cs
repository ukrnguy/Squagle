using Microsoft.Data.Sqlite;

namespace Squagle.Storage;

public sealed partial class NotebookStore
{
    /// <summary>
    /// A consistent copy of the whole notebook (SQLite online backup), written to a temporary file and then
    /// moved into place, so a crash never leaves a half-written backup under the real name.
    /// </summary>
    public void BackupTo(string path)
    {
        Flush();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string tmp = path + ".tmp";
        if (File.Exists(tmp)) File.Delete(tmp);
        lock (_dbLock)
        {
            using var dest = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = tmp,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Pooling = false,
            }.ToString());
            dest.Open();
            _db.BackupDatabase(dest);
            Exec(dest, null, "PRAGMA journal_mode=DELETE");
        }
        File.Move(tmp, path, overwrite: true);
    }
}
