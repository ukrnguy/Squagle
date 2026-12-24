using System.Numerics;
using Squagle.Ink;
using Squagle.Pages;
using Squagle.Table;
using Xunit;

namespace Squagle.Tests;

public class TableTests
{
    /// <summary>A few people on one in-memory relay, with a clock the test moves.</summary>
    private sealed class Friends
    {
        public readonly MemoryHub Hub = new();
        public readonly TableCode Code = TableCode.New();
        public readonly List<TableRoom> Rooms = new();
        public DateTime Now = new(2026, 12, 24, 10, 0, 0, DateTimeKind.Utc);

        public TableRoom Add(string name, bool starting = false, TableCode? code = null)
        {
            var r = new TableRoom(Hub.Connect(), code ?? Code, name, starting, () => Now);
            r.Draw = (what, sheet) => Task.FromResult<TablePicture?>(new TablePicture("image/png", new byte[] { 1, 2, 3 }));
            Rooms.Add(r);
            return r;
        }

        public void Run(double seconds, Random? shuffle = null)
        {
            for (double t = 0; t < seconds; t += 0.25)
            {
                Now = Now.AddSeconds(0.25);
                foreach (var r in Rooms.ToList()) r.Tick();
                Hub.Deliver(shuffle);
            }
        }

        public static Friends With(params string[] names)
        {
            var f = new Friends();
            for (int i = 0; i < names.Length; i++) { f.Add(names[i], starting: i == 0); f.Run(1); }
            return f;
        }
    }

    private static Stroke Ink(float x, float y, float w = 30, uint color = 0xFFEDEBE6)
    {
        var s = new Stroke(color, 2.4f, false);
        for (int i = 0; i <= 10; i++) s.Add(new InkPoint(x + w * i / 10, y + (i % 2) * 3, 0.5f));
        return s;
    }

    private static Stroke Box(float x, float y, float w, float h)
    {
        var s = new Stroke(0xFFEDEBE6, 2.4f, false);
        Vector2[] c = [new(x, y), new(x + w, y), new(x + w, y + h), new(x, y + h), new(x, y + 1)];
        for (int i = 0; i < 4; i++)
            for (int k = 0; k <= 10; k++) { var p = Vector2.Lerp(c[i], c[i + 1], k / 10f); s.Add(new InkPoint(p.X, p.Y, 0.5f)); }
        return s;
    }

    private static (InkDocument Doc, SharedPage Page) Sheet(params Stroke[] strokes)
    {
        var doc = new InkDocument();
        doc.Add(strokes);
        return (doc, new SharedPage(doc, PageSettings.Default, "4.12"));
    }

    // ------------------------------------------------------------ codes

    [Fact]
    public void A_link_and_the_two_typed_codes_open_the_same_table()
    {
        var code = TableCode.New();
        Assert.Equal(code, TableCode.Parse(code.Link("https://example.org/table/")));
        Assert.Equal(code, TableCode.Parse($" {code.Room.ToLowerInvariant()}  {code.SecretInGroups} "));
        Assert.Equal(code, TableCode.Parse(code.Room, code.SecretInGroups));
        Assert.Null(TableCode.Parse("hello"));
        Assert.Null(TableCode.Parse(""));
    }

    [Fact]
    public void Both_codes_are_after_the_hash_so_no_server_sees_them()
    {
        var code = TableCode.New();
        string before = code.Link("https://example.org/table/").Split('#')[0];
        Assert.DoesNotContain(code.Secret, before);
        Assert.DoesNotContain(code.Room, before);
    }

    // ------------------------------------------------------------ wire

    [Fact]
    public void A_long_message_is_split_small_enough_and_put_back_in_any_order()
    {
        var code = TableCode.New();
        var a = new TableWire(code, "aaaaaaaa");
        var b = new TableWire(code, "bbbbbbbb");
        var bytes = new byte[600_000];
        new Random(1).NextBytes(bytes);
        var frames = a.Pack(new SheetMessage("s", 0, 1, "image/jpeg", bytes)).ToList();
        Assert.True(frames.Count > 2);
        Assert.All(frames, f => Assert.True(f.Length <= TableWire.MaxFrame));
        frames.Reverse();
        var got = frames.Select(f => b.Unpack(f, DateTime.UtcNow)).Where(r => r.Message is not null).ToList();
        Assert.Equal(bytes, Assert.IsType<SheetMessage>(Assert.Single(got).Message).Data);
        Assert.Equal("aaaaaaaa", got[0].From);
    }

