using System.Text.Json;
using System.Text.Json.Serialization;
using Squagle.Pages;

namespace Squagle.Storage;

/// <summary>Everything on the settings screen (Ctrl+,), saved as %LOCALAPPDATA%\Squagle\settings.json.</summary>
public sealed record AppSettings
{
    public PageLayout NewPageLayout { get; init; } = PageLayout.Pages;
    public PaperPattern NewPagePattern { get; init; } = PaperPattern.EngineeringGrid;
    public PaperSize NewPageSize { get; init; } = PaperSize.Letter;
    public PageTemplate NewPageTemplate { get; init; } = PageTemplate.None;

    /// <summary>Null means <see cref="Backups.DefaultFolder"/>.</summary>
    public string? BackupFolder { get; init; }
    public int KeepDailyBackups { get; init; } = 14;
    public int KeepWeeklyBackups { get; init; } = 8;

    /// <summary>Exports use light paper with dark ink, for printing and handing in.</summary>
    public bool ExportPrintColours { get; init; } = true;
    public bool ExportPaperPattern { get; init; } = true;

    public bool UiEffects { get; init; } = true;
    public bool ShowTestPanel { get; init; } = true;
    public bool CheckForUpdates { get; init; } = true;

    /// <summary>A GitHub token for updates from a private repository, encrypted for this Windows user (DPAPI) by the app.</summary>
    public string? UpdateToken { get; init; }

    [JsonIgnore]
    public PageSettings NewPage => new(NewPageLayout, NewPagePattern, NewPageSize, NewPageTemplate);

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string DefaultPath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Squagle", "settings.json");

    /// <summary>Missing or damaged files give the defaults; unknown keys are ignored, so older builds can read newer files.</summary>
    public static AppSettings Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return new AppSettings();
            var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Options) ?? new AppSettings();
            return s with
            {
                KeepDailyBackups = Math.Clamp(s.KeepDailyBackups, 1, 365),
                KeepWeeklyBackups = Math.Clamp(s.KeepWeeklyBackups, 0, 520),
            };
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new AppSettings();
        }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Options));
        File.Move(tmp, path, overwrite: true);
    }
}
