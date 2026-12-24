using System.Text.Json.Serialization;

namespace Squagle.Table;

/// <summary>
/// What people at a study table send each other. This file is the source of truth for the format; web/table reads the
/// same messages. Every message is packed, encrypted and split by <see cref="TableWire"/>, so the relay sees none of it.
/// Names are short because they are sent often. "Owner" is whoever's page it is; "share" changes with every page shared.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "t", UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FailSerialization)]
[JsonDerivedType(typeof(HelloMessage), "hello")]
[JsonDerivedType(typeof(TableMessage), "table")]
[JsonDerivedType(typeof(HereMessage), "here")]
[JsonDerivedType(typeof(ByeMessage), "bye")]
[JsonDerivedType(typeof(RemoveMessage), "remove")]
[JsonDerivedType(typeof(WantMessage), "want")]
[JsonDerivedType(typeof(PageMessage), "page")]
[JsonDerivedType(typeof(InkMessage), "ink")]
[JsonDerivedType(typeof(AskMessage), "ask")]
[JsonDerivedType(typeof(SheetMessage), "sheet")]
[JsonDerivedType(typeof(ThumbMessage), "thumb")]
[JsonDerivedType(typeof(MarkMessage), "mark")]
public abstract record Message;

/// <summary>Someone wants to sit down. Try counts up while nobody answers, so the next person in line answers.</summary>
public sealed record HelloMessage(string Name, int Try = 0) : Message;

/// <summary>Who is at the table, in the order they came. Full names a person who found no free seat.</summary>
public sealed record TableMessage(int Version, string? Starter, IReadOnlyList<Seat> Seats, string? Full = null) : Message;

public sealed record Seat(string Id, string Name, int Colour);

/// <summary>
/// "Still here", every ten seconds and whenever something in it changes. Parts is how much each person did for the goal,
/// by person: the sender's own is certain, the rest is there for people who already left. Show lets others see the
/// sender's own count.
/// </summary>
public sealed record HereMessage(string Name, string? Share = null, string? Title = null, int Rev = 0, string? Watch = null,
    GoalInfo? Goal = null, IReadOnlyDictionary<string, GoalPart>? Parts = null, bool Show = false) : Message;

/// <summary>What the table is working towards. The highest version wins; a target of 0 means there is no goal now.</summary>
public sealed record GoalInfo(string Id, int Ver, int Target, bool Each, string Topic);

/// <summary>What one person did: C checked by the app (and mistakes fixed), H marked by hand.</summary>
public sealed record GoalPart(int C, int H);

public sealed record ByeMessage : Message;

public sealed record RemoveMessage(string Who) : Message;

/// <summary>A watcher asks the owner for the whole page.</summary>
public sealed record WantMessage(string Owner, string Share) : Message;

/// <summary>The whole page: its sheets (pictures are asked for one by one), pen strokes, and covered answers.</summary>
public sealed record PageMessage(string Share, string Title, int Rev, IReadOnlyList<SheetInfo> Sheets, IReadOnlyList<InkStroke> Strokes, IReadOnlyList<Cover> Covers) : Message;

/// <summary>What changed from Rev - 1 to Rev. An added stroke replaces one with the same id. Null lists didn't change.</summary>
public sealed record InkMessage(string Share, int Rev, IReadOnlyList<InkStroke> Add, IReadOnlyList<string> Gone, IReadOnlyList<SheetInfo>? Sheets = null, IReadOnlyList<Cover>? Covers = null) : Message;

public sealed record AskMessage(string Owner, string Share, IReadOnlyList<int> Sheets) : Message;

/// <summary>A picture of one sheet: paper, text, formulas, pictures and shapes. Pen strokes come separately.</summary>
public sealed record SheetMessage(string Share, int Index, int Version, string Type, byte[] Data) : Message;

public sealed record ThumbMessage(string Share, string Type, byte[] Data) : Message;

/// <summary>One line of a watcher's marker on someone's page. Everyone looking sees it, it fades, and it is never part of the page.</summary>
public sealed record MarkMessage(string Owner, string Share, InkStroke S) : Message;

/// <summary>Where a sheet lies on the page, in page units (96 to the inch), and the version of its picture.</summary>
public sealed record SheetInfo(float X, float Y, float W, float H, int V);

/// <summary>A boxed answer its owner hasn't shown yet.</summary>
public sealed record Cover(string Id, float X, float Y, float W, float H);

/// <summary>
/// One pen stroke. C is 0xAARRGGBB; Q is its place in the stack; P holds x, y and pressure for each point, x and y in
/// tenths of a page unit and pressure 0 to 255, each as the difference from the point before.
/// </summary>
public sealed record InkStroke(string Id, long Q, uint C, float W, bool H, int[] P);

public sealed record TablePicture(string Type, byte[] Data);
