using System.Collections.Concurrent;
using Squagle.Ink;

namespace Squagle.Table;

/// <summary>Joining: looking for the table. Open: sitting at it. Paused: the line is down; it comes back by itself. The rest are final.</summary>
public enum TableState { Joining, Open, Paused, Full, NotFound, WrongCode, Removed, Left }

/// <summary>One line of someone's marker. It is full for most of its time, then fades.</summary>
public sealed record TableMark(string From, int Colour, Stroke Line, DateTime Born)
{
    public static readonly TimeSpan Life = TimeSpan.FromSeconds(30), Fade = TimeSpan.FromSeconds(8);

    /// <summary>1 when new, 0 when gone.</summary>
    public double Strength(DateTime now) => Math.Clamp((Life - (now - Born)) / Fade, 0, 1);
}

public sealed class Member(string id, string name, int colour)
{
    public string Id { get; } = id;
    public string Name { get; internal set; } = name;
    /// <summary>0 to 4: which of the table's five colours is theirs.</summary>
    public int Colour { get; internal set; } = colour;
    /// <summary>The page they share, or null.</summary>
    public string? PageTitle { get; internal set; }
    public TablePicture? Thumb { get; internal set; }

    internal bool Show { get; set; }
    internal string? Share { get; set; }
    internal int Rev { get; set; }
    internal string? Watch { get; set; }
    internal DateTime Seen { get; set; }
}

/// <summary>
/// One person's seat at a study table of up to five. There is no server that knows the table: everyone keeps the list
/// of who is there, and whoever has been there longest answers people who want to join. When the last one leaves, the
/// table is gone. Call <see cref="Tick"/> about four times a second; everything happens on that thread.
/// </summary>
public sealed class TableRoom : IDisposable
{
    public const int MaxPeople = 5, MaxName = 24;
    private const int MaxMarks = 80;

    /// <summary>One colour a person, 0xAARRGGBB: quiet, and none of them the app's own orange or yellow.</summary>
    public static readonly uint[] Colours = [0xFF6FA8D6, 0xFF5DBB77, 0xFFB08BD9, 0xFFD98BA8, 0xFF8FB8B0];

    private static readonly TimeSpan
        HereEvery = TimeSpan.FromSeconds(10), GoneAfter = TimeSpan.FromSeconds(35), AskAgain = TimeSpan.FromSeconds(4),
        InkEvery = TimeSpan.FromSeconds(1), SnapshotEvery = TimeSpan.FromSeconds(1.5), ThumbEvery = TimeSpan.FromSeconds(20);

    private readonly TableWire _wire;
    private readonly Func<DateTime> _now;
    private readonly string _name;
    private readonly bool _starting;
    private readonly ConcurrentQueue<string> _inbox = new();
    private readonly Queue<string> _fast = new(), _slow = new();
    private readonly List<Member> _members = new();
    private readonly HashSet<string> _removed = new(), _muted = new();
    private int _version;
    private bool _wasOnline, _heard, _unreadable, _sendHere;
    private int _tries;
    private DateTime _lastHello, _lastHere, _lastReply;

    private DateTime _lastInk, _lastSnapshot, _lastThumb;
    private bool _wantSnapshot, _drawing;
    private int _thumbEdits = -1;
    private string? _saidTitle;
    private readonly HashSet<int> _askedSheets = new();

    private string? _watch;
    private WatchedPage? _page;
    private DateTime _lastWant, _behindSince;

    public TableRoom(ITableChannel channel, TableCode code, string name, bool starting, Func<DateTime>? now = null)
    {
        (Channel, Code, _starting, _now) = (channel, code, starting, now ?? (() => DateTime.UtcNow));
        _name = CleanName(name);
        _wire = new TableWire(code, MyId);
        Channel.Received += _inbox.Enqueue;
        Channel.Open(code.Room);
    }

    public ITableChannel Channel { get; }
    public TableCode Code { get; }
    public string MyId { get; } = Guid.NewGuid().ToString("N")[..8];
    public TableState State { get; private set; } = TableState.Joining;
    public bool AtTable => State is TableState.Open or TableState.Paused;

    /// <summary>Everyone at the table, me included, in the order they came.</summary>
    public IReadOnlyList<Member> Members => _members;
    public string? StarterId { get; private set; }
    public bool CanRemove => AtTable && StarterId == MyId;

    /// <summary>The page I share, or null.</summary>
    public SharedPage? Mine { get; private set; }
    public IReadOnlyList<Member> Watchers => Mine is null ? [] : _members.Where(m => m.Id != MyId && m.Watch == MyId).ToList();

