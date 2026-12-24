namespace Squagle.Table;

/// <summary>Where a table's goal stands. Checked and ByHand are never mixed on screen: one the app saw, one is someone's word.</summary>
public sealed record GoalProgress(int Done, int Target, int Checked, int ByHand, int Added, int People)
{
    public bool Reached => Target > 0 && Done >= Target;

    /// <summary>After a missed goal, one the table would have met or nearly met.</summary>
    public int NextTime => Reached ? Target : Math.Clamp(Done > 0 ? Done + 1 : Target / 4, 1, Math.Max(1, Target));
}

/// <summary>
/// The table's shared goal: so many problems between everyone, or so many each. Everyone keeps the same small list of
/// who did how much, and what someone finished still counts after they leave.
/// </summary>
internal sealed class SessionGoal
{
    public const int MaxTarget = 200, MaxTopic = 60;
    private Dictionary<string, GoalPart> _parts = new();

    public GoalInfo? Info { get; private set; }
    public GoalInfo? Open => Info is { Target: > 0 } ? Info : null;
    public IReadOnlyDictionary<string, GoalPart> Parts => _parts;

    public void Set(int target, bool each, string topic)
    {
        target = Math.Clamp(target, 1, MaxTarget);
        topic = string.Concat(topic.Where(c => !char.IsControl(c))).Trim();
        if (topic.Length > MaxTopic) topic = topic[..MaxTopic];
        bool fresh = Open is null;
        Info = new GoalInfo(fresh ? Guid.NewGuid().ToString("N")[..8] : Info!.Id, (Info?.Ver ?? 0) + 1, target, each, topic);
        if (fresh) _parts.Clear();
    }

    public void End()
    {
        if (Open is null) return;
        Info = Info! with { Ver = Info.Ver + 1, Target = 0 };
    }

    /// <summary>Takes over a newer goal. True when it is another goal, so counting starts again.</summary>
    public bool Hear(GoalInfo? other)
    {
        if (other is null || other.Target is < 0 or > MaxTarget || other.Id is null || other.Topic is not { Length: <= MaxTopic }) return false;
        if (Info is { } mine && (other.Ver < mine.Ver || other.Ver == mine.Ver && string.CompareOrdinal(Key(other), Key(mine)) <= 0)) return false;
        bool another = Info?.Id != other.Id;
        Info = other;
        if (another) _parts.Clear();
        return another;

        static string Key(GoalInfo g) => $"{g.Id} {g.Target} {g.Each} {g.Topic}";
    }

    public void Put(string id, GoalPart part) => _parts[id] = new GoalPart(Math.Clamp(part.C, 0, 999), Math.Clamp(part.H, 0, 999));

    /// <summary>What another person's list says: their own part as it is, and the parts of people who aren't here any more.</summary>
    public void Merge(string from, IReadOnlyDictionary<string, GoalPart>? parts, Func<string, bool> here)
    {
        foreach (var (id, p) in parts?.Take(50) ?? [])
        {
            if (p is null) continue;
            if (id == from) Put(id, p);
            else if (!here(id) && _parts.Count < 50)
            {
                var old = _parts.GetValueOrDefault(id) ?? new GoalPart(0, 0);
                Put(id, new GoalPart(Math.Max(old.C, p.C), Math.Max(old.H, p.H)));
            }
        }
    }

    public GoalProgress? Progress(IEnumerable<string> here)
    {
        if (Open is not { } goal) return null;
        int target = goal.Each ? 0 : goal.Target, byApp = 0, byHand = 0, added = 0, people = 0;
        var seats = here.ToHashSet();
        foreach (var id in seats.Union(_parts.Keys))
        {
            var p = _parts.GetValueOrDefault(id) ?? new GoalPart(0, 0);
            int c = p.C, h = p.H;
            if (goal.Each) (c, h) = (Math.Min(c, goal.Target), Math.Min(h, goal.Target - Math.Min(c, goal.Target)));
            if (c + h > 0) added++;
            else if (!seats.Contains(id)) continue;
            people++;
            if (goal.Each) target += seats.Contains(id) ? goal.Target : c + h; // a leaver's unfinished share goes with them
            byApp += c;
            byHand += h;
        }
        return new GoalProgress(byApp + byHand, target, byApp, byHand, added, people);
    }
}
