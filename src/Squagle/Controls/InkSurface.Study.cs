using System.Numerics;
using Squagle.Ink;
using Squagle.Pages;
using Squagle.Rendering;

namespace Squagle.Controls;

/// <summary>Lays out a formula sheet: a heading per source page and its formulas below, sheet by sheet.</summary>
public sealed partial class InkSurface
{
    public void AddFormulaSheet(IReadOnlyList<(string PageTitle, List<string> Latex)> sheet)
    {
        const float margin = 56, gap = 14;
        int pageIndex = 0;
        RectF Area() => _settings.Layout == PageLayout.Pages
            ? PageGeometry.PageRect(_settings.Size, pageIndex)
            : new RectF(0, 0, 760, float.MaxValue / 4);
        var area = Area();
        float y = area.Y + margin;
        float maxW = area.Width - 2 * margin;
        var added = new List<Stroke>();

        void Place(BlockContent c, uint color, float extraGap)
        {
            if (y + c.Height > area.Bottom - margin && _settings.Layout == PageLayout.Pages)
            {
                pageIndex++;
                area = Area();
                y = area.Y + margin;
            }
            added.Add(Stroke.CreateBlock(c, new Vector2(area.X + margin, y), color));
            y += c.Height + gap + extraGap;
        }

        string title = "Formula sheet";
        Place(new TextContent(title, 26, maxW, BlockRenderer.MeasureText(title, 26, maxW)), 0xFFEDEBE6, 6);
        foreach (var (pageTitle, formulas) in sheet)
        {
            Place(new TextContent(pageTitle, 17, maxW, BlockRenderer.MeasureText(pageTitle, 17, maxW)), 0xFFFF7A1A, -4);
            foreach (var latex in formulas)
            {
                float size = MathContent.DefaultFontSize;
                var (w, h) = BlockRenderer.MathSize(latex, size);
                if (w > maxW) { size *= maxW / w; (w, h) = BlockRenderer.MathSize(latex, size); }
                Place(new MathContent(latex, size, w, h), 0xFFEDEBE6, 0);
            }
            y += gap;
        }
        Document.Add(added);
        Document.Commit(new AddOp(added));
        Diagnostics.Log($"Formula sheet: {sheet.Sum(s => s.Latex.Count)} formulas from {sheet.Count} pages");
    }
}
