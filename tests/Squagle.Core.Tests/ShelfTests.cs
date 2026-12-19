using Microsoft.Data.Sqlite;
using Squagle.Storage;

namespace Squagle.Tests;

public sealed class ShelfTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "squagle-shelves-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public void Shelves_are_folders_in_saved_order_with_colour_and_collapse()
    {
        using var lib = new Library(_dir);
        Assert.Equal("Fall 2026", lib.CreateShelf("Fall 2026", 0xFFD05D28));
        lib.CreateShelf("Archive");
        Assert.True(Directory.Exists(Path.Combine(_dir, "Fall 2026")));
        var archive = lib.Shelves()[1];
        lib.UpdateShelf(archive with { Collapsed = true }, moveTo: 0);
        var shelves = lib.Shelves();
        Assert.Equal(new[] { "Archive", "Fall 2026" }, shelves.Select(s => s.Name));
        Assert.True(shelves[0].Collapsed);
        Assert.Equal(0xFFD05D28u, shelves[1].Color);
        // A folder made in File Explorer shows up as a shelf too.
        Directory.CreateDirectory(Path.Combine(_dir, "Labs"));
        Assert.Equal("Labs", lib.Shelves()[2].Name);
        Assert.Equal("Archive 2", lib.CreateShelf("Archive"));
    }

    [Fact]
    public void Moving_a_notebook_keeps_its_pages_and_names_stay_unique()
    {
        using var lib = new Library(_dir);
        var nb = lib.CreateNotebook("ECE 240");
        var page = nb.OpenLastPage();
        nb.RenamePage(page.Id, "Op amps");
        nb.Flush();
        lib.CreateShelf("Fall 2026");
        var moved = lib.MoveNotebook(nb, "Fall 2026");
        Assert.Equal("Fall 2026", lib.ShelfOf(moved.FilePath));
        Assert.Equal("Op amps", moved.Pages().Single().Title);
        Assert.False(File.Exists(Path.Combine(_dir, "ECE 240.sqn")));
        // Same title, off the shelf: gets its own file name.
        var other = lib.CreateNotebook("ECE 240");
        Assert.Equal("ECE 240 2.sqn", Path.GetFileName(other.FilePath));
        Assert.Equal(2, lib.Notebooks().Count);
        var back = lib.MoveNotebook(moved, null);
        Assert.Null(lib.ShelfOf(back.FilePath));
    }

    [Fact]
    public void Renaming_and_removing_a_shelf_map_old_paths_to_new()
    {
        using var lib = new Library(_dir);
        lib.CreateShelf("Fall");
        var nb = lib.CreateNotebook("Math 209", "Fall");
        string old = nb.FilePath;
        var map = lib.RenameShelf("Fall", "Fall 2026");
        Assert.Equal(Path.Combine(_dir, "Fall 2026", "Math 209.sqn"), map[old]);
        Assert.NotNull(lib.Open(map[old]));
        var map2 = lib.RemoveShelf("Fall 2026");
        Assert.Equal(Path.Combine(_dir, "Math 209.sqn"), map2[map[old]]);
        Assert.Empty(lib.Shelves());
    }
}
