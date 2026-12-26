using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Squagle.Recognition;

namespace Squagle;

/// <summary>The selection bar's Convert menu: handwriting to text, and handwriting to LaTeX.</summary>
public sealed partial class MainWindow
{
    private FormulaRecognizer? _formula;
    private bool _formulaBusy;

    private async Task ConvertSelectionToTextAsync()
    {
        ShowNotice("Reading your handwriting…");
        ShowNotice(await Surface.ConvertSelectionToTextAsync());
    }

    private async Task ConvertSelectionToPlotAsync()
    {
        if (_formulaBusy) return;
        _formulaBusy = true;
        try
        {
            if (await GetFormulaRecognizerAsync(ask: true) is not { } recognizer) return;
            ShowNotice("Reading the equation…");
            ShowNotice(await Surface.ConvertSelectionToPlotAsync(recognizer));
        }
        finally
        {
            _formulaBusy = false;
        }
    }

    private async Task ConvertSelectionToFormulaAsync()
    {
        if (_formulaBusy) return;
        _formulaBusy = true;
        try
        {
            var recognizer = await GetFormulaRecognizerAsync(ask: true);
            if (recognizer is null) return;
            ShowNotice("Reading the formula…");
            ShowNotice(await Surface.ConvertSelectionToFormulaAsync(recognizer));
        }
        finally
        {
            _formulaBusy = false;
        }
    }

    /// <summary>Loads the formula model, downloading it first (once, after asking) if it isn't there.</summary>
    private async Task<FormulaRecognizer?> GetFormulaRecognizerAsync(bool ask)
    {
        if (_formula is not null) return _formula;
        var (spec, dir) = FormulaModel.Locate(_settings.FormulaModel, AppContext.BaseDirectory);
        if (!FormulaModel.IsInstalled(dir))
        {
            if (ask && !await ConfirmModelDownloadAsync()) return null;
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
                int shown = -1;
                var progress = new Progress<double>(p =>
                {
                    int pct = (int)(p * 100);
                    if (pct == shown) return;
                    shown = pct;
                    ShowNotice($"Downloading the formula model… {pct}%");
                });
                await FormulaModel.DownloadAsync(spec, dir, http, progress, CancellationToken.None);
                Surface.Diagnostics.Log("Formula model downloaded to " + dir);
            }
            catch (Exception ex)
            {
                Surface.Diagnostics.Log("Formula model download failed: " + ex.Message);
                ShowNotice("Couldn't download the formula model: " + ex.Message);
                return null;
            }
        }
        try
        {
            ShowNotice("Loading the formula model…");
            var started = DateTime.Now;
            _formula = await Task.Run(() => new FormulaRecognizer(dir));
            Surface.Diagnostics.Log($"Formula model {spec.Title} loaded in {(DateTime.Now - started).TotalMilliseconds:0} ms");
            return _formula;
        }
        catch (Exception ex)
        {
            Surface.Diagnostics.Log("Formula model failed to load: " + ex.Message);
            ShowNotice("The formula model didn't load: " + ex.Message);
            return null;
        }
    }

    private async Task<bool> ConfirmModelDownloadAsync()
    {
        var dialog = new ContentDialog
        {
            Title = "Download the formula reader?",
            Content = new TextBlock
            {
                Text = "Turning handwriting into LaTeX uses a free model (Pix2Text MFR, MIT licence) that runs on this " +
                       "PC. It's about 118 MB and is downloaded once from Hugging Face. Your notes never leave the device.",
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 420,
            },
            PrimaryButtonText = "Download",
            CloseButtonText = "Not now",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = Root.XamlRoot,
            RequestedTheme = ElementTheme.Dark,
        };
        try { return await dialog.ShowAsync() == ContentDialogResult.Primary; }
        catch (Exception) { return false; }
    }

    /// <summary>
    /// CI check (--selftest-recognition): downloads and loads the formula model, reads a printed formula back,
    /// and counts Windows' handwriting recognisers. Results go to %LOCALAPPDATA%\Squagle\selftest.log.
    /// </summary>
    private async Task RunRecognitionSelfTestAsync()
    {
        var lines = new List<string> { $"text recognisers: {Controls.InkSurface.TextRecognizerCount()}" };
        try
        {
            var recognizer = await GetFormulaRecognizerAsync(ask: false);
            if (recognizer is null) lines.Add("formula: model unavailable");
            else
            {
                const string sample = @"\frac{a+b}{2}=x^{2}";
                var (gray, w, h) = Surface.RenderSampleFormula(sample);
                var started = DateTime.Now;
                string latex = await Task.Run(() => recognizer.Recognize(gray, w, h));
                lines.Add($"formula: wrote {sample}, read {latex} in {(DateTime.Now - started).TotalMilliseconds:0} ms");
                lines.Add("formula: well formed " + LatexCheck.IsWellFormed(latex));
                lines.Add("formula: guesses " + string.Join("  |  ", recognizer.Candidates(gray, w, h)));
                lines.Add(CheckPrintedProblem(recognizer));
                await CompareModelsOnPrintAsync(recognizer, lines);
            }
        }
        catch (Exception ex)
        {
            lines.Add("formula: failed: " + ex);
        }
        try
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Squagle", "selftest.log");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllLines(path, lines);
        }
        catch { }
    }
}
