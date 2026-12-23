using Microsoft.Data.Sqlite;
using Squagle.Recognition;
using Squagle.Storage;

namespace Squagle.Tests;

public sealed class NotebookMoveTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "squagle-move-" + Guid.NewGuid().ToString("N"));
    private readonly UserFolders _synced;
    private string Settings => Path.Combine(_dir, "settings.json");
    private string Session => Path.Combine(_dir, "session.json");

    public NotebookMoveTests() => _synced = new(
        Path.Combine(_dir, "OneDrive", "Documents"), Path.Combine(_dir, "vlad"), Path.Combine(_dir, "AppData"));

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private NotebookMove Move(string version = "0.18.1") => new(_synced, Settings, Session, version);

    /// <summary>A loose notebook, one on a shelf, and open tabs, as v0.17 leaves them.</summary>
    private void MakeOld(string folder)
    {
        using var lib = new Library(folder);
        lib.CreateShelf("Fall 2026", 0xFFD05D28);
        var loose = lib.CreateNotebook("Statics");
        var page = loose.OpenLastPage();
        loose.RenamePage(page.Id, "Cantilever");
        var shelved = lib.CreateNotebook("ECE 240", "Fall 2026");
        new SessionState([new(loose.FilePath, page.Id), new(shelved.FilePath, shelved.OpenLastPage().Id)], 1, true).Save(Session);
        loose.Flush();
        shelved.Flush();
    }

    [Fact]
    public void The_home_is_documents_the_profile_folder_or_the_saved_one()
    {
        var plain = _synced with { Documents = Path.Combine(_dir, "Documents") };
        Assert.Equal(plain.DocumentsHome, NotebookPaths.Choose(plain, null));
        Assert.Equal(_synced.ProfileHome, NotebookPaths.Choose(_synced, null));
        Assert.Equal(_synced.ProfileHome, NotebookPaths.Choose(_synced with { Documents = "" }, null));
        Assert.Equal("D:/Notes", NotebookPaths.Choose(plain, "D:/Notes"));
        MakeOld(_synced.OldAppDataHome);
        Assert.Equal(_synced.OldAppDataHome, NotebookPaths.Choose(_synced, null)); // not moved yet: still used
    }

    [Fact]
    public void Moving_keeps_shelves_pages_and_tabs_and_the_old_folder()
    {
        MakeOld(_synced.OldAppDataHome);
        string? safety = null;
        Assert.Equal(MoveResult.Moved, Move().Run(old => safety = old));
        Assert.Equal(_synced.OldAppDataHome, safety);
        string home = _synced.ProfileHome;
        Assert.Equal(home, AppSettings.Load(Settings).NotebookFolder);
        Assert.False(Directory.Exists(_synced.OldAppDataHome));
        Assert.True(File.Exists(Path.Combine(_synced.OldAppDataHome + "-moved", "Statics.sqn")));
        var session = SessionState.Load(Session);
        Assert.Equal(1, session.Active);
        Assert.All(session.Tabs, t => { Assert.StartsWith(home, t.Notebook); Assert.True(File.Exists(t.Notebook)); });
        using (var lib = new Library(home))
        {
            Assert.Equal(0xFFD05D28u, lib.Shelves().Single().Color);
            Assert.Equal(2, lib.Notebooks().Count);
            Assert.Equal("Cantilever", lib.Open(session.Tabs[0].Notebook)!.Pages().Single().Title);
        }

        // The second start does nothing.
        Assert.Equal(MoveResult.NotNeeded, Move().Run(_ => Assert.Fail("copied again")));
        Assert.False(Directory.Exists(_synced.OldAppDataHome + "-moved 2"));
    }

    [Fact]
    public void Work_still_in_the_write_ahead_log_is_moved_too()
    {
        MakeOld(_synced.OldAppDataHome);
        string path = Path.Combine(_synced.OldAppDataHome, "Statics.sqn");
        // As after a crash: the newest change is only in the -wal file.
        using (var store = NotebookStore.Open(path))
        {
            store.RenamePage(store.OpenLastPage().Id, "Only in the log");
            store.Flush();
            foreach (var side in new[] { "", "-wal" }) File.Copy(path + side, Path.Combine(_dir, "crash.sqn" + side));
        }
        SqliteConnection.ClearAllPools();
        foreach (var side in new[] { "", "-wal" }) File.Copy(Path.Combine(_dir, "crash.sqn" + side), path + side, true);
        Assert.True(new FileInfo(path + "-wal").Length > 0);
        Assert.Equal(MoveResult.Moved, Move().Run(_ => { }));
        using var moved = NotebookStore.Open(Path.Combine(_synced.ProfileHome, "Statics.sqn"));
        Assert.Equal("Only in the log", moved.Pages().Single().Title);
    }

    [Fact]
    public void A_failing_copy_leaves_the_old_folder_in_use_and_waits_for_the_next_version()
    {
        MakeOld(_synced.OldAppDataHome);
        int n = 0;
        var broken = new NotebookMove(_synced, Settings, Session, "0.18.1")
        {
            CopyFile = (a, b) => { if (++n == 2) throw new IOException("disk full"); File.Copy(a, b); },
        };
        Assert.Equal(MoveResult.Failed, broken.Run(_ => { }));
        Assert.Equal("disk full", broken.Error!.Message);
        Assert.Equal(_synced.OldAppDataHome, NotebookPaths.Choose(_synced, AppSettings.Load(Settings).NotebookFolder));
        Assert.False(Directory.Exists(_synced.ProfileHome));
        Assert.False(Directory.Exists(_synced.ProfileHome + ".moving"));
        Assert.All(SessionState.Load(Session).Tabs, t => Assert.True(File.Exists(t.Notebook)));

        Assert.Equal(MoveResult.NotNeeded, Move().Run(_ => { })); // one notice per version, not one per start
        Assert.Equal(MoveResult.Moved, Move("0.18.2").Run(_ => { }));
    }

    [Fact]
    public void A_damaged_copy_or_a_failed_safety_copy_moves_nothing()
    {
        MakeOld(_synced.OldAppDataHome);
        Assert.Equal(MoveResult.Failed, Move().Run(_ => throw new IOException("backups folder is gone")));
        Assert.False(Directory.Exists(_synced.ProfileHome));

        var damaged = new NotebookMove(_synced, Settings, Session, "0.18.2")
        {
            CopyFile = (a, b) =>
            {
                var bytes = File.ReadAllBytes(a);
                if (b.EndsWith(".sqn")) Array.Fill(bytes, (byte)0x5A, 100, bytes.Length - 100);
                File.WriteAllBytes(b, bytes);
            },
        };
        Assert.Equal(MoveResult.Failed, damaged.Run(_ => { }));
        Assert.Equal(2, new Library(_synced.OldAppDataHome).Notebooks().Count);
    }

    [Fact]
    public void A_move_cut_off_after_the_copy_finishes_at_the_next_start()
    {
        MakeOld(_synced.OldAppDataHome);
        // The process ended between the copy landing and the settings being saved.
        new AppSettings { MoveFrom = _synced.OldAppDataHome }.Save(Settings);
        foreach (var f in Directory.GetFiles(_synced.OldAppDataHome, "*", SearchOption.AllDirectories))
        {
            string to = Path.Combine(_synced.ProfileHome, Path.GetRelativePath(_synced.OldAppDataHome, f));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(f, to);
        }
        Assert.Equal(MoveResult.NotNeeded, Move().Run(_ => { }));
        Assert.Equal(_synced.ProfileHome, AppSettings.Load(Settings).NotebookFolder);
        Assert.True(Directory.Exists(_synced.OldAppDataHome + "-moved"));
        Assert.All(SessionState.Load(Session).Tabs, t => Assert.StartsWith(_synced.ProfileHome, t.Notebook));
    }

    [Fact]
    public void Documents_that_went_into_onedrive_later_are_moved_out()
    {
        MakeOld(_synced.DocumentsHome);
        Assert.Equal(MoveResult.Moved, Move().Run(_ => { }));
        Assert.True(File.Exists(Path.Combine(_synced.ProfileHome, "Statics.sqn")));
        Assert.True(Directory.Exists(_synced.DocumentsHome + "-moved"));
    }

    [Fact]
    public void Nothing_moves_when_documents_is_not_synced_or_there_is_nothing_to_move()
    {
        MakeOld(_synced.OldAppDataHome);
        var plain = new NotebookMove(_synced with { Documents = Path.Combine(_dir, "Documents") }, Settings, Session, "0.18.1");
        Assert.Equal(MoveResult.NotNeeded, plain.Run(_ => Assert.Fail("copied")));
        var empty = new NotebookMove(_synced with { LocalAppData = Path.Combine(_dir, "none") }, Settings, Session, "0.18.1");
        Assert.Equal(MoveResult.NotNeeded, empty.Run(_ => Assert.Fail("copied")));
    }

    [Fact]
    public void The_model_in_the_package_is_used_before_any_download()
    {
        string app = Path.Combine(_dir, "app");
        Assert.Equal(FormulaModel.Mfr, FormulaModel.Locate("mfr", app).Model); // no package: as before
        string bundled = FormulaModel.Mfr15.BundledDirectory(app);
        Directory.CreateDirectory(bundled);
        File.WriteAllText(Path.Combine(bundled, "complete"), "");
        Assert.Equal((FormulaModel.Mfr15, bundled), FormulaModel.Locate("mfr-1.5", app));
        if (!FormulaModel.IsInstalled(FormulaModel.Mfr.Directory))
            Assert.Equal((FormulaModel.Mfr15, bundled), FormulaModel.Locate("mfr", app));
    }
}