    [Fact]
    public void The_relay_sees_no_names_or_words()
    {
        var code = TableCode.New();
        string all = string.Concat(new TableWire(code, "aaaaaaaa").Pack(new HelloMessage("Priya")));
        Assert.DoesNotContain("Priya", all);
        Assert.DoesNotContain(code.Secret, all);
    }

    [Fact]
    public void Changed_repeated_and_broken_frames_are_dropped()
    {
        var code = TableCode.New();
        var a = new TableWire(code, "aaaaaaaa");
        var b = new TableWire(code, "bbbbbbbb");
        string f = a.Pack(new HelloMessage("Priya")).Single();
        Assert.True(b.Unpack(f.Replace("aaaaaaaa", "cccccccc"), DateTime.UtcNow).Unreadable); // someone else's name on it
        Assert.NotNull(b.Unpack(f, DateTime.UtcNow).Message);
        Assert.Null(b.Unpack(f, DateTime.UtcNow).Message); // played again
        foreach (var junk in new[] { "", "{}", "[1]", "not json", "{\"v\":1,\"f\":\"x\",\"n\":1,\"i\":9,\"c\":2,\"d\":\"\"}", "{\"v\":1,\"f\":\"xxxxxxxx\",\"n\":1,\"i\":0,\"c\":999999,\"d\":\"AA==\"}" })
            Assert.Null(b.Unpack(junk, DateTime.UtcNow).Message);
    }

    // ------------------------------------------------------------ people

    [Fact]
    public void Five_people_join_and_see_the_same_names()
    {
        var f = Friends.With("Maya", "Jonas", "Priya", "Sam", "Vlad");
        Assert.All(f.Rooms, r => Assert.Equal(TableState.Open, r.State));
        Assert.All(f.Rooms, r => Assert.Equal(["Maya", "Jonas", "Priya", "Sam", "Vlad"], r.Members.Select(m => m.Name)));
        Assert.All(f.Rooms, r => Assert.Equal(f.Rooms[0].MyId, r.StarterId));
        Assert.Equal(5, f.Rooms[0].Members.Select(m => m.Colour).Distinct().Count());
    }

    [Fact]
    public void The_sixth_is_told_the_table_is_full_and_can_join_when_someone_leaves()
    {
        var f = Friends.With("A", "B", "C", "D", "E");
        var six = f.Add("F");
        f.Run(3);
        Assert.Equal(TableState.Full, six.State);
        Assert.All(f.Rooms.Take(5), r => Assert.Equal(5, r.Members.Count));
        f.Rooms[2].Leave();
        f.Run(1);
        var again = f.Add("F");
        f.Run(2);
        Assert.Equal(TableState.Open, again.State);
        Assert.Equal(5, again.Members.Count);
    }

    [Fact]
    public void Two_people_who_join_at_once_cannot_make_six()
    {
        var f = Friends.With("A", "B", "C", "D");
        var x = f.Add("X");
        var y = f.Add("Y");
        f.Run(5);
        Assert.Single(new[] { x, y }, r => r.State == TableState.Open);
        Assert.Single(new[] { x, y }, r => r.State == TableState.Full);
        Assert.All(f.Rooms.Take(4), r => Assert.Equal(5, r.Members.Count));
    }

    [Fact]
    public void A_wrong_second_code_opens_nothing()
    {
        var f = Friends.With("Maya", "Jonas");
        var stranger = f.Add("X", code: f.Code with { Secret = TableCode.New().Secret });
        f.Run(4);
        Assert.Equal(TableState.WrongCode, stranger.State);
        Assert.Equal(2, f.Rooms[0].Members.Count);
        Assert.Empty(stranger.Members);
    }

