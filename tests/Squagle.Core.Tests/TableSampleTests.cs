using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Squagle.Table;
using Xunit;

namespace Squagle.Tests;

/// <summary>
/// Message samples shared with the web page (web/table/test/samples.test.mjs): both sides read the same files, so the app
/// and the page can't drift apart. After a wanted change run this test and then the page's once with WRITE_SAMPLES=1.
/// </summary>
public class TableSampleTests
{
    private static string Sample(string name, [CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here)!, "..", "table-samples", name);
    private static readonly bool Write = Environment.GetEnvironmentVariable("WRITE_SAMPLES") == "1";
    private static readonly TableCode Code = new("ABC234", "ABCDEFGHJKMN");
    private static readonly InkStroke Line = new("0123456789abcdef0123456789abcdef", 7, 0xFFEDEBE6, 2.4f, false, [1205, 3300, 128, 14, -9, 6, 13, 0, -20]);

    /// <summary>Every kind, with every part filled in, and the short forms.</summary>
    private static readonly Message[] All =
    [
        new HelloMessage("Zoë & Søren \"Z\"", 2),
        new TableMessage(4, "aaaaaaaa", [new Seat("aaaaaaaa", "Maya", 0), new Seat("bbbbbbbb", "Jonas", 3)], "cccccccc"),
        new HereMessage("Maya", "share1", "4.12 Cantilever → beam", 12, "bbbbbbbb", new GoalInfo("goal0001", 3, 12, true, "4.12, 4.31"),
            new Dictionary<string, GoalPart> { ["aaaaaaaa"] = new(3, 1), ["bbbbbbbb"] = new(0, 2) }, true),
        new HereMessage("Jonas"),
        new ByeMessage(),
        new RemoveMessage("cccccccc"),
        new WantMessage("aaaaaaaa", "share1"),
        new PageMessage("share1", "4.12", 12, [new SheetInfo(0, 0, 816, 1056, 2), new SheetInfo(0, 1080.5f, 816, 1056, 1)], [Line], [new Cover("box1", 120, 330.25f, 200, 32)]),
        new InkMessage("share1", 13, [Line with { Q = 8, H = true, C = 0x80FFC83D }], ["fedcba9876543210fedcba9876543210"], [new SheetInfo(0, 0, 816, 1056, 3)], []),
        new InkMessage("share1", 14, [], []),
        new AskMessage("aaaaaaaa", "share1", [0, 1]),
        new SheetMessage("share1", 1, 3, "image/png", [137, 80, 78, 71, 0, 255]),
        new ThumbMessage("share1", "image/jpeg", [255, 216, 255]),
        new MarkMessage("aaaaaaaa", "share1", Line),
    ];

    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true };
    private static JsonNode Json(Message m) => JsonNode.Parse(JsonSerializer.Serialize(m, TableWire.Json))!;
    private static JsonNode Read(string name) => JsonNode.Parse(File.ReadAllText(Sample(name)))!;

    [Fact]
    public void The_samples_are_what_the_app_writes_and_reads()
    {
        if (Write) File.WriteAllText(Sample("messages.json"), new JsonArray(All.Select(Json).ToArray()).ToJsonString(Pretty) + "\n");
        var saved = Read("messages.json").AsArray();
        Assert.Equal(All.Length, saved.Count);
        for (int i = 0; i < All.Length; i++)
        {
            string kind = All[i].GetType().Name;
            Assert.True(JsonNode.DeepEquals(saved[i], Json(All[i])), kind + " is written another way now");
            Assert.True(JsonNode.DeepEquals(saved[i], Json(saved[i].Deserialize<Message>(TableWire.Json)!)), kind + " is read another way now");
        }
    }

    [Theory]
    [InlineData("frames-app.json")]
    [InlineData("frames-web.json")]
    public void Frames_from_the_app_and_from_the_page_open_here(string file)
    {
        if (Write && file == "frames-app.json")
        {
            var app = new TableWire(Code, "app00000");
            var made = new JsonObject
            {
                ["code"] = new JsonObject { ["room"] = Code.Room, ["secret"] = Code.Secret },
                ["frames"] = new JsonArray(All.SelectMany(app.Pack).Select(f => JsonNode.Parse(f)).ToArray()),
            };
            File.WriteAllText(Sample(file), made.ToJsonString(Pretty) + "\n");
        }
        var wire = new TableWire(Code, "me000000");
        var got = Read(file)["frames"]!.AsArray().Select(f => wire.Unpack(f!.ToJsonString(), DateTime.UnixEpoch).Message).OfType<Message>().ToList();
        Assert.Equal(All.Length, got.Count);
        for (int i = 0; i < All.Length; i++) Assert.True(JsonNode.DeepEquals(Json(All[i]), Json(got[i])), All[i].GetType().Name);
    }
}
