using System.Text;
using System.Text.RegularExpressions;

namespace Squagle.Diagnostics;

/// <summary>
/// The text of Settings, Send report. crash.log can hold folder names, notebook names and even words from a page
/// (error messages quote them), so nothing is copied from it as is: only the time, the kind of error and the names of
/// Squagle's own code steps are picked out. Whatever isn't recognised is left out.
/// </summary>
public static partial class ProblemReport
{
    /// <summary>Where "Open email" writes to. Blank hides the button.</summary>
    public const string SupportAddress = "zaxvlad10@gmail.com";

    public const int MaxCrashes = 5, MaxLines = 80;

    public static string Build(string appVersion, string windowsVersion, string architecture, string crashLog)
    {
        var crashes = Crashes(crashLog);
        var sb = new StringBuilder();
        sb.Append("Squagle problem report\n");
        sb.Append($"Squagle {appVersion}\n");
        sb.Append($"Windows {windowsVersion}, {architecture}\n\n");
        if (crashes.Count == 0) return sb.Append("No errors recorded.\n").ToString();
        var last = crashes.TakeLast(MaxCrashes).ToList();
        sb.Append($"Last errors ({last.Count} of {crashes.Count}):\n");
        // The newest matter most, so the oldest are dropped first.
        int lines = 0;
        var kept = new List<List<string>>();
        foreach (var crash in Enumerable.Reverse(last))
        {
            var part = crash.Take(MaxLines - lines).ToList();
            if (part.Count == 0) break;
            lines += part.Count;
            kept.Insert(0, part);
        }
        foreach (var crash in kept) sb.Append('\n').Append(string.Join('\n', crash)).Append('\n');
        return sb.ToString();
    }

    private static List<List<string>> Crashes(string log)
    {
        var all = new List<List<string>>();
        foreach (var line in log.Replace("\r\n", "\n").Split('\n'))
        {
            if (Header().Match(line) is { Success: true } h)
            {
                string rest = h.Groups[2].Value;
                var type = ErrorType().Match(rest);
                string where = Step(type.Success ? rest[..type.Index] : rest);
                all.Add([$"{h.Groups[1].Value} {where}{(type.Success ? ": " + type.Value : "")}"]);
                continue;
            }
            if (all.Count > 0 && Safe(line) is { } safe) all[^1].Add(safe);
        }
        return all;
    }

    /// <summary>The part of a crash.log line that is about Squagle's code, or null to leave the line out.</summary>
    private static string? Safe(string line)
    {
        if (Frame().Match(line) is { Success: true } f)
            return "  at " + f.Groups[1].Value + (f.Groups[2].Success ? $" ({f.Groups[2].Value}:{f.Groups[3].Value})" : "");
        if (line.StartsWith(" ---> ", StringComparison.Ordinal) && ErrorType().Match(line) is { Success: true } inner) return "  caused by " + inner.Value;
        if (Trail().Match(line) is { Success: true } t)
        {
            string what = t.Groups[2].Value;
            foreach (var prefix in new[] { "step: ", "crash logged: " })
                if (what.StartsWith(prefix, StringComparison.Ordinal)) what = what[prefix.Length..];
            if (!what.StartsWith("first-chance ", StringComparison.Ordinal)) return $"  {t.Groups[1].Value} {Step(what)}";
            return ErrorType().Match(what) is { Success: true } e ? $"  {t.Groups[1].Value} error {e.Value}" : null;
        }
        return null;
    }

    /// <summary>
    /// A step's name ("open notebook", "switch page") without the path or page some steps add after it: it stops at the
    /// first character that isn't part of a plain phrase, and drops the drive letter in front of a colon.
    /// </summary>
    private static string Step(string text)
    {
        string plain = Phrase().Match(text).Value;
        if (plain.Length < text.Length && text[plain.Length] == ':') plain = DriveLetter().Replace(plain, "");
        return KnownSteps.FirstOrDefault(s => plain.StartsWith(s, StringComparison.Ordinal)) ?? "a step";
    }

    /// <summary>Every step name the app writes to crash.log or the start-up trail, longest first where one starts another.</summary>
    private static readonly string[] KnownSteps = new[]
    {
        "UI thread", "background task", "background", "startup", "installer hooks", "installer check", "open notebook",
        "close notebook", "move notebook", "notebook move", "drop notebook", "drop in library", "autosave", "switch page",
        "pdf picker", "pdf import", "handwriting search", "previous run ended without closing", "open folder",
        "export pdf", "export preview", "export png", "export archive", "import archive", "backup before update", "backup",
        "drawing a frame", "example notebook", "delete example", "runtime", "XAML ready", "activated", "window XAML",
        "ink surface", "layout", "first frame", "window", "notebook", "settings",
    }.OrderByDescending(s => s.Length).ToArray();

    [GeneratedRegex(@"^\[(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)\] (.*)$")]
    private static partial Regex Header();

    /// <summary>A .NET error type with its namespace: "System.IO.IOException".</summary>
    [GeneratedRegex(@"\b(?:System|Microsoft|Squagle|Velopack|UglyToad|CSharpMath|WinRT|Windows)(?:\.\w+)*\.\w*(?:Exception|Error)\b|\b(?:\w+)Exception(?=:)")]
    private static partial Regex ErrorType();

    /// <summary>A stack line in known code, with the source file's own name but not its folder.</summary>
    [GeneratedRegex(@"^\s+at ((?:System|Microsoft|Squagle|Velopack|UglyToad|CSharpMath|Clipper2Lib|WinRT|Windows|ABI|SQLitePCL)\.[\w.`<>|\[\],+]+\([\w.`<>|\[\],+&* ]*\))(?: in .*?([\w.]+\.cs):line (\d+))?")]
    private static partial Regex Frame();

    [GeneratedRegex(@"^(\+\d+ ms)  (.+)$")]
    private static partial Regex Trail();

    [GeneratedRegex(@"^[\w ,()-]*")]
    private static partial Regex Phrase();

    [GeneratedRegex(@" ?\b[A-Za-z]$")]
    private static partial Regex DriveLetter();
}
