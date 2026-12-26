using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Squagle.Diagnostics;
using Squagle.Ink;
using Squagle.Precision;

namespace Squagle;

/// <summary>
/// v0.17: Record samples (Settings > Recognition). A card at the top of a fresh page asks for one thing at a time
/// (a circle, a slot, a cursive word...). Each stroke is saved with what was asked and what Squagle recognised, to
/// Documents\Squagle\Test reports\Samples. They become test cases, so every change is scored on Vlad's own
/// handwriting before it ships. Nothing leaves the PC.
/// </summary>
public sealed partial class MainWindow
{
    private IReadOnlyList<SamplePrompts.Prompt>? _samplePrompts;
    private int _sampleIndex;
    private int _samplesSaved;
    private readonly List<Stroke> _sampleStrokes = new();
    private Border? _sampleCard;
    private TextBlock _sampleStep = null!, _sampleText = null!;
    private Button _sampleNext = null!;

    private async Task StartSamplesAsync(IReadOnlyList<SamplePrompts.Prompt> prompts)
    {
        if (_samplePrompts is not null || prompts.Count == 0) return;
        CloseSettings();
        // A fresh page, so the samples don't land in real notes.
        await NewPageAsync();
        _samplePrompts = prompts;
        _sampleIndex = 0;
        _samplesSaved = 0;
        _sampleStrokes.Clear();
        SelectTool("pen-0");
        Surface.InkCommitted += OnSampleInk;
        ShowSampleCard();
        Surface.Diagnostics.Log($"Recording samples: {prompts.Count} prompts");
    }

    private void ShowSampleCard()
    {
        if (_sampleCard is null)
        {
            _sampleStep = new TextBlock { FontFamily = MonoFont, FontSize = 11, Foreground = B(MutedColor) };
            _sampleText = new TextBlock { FontSize = 14, Foreground = B(TextColor), TextWrapping = TextWrapping.Wrap, MaxWidth = 420 };
            _sampleNext = PanelButton("Next", () => SaveSampleAndAdvance(skip: false));
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
            buttons.Children.Add(_sampleNext);
            buttons.Children.Add(PanelButton("Skip", () => SaveSampleAndAdvance(skip: true)));
            buttons.Children.Add(PanelButton("Stop", () => StopSamples()));
            var body = new StackPanel { Spacing = 8 };
            body.Children.Add(_sampleStep);
            body.Children.Add(_sampleText);
            body.Children.Add(buttons);
            _sampleCard = RaisedPanel(body, new Thickness(16, 12, 16, 12));
            _sampleCard.HorizontalAlignment = HorizontalAlignment.Center;
            _sampleCard.VerticalAlignment = VerticalAlignment.Top;
            _sampleCard.Margin = new Thickness(0, 16, 0, 0);
            Stage.Children.Add(_sampleCard);
        }
        _sampleCard.Visibility = Visibility.Visible;
        RefreshSampleCard();
    }

    private void RefreshSampleCard()
    {
        if (_samplePrompts is null || _sampleIndex >= _samplePrompts.Count) return;
        var prompt = _samplePrompts[_sampleIndex];
        _sampleStep.Text = $"RECORD SAMPLES  {_sampleIndex + 1:00} / {_samplePrompts.Count:00}  ·  {_samplesSaved} saved";
        _sampleText.Text = prompt.Text;
        // One-stroke prompts move on by themselves; the others wait for Next.
        _sampleNext.Visibility = prompt.OneStroke ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnSampleInk(Stroke stroke, ShapeKind? snapped)
    {
        if (_samplePrompts is null || _sampleIndex >= _samplePrompts.Count) return;
        _sampleStrokes.Add(stroke);
        if (_samplePrompts[_sampleIndex].OneStroke) SaveSampleAndAdvance(skip: false);
    }

    private void SaveSampleAndAdvance(bool skip)
    {
        if (_samplePrompts is null) return;
        var prompt = _samplePrompts[_sampleIndex];
        if (!skip && _sampleStrokes.Count > 0)
        {
            var first = _sampleStrokes[0].Points;
            string? result = prompt.Kind == "shape" ? ShapeRecognizer.Recognize(first.ToList())?.Kind.ToString() ?? "ink" : null;
            var sample = new Sample
            {
                Kind = prompt.Kind,
                Label = prompt.Label,
                Result = result,
                Version = AppVersion,
                At = DateTime.Now,
                Strokes = _sampleStrokes.Select(s => Sample.Pack(s.Points.ToList())).ToList(),
            };
            if (prompt.Kind == "steps") _ = SaveStepsSampleAsync(sample, _sampleStrokes.ToList());
            else if (SampleFiles.Append(SampleFiles.DefaultFolder(), sample)) _samplesSaved++;
            else ShowNotice("Couldn't save the sample to Test reports\\Samples");
            Surface.Diagnostics.Log($"Sample {prompt.Label}: recognised as {result ?? "-"}");
        }
        _sampleStrokes.Clear();
        _sampleIndex++;
        if (_sampleIndex >= _samplePrompts.Count) StopSamples();
        else RefreshSampleCard();
    }

    private Task _stepSamples = Task.CompletedTask;

    /// <summary>Working is read line by line first, one sample after the other, so its marks can be scored later without the reader.</summary>
    private Task SaveStepsSampleAsync(Sample sample, List<Stroke> ink)
    {
        return _stepSamples = After(_stepSamples);

        async Task After(Task before)
        {
            await before;
            try
            {
                if (await GetFormulaRecognizerAsync(ask: true) is not { } reader) return;
                var reads = new Dictionary<string, Study.LineRead>();
                long started = Environment.TickCount64;
                foreach (var line in Study.ProblemFinder.Find(ink).SelectMany(p => p.Lines))
                {
                    var (gray, w, h) = Surface.DrawLineToRead(line);
                    reads[line.Signature] = Study.LineRead.From(await Task.Run(() => reader.Guesses(gray, w, h)));
                }
                sample = sample with { Reads = reads, Seconds = (Environment.TickCount64 - started) / 1000.0 };
                if (!SampleFiles.Append(SampleFiles.DefaultFolder(), sample)) { ShowNotice("Couldn't save the sample to Test reports\\Samples"); return; }
                var score = SampleFiles.ScoreSteps(SampleFiles.Read(SampleFiles.FileFor(SampleFiles.DefaultFolder(), "steps")));
                Surface.Diagnostics.Log("Steps samples: " + score);
                if (_samplePrompts is null) ShowNotice("Working samples: " + score);
            }
            catch (Exception ex) { Surface.Diagnostics.Log("Steps sample failed: " + ex.Message); }
        }
    }

    private void StopSamples()
    {
        if (_samplePrompts is null) return;
        Surface.InkCommitted -= OnSampleInk;
        _samplePrompts = null;
        _sampleStrokes.Clear();
        if (_sampleCard is not null) _sampleCard.Visibility = Visibility.Collapsed;
        // How today's recogniser did on everything recorded so far.
        var score = SampleFiles.ScoreShapes(SampleFiles.Read(SampleFiles.FileFor(SampleFiles.DefaultFolder(), "shape")));
        if (score.Count > 0) Surface.Diagnostics.Log("Shape samples: " + SampleFiles.Describe(score));
        ShowNotice($"Saved {_samplesSaved} sample(s) to Documents\\Squagle\\Test reports\\Samples");
    }
}
