namespace Squagle.Ink;

/// <summary>The 12 quick colours (a full rainbow tuned for the dark paper) and the default favourite pens.</summary>
public static class Palette
{
    public static readonly IReadOnlyList<(string Name, uint Color)> Quick =
    [
        ("White", 0xFFEDEBE6), ("Light grey", 0xFFB8B4AD), ("Red", 0xFFFF4D5E), ("Orange", 0xFFFF7A1A),
        ("Yellow", 0xFFFFC83D), ("Lime", 0xFFB5E655), ("Green", 0xFF5FD38D), ("Teal", 0xFF3CCFC0),
        ("Light blue", 0xFF8FD0FF), ("Blue", 0xFF4DA3FF), ("Purple", 0xFFB48CFF), ("Pink", 0xFFFF7EB6),
    ];

    public const int FavoriteCount = 8;

    /// <summary>The first three are the pens of earlier versions (decided), then five more from the rainbow.</summary>
    public static IReadOnlyList<PenPreset> DefaultFavorites() =>
    [
        new("White 0.5 mm", 0xFFEDEBE6, 2.4f),
        new("Orange 0.5 mm", 0xFFFF7A1A, 2.4f),
        new("Blue 0.3 mm", 0xFF5FA8F5, 1.6f),
        new("Red 0.5 mm", 0xFFFF4D5E, 2.4f),
        new("Green 0.5 mm", 0xFF5FD38D, 2.4f),
        new("Yellow 0.5 mm", 0xFFFFC83D, 2.4f),
        new("Purple 0.5 mm", 0xFFB48CFF, 2.4f),
        new("Grey 0.25 mm", 0xFFB8B4AD, 1.2f),
    ];

    /// <summary>Exactly <see cref="FavoriteCount"/> presets: missing ones from the defaults, extras dropped.</summary>
    public static List<PenPreset> Normalize(IReadOnlyList<PenPreset>? list)
    {
        var defaults = DefaultFavorites();
        var result = new List<PenPreset>();
        for (int i = 0; i < FavoriteCount; i++)
        {
            var p = list is not null && i < list.Count && list[i] is { } given ? given : defaults[i];
            result.Add(p with
            {
                Name = string.IsNullOrWhiteSpace(p.Name) ? defaults[i].Name : p.Name,
                Color = p.Color | 0xFF000000,
                Width = Math.Clamp(p.Width, 0.1f * PenPreset.DipsPerMm, 3f * PenPreset.DipsPerMm),
                Pressure = Math.Clamp(p.Pressure, 0f, 1f),
            });
        }
        return result;
    }

    /// <summary>"#RRGGBB" or "RRGGBB" (or 3-digit) to an opaque colour.</summary>
    public static uint? ParseHex(string text)
    {
        var t = text.Trim().TrimStart('#');
        if (t.Length == 3) t = string.Concat(t.Select(c => $"{c}{c}"));
        if (t.Length != 6 || !uint.TryParse(t, System.Globalization.NumberStyles.HexNumber, null, out uint rgb)) return null;
        return 0xFF000000 | rgb;
    }

    public static string ToHex(uint color) => $"#{color & 0xFFFFFF:X6}";

    /// <summary>A short name for a preset: the colour's name and the width in mm.</summary>
    public static string NameFor(uint color, float width)
    {
        var named = Quick.FirstOrDefault(q => (q.Color & 0xFFFFFF) == (color & 0xFFFFFF)).Name ?? ToHex(color);
        return $"{named} {width / PenPreset.DipsPerMm:0.0#} mm";
    }
}
