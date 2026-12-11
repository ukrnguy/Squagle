using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace Squagle.Pdf;

/// <summary>
/// Reads the words on each page of a PDF for search (PdfPig, pure .NET, so it is tested on Linux too).
/// Drawing the pages is the app's job (Windows.Data.Pdf). Scanned PDFs without a text layer give nothing.
/// </summary>
public static class PdfText
{
    /// <summary>Page count and sizes in PDF points (1/72 inch).</summary>
    public static IReadOnlyList<(double Width, double Height)> PageSizes(byte[] pdf)
    {
        using var doc = PdfDocument.Open(pdf, new ParsingOptions { UseLenientParsing = true });
        var sizes = new List<(double, double)>(doc.NumberOfPages);
        for (int i = 1; i <= doc.NumberOfPages; i++)
        {
            var page = doc.GetPage(i);
            sizes.Add((page.Width, page.Height));
        }
        return sizes;
    }

    /// <summary>The text of every page, in page order. A page that fails to parse gives an empty string.</summary>
    public static IEnumerable<string> PagesText(byte[] pdf, CancellationToken cancel = default)
    {
        using var doc = PdfDocument.Open(pdf, new ParsingOptions { UseLenientParsing = true, SkipMissingFonts = true });
        for (int i = 1; i <= doc.NumberOfPages; i++)
        {
            cancel.ThrowIfCancellationRequested();
            string text;
            try
            {
                Page page = doc.GetPage(i);
                text = string.Join(' ', page.GetWords().Select(w => w.Text));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                text = "";
            }
            yield return text;
        }
    }
}