    [Fact]
    public void A_table_that_is_over_is_not_found()
    {
        var f = Friends.With("Maya", "Jonas");
        f.Rooms[0].Leave(); f.Rooms[1].Leave();
        f.Run(1);
        var late = f.Add("Priya");
        f.Run(12);
        Assert.Equal(TableState.NotFound, late.State);
    }

    [Fact]
    public void Someone_who_vanishes_is_gone_after_a_while_and_the_table_goes_on()
    {
        var f = Friends.With("Maya", "Jonas", "Priya");
        var maya = f.Rooms[0];
        f.Rooms.Remove(maya); // closed the laptop: no goodbye
        f.Run(20);
        Assert.Equal(3, f.Rooms[0].Members.Count);
        f.Run(25);
        Assert.Equal(["Jonas", "Priya"], f.Rooms[0].Members.Select(m => m.Name));
        var sam = f.Add("Sam");
        f.Run(3);
        Assert.Equal(TableState.Open, sam.State);
    }

    [Fact]
    public void Only_the_one_who_started_can_remove_someone()
    {
        var f = Friends.With("Maya", "Jonas", "Priya");
        Assert.False(f.Rooms[1].CanRemove);
        f.Rooms[1].Remove(f.Rooms[2].MyId);
        f.Run(1);
        Assert.Equal(3, f.Rooms[0].Members.Count);
        f.Rooms[0].Remove(f.Rooms[2].MyId);
        f.Run(12);
        Assert.Equal(TableState.Removed, f.Rooms[2].State);
        Assert.Equal(["Maya", "Jonas"], f.Rooms[1].Members.Select(m => m.Name));
    }

    [Fact]
    public void A_lost_connection_pauses_and_comes_back()
    {
        var f = Friends.With("Maya", "Jonas");
        var (doc, page) = Sheet(Ink(100, 100));
        f.Rooms[0].Share(page);
        f.Run(1);
        f.Rooms[1].Watch(f.Rooms[0].MyId);
        f.Run(3);
        f.Hub.SetOnline(f.Rooms[0].Channel, false);
        f.Run(1);
        Assert.Equal(TableState.Paused, f.Rooms[0].State);
        doc.Add(Ink(100, 200));
        f.Run(60);
        f.Hub.SetOnline(f.Rooms[0].Channel, true);
        f.Run(15);
        Assert.All(f.Rooms, r => Assert.Equal(TableState.Open, r.State));
        Assert.All(f.Rooms, r => Assert.Equal(2, r.Members.Count));
        f.Rooms[1].Watch(f.Rooms[0].MyId);
        f.Run(5);
        Assert.Equal(2, f.Rooms[1].Watching!.Strokes.Count);
    }

    [Fact]
    public void The_starter_can_still_remove_someone_after_a_lost_line_but_not_after_leaving()
    {
        var f = Friends.With("Maya", "Jonas", "Priya");
        f.Hub.SetOnline(f.Rooms[0].Channel, false);
        f.Run(50);
        f.Hub.SetOnline(f.Rooms[0].Channel, true);
        f.Run(12);
        Assert.True(f.Rooms[0].CanRemove);
        f.Rooms[0].Leave();
        f.Run(2);
        Assert.All(f.Rooms.Skip(1), r => Assert.Null(r.StarterId));
    }

    // ------------------------------------------------------------ sharing and watching

    [Fact]
    public void A_watcher_sees_the_page_then_every_change()
    {
        var f = Friends.With("Maya", "Jonas");
        var first = Ink(100, 100);
        var (doc, page) = Sheet(first);
        f.Rooms[0].Share(page);
        f.Run(1);
        Assert.Equal("4.12", f.Rooms[1].Members[0].PageTitle);
        f.Rooms[1].Watch(f.Rooms[0].MyId);
        f.Run(3);
        var seen = f.Rooms[1].Watching!;
        Assert.Equal(first.Points.Count, Assert.Single(seen.Strokes).Points.Count);
        Assert.Equal(first.Points[3].X, seen.Strokes[0].Points[3].X, 0.06);
        Assert.Equal(["Jonas"], f.Rooms[0].Watchers.Select(m => m.Name));

        var second = Ink(100, 200);
        doc.Add(second);
        doc.Commit(new AddOp([second]));
        f.Run(2.5);
        Assert.Equal(2, seen.Strokes.Count);
        doc.Undo();
        f.Run(2.5);
        Assert.Single(seen.Strokes);
        doc.Translate([first], 50, 0);
        f.Run(2.5);
        Assert.Equal(first.Points[0].X, Assert.Single(seen.Strokes).Points[0].X, 0.06);
    }

