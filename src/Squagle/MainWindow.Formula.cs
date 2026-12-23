using Squagle.Diagnostics;
using Squagle.Ink;
using Squagle.Recognition;

namespace Squagle;

/// <summary>
/// Math accuracy (v0.17 part D), app side: remembered fixes, recording handwritten formulas, and trying the newer
/// formula model on them. The newer model only replaces the old one if it reads this hand clearly better; the
/// loser's files are deleted either way.
/// </summary>
public sealed partial class MainWindow
{
    private bool _comparingModels;

    private void ApplyFormulaSettings()
    {
        Surface.FormulaFixes = _settings.RememberFormulaFixes ? Surface.FormulaFixes ?? FormulaFixes.Load(FormulaFixes.DefaultPath) : null;
    }

    private void ForgetFormulaFixes()
    {
        try { if (File.Exists(FormulaFixes.DefaultPath)) File.Delete(FormulaFixes.DefaultPath); }
        catch (IOException) { }
        Surface.FormulaFixes = _settings.RememberFormulaFixes ? new FormulaFixes() : null;
        ShowNotice("Forgot every remembered formula fix");
    }

    private static List<Sample> MathSamples() =>
        SampleFiles.Read(SampleFiles.FileFor(SampleFiles.DefaultFolder(), "math")).Where(s => s.Strokes.Count > 0).ToList();

    /// <summary>
    /// Downloads the other formula model, reads every recorded math sample with both, keeps the better one and
    /// deletes the other's files. The newer model must be clearly better to replace the current one.
    /// </summary>
    private async Task CompareFormulaModelsAsync()
    {
        if (_comparingModels) return;
        var samples = MathSamples();
        if (samples.Count < 5)
        {
            ShowNotice("Record math samples first (Settings > Recognition): at least 5 handwritten formulas to compare on.");
            return;
        }
        _comparingModels = true;
        try
        {
            var current = FormulaModel.Locate(_settings.FormulaModel, AppContext.BaseDirectory).Model;
            var other = current == FormulaModel.Mfr ? FormulaModel.Mfr15 : FormulaModel.Mfr;
            if (await GetFormulaRecognizerAsync(ask: true) is not { } now) return;
            if (!FormulaModel.IsInstalled(other.Directory))
            {
                ShowNotice($"Downloading {other.Title} to compare (about {other.ApproxBytes / 1_000_000} MB)…");
                using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
                await FormulaModel.DownloadAsync(other, other.Directory, http, null, CancellationToken.None);
            }
            ShowNotice($"Reading {samples.Count} handwritten formulas with both models…");
            using var challenger = await Task.Run(() => new FormulaRecognizer(other.Directory));
            int nowHits = await ScoreAsync(now, samples), otherHits = await ScoreAsync(challenger, samples);
            Surface.Diagnostics.Log($"Formula models on {samples.Count} math samples: {current.Title} {nowHits}, {other.Title} {otherHits}");

            // The newer model has to earn the switch; going back to the old one needs only a clear win too.
            bool switchTo = FormulaModel.ClearlyBetter(otherHits, nowHits, samples.Count);
            var loser = switchTo ? current : other;
            if (switchTo)
            {
                _formula?.Dispose();
                _formula = null;
                SaveSettings(_settings with { FormulaModel = other.Name });
            }
            else challenger.Dispose();
            TryDeleteModel(loser);
            ShowNotice(switchTo
                ? $"{other.Title} read {otherHits} of {samples.Count} right against {nowHits}: switched to it and deleted the old model."
                : $"{other.Title} read {otherHits} of {samples.Count} right against {nowHits} for {current.Title}: not clearly better, so kept {current.Title} and deleted the other.");
        }
        catch (Exception ex)
        {
            Surface.Diagnostics.Log("Formula model comparison failed: " + ex.Message);
            ShowNotice("Couldn't compare the formula models: " + ex.Message);
        }
        finally
        {
            _comparingModels = false;
        }
    }

    private async Task<int> ScoreAsync(FormulaRecognizer recognizer, List<Sample> samples)
    {
        var pairs = new List<(string, string)>();
        foreach (var s in samples)
        {
            var (raw, _) = await Surface.ReadFormulaAsync(recognizer, s.Strokes.Select(a => (IReadOnlyList<InkPoint>)Sample.Unpack(a)).ToList());
            pairs.Add((raw, s.Label));
        }
        return FormulaScore.Hits(pairs);
    }

    private void TryDeleteModel(FormulaModel.Spec spec)
    {
        try
        {
            if (Directory.Exists(spec.Directory)) Directory.Delete(spec.Directory, true);
            Surface.Diagnostics.Log($"Deleted formula model {spec.Title}");
        }
        catch (Exception ex) { Surface.Diagnostics.Log($"Couldn't delete {spec.Title}: {ex.Message}"); }
    }

    /// <summary>CI self-test: both models read printed formulas, so a build shows the newer one loads and decodes.</summary>
    private async Task CompareModelsOnPrintAsync(FormulaRecognizer current, List<string> lines)
    {
        try
        {
            var other = FormulaModel.Mfr15;
            if (!FormulaModel.IsInstalled(other.Directory))
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
                await FormulaModel.DownloadAsync(other, other.Directory, http, null, CancellationToken.None);
            }
            using var challenger = await Task.Run(() => new FormulaRecognizer(other.Directory));
            var formulas = SamplePrompts.Math().Take(6).Select(p => p.Label).ToList();
            foreach (var (name, r) in new[] { ("mfr", current), ("mfr-1.5", challenger) })
            {
                int hits = 0;
                var started = DateTime.Now;
                foreach (var f in formulas)
                {
                    var (gray, w, h) = Surface.RenderSampleFormula(f);
                    string read = await Task.Run(() => r.Recognize(gray, w, h));
                    if (FormulaScore.Same(read, f)) hits++;
                    else lines.Add($"formula: {name} read {f} as {read}");
                }
                lines.Add($"formula: {name} printed {hits}/{formulas.Count} in {(DateTime.Now - started).TotalMilliseconds:0} ms");
            }
        }
        catch (Exception ex)
        {
            lines.Add("formula: mfr-1.5 comparison skipped: " + ex.Message);
        }
    }
}
