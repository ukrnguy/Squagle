using System.Text.Json;

namespace Squagle.Recognition;

/// <summary>
/// Where the formula model lives and how it gets there: about 118 MB downloaded once from Hugging Face
/// (breezedeus/pix2text-mfr, MIT licence, pinned to one revision) into %LOCALAPPDATA%\Squagle\Models.
/// Nothing is sent anywhere: recognition runs on the device.
/// </summary>
public static class FormulaModel
{
    public const string Repo = "breezedeus/pix2text-mfr";
    public const string Revision = "bea257edb2653f2ae413b084f2ac0e8299d08df0";
    public const long ApproxBytes = 118_000_000;

    public static readonly string[] Files =
    [
        "tokenizer.json", "generation_config.json", "config.json", "preprocessor_config.json",
        "encoder_model.onnx", "decoder_model.onnx",
    ];

    public static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Squagle", "Models", "pix2text-mfr-" + Revision[..7]);

    private const string DoneMarker = "complete";

    public static bool IsInstalled(string dir) => File.Exists(Path.Combine(dir, DoneMarker));

    public static string Url(string file) => $"https://huggingface.co/{Repo}/resolve/{Revision}/{file}";

    /// <summary>Downloads every file (skipping ones already there), reporting progress from 0 to 1.</summary>
    public static async Task DownloadAsync(string dir, HttpClient http, IProgress<double>? progress, CancellationToken cancel)
    {
        Directory.CreateDirectory(dir);
        long done = 0;
        foreach (var file in Files)
        {
            var target = Path.Combine(dir, file);
            if (File.Exists(target)) { done += new FileInfo(target).Length; continue; }
            var part = target + ".part";
            using (var response = await http.GetAsync(Url(file), HttpCompletionOption.ResponseHeadersRead, cancel))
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
                    progress?.Report(Math.Min(0.99, (double)done / ApproxBytes));
                }
            }
            File.Move(part, target, true);
        }
        await File.WriteAllTextAsync(Path.Combine(dir, DoneMarker), Revision, cancel);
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