    [Fact]
    public void Nothing_from_the_page_is_sent_while_nobody_watches()
    {
        var f = Friends.With("Maya");
        var (doc, page) = Sheet(Ink(100, 100));
        f.Rooms[0].Share(page);
        f.Run(2);
        int before = f.Hub.Sent;
        for (int i = 0; i < 20; i++) { doc.Add(Ink(100, 200 + i)); f.Run(0.25); }
        Assert.InRange(f.Hub.Sent - before, 0, 1); // only "still here"
    }

    [Fact]
    public void Lost_and_shuffled_messages_heal()
    {
        var f = Friends.With("Maya", "Jonas");
        var (doc, page) = Sheet(Ink(100, 100));
        f.Rooms[0].Share(page);
        f.Run(1);
        f.Rooms[1].Watch(f.Rooms[0].MyId);
        f.Run(2);
        var rnd = new Random(7);
        f.Hub.Drop = _ => rnd.Next(3) == 0;
        for (int i = 0; i < 40; i++)
        {
            doc.Add(Ink(100, 120 + i * 5));
            if (i % 5 == 4) doc.Remove(doc.Strokes[rnd.Next(doc.Strokes.Count)]);
            f.Run(1, rnd);
        }
        f.Hub.Drop = null;
        f.Run(20, rnd);
        Assert.Equal(doc.Strokes.Select(s => MathF.Round(s.Points[0].Y)).Order(), f.Rooms[1].Watching!.Strokes.Select(s => MathF.Round(s.Points[0].Y)).Order());
    }

    [Fact]
    public void Pictures_come_for_the_sheets_a_watcher_asks_for()
    {
        var f = Friends.With("Maya", "Jonas");
        var (doc, page) = Sheet(Ink(100, 100), Ink(100, 1500));
        f.Rooms[0].Share(page);
        f.Run(1);
        f.Rooms[1].Watch(f.Rooms[0].MyId);
        f.Run(2);
        var seen = f.Rooms[1].Watching!;
        Assert.True(seen.Sheets.Count >= 2);
        seen.Look(seen.Sheets[1].Area);
        f.Run(3);
        Assert.NotNull(seen.Sheets[1].Picture);
        Assert.Null(seen.Sheets[0].Picture);
        // A new formula changes the picture of its own sheet only.
        int was = seen.Sheets[1].PictureVersion;
        doc.Add(Stroke.CreateBlock(new MathContent("x", 22, 40, 30), new Vector2(200, 1500), 0xFFFFFFFF));
        f.Run(4);
        Assert.True(seen.Sheets[1].PictureVersion > was);
        Assert.Null(seen.Sheets[0].Picture);
    }

    [Fact]
    public void Stopping_ends_it_for_watchers_at_once()
    {
        var f = Friends.With("Maya", "Jonas");
        var (_, page) = Sheet(Ink(100, 100));
        f.Rooms[0].Share(page);
        f.Run(1);
        f.Rooms[1].Watch(f.Rooms[0].MyId);
        f.Run(2);
        f.Rooms[0].StopSharing();
        f.Run(1);
        Assert.Null(f.Rooms[1].Watching);
        Assert.Null(f.Rooms[1].Members[0].PageTitle);
        Assert.Empty(f.Rooms[0].Watchers);
    }

