using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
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
        await UntilAsync(() => mine.Members.Count == 3 && maya.Members.Count == 3 && jonas.Members.Count == 3);
        if (mine.Members.Count != 3) return $"FAILED {mine.Members.Count} at the table";

        mine.SetGoal(12, each: false, "4.12, 4.31, 4.35");
        await UntilAsync(() => maya.Goal is not null && jonas.Goal is not null); // nobody can count before they hear of it
        mine.AddByHand(3); // what is checked comes from the study record, and there is none here
        maya.SetChecked(4);
        jonas.AddByHand(2);
        jonas.ShowMyCount = true;
        jonas.Watch(maya.MyId);
        WatchFriend(maya.MyId);
        await UntilAsync(() => mine.Watching is { Arrived: true } && jonas.Watching is { Arrived: true });
        page.Add(Word(120, 330, 3)); // Maya keeps writing
        await UntilAsync(() => mine.Watching is { Strokes.Count: 5 } && _watchView!.PicturesShown >= 1);
        var seen = mine.Watching;
        jonas.Mark(Ring(210, 292)); // Jonas points at something on Maya's page
        _watchView!.MarkMiddle();
        await UntilAsync(() => mine.Marks.Count == 2 && maya.Marks.Count == 2 && maya.Progress is { Done: 9 } && mine.Progress is { Done: 9 });
        string watched = $"{mine.Marks.Count} marks, {maya.Marks.Count} on the page itself, goal {mine.Progress?.Done} of {mine.Progress?.Target}, {seen?.Strokes.Count} strokes, {seen?.Covers.Count} covered, {_watchView!.PicturesShown} pictures";
        bool ok = seen is { Strokes.Count: 5, Covers.Count: 1 } && _watchView.PicturesShown >= 1 && maya.Members.Count == 3
            && mine.Marks.Count == 2 && maya.Marks.Count == 2 && page.Strokes.Count == 8 && maya.Progress is { Done: 9, Checked: 4, ByHand: 5 };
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
            maya.Watch(mine.MyId);
            await UntilAsync(() => jonas.Watching is { Arrived: true } && maya.Watching is { Arrived: true });
            if (jonas.Watching is { Arrived: true, Sheets.Count: > 0 } j) j.Look(j.Sheets[0].Area);
            await UntilAsync(() => jonas.Watching?.Sheets.FirstOrDefault()?.Picture is not null);
            // Maya's mark is kept and undone, Jonas's stays on screen for the picture.
            int before = Surface.Document.Strokes.Count;
            var middle = Surface.View.ToWorld(new Vector2(260, 200)); // where the picture is taken
            maya.Mark(Ring(middle.X + 200, middle.Y));
            jonas.Mark(Ring(middle.X, middle.Y));
            await UntilAsync(() => mine.Marks.Count == 2);
            KeepMarks(maya.MyId);
            int kept = Surface.Document.Strokes.Count;
            Surface.Undo();
            string marks = $"marks {before} {kept} {Surface.Document.Strokes.Count}, left {mine.Marks.Count}, ";
            bool marksOk = kept == before + 1 && Surface.Document.Strokes.Count == before && mine.Marks.Count == 1 && _keeps.Count == 1;
            jonas.AddByHand(3);
            await UntilAsync(() => _goalCard is not null);
            await Task.Delay(300); // the panel is drawn again
            ((ScrollViewer)_tablePanel!.Child).ChangeView(null, 560, null, true);
            bool met = _goalCard is not null && _goalMoment is not null;
            if (_goalCard is { } card) await File.WriteAllBytesAsync(Path.ChangeExtension(ResultPath(), ".png"), await CardImage.DrawAsync(card));
            var p = jonas.Watching;
            string sent = marks + $"goal met {met}, {p?.Strokes.Count} strokes, {p?.Sheets.Count} sheets, picture {p?.Sheets.FirstOrDefault()?.Picture?.Data.Length ?? 0} bytes";
            File.AppendAllText(ResultPath(),
                (p?.Sheets.FirstOrDefault()?.Picture is not null && mine.Watchers.Count == 2 && marksOk && met ? "\nSHARED " : "\nFAILED sharing: ") + sent);
        };
        later.Start();
        return "OK watching: " + watched;
    }

    /// <summary>Waits for messages to arrive, up to five seconds: CI machines have slow moments, so fixed waits aren't enough.</summary>
    private static async Task UntilAsync(Func<bool> done)
    {
        for (int i = 0; i < 50 && !done(); i++) await Task.Delay(100);
    }

    private static string ResultPath() => Environment.GetCommandLineArgs() is var args ? args[Array.IndexOf(args, "--table-test") + 1] : "";

    private static List<InkPoint> Ring(float x, float y) =>
        Enumerable.Range(0, 41).Select(i => new InkPoint(x + 34 * MathF.Cos(i * 0.16f), y + 20 * MathF.Sin(i * 0.16f), 0.5f)).ToList();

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
