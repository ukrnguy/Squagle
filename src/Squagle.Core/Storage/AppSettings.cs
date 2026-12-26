using System.Text.Json;
using System.Text.Json.Serialization;
using Squagle.Ink;
using Squagle.Pages;

namespace Squagle.Storage;

/// <summary>Everything on the settings screen (Ctrl+,), saved as %LOCALAPPDATA%\Squagle\settings.json.</summary>
public sealed record AppSettings
{
    public PageLayout NewPageLayout { get; init; } = PageLayout.Pages;
    public PaperPattern NewPagePattern { get; init; } = PaperPattern.EngineeringGrid;
    public PaperSize NewPageSize { get; init; } = PaperSize.Letter;
    public PageTemplate NewPageTemplate { get; init; } = PageTemplate.None;

    /// <summary>Where the live notebooks are; null means <see cref="NotebookPaths.Choose"/> decides.</summary>
    public string? NotebookFolder { get; init; }
    /// <summary>Set while <see cref="NotebookMove"/> is copying from this folder, so an interrupted move can finish.</summary>
    public string? MoveFrom { get; init; }
    /// <summary>The app version whose move failed; it isn't tried again until the next version.</summary>
    public string? MoveFailedIn { get; init; }

    /// <summary>Null means <see cref="Backups.DefaultFolder"/>.</summary>
    public string? BackupFolder { get; init; }
    public int KeepDailyBackups { get; init; } = 14;
    public int KeepWeeklyBackups { get; init; } = 8;

    /// <summary>Exports use light paper with dark ink, for printing and handing in.</summary>
    public bool ExportPrintColours { get; init; } = true;
    public bool ExportPaperPattern { get; init; } = true;
    /// <summary>Construction lines (v0.17) are left out of exports unless this is on (the Export PDF dialog's switch).</summary>
    public bool ExportConstruction { get; init; }

    /// <summary>
    /// v0.17 smarter pen. Firm press snaps a stroke at once: the raw pressure threshold from the press-firmly setup
    /// (0 = not set up, so off). Light strokes that snap become construction lines; a flat pen shades.
    /// </summary>
    public float FirmPress { get; init; }
    public bool LightConstruction { get; init; } = true;
    public bool TiltShading { get; init; } = true;
    public bool HoverPreview { get; init; } = true;
    /// <summary>Handwriting never gets a shape from a hold.</summary>
    public bool WritingGuard { get; init; } = true;

    /// <summary>
    /// v0.17 palm rejection. Palm size in px learned by calibration (0 = the default 70 px); touches below and right
    /// of the last pen stroke are ignored for a few seconds; touch stays off this long after the pen leaves range.
    /// </summary>
    public float PalmSize { get; init; }
    public bool PalmZone { get; init; } = true;
    public int PalmGraceMs { get; init; } = 500;

    /// <summary>v0.17 math: which formula model reads handwriting ("mfr" or "mfr-1.5"), and whether fixes are remembered.</summary>
    public string FormulaModel { get; init; } = "mfr";
    public bool RememberFormulaFixes { get; init; } = true;

    /// <summary>v0.17: handwriting is read in the background (Windows, English) and found by search.</summary>
    public bool HandwritingSearch { get; init; } = true;

    /// <summary>How long the pen must stay still before a hold acts (250-700 ms).</summary>
    public int HoldMs { get; init; } = 400;
    /// <summary>Scribble over ink to erase it; more than <see cref="ScratchOutCap"/> strokes asks first.</summary>
    public bool ScratchOut { get; init; } = true;
    public int ScratchOutCap { get; init; } = 25;
    /// <summary>A closed loop drawn around ink offers to select it.</summary>
    public bool LoopSelect { get; init; } = true;
    /// <summary>Holding a number in a calculation or formula lets it slide, and its answers follow.</summary>
    public bool DragNumbers { get; init; } = true;
    /// <summary>Tapping a 3D graph wakes it, so it can be turned.</summary>
    public bool TurnGraphs { get; init; } = true;
    /// <summary>While a number slides, the answers stay hidden until the pen lifts.</summary>
    public bool GuessFirst { get; init; }
    /// <summary>A quiet tick when a shape snaps or a final answer is worked out.</summary>
    public bool TickSound { get; init; }
    /// <summary>A hold that finds no clean shape offers likely shapes in a ring.</summary>
    public bool SuggestionRing { get; init; } = true;
    /// <summary>When the canvas crosshair shows (v0.16): never while writing; by default only for precise work.</summary>
    public Squagle.Precision.CrosshairMode Crosshair { get; init; } = Squagle.Precision.CrosshairMode.PrecisionOnly;