    /// <summary>Whose page I look at, and the page once they share one.</summary>
    public string? WatchingId => _watch;
    public WatchedPage? Watching => _page;

    /// <summary>Draws one sheet of my page as a picture; sheet -1 is the small one for the others' tiles. Covered answers must be covered in it.</summary>
    public Func<SharedPage, int, Task<TablePicture?>>? Draw { get; set; }

    /// <summary>True while the pen is on the page: work on my page waits until it lifts.</summary>
    public Func<bool>? Busy { get; set; }

    /// <summary>People, pages or the state changed. Not raised for every stroke: compare <see cref="WatchedPage.Stamp"/> for that.</summary>
    public event Action? Changed;

    public static string CleanName(string name)
    {
        string s = string.Concat(name.Where(c => !char.IsControl(c))).Trim();
        if (s.Length > MaxName) s = s[..MaxName].TrimEnd();
        return s.Length == 0 ? "Friend" : s;
    }

    // ------------------------------------------------------------ what I do

    public void Share(SharedPage page)
    {
        Mine?.Dispose();
        Mine = page;
        if (_page is null) _marks.Clear();
        _askedSheets.Clear();
        (_wantSnapshot, _thumbEdits, _lastThumb, _sendHere) = (false, -1, default, true);
        Changed?.Invoke();
    }

    public void StopSharing()
    {
        if (Mine is null) return;
        Mine.Dispose();
        Mine = null;
        if (_page is null) _marks.Clear();
        _slow.Clear(); // parts of the page still waiting to go
        _fast.Clear();
        _sendHere = true;
        Changed?.Invoke();
    }

    /// <summary>Looks at someone's page, live, or at nobody's.</summary>
    public void Watch(string? id)
    {
        _watch = id == MyId ? null : id;
        _page = null;
        _marks.Clear();
        _sendHere = true;
        FollowWatched();
        Changed?.Invoke();
    }

    /// <summary>Only on my screen; nobody is told.</summary>
    public void Mute(string id, bool on)
    {
        if (on) _muted.Add(id); else _muted.Remove(id);
        if (on && _watch == id) Watch(null);
        Changed?.Invoke();
    }

    public bool IsMuted(string id) => _muted.Contains(id);

    public void Remove(string id)
    {
        if (!CanRemove || id == MyId) return;
        Say(new RemoveMessage(id));
        Drop(id, removed: true);
        SendTable();
    }

    public void Leave() => End(TableState.Left);

    private void End(TableState state)
    {
        if (State is not (TableState.Joining or TableState.Open or TableState.Paused)) return;
        bool was = AtTable;
        Mine?.Dispose();
        (Mine, _page, _watch, State) = (null, null, null, state);
        _fast.Clear();
        _slow.Clear();
        if (was && state == TableState.Left)
            foreach (var f in _wire.Pack(new ByeMessage())) Channel.Send(f);
        Channel.Received -= _inbox.Enqueue;
        Channel.Close();
        _members.Clear();
        Changed?.Invoke();
    }

    public void Dispose()
    {
        Leave();
        Channel.Dispose();
    }

    // ------------------------------------------------------------ markers

    private readonly List<TableMark> _marks = new();
    private readonly HashSet<string> _markersMuted = new();
    private bool _markersOff;

    /// <summary>Marks on the page I look at, or on mine. They fade by themselves and are never saved.</summary>
    public IReadOnlyList<TableMark> Marks => _marks;

    /// <summary>Draws one line with my marker on the page I look at.</summary>
    public void Mark(IReadOnlyList<InkPoint> points)
    {
        if (_page is not { Arrived: true } page || points.Count == 0 || State != TableState.Open || _members.Find(m => m.Id == MyId) is not { } me) return;
        var line = new Stroke(Colours[me.Colour], 3, false);
        line.AddRange(points);
        AddMark(new TableMark(MyId, me.Colour, line, _now()));
        Say(new MarkMessage(page.Owner, page.Share, new InkStroke(line.Id.ToString("N"), 0, line.Color, line.Width, false, InkPoints.Pack(line.Points))));
    }

    /// <summary>Someone's marks on my page as ink in their colour, ready to add in one undoable step. They stop being marks.</summary>
    public List<Stroke> KeepMarks(string from)
    {
        var kept = _marks.Where(m => m.From == from).Select(m => m.Line).ToList();
        _marks.RemoveAll(m => m.From == from);
        return kept.Select(l => { var s = new Stroke(l.Color, 2.4f, false); s.AddRange(l.Points); return s; }).ToList();
    }

