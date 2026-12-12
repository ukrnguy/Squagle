using System.Globalization;

namespace Squagle.Precision;

/// <summary>
/// The one number format (v0.14, no setting): 3 significant figures, with the engineering unit picked by size
/// (N, kN, MN; Pa, kPa, MPa, GPa; mm or m). Values the user typed or wrote keep the precision they entered,
/// so this is only for numbers the app computes and shows.
/// </summary>
public static class NumberFormat
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>3 significant figures without exponent: 0.00123, 1.23, 12.3, 123, 1230.</summary>
    public static string Sig3(double v)
    {
        if (double.IsNaN(v) || double.IsInfinity(v)) return "—";
        if (v == 0) return "0";
        double a = Math.Abs(v);
        int mag = (int)Math.Floor(Math.Log10(a));
        double rounded = Math.Round(v / Math.Pow(10, mag - 2)) * Math.Pow(10, mag - 2);
        // Rounding can carry into the next power of ten (9.996 -> 10.0).
        if (Math.Abs(rounded) >= Math.Pow(10, mag + 1)) mag++;
        int decimals = Math.Max(0, 2 - mag);
        return rounded.ToString("F" + decimals, Inv);
    }

    /// <summary>
    /// A value in SI base units shown with the engineering prefix that keeps 1 to 999 before the point:
    /// Eng(12500, "N") = "12.5 kN", Eng(2.1e11, "Pa") = "210 GPa", Eng(0.0042, "m") = "4.20 mm".
    /// Lengths use only mm and m, as engineering drawings do.
    /// </summary>
    public static string Eng(double si, string unit)
    {
        if (double.IsNaN(si) || double.IsInfinity(si)) return "— " + unit;
        if (si == 0) return "0 " + unit;
        double a = Math.Abs(si);
        if (unit == "m")
            return a < 1 ? Sig3Fixed(si * 1000) + " mm" : Sig3Fixed(si) + " m";
        string[] prefixes = ["n", "µ", "m", "", "k", "M", "G", "T"];
        int exp3 = (int)Math.Floor(Math.Log10(a) / 3);
        exp3 = Math.Clamp(exp3, -3, 4);
        double scaled = si / Math.Pow(1000, exp3);
        // 999.6 kN rounds to 1000 kN: move up a prefix.
        if (Math.Abs(double.Parse(Sig3(scaled), Inv)) >= 1000 && exp3 < 4) { exp3++; scaled = si / Math.Pow(1000, exp3); }
        return Sig3Fixed(scaled) + " " + prefixes[exp3 + 3] + unit;
    }

    /// <summary>Like <see cref="Sig3"/> but keeps trailing zeros that are significant (4.20, 1.00).</summary>
    public static string Sig3Fixed(double v)
    {
        if (v == 0) return "0";
        double a = Math.Abs(v);
        int mag = (int)Math.Floor(Math.Log10(a));
        double rounded = Math.Round(v / Math.Pow(10, mag - 2)) * Math.Pow(10, mag - 2);
        if (Math.Abs(rounded) >= Math.Pow(10, mag + 1)) mag++;
        return rounded.ToString("F" + Math.Max(0, 2 - mag), Inv);
    }
}