    /// <summary>The 8 favourite pens: the first 3 sit in the writing ribbon, all 8 on the tool wheel.</summary>
    public List<PenPreset>? Favorites { get; init; }
    /// <summary>Up to 16 saved custom colours.</summary>
    public List<uint> CustomColors { get; init; } = [];
    /// <summary>Shape menu: last used and pinned items (registry ids).</summary>
    public List<string> RecentShapes { get; init; } = [];
    public List<string> FavoriteShapes { get; init; } = [];
    /// <summary>Home: notebook files pinned first (by file name).</summary>
    public List<string> FavoriteNotebooks { get; init; } = [];

    /// <summary>
    /// The Claude connector (build 9), off by default: which notebooks are ticked (by <see cref="NotebookStore.NotebookId"/>,
    /// so a rename or a move keeps the tick), and whether the study record goes with them. The ticks stay while it is off.
    /// </summary>
    public bool ClaudeConnector { get; init; }
    public List<string> ClaudeNotebooks { get; init; } = [];
    public bool ClaudeStudyRecord { get; init; }

    /// <summary>
    /// Checkmarks (build 8): whether steps can be checked at all, whether checked problems and slips go into the study
    /// record, and whether the one-time note on what a tick means was shown.
    /// </summary>
    public bool CheckSteps { get; init; } = true;
    public bool KeepStudyRecord { get; init; } = true;
    public bool CheckNoteSeen { get; init; }

    /// <summary>The study table (build 13): its button, the name friends see, and whether the short rules were read once.</summary>
    public bool StudyTable { get; init; } = true;
    public string TableName { get; init; } = "";
    public bool TableRulesSeen { get; init; }
    /// <summary>Friends' markers show on my page (build 14).</summary>
    public bool TableMarkers { get; init; } = true;
    /// <summary>Friends at the table see how many problems I boxed, and on which shared pages (build 10).</summary>
    public bool TableShowDone { get; init; } = true;

    [JsonIgnore]
    public IReadOnlyList<PenPreset> Pens => Palette.Normalize(Favorites);

    /// <summary>The app version that last ran; a different one means an update, so the library is copied first.</summary>
    public string? LastRunVersion { get; init; }

    /// <summary>The version whose first-run tour was seen or skipped ("0.14"); the tour shows after each major update.</summary>
    public string? TourSeen { get; init; }

    /// <summary>File name of the example notebook; "" once it was deleted or was never needed, null before the first start.</summary>
    public string? ExampleNotebook { get; init; }

    public bool UiEffects { get; init; } = true;
    /// <summary>Old setting (on by default before v0.15); kept so old settings files still read.</summary>
    public bool ShowTestPanel { get; init; } = true;
    /// <summary>The test panel stays hidden at start (F12 shows it); reports save to a file on their own.</summary>
    public bool TestPanelAtStart { get; init; }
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
                HoldMs = Math.Clamp(s.HoldMs, 250, 700),
                PalmGraceMs = Math.Clamp(s.PalmGraceMs, 200, 1500),
                ScratchOutCap = Math.Clamp(s.ScratchOutCap, 1, 1000),
                Favorites = Palette.Normalize(s.Favorites),
                CustomColors = (s.CustomColors ?? []).Take(16).ToList(),
                ClaudeNotebooks = s.ClaudeNotebooks ?? [],
                RecentShapes = s.RecentShapes ?? [],
                FavoriteShapes = s.FavoriteShapes ?? [],
                FavoriteNotebooks = s.FavoriteNotebooks ?? [],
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