    /// <summary>Lets marks go before their time.</summary>
    public void DropMarks(string from) => _marks.RemoveAll(m => m.From == from);

    public void MuteMarker(string id, bool on)
    {
        if (on) { _markersMuted.Add(id); DropMarks(id); } else _markersMuted.Remove(id);
        Changed?.Invoke();
    }

    public bool IsMarkerMuted(string id) => _markersMuted.Contains(id) || _muted.Contains(id);

    /// <summary>No markers from anyone, on my screen.</summary>
    public bool MarkersOff
    {
        get => _markersOff;
        set { _markersOff = value; if (value) _marks.RemoveAll(m => m.From != MyId); Changed?.Invoke(); }
    }

    private void AddMark(TableMark mark)
    {
        _marks.Add(mark);
        if (_marks.Count(m => m.From == mark.From) > MaxMarks) _marks.Remove(_marks.First(m => m.From == mark.From));
    }

    private void Hear(Member who, MarkMessage m, DateTime now)
    {
        bool here = m.Owner == MyId ? Mine is not null && Mine.Id == m.Share && _page is null : _page is not null && _page.Owner == m.Owner && _page.Share == m.Share;
        if (!here || _markersOff || IsMarkerMuted(who.Id) || m.S?.P is not { Length: >= 3 and < 30_000 }) return;
        var line = new Stroke(Colours[who.Colour], 3, false);
        line.AddRange(InkPoints.Unpack(m.S.P));
        AddMark(new TableMark(who.Id, who.Colour, line, now));
    }

    // ------------------------------------------------------------ the shared goal

    private readonly SessionGoal _goal = new();
    private GoalPart _myPart = new(0, 0);
    private string? _openGoal, _metGoal;
    private bool _showMine;

    public GoalInfo? Goal => _goal.Open;
    public GoalProgress? Progress => _goal.Progress(_members.Select(m => m.Id));
    /// <summary>When this goal started for me: what I finished earlier doesn't count.</summary>
    public DateTime GoalSince { get; private set; }
    public GoalPart MyPart => _myPart;
    /// <summary>Raised once for a goal, for everyone who was there while it was still open.</summary>
    public event Action? GoalReached;

    public bool ShowMyCount
    {
        get => _showMine;
        set { _showMine = value; _sendHere = true; Changed?.Invoke(); }
    }

    /// <summary>Anyone can set or change the goal. Changing it keeps what is done.</summary>
    public void SetGoal(int target, bool each, string topic)
    {
        if (!AtTable) return;
        bool fresh = Goal is null;
        _goal.Set(target, each, topic);
        if (fresh) StartCounting();
        GoalChanged();
    }

    public void EndGoal()
    {
        _goal.End();
        GoalChanged();
    }

    /// <summary>Problems I marked done myself: one more, or one back.</summary>
    public void AddByHand(int n) => Count(_myPart with { H = Math.Max(0, _myPart.H + n) });

    /// <summary>What the app checked for me since <see cref="GoalSince"/>, fixed mistakes included.</summary>
    public void SetChecked(int n) => Count(_myPart with { C = Math.Max(0, n) });

    /// <summary>What someone did, or null when they keep it to themselves.</summary>
    public int? CountOf(string id)
    {
        var who = _members.Find(m => m.Id == id);
        return Goal is not null && (id == MyId || who is { Show: true }) ? _goal.Parts.GetValueOrDefault(id) is { } p ? p.C + p.H : 0 : null;
    }

    private void Count(GoalPart part)
    {
        if (Goal is null || part == _myPart) return;
        _myPart = part;
        GoalChanged();
    }

    private static string Met(GoalInfo goal) => $"{goal.Id} {goal.Target}"; // a bigger goal can be reached again

    private void StartCounting()
    {
        _myPart = new GoalPart(0, 0);
        GoalSince = _now();
    }

    private void GoalChanged(bool tell = true)
    {
        if (Goal is not null) _goal.Put(MyId, _myPart);
        _sendHere |= tell;
        if (Goal is { } goal && Progress is { } p)
        {
            if (!p.Reached) _openGoal = goal.Id;
            else if (_openGoal == goal.Id && _metGoal != Met(goal)) { _metGoal = Met(goal); GoalReached?.Invoke(); }
        }
        Changed?.Invoke();
    }