    [Fact]
    public void A_shared_page_never_holds_on_to_the_document_after_it_stops()
    {
        var f = Friends.With("Maya", "Jonas");
        var (doc, page) = Sheet(Ink(100, 100));
        f.Rooms[0].Share(page);
        f.Run(1);
        f.Rooms[1].Watch(f.Rooms[0].MyId);
        f.Run(2);
        f.Rooms[0].StopSharing();
        doc.Restore([Ink(5, 5), Ink(5, 15)], [], [], 1); // the next page
        f.Run(4);
        Assert.Null(f.Rooms[1].Watching);
    }

    // ------------------------------------------------------------ covered answers

    [Fact]
    public void A_boxed_answer_is_covered_until_its_owner_shows_it()
    {
        var f = Friends.With("Maya", "Jonas");
        var answer = Ink(120, 220);
        var box = Box(100, 200, 120, 50);
        var (_, page) = Sheet(Ink(100, 100), answer, box);
        f.Rooms[0].Share(page);
        f.Run(1);
        f.Rooms[1].Watch(f.Rooms[0].MyId);
        f.Run(3);
        var seen = f.Rooms[1].Watching!;
        Assert.Equal(2, seen.Strokes.Count); // the work and the box, not the answer
        Assert.Single(seen.Covers);
        page.Show(box.Id);
        f.Run(2.5);
        Assert.Equal(3, seen.Strokes.Count);
        Assert.Empty(seen.Covers);
    }

    [Fact]
    public void Writing_in_a_box_while_someone_watches_is_never_sent()
    {
        var box = Box(100, 200, 120, 50);
        var (doc, page) = Sheet(box, Ink(110, 215));
        page.Snapshot();
        var secret = Ink(130, 230);
        doc.Add(secret);
        var change = page.TakeChanges();
        Assert.True(change is null || change.Add.Count == 0);
        // Boxing an answer that was already seen takes it back.
        var late = Ink(120, 420);
        doc.Add(late);
        Assert.Single(page.TakeChanges()!.Add);
        doc.Add(Box(100, 400, 120, 50));
        var after = page.TakeChanges()!;
        Assert.Single(after.Gone);
        Assert.Equal(2, after.Covers!.Count);
    }

    [Fact]
    public void Only_boxes_the_size_of_an_answer_with_something_inside_are_covered()
    {
        Assert.Empty(AnswerBoxes.Find([Box(100, 200, 120, 50)])); // empty
        Assert.Empty(AnswerBoxes.Find([Box(50, 50, 700, 700), Ink(100, 100)])); // a frame round the page
        var circle = new Stroke(0xFFFFFFFF, 2, false);
        for (int i = 0; i <= 40; i++) circle.Add(new InkPoint(200 + 50 * MathF.Cos(i * MathF.Tau / 40), 200 + 50 * MathF.Sin(i * MathF.Tau / 40), 0.5f));
        Assert.Empty(AnswerBoxes.Find([circle, Ink(190, 200, 10)]));
        Assert.Single(AnswerBoxes.Find([Box(100, 200, 120, 50), Ink(110, 215)]));
        var formula = Stroke.CreateBlock(new MathContent(@"\boxed{M = 12}", 22, 100, 30), new Vector2(10, 10), 0xFFFFFFFF);
        Assert.Single(AnswerBoxes.Find([formula]));
    }

    [Fact]
    public void The_infinite_canvas_is_sent_in_cells_that_have_something_on_them()
    {
        var doc = new InkDocument();
        doc.Add(Ink(100, 100));
        doc.Add(Ink(9000, 100));
        var page = new SharedPage(doc, PageSettings.Default with { Layout = PageLayout.Infinite }, "x");
        Assert.Equal(2, page.Snapshot().Sheets.Count);
        doc.Add(Ink(-5000, 100));
        Assert.Equal(3, page.TakeChanges()!.Sheets!.Count);
    }

    [Fact]
    public void Muting_is_only_on_your_side()
    {
        var f = Friends.With("Maya", "Jonas", "Priya");
        f.Rooms[0].Mute(f.Rooms[1].MyId, true);
        f.Run(1);
        Assert.True(f.Rooms[0].IsMuted(f.Rooms[1].MyId));
        Assert.False(f.Rooms[2].IsMuted(f.Rooms[1].MyId));
        Assert.Equal(3, f.Rooms[1].Members.Count);
    }
}
