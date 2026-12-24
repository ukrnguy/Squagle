using System.Numerics;
using Microsoft.UI.Xaml;
using Squagle.Ink;
using Squagle.Pages;
using Squagle.Rendering;
using Squagle.Table;

namespace Squagle;

/// <summary>CI: a table with two friends inside the program. First Maya's page is open, then my own page is shared.</summary>
public sealed partial class MainWindow
{
    private void StartTableTest()
    {
        var args = Environment.GetCommandLineArgs();
        int at = Array.IndexOf(args, "--table-test");
        if (at < 0 || at + 1 >= args.Length) return;
        var wait = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        wait.Tick += async (_, _) =>
        {
            wait.Stop();
            _diagToggle.IsChecked = false;
            string result;
            try { result = await RunTableTestAsync(); }
            catch (Exception ex) { result = "FAILED " + ex; }
            File.WriteAllText(args[at + 1], result);
        };
        wait.Start();
    }

    private async Task<string> RunTableTestAsync()
    {
        SaveSettings(_settings with { TableName = "Vlad", TableRulesSeen = true });
        var hub = new MemoryHub();
        _testRelay = hub.Connect;
        ToggleTable();
        OpenTable(TableCode.New(), starting: true);
        var mine = _room!;
        var friends = new List<TableRoom>();
        var beat = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        beat.Tick += (_, _) => { foreach (var f in friends) f.Tick(); hub.Deliver(); };
        beat.Start();
        await Task.Delay(400);

        var page = MayasPage();
        var maya = new TableRoom(hub.Connect(), mine.Code, "Maya", false);
        maya.Draw = (p, sheet) => TablePictures.DrawAsync(page, p, sheet, new Vector2(300, 250));
        friends.Add(maya);
        await Task.Delay(600);
        maya.Share(new SharedPage(page, PageSettings.Default, "4.12 Cantilever beam"));
        var jonas = new TableRoom(hub.Connect(), mine.Code, "Jonas", false);
        friends.Add(jonas);
        await Task.Delay(1500);
        if (mine.Members.Count != 3) return $"FAILED {mine.Members.Count} at the table";

        WatchFriend(maya.MyId);
        await Task.Delay(1500);
        page.Add(Word(120, 330, 3)); // Maya keeps writing
        await Task.Delay(2000);
        var seen = mine.Watching;
        string watched = $"{seen?.Strokes.Count} strokes, {seen?.Covers.Count} covered, {_watchView!.PicturesShown} pictures";
        bool ok = seen is { Strokes.Count: 5, Covers.Count: 1 } && _watchView.PicturesShown >= 1 && maya.Members.Count == 3;
        if (!ok) return "FAILED watching: " + watched;

        // The second picture: my own page with its edge, after CI has taken the first one.
        var later = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        later.Tick += async (_, _) =>
        {
            later.Stop();
            StopWatching();
            ToggleSharing();
            await Task.Delay(1200);
            jonas.Watch(mine.MyId);
            await Task.Delay(1500);
            if (jonas.Watching is { Arrived: true, Sheets.Count: > 0 } j) j.Look(j.Sheets[0].Area);
            await Task.Delay(2500);
            var p = jonas.Watching;
            string sent = $"{p?.Strokes.Count} strokes, {p?.Sheets.Count} sheets, picture {p?.Sheets.FirstOrDefault()?.Picture?.Data.Length ?? 0} bytes";
            File.AppendAllText(Environment.GetCommandLineArgs()[Array.IndexOf(Environment.GetCommandLineArgs(), "--table-test") + 1],
                (p?.Sheets.FirstOrDefault()?.Picture is not null && mine.Watchers.Count == 1 ? "\nSHARED " : "\nFAILED sharing: ") + sent);
        };
        later.Start();
        return "OK watching: " + watched;
    }

    private static InkDocument MayasPage()
    {
        const uint white = 0xFFEDEBE6;
        var doc = new InkDocument();
        float x = 6 * PageGeometry.GridSpacing, y = 6 * PageGeometry.GridSpacing;
        foreach (var (latex, dy) in new[] { (@"w = 2\ \mathrm{kN/m},\quad L = 4\ \mathrm{m}", 0f), (@"R_A = wL = 8\ \mathrm{kN}", 60f), (@"\boxed{M_A = 16\ \mathrm{kN\,m}}", 120f) })
        {
            var (w, h) = BlockRenderer.MathSize(latex, 24);
            doc.Add(Stroke.CreateBlock(new MathContent(latex, 24, w, h), new Vector2(x, y + dy), white));
        }
        for (int i = 0; i < 4; i++) doc.Add(Word(120 + i * 90, 290, i));
        return doc;
    }

    /// <summary>A squiggle that looks like a written word.</summary>
    private static Stroke Word(float x, float y, int kind)
    {
        var s = new Stroke(0xFFEDEBE6, 2.4f, false);
        for (int i = 0; i <= 40; i++)
            s.Add(new InkPoint(x + i * 1.6f, y + MathF.Sin(i * (0.7f + kind * 0.1f)) * 7 * MathF.Cos(i * 0.21f), 0.4f + 0.2f * MathF.Sin(i * 0.3f)));
        return s;
    }
}
