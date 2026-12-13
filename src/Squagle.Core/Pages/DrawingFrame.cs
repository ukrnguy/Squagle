using System.Numerics;

namespace Squagle.Pages;

/// <summary>
/// ISO 5457-style drawing frame for a sheet: a 20 mm filing margin on the left and 10 mm elsewhere, zones A to F
/// down the sides and 1 to 8 along the top and bottom, and centring marks in the middle of each edge. Zone
/// references ("C4") work in notes and search, and the sheet prints like a real drawing.
/// </summary>
public sealed record DrawingFrame(RectF Border, IReadOnlyList<float> ColumnLines, IReadOnlyList<float> RowLines,
    IReadOnlyList<(string Label, Vector2 At)> Labels, IReadOnlyList<(Vector2 A, Vector2 B)> CentringMarks)
{
    public const int Columns = 8, Rows = 6;
    public const float ZoneBand = 5 * PageGeometry.DipsPerMm;

    public static DrawingFrame For(RectF sheet)
    {
        float mm = PageGeometry.DipsPerMm;
        var border = RectF.FromEdges(sheet.X + 20 * mm, sheet.Y + 10 * mm, sheet.Right - 10 * mm, sheet.Bottom - 10 * mm);
        var cols = new List<float>();
        var rows = new List<float>();
        var labels = new List<(string, Vector2)>();
        float cw = border.Width / Columns, rh = border.Height / Rows;
        for (int i = 1; i < Columns; i++) cols.Add(border.X + i * cw);
        for (int j = 1; j < Rows; j++) rows.Add(border.Y + j * rh);
        for (int i = 0; i < Columns; i++)
        {
            float x = border.X + (i + 0.5f) * cw;
            string n = (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            labels.Add((n, new Vector2(x, border.Y + ZoneBand / 2)));
            labels.Add((n, new Vector2(x, border.Bottom - ZoneBand / 2)));
        }
        for (int j = 0; j < Rows; j++)
        {
            float y = border.Y + (j + 0.5f) * rh;
            string letter = ((char)('A' + j)).ToString();
            labels.Add((letter, new Vector2(border.X + ZoneBand / 2, y)));
            labels.Add((letter, new Vector2(border.Right - ZoneBand / 2, y)));
        }
        var c = border.Center;
        float mark = 5 * mm;
        var marks = new List<(Vector2, Vector2)>
        {
            (new Vector2(c.X, sheet.Y + 5 * mm), new Vector2(c.X, border.Y + mark)),
            (new Vector2(c.X, sheet.Bottom - 5 * mm), new Vector2(c.X, border.Bottom - mark)),
            (new Vector2(sheet.X + 15 * mm, c.Y), new Vector2(border.X + mark, c.Y)),
            (new Vector2(sheet.Right - 5 * mm, c.Y), new Vector2(border.Right - mark, c.Y)),
        };
        return new DrawingFrame(border, cols, rows, labels, marks);
    }

    /// <summary>The zone ("C4") that holds a point on the sheet, or null outside the border.</summary>
    public string? ZoneAt(Vector2 p)
    {
        if (!Border.Contains(p)) return null;
        int col = Math.Clamp((int)((p.X - Border.X) / (Border.Width / Columns)), 0, Columns - 1);
        int row = Math.Clamp((int)((p.Y - Border.Y) / (Border.Height / Rows)), 0, Rows - 1);
        return $"{(char)('A' + row)}{col + 1}";
    }
}
