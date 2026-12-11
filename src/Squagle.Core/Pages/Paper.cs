namespace Squagle.Pages;

/// <summary>Pages stack sheets of paper top to bottom; Infinite is one endless sheet.</summary>
public enum PageLayout { Pages = 0, Infinite = 1 }

public enum PaperPattern { EngineeringGrid = 0, Lined = 1, Dots = 2, Blank = 3 }

public enum PaperSize { Letter = 0, A4 = 1 }

/// <summary>How one page looks. The default is the dark engineering grid on Letter pages.</summary>
public sealed record PageSettings(PageLayout Layout = PageLayout.Pages, PaperPattern Pattern = PaperPattern.EngineeringGrid,
    PaperSize Size = PaperSize.Letter)
{
    public static readonly PageSettings Default = new();
}

/// <summary>Sizes are in DIPs: 96 per inch, so 1 mm = 3.7795 DIPs.</summary>
public static class PageGeometry
{
    public const float DipsPerMm = 96f / 25.4f;

    /// <summary>Engineering grid: 5 mm squares, with a heavier line every 5 squares.</summary>
    public const float GridSpacing = 5 * DipsPerMm;
    public const int GridMajorEvery = 5;

    /// <summary>Lined paper: college rule (9/32 inch) with a one-inch top margin.</summary>
    public const float LineSpacing = 96f * 9 / 32;
    public const float LinedTopMargin = 96f;
    public const float LinedLeftMargin = 96f * 1.25f;

    /// <summary>Space between stacked sheets.</summary>
    public const float PageGap = 24f;

    public static (float Width, float Height) SizeOf(PaperSize size) => size switch
    {
        PaperSize.A4 => (210 * DipsPerMm, 297 * DipsPerMm),
        _ => (8.5f * 96, 11f * 96),
    };

    public static RectF PageRect(PaperSize size, int index)
    {
        var (w, h) = SizeOf(size);
        return new RectF(0, index * (h + PageGap), w, h);
    }

    /// <summary>
    /// How many sheets to show: every sheet that has ink, plus one empty sheet after the last,
    /// so there is always somewhere to keep writing.
    /// </summary>
    public static int PageCount(PaperSize size, float contentBottom)
    {
        if (float.IsNegativeInfinity(contentBottom) || contentBottom < 0) return 2;
        var (_, h) = SizeOf(size);
        int last = (int)MathF.Floor(contentBottom / (h + PageGap));
        return Math.Max(2, last + 2);
    }

    /// <summary>Indices of the sheets that overlap a world rectangle.</summary>
    public static (int First, int Last) PagesIn(PaperSize size, RectF world, int pageCount)
    {
        var (_, h) = SizeOf(size);
        float pitch = h + PageGap;
        int first = Math.Max(0, (int)MathF.Floor(world.Y / pitch));
        int last = Math.Min(pageCount - 1, (int)MathF.Floor(world.Bottom / pitch));
        return (first, last);
    }
}