    private void HearGoal(string from, HereMessage m)
    {
        if (m.Goal is null) return;
        var (before, was) = (Progress, Goal);
        if (_goal.Hear(m.Goal))
        {
            StartCounting();
            _goal.Merge(from, m.Parts, id => id == MyId); // new to me: take the whole list as it is told
            if (Progress is { Reached: true }) _metGoal = Met(m.Goal); // met before I came
        }
        if (m.Goal.Id == _goal.Info?.Id) _goal.Merge(from, m.Parts, id => _members.Any(x => x.Id == id));
        if (Progress != before || Goal != was) GoalChanged(tell: false);
    }

    // ------------------------------------------------------------ the beat

    public void Tick()
    {
        if (State is not (TableState.Joining or TableState.Open or TableState.Paused)) return;
        var now = _now();
        if (Channel.Online != _wasOnline) LineChanged(now);
        while (_inbox.TryDequeue(out var frame))
        {
            var got = _wire.Unpack(frame, now);
            if (got.Unreadable) Unreadable(now);
            else if (got.Message is not null && !_removed.Contains(got.From)) Hear(got.From, got.Message, now);
            if (State is not (TableState.Joining or TableState.Open or TableState.Paused)) return;
        }
        if (!Channel.Online) return;
        if (State == TableState.Joining) { KeepAsking(now); Flush(); return; }

        foreach (var m in _members.Where(m => m.Id != MyId && now - m.Seen > GoneAfter).ToList())
        {
            bool answering = First;
            Drop(m.Id);
            if (First || answering) SendTable();
        }
        _marks.RemoveAll(m => now - m.Born >= TableMark.Life);
        SendPage(now);
        AskForPage(now);
        if (_sendHere || Mine?.Title != _saidTitle || now - _lastHere >= HereEvery)
        {
            (_sendHere, _lastHere, _saidTitle) = (false, now, Mine?.Title);
            Say(new HereMessage(_name, Mine?.Id, Mine?.Title, Mine?.Rev ?? 0, _watch, _goal.Info, Goal is null ? null : _goal.Parts, _showMine));
        }
        Flush();
    }

    /// <summary>At most a few frames a beat: the free relay passes about 100 messages a second for all tables together.</summary>
    private void Flush()
    {
        int n = 0;
        while (n < 4 && _fast.TryDequeue(out var f)) { Channel.Send(f); n++; }
        while (n < 2 && _slow.TryDequeue(out var f)) { Channel.Send(f); n++; }
    }

    private void Say(Message m) { foreach (var f in _wire.Pack(m)) _fast.Enqueue(f); }
    private void SayLater(Message m) { foreach (var f in _wire.Pack(m)) _slow.Enqueue(f); }

    private void LineChanged(DateTime now)
    {
        _wasOnline = Channel.Online;
        if (!_wasOnline)
        {
            if (State == TableState.Open) State = TableState.Paused;
            _fast.Clear();
            _slow.Clear();
        }
        else if (State == TableState.Joining && _starting)
        {
            _members.Add(new Member(MyId, _name, 0) { Seen = now });
            (State, StarterId, _version) = (TableState.Open, MyId, 1);
        }
        else if (State == TableState.Paused)
        {
            State = TableState.Open;
            foreach (var m in _members) m.Seen = now; // nobody could be heard meanwhile
            (_sendHere, _wantSnapshot, _lastWant) = (true, Watchers.Count > 0, default);
            if (_watch is not null && _page is not null) Want(now);
        }
        Changed?.Invoke();
    }

    private bool First => _members.Count > 0 && _members[0].Id == MyId;

    private void KeepAsking(DateTime now)
    {
        if (now - _lastHello < TimeSpan.FromSeconds(1.5)) return;
        if (_tries > 0 && _unreadable && !_heard) { End(TableState.WrongCode); return; }
        if (_tries >= 6) { End(TableState.NotFound); return; }
        _lastHello = now;
        Say(new HelloMessage(_name, _tries++));
    }

    /// <summary>Someone in this room has another second code. The person asking to join needs a sign that a table is here.</summary>
    private void Unreadable(DateTime now)
    {
        _unreadable = true;
        if (State != TableState.Open || !First || now - _lastReply < TimeSpan.FromSeconds(1)) return;
        _lastReply = now;
        _sendHere = true;
    }

    // ------------------------------------------------------------ people

