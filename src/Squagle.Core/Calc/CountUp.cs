using System.Globalization;
using System.Text.RegularExpressions;

namespace Squagle.Calc;

/// <summary>An answer on its way to its value: "12 kN·m" halfway from "0", or from the answer it replaces.</summary>
public static partial class CountUp
{
    [GeneratedRegex(@"^(?<n>[-−]?\d+(?:\.\d+)?)(?<rest>(?: .*)?)$")]
    private static partial Regex Plain();

    /// <param name="from">The answer before, or null to count from zero. Used only when it has the same unit.</param>
    /// <param name="t">0 to 1. At 1 the text is exactly <paramref name="to"/>.</param>
    public static string At(string? from, string to, double t)
    {
        if (t >= 1 || Read(to) is not { } end) return to; // powers of ten and words just appear
        decimal start = from is not null && Read(from) is { } f && f.Unit == end.Unit ? f.Value : 0;
        decimal v = Math.Round(start + (end.Value - start) * (decimal)Math.Max(0, t), end.Decimals);
        return v.ToString("F" + end.Decimals, CultureInfo.InvariantCulture).Replace('-', '−') + end.Unit;
    }

    private static (decimal Value, int Decimals, string Unit)? Read(string text)
    {
        if (Plain().Match(text) is not { Success: true } m) return null;
        string n = m.Groups["n"].Value.Replace('−', '-');
        if (!decimal.TryParse(n, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v)) return null;
        int dot = n.IndexOf('.');
        return (v, dot < 0 ? 0 : n.Length - dot - 1, m.Groups["rest"].Value);
    }
}
