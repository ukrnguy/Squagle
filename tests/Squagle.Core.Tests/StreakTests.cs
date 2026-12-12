using Squagle.Study;
using Xunit;

namespace Squagle.Core.Tests;

public class StreakTests
{
    private static readonly DateOnly D0 = new(2026, 12, 1);

    [Fact]
    public void Consecutive_days_grow_the_streak_and_repeat_marks_do_nothing()
    {
        var s = new Streak();
        Assert.Null(s.MarkActive(D0));
        Assert.Null(s.MarkActive(D0));
        s.MarkActive(D0.AddDays(1));
        Assert.Equal(3, s.MarkActive(D0.AddDays(2))); // milestone
        Assert.Equal(3, s.Current);
        Assert.Equal(3, s.TotalDays);
        Assert.True(s.CountsToday(D0.AddDays(2)));
        Assert.False(s.CountsToday(D0.AddDays(3)));
        Assert.Equal(3, s.Shown(D0.AddDays(3)));
    }

    [Fact]
    public void One_missed_day_is_forgiven_once_a_week()
    {
        var s = new Streak();
        for (int i = 0; i < 5; i++) s.MarkActive(D0.AddDays(i));
        // Skip day 5, write on day 6: rest day used.
        Assert.Equal(5, s.Shown(D0.AddDays(6)));
        s.MarkActive(D0.AddDays(6));
        Assert.Equal(6, s.Current);
        Assert.Equal(D0.AddDays(5), s.LastRestDay);
        // Skip again two days later: no rest day left yet, so it restarts.
        s.MarkActive(D0.AddDays(7));
        Assert.Equal(0, s.Shown(D0.AddDays(9)));
        s.MarkActive(D0.AddDays(9));
        Assert.Equal(1, s.Current);
        Assert.Equal(7, s.Best);
    }

    [Fact]
    public void Two_missed_days_reset()
    {
        var s = new Streak();
        s.MarkActive(D0);
        s.MarkActive(D0.AddDays(1));
        Assert.Equal(0, s.Shown(D0.AddDays(4)));
        s.MarkActive(D0.AddDays(4));
        Assert.Equal(1, s.Current);
        Assert.Equal(2, s.Best);
    }

    [Fact]
    public void Survives_save_and_load_and_damaged_files()
    {
        var dir = Path.Combine(Path.GetTempPath(), "squagle-streak-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "streak.json");
        var s = new Streak();
        s.MarkActive(D0);
        s.MarkActive(D0.AddDays(1));
        s.Save(path);
        var back = Streak.Load(path);
        Assert.Equal(2, back.Current);
        Assert.Equal(D0.AddDays(1), back.LastDay);
        File.WriteAllText(path, "{ not json");
        Assert.Equal(0, Streak.Load(path).Current);
        Directory.Delete(dir, true);
    }
}
