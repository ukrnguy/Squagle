using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.Graphics.Canvas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Squagle.Ink;
using Squagle.Rendering;
using Squagle.Storage;
using Squagle.Study;
using Windows.Storage.Streams;

namespace Squagle;

/// <summary>
/// Formula sheets, from a notebook's menu in the library. Flashcards are hidden since build 10: no menu opens
/// <see cref="StudyAsync"/>, but it and flashcards.json stay, so nobody's progress is lost.
/// </summary>
public sealed partial class MainWindow
{
    private const string SheetTitle = "Formula sheet";

    private static string CardProgressPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Squagle", "flashcards.json");

    /// <summary>Every page's blocks, in library order (the formula sheet itself left out).</summary>
    private static List<(string Title, List<BlockContent> Blocks)> NotebookBlocks(NotebookStore nb) =>
        nb.Pages().Where(p => p.Title != SheetTitle).Select(p => (p.Title, nb.BlocksOf(p.Id))).ToList();

    private async Task MakeFormulaSheetAsync(NotebookStore nb)
    {
        var sheet = FormulaSheet.Collect(NotebookBlocks(nb).Select(p => (p.Title, p.Blocks.AsEnumerable())));
        if (sheet.Count == 0)
        {
            ShowNotice("No formulas in this notebook yet: add some with the LaTeX tool or Convert");
            return;
        }
        var section = nb.Sections().First();
        var page = nb.CreatePage(section.Id, SheetTitle, _settings.NewPage);
        await ShowPageAsync(nb, page.Id, newTab: true);
        Surface.AddFormulaSheet(sheet);
        RebuildLibrary();
        ShowNotice($"Formula sheet: {sheet.Sum(s => s.Latex.Count)} formulas. Export it with Ctrl+P");
    }

    private async Task StudyAsync(NotebookStore nb)
    {
        var cards = NotebookBlocks(nb).SelectMany(p => Flashcards.FromBlocks(p.Title, p.Blocks)).ToList();
        if (cards.Count == 0)
        {
            await MessageAsync("No flashcards yet",
                "Write cards in a text box, one per line, as  term :: meaning,  or a Q: line followed by an A: line. " +
                "Named formulas like  \\sigma = \\frac{My}{I}  become cards too.");
            return;
        }
        var progress = Flashcards.Load(CardProgressPath);
        var session = Flashcards.Session(cards, progress, DateTime.Now);
        if (session.Count == 0)
        {
            var next = cards.Select(c => progress.TryGetValue(c.Key, out var p) ? p.Due : DateTime.Now).Min();
            await MessageAsync("All caught up", $"{cards.Count} cards, none due. The next is due {next:dddd d MMMM}.");
            return;
        }

        int index = 0, known = 0;
        bool revealed = false;
        var counter = new TextBlock { FontSize = 12, Foreground = B(MutedColor) };
        var front = new TextBlock { FontSize = 22, TextWrapping = TextWrapping.Wrap, Foreground = B(TextColor) };
        var frontImage = new Image { MaxHeight = 120, HorizontalAlignment = HorizontalAlignment.Left, Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform };
        var back = new TextBlock { FontSize = 18, TextWrapping = TextWrapping.Wrap, Foreground = B(C(0xFFE0A82E)) };
        var backImage = new Image { MaxHeight = 160, HorizontalAlignment = HorizontalAlignment.Left, Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform };
        var panel = new StackPanel { Spacing = 12, MinWidth = 420, MinHeight = 200 };
        panel.Children.Add(counter);
        panel.Children.Add(front);
        panel.Children.Add(frontImage);
        panel.Children.Add(new Border { Height = 1, Background = B(LineColor) });
        panel.Children.Add(back);
        panel.Children.Add(backImage);

        var dialog = new ContentDialog
        {
            Title = "Flashcards",
            Content = panel,
            PrimaryButtonText = "Show answer",
            CloseButtonText = "Stop",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = Root.XamlRoot,
            RequestedTheme = ElementTheme.Dark,
        };

        async Task ShowCard()
        {
            var card = session[index];
            counter.Text = $"{index + 1} of {session.Count}  ·  {card.PageTitle}";
            front.Text = card.Front;
            frontImage.Source = null;
            if (card.IsFormula) { front.Text = "What is this formula?"; frontImage.Source = await FormulaImageAsync(card.Front.Replace(" = ?", "") + "=\\,?"); }
            back.Text = "";
            backImage.Source = null;
            revealed = false;
            dialog.PrimaryButtonText = "Show answer";
            dialog.SecondaryButtonText = "";
        }

        async Task Reveal()
        {
            var card = session[index];
            if (card.IsFormula) backImage.Source = await FormulaImageAsync(card.Back);
            else back.Text = card.Back;
            revealed = true;
            dialog.PrimaryButtonText = "Got it";
            dialog.SecondaryButtonText = "Again";
        }

        async Task Answer(bool knew)
        {
            var card = session[index];
            progress[card.Key] = Flashcards.Review(progress.GetValueOrDefault(card.Key), knew, DateTime.Now);
            if (knew) known++;
            else session.Add(card); // missed cards come back at the end of this session
            Flashcards.Save(CardProgressPath, progress);
            index++;
            if (index >= session.Count || index >= 60)
            {
                dialog.Hide();
                return;
            }
            await ShowCard();
        }

        dialog.PrimaryButtonClick += async (_, e) =>
        {
            e.Cancel = true;
            var d = e.GetDeferral();
            try { if (!revealed) await Reveal(); else await Answer(true); }
            finally { d.Complete(); }
        };
        dialog.SecondaryButtonClick += async (_, e) =>
        {
            e.Cancel = true;
            var d = e.GetDeferral();
            try { if (revealed) await Answer(false); }
            finally { d.Complete(); }
        };
        await ShowCard();
        try { await dialog.ShowAsync(); }
        catch (Exception) { return; }
        Surface.Diagnostics.Log($"Flashcards: {known} known of {index} reviewed");
        if (index > 0) ShowNotice($"{known} of {index} cards known. They'll come back when due.");
    }

    /// <summary>A formula drawn light-on-transparent, as a picture for the flashcard dialog.</summary>
    private static async Task<BitmapImage?> FormulaImageAsync(string latex)
    {
        try
        {
            var (w, h) = BlockRenderer.MathSize(latex, 30);
            var block = Stroke.CreateBlock(new MathContent(latex, 30, w, h), new System.Numerics.Vector2(4, 4), 0xFFEDEBE6);
            using var target = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), w + 8, h + 8, 96);
            using (var ds = target.CreateDrawingSession())
            {
                ds.Clear(Microsoft.UI.Colors.Transparent);
                BlockRenderer.Draw(ds, block);
            }
            using var stream = new InMemoryRandomAccessStream();
            await target.SaveAsync(stream, CanvasBitmapFileFormat.Png);
            stream.Seek(0);
            var image = new BitmapImage();
            await image.SetSourceAsync(stream);
            return image;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private async Task MessageAsync(string title, string text)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 },
            CloseButtonText = "OK",
            XamlRoot = Root.XamlRoot,
            RequestedTheme = ElementTheme.Dark,
        };
        try { await dialog.ShowAsync(); } catch (Exception) { }
    }
}