    private void Hear(string from, Message message, DateTime now)
    {
        _heard = true;
        var who = _members.Find(m => m.Id == from);
        if (who is not null) who.Seen = now;
        switch (message)
        {
            case HelloMessage m: Seat(from, m.Name, m.Try, now); break;
            case TableMessage m: Hear(from, m, now); break;
            case HereMessage m when who is null: if (State == TableState.Open && First) Seat(from, m.Name, 0, now); break;
            case HereMessage m: Hear(who!, m); break;
            case ByeMessage when who is not null:
                bool first = First;
                Drop(from);
                if (StarterId == from) StarterId = null; // someone who only lost the line is still the starter when they return
                if (first || First) SendTable();
                break;
            case RemoveMessage m when from == StarterId:
                if (m.Who == MyId) End(TableState.Removed); else Drop(m.Who, removed: true);
                break;
            case WantMessage m when who is not null && Mine is not null && m.Owner == MyId && m.Share == Mine.Id:
                who.Watch = MyId;
                _wantSnapshot = true;
                Changed?.Invoke();
                break;
            case AskMessage m when who is not null && Mine is not null && m.Owner == MyId && m.Share == Mine.Id:
                foreach (int i in m.Sheets.Take(8)) if (i >= 0 && i < Mine.Sheets.Count) _askedSheets.Add(i);
                break;
            case PageMessage m when OnMyScreen(from, m.Share): _page!.Apply(m); Changed?.Invoke(); break;
            case InkMessage m when OnMyScreen(from, m.Share): _page!.Apply(m); break;
            case SheetMessage m when OnMyScreen(from, m.Share): _page!.Apply(m); break;
            case MarkMessage m when who is not null: Hear(who, m, now); break;
            case ThumbMessage m when who is not null && who.Share == m.Share:
                who.Thumb = new TablePicture(m.Type, m.Data);
                Changed?.Invoke();
                break;
        }
    }

    private bool OnMyScreen(string from, string share) => _page is not null && _page.Owner == from && _page.Share == share;

    private void Hear(Member who, HereMessage m)
    {
        bool same = who.Share == m.Share && who.PageTitle == m.Title && who.Watch == m.Watch && who.Show == m.Show;
        if (who.Share != m.Share) who.Thumb = null;
        (who.Share, who.PageTitle, who.Rev, who.Watch, who.Show) = (m.Share, m.Share is null ? null : m.Title ?? "", m.Rev, m.Watch, m.Show);
        HearGoal(who.Id, m);
        if (who.Id == _watch) FollowWatched();
        if (!same) Changed?.Invoke();
    }

    /// <summary>Gives someone a seat if one is free. Only one person answers: the first in line, or the next when they stay silent.</summary>
    private void Seat(string id, string name, int tries, DateTime now)
    {
        if (State != TableState.Open || _members.FindIndex(m => m.Id == MyId) > tries) return;
        if (_members.All(m => m.Id != id))
        {
            if (_members.Count >= MaxPeople) { SendTable(full: id); return; }
            int colour = Enumerable.Range(0, MaxPeople).First(c => _members.All(m => m.Colour != c));
            _members.Add(new Member(id, CleanName(name), colour) { Seen = now });
            _version++;
            _thumbEdits = -1; // they have no small picture of my page yet
            Changed?.Invoke();
        }
        SendTable();
        _sendHere = true;
    }

    private void SendTable(string? full = null)
    {
        if (State != TableState.Open) return;
        Say(new TableMessage(_version, StarterId, _members.Select(m => new Seat(m.Id, m.Name, m.Colour)).ToList(), full));
    }

    private void Hear(string from, TableMessage m, DateTime now)
    {
        if (m.Full == MyId) { if (State == TableState.Joining || _members.Count > MaxPeople || m.Seats.All(s => s.Id != MyId)) End(TableState.Full); return; }
        if (m.Seats.Count > MaxPeople || m.Seats.Select(s => s.Id).Distinct().Count() != m.Seats.Count) return;
        bool mine = m.Seats.Any(s => s.Id == MyId);
        if (State == TableState.Joining) { if (!mine) return; }
        else if (m.Version < _version || m.Version == _version && _members.FindIndex(x => x.Id == from) > _members.FindIndex(x => x.Id == MyId)) return;
        if (!mine) { _sendHere = true; return; } // they lost sight of me; my "here" gets the seat back

        var old = _members.ToDictionary(x => x.Id);
        bool changed = State == TableState.Joining || !_members.Select(x => x.Id).SequenceEqual(m.Seats.Select(s => s.Id));
        _members.Clear();
        foreach (var s in m.Seats)
        {
            if (_removed.Contains(s.Id)) continue;
            if (!old.TryGetValue(s.Id, out var member)) { member = new Member(s.Id, CleanName(s.Name), 0) { Seen = now }; _thumbEdits = -1; }
            member.Colour = Math.Clamp(s.Colour, 0, MaxPeople - 1);
            _members.Add(member);
        }
        (_version, StarterId) = (m.Version, m.Starter);
        if (State == TableState.Joining) (State, _sendHere) = (TableState.Open, true);
        if (_watch is not null && _members.All(x => x.Id != _watch)) (_watch, _page) = (null, null);
        if (changed) { _sendHere = true; Changed?.Invoke(); }
    }

