using System.Text.Json;

namespace Squagle.Study;

/// <summary>
/// Daily writing streak: a day counts once you write or add something. Missing one day is forgiven once a
/// week (a "rest day"), so a single busy day doesn't wipe out a long run. Stored as JSON beside the notes.
/// </summary>
public sealed class Streak
{
    public DateOnly? LastDay { get; set; }
    public int Current { get; set; }
    public int Best { get; set; }
    public int TotalDays { get; set; }
    /// <summary>The last date a rest day was used; one is allowed every 7 days.</summary>
    public DateOnly? LastRestDay { get; set; }

    /// <summary>Milestones that get a short notice when reached.</summary>
    public static readonly int[] Milestones = [3, 7, 14, 30, 50, 100, 200, 365];

    /// <summary>True when today already counts.</summary>
    public bool CountsToday(DateOnly today) => LastDay == today;

    /// <summary>The streak as it stands today: 0 if it has lapsed (more than one rest day missed).</summary>
    public int Shown(DateOnly today)
    {
        if (LastDay is not { } last) return 0;
        int gap = today.DayNumber - last.DayNumber;
        if (gap <= 1) return Current;
        if (gap == 2 && RestAvailable(today.AddDays(-1))) return Current;
        return 0;
    }

    private bool RestAvailable(DateOnly day) =>
        LastRestDay is not { } r || day.DayNumber - r.DayNumber >= 7;

    /// <summary>
    /// Records activity on <paramref name="today"/>. Returns the milestone reached, if this made the streak
    /// land on one, otherwise null. Calling it again on the same day does nothing.
    /// </summary>
    public int? MarkActive(DateOnly today)
    {
        if (LastDay == today) return null;
        if (LastDay is { } last && last > today) return null; // clock went backwards; ignore
        int gap = LastDay is { } l ? today.DayNumber - l.DayNumber : int.MaxValue;
        if (gap == 1) Current++;
        else if (gap == 2 && RestAvailable(today.AddDays(-1)))
        {
            LastRestDay = today.AddDays(-1);
            Current++;
        }
        else Current = 1;
        LastDay = today;
        TotalDays++;
        if (Current > Best) Best = Current;
        return Array.IndexOf(Milestones, Current) >= 0 ? Current : null;
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static Streak Load(string path)
    {
        try
        {
            if (File.Exists(path)) return JsonSerializer.Deserialize<Streak>(File.ReadAllText(path)) ?? new Streak();
        }
        catch (Exception)
        {
            // A damaged file starts a fresh streak rather than breaking start-up.
        }
        return new Streak();
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
        File.Move(tmp, path, overwrite: true);
    }
}
