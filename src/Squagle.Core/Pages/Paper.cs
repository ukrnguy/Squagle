namespace Squagle.Pages;

/// <summary>Pages stack sheets of paper top to bottom; Infinite is one endless sheet.</summary>
public enum PageLayout { Pages = 0, Infinite = 1 }

/// <summary>The paper's background pattern. Values are stored in the notebook file: only ever append.</summary>
public enum PaperPattern
{
    EngineeringGrid = 0,
    Lined = 1,          // college rule
    Dots = 2,
    Blank = 3,
    LinedWide = 4,      // wide rule
    Grid5mm = 5,        // plain 5 mm squares
    GridQuarterInch = 6,
    Isometric = 7,
    GraphAxes = 8,      // 5 mm grid with x and y axes through the middle of the sheet
    SemiLog = 9,        // log x, linear y
    LogLog = 10,
    Polar = 11,
}

/// <summary>A layout printed on each sheet, over the pattern. Stored in the notebook file: only ever append.</summary>
public enum PageTemplate
{
    None = 0,
    Cornell = 1,
    ProblemSet = 2,
    LabReport = 3,
    LectureNotes = 4,
    WeeklyPlanner = 5,
    DrawingFrame = 6,   // ISO 5457 border with zones A-F and 1-8 (v0.15)
}

public enum PaperSize { Letter = 0, A4 = 1 }

/// <summary>How one page looks. The default is the dark engineering grid on Letter pages.</summary>
public sealed record PageSettings(PageLayout Layout = PageLayout.Pages, PaperPattern Pattern = PaperPattern.EngineeringGrid,
    PaperSize Size = PaperSize.Letter, PageTemplate Template = PageTemplate.None)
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
    public const float WideLineSpacing = 96f * 11 / 32;
    public const float QuarterInch = 24f;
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

    /// <summary>How many sheets to export: up to the last one with something on it, without the empty one kept for writing.</summary>
    public static int WrittenPageCount(PaperSize size, float contentBottom)
    {
        if (float.IsNaN(contentBottom) || contentBottom <= 0) return 1;
        var (_, h) = SizeOf(size);
        return Math.Min((int)MathF.Floor(contentBottom / (h + PageGap)) + 1, PageCount(size, contentBottom));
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
