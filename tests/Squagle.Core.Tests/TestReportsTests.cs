using Squagle.Diagnostics;
using Xunit;

namespace Squagle.Tests;

public class TestReportsTests
{
    [Fact]
    public void Writes_session_and_latest_and_keeps_30()
    {
        string dir = Path.Combine(Path.GetTempPath(), "sq-reports-" + Guid.NewGuid().ToString("N"));
        try
        {
            var start = new DateTime(2026, 12, 13, 9, 0, 0);
            for (int i = 0; i < 35; i++)
                Assert.True(new TestReports(dir, start.AddMinutes(i), "0.15.1").Write("old " + i));
            var now = new TestReports(dir, start.AddHours(2), "0.15.2");
            Assert.True(now.Write("first"));
            Assert.True(now.Write("second"));
            Assert.Equal("second", File.ReadAllText(now.SessionFile));
            Assert.Equal("second", File.ReadAllText(now.LatestFile));
            var sessions = now.Sessions();
            Assert.Equal(TestReports.Keep, sessions.Count);
            Assert.Equal(now.SessionFile, sessions[^1]);
            Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
