using System.Text.Json;

namespace Squagle.Recognition;

/// <summary>
/// Where the formula model lives and how it gets there: about 118 MB downloaded once from Hugging Face
/// (breezedeus/pix2text-mfr, MIT licence, pinned to one revision) into %LOCALAPPDATA%\Squagle\Models.
/// Nothing is sent anywhere: recognition runs on the device.
/// </summary>
public static class FormulaModel
{
    /// <summary>One downloadable formula model: Hugging Face repo pinned to a revision.</summary>
    public sealed record Spec(string Name, string Repo, string Revision, long ApproxBytes, string Title)
    {
        public string Directory => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Squagle", "Models",
            FolderName);

        private string FolderName => Repo.Split('/')[1] + "-" + Revision[..7];

        /// <summary>The copy that ships inside the Store package, if there is one: Models\... beside the app.</summary>
        public string BundledDirectory(string appFolder) => Path.Combine(appFolder, "Models", FolderName);

        public string Url(string file) => $"https://huggingface.co/{Repo}/resolve/{Revision}/{file}";
    }

    /// <summary>The model Squagle has used since v0.9.</summary>
    public static readonly Spec Mfr = new("mfr", "breezedeus/pix2text-mfr", "bea257edb2653f2ae413b084f2ac0e8299d08df0", 118_000_000, "Pix2Text MFR");

    /// <summary>
    /// The newer one (v0.17 part D): same layout, about 120 MB. It replaces the old one only if it reads this hand's
    /// recorded formulas clearly better; the loser's files are deleted.
    /// </summary>
    public static readonly Spec Mfr15 = new("mfr-1.5", "breezedeus/pix2text-mfr-1.5", "1cef9f0bdcd6a4c63df7de1311fb0894593340cc", 120_000_000, "Pix2Text MFR 1.5");

    public static Spec ByName(string? name) => name == Mfr15.Name ? Mfr15 : Mfr;

    /// <summary>
    /// The model to read with and its folder: the chosen one if it is on this PC (in the package or downloaded),
    /// else any model that came in the package, else the chosen one's download folder.
    /// </summary>
    public static (Spec Model, string Directory) Locate(string? name, string appFolder)
    {
        var chosen = ByName(name);
        if (IsInstalled(chosen.BundledDirectory(appFolder))) return (chosen, chosen.BundledDirectory(appFolder));
        if (IsInstalled(chosen.Directory)) return (chosen, chosen.Directory);
        foreach (var spec in new[] { Mfr15, Mfr })
            if (IsInstalled(spec.BundledDirectory(appFolder))) return (spec, spec.BundledDirectory(appFolder));
        return (chosen, chosen.Directory);
    }

    /// <summary>"Clearly better": right on at least two more samples and a tenth more of them, and never fewer.</summary>
    public static bool ClearlyBetter(int newHits, int oldHits, int total) =>
        total > 0 && newHits - oldHits >= Math.Max(2, (int)Math.Ceiling(total * 0.1));

    public const string Repo = "breezedeus/pix2text-mfr";
    public const string Revision = "bea257edb2653f2ae413b084f2ac0e8299d08df0";
    public const long ApproxBytes = 118_000_000;

    public static readonly string[] Files =
    [
        "tokenizer.json", "generation_config.json", "config.json", "preprocessor_config.json",
        "encoder_model.onnx", "decoder_model.onnx",
    ];

    public static string DefaultDirectory => Mfr.Directory;

    private const string DoneMarker = "complete";

    public static bool IsInstalled(string dir) => File.Exists(Path.Combine(dir, DoneMarker));

    public static string Url(string file) => $"https://huggingface.co/{Repo}/resolve/{Revision}/{file}";

    /// <summary>Downloads every file (skipping ones already there), reporting progress from 0 to 1.</summary>
    public static Task DownloadAsync(string dir, HttpClient http, IProgress<double>? progress, CancellationToken cancel) =>
        DownloadAsync(Mfr, dir, http, progress, cancel);

    public static async Task DownloadAsync(Spec spec, string dir, HttpClient http, IProgress<double>? progress, CancellationToken cancel)
    {
        Directory.CreateDirectory(dir);
        long done = 0;
        foreach (var file in Files)
        {
            var target = Path.Combine(dir, file);
            if (File.Exists(target)) { done += new FileInfo(target).Length; continue; }
            var part = target + ".part";
            using (var response = await http.GetAsync(spec.Url(file), HttpCompletionOption.ResponseHeadersRead, cancel))
            {
                response.EnsureSuccessStatusCode();
                await using var src = await response.Content.ReadAsStreamAsync(cancel);
                await using var dst = File.Create(part);
                var buffer = new byte[1 << 16];
                int n;
                while ((n = await src.ReadAsync(buffer, cancel)) > 0)
                {
                    await dst.WriteAsync(buffer.AsMemory(0, n), cancel);
                    done += n;
                    progress?.Report(Math.Min(0.99, (double)done / spec.ApproxBytes));
                }
            }
            File.Move(part, target, true);
        }
        await File.WriteAllTextAsync(Path.Combine(dir, DoneMarker), spec.Revision, cancel);
        progress?.Report(1);
    }

    /// <summary>The token the decoder starts from and the one that ends the formula.</summary>
    public static (int Start, int End) ReadStartEnd(string dir)
    {
        int start = 2, end = 2;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "generation_config.json")));
            if (doc.RootElement.TryGetProperty("decoder_start_token_id", out var s)) start = s.GetInt32();
            if (doc.RootElement.TryGetProperty("eos_token_id", out var e) && e.ValueKind == JsonValueKind.Number) end = e.GetInt32();
        }
        catch (IOException) { }
        catch (JsonException) { }
        return (start, end);
    }
}