    private void Drop(string id, bool removed = false)
    {
        if (removed) _removed.Add(id);
        if (_members.RemoveAll(m => m.Id == id) == 0) return;
        _version++;
        if (_watch == id) (_watch, _page) = (null, null);
        Changed?.Invoke();
    }

    // ------------------------------------------------------------ my page, going out

    private void SendPage(DateTime now)
    {
        if (Mine is not { } mine || Busy?.Invoke() == true) return;
        bool watched = Watchers.Count > 0;
        if (watched && mine.Started && (_wantSnapshot || now - _lastInk >= InkEvery))
        {
            _lastInk = now;
            if (mine.TakeChanges() is { } change) Say(change);
        }
        if (watched && _wantSnapshot && now - _lastSnapshot >= SnapshotEvery)
        {
            (_wantSnapshot, _lastSnapshot, _lastInk) = (false, now, now);
            SayLater(mine.Snapshot());
        }
        if (_drawing || Draw is null || _slow.Count > 2) return;
        if (watched && _askedSheets.Count > 0)
        {
            int i = _askedSheets.Min();
            _askedSheets.Remove(i);
            _ = DrawAsync(mine, i);
        }
        else if (_members.Count > 1 && mine.Edits != _thumbEdits && (_thumbEdits < 0 || now - _lastThumb >= ThumbEvery))
        {
            (_thumbEdits, _lastThumb) = (mine.Edits, now);
            _ = DrawAsync(mine, -1);
        }
    }

    private async Task DrawAsync(SharedPage page, int sheet)
    {
        _drawing = true;
        try
        {
            page.Refresh();
            if (sheet >= page.Sheets.Count) return;
            int version = sheet < 0 ? 0 : page.Sheets[sheet].V;
            var picture = await Draw!(page, sheet);
            if (picture is null || Mine != page || State != TableState.Open) return;
            // A box closed while the picture was being made: the answer may be in it. The next ask draws it covered.
            page.Refresh();
            if (sheet >= 0 && (sheet >= page.Sheets.Count || page.Sheets[sheet].V != version)) { _askedSheets.Add(sheet); return; }
            SayLater(sheet < 0 ? new ThumbMessage(page.Id, picture.Type, picture.Data) : new SheetMessage(page.Id, sheet, version, picture.Type, picture.Data));
        }
        finally { _drawing = false; }
    }

    // ------------------------------------------------------------ their page, coming in

    /// <summary>Keeps watching the same person when they share another page.</summary>
    private void FollowWatched()
    {
        var who = _members.Find(m => m.Id == _watch);
        if (who?.Share is not { } share) { if (_page is not null) { _page = null; _marks.Clear(); Changed?.Invoke(); } return; }
        if (_page?.Share == share) return;
        _marks.Clear();
        _page = new WatchedPage(who.Id, share);
        Want(_now());
        Changed?.Invoke();
    }

    private void Want(DateTime now)
    {
        (_lastWant, _behindSince) = (now, default);
        Say(new WantMessage(_page!.Owner, _page.Share));
    }

    private void AskForPage(DateTime now)
    {
        if (_page is not { } page || _members.Find(m => m.Id == page.Owner) is not { } owner) return;
        if (!page.Arrived) { if (now - _lastWant >= AskAgain) Want(now); return; }
        // A gap can be a message that is only late, so it gets a moment before the whole page is asked for again.
        bool behind = page.Missing || page.Rev < owner.Rev;
        if (!behind) _behindSince = default;
        else if (_behindSince == default) _behindSince = now;
        else if (now - _behindSince > TimeSpan.FromSeconds(2) && now - _lastWant >= AskAgain) Want(now);
        if (page.TakeWanted(now) is { Count: > 0 } sheets) Say(new AskMessage(page.Owner, page.Share, sheets));
    }
}
