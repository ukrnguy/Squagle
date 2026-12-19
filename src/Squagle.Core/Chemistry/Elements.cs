using System.Globalization;
using System.Text;

namespace Squagle.Chemistry;

public enum ElementCategory
{
    AlkaliMetal, AlkalineEarth, TransitionMetal, PostTransition, Metalloid, Nonmetal, Halogen, NobleGas,
    Lanthanide, Actinide, Unknown,
}

public enum Phase { Solid, Liquid, Gas, Unknown }

/// <summary>
/// One element. <see cref="Group"/> is 0 for the f-block (except La and Ac, in group 3). <see cref="Col"/> and
/// <see cref="Row"/> place it in the 18-column table, with the lanthanides on row 9 and the actinides on row 10.
/// Electron configurations use the noble-gas core and "4s2" for 4s²; <see cref="Superscript"/> prints them.
/// </summary>
public sealed record Element(
    int Z, string Symbol, string Name, string Mass, double MassValue, int Group, int Period, char Block,
    ElementCategory Category, string Config, double? Electronegativity, string Oxidation, Phase Phase,
    double? Density, double? MeltK, double? BoilK, double? Ionization, int? RadiusPm, int Col, int Row)
{
    /// <summary>Mass number in brackets: no stable isotope.</summary>
    public bool Radioactive => Mass.StartsWith('[') || Z is 43 or 61 or >= 84;

    /// <summary>"[Ar] 3d⁶ 4s²" from "[Ar] 3d6 4s2".</summary>
    public string ConfigPretty => Superscript(Config);

    public static string Superscript(string config)
    {
        const string digits = "⁰¹²³⁴⁵⁶⁷⁸⁹";
        var sb = new StringBuilder();
        for (int i = 0; i < config.Length; i++)
        {
            char c = config[i];
            // A digit right after an orbital letter (s p d f) and its following digits are the electron count.
            bool afterOrbital = char.IsDigit(c) && i > 0 && (config[i - 1] is 's' or 'p' or 'd' or 'f' || (char.IsDigit(config[i - 1]) && sb.Length > 0 && digits.Contains(sb[^1])));
            sb.Append(afterOrbital ? digits[c - '0'] : c);
        }
        return sb.ToString();
    }

    public string CategoryName => Category switch
    {
        ElementCategory.AlkaliMetal => "Alkali metal",
        ElementCategory.AlkalineEarth => "Alkaline earth metal",
        ElementCategory.TransitionMetal => "Transition metal",
        ElementCategory.PostTransition => "Post-transition metal",
        ElementCategory.Metalloid => "Metalloid",
        ElementCategory.Nonmetal => "Nonmetal",
        ElementCategory.Halogen => "Halogen",
        ElementCategory.NobleGas => "Noble gas",
        ElementCategory.Lanthanide => "Lanthanide",
        ElementCategory.Actinide => "Actinide",
        _ => "Unknown properties",
    };

    /// <summary>Density as people quote it: g/L for gases, g/cm³ otherwise.</summary>
    public string? DensityText => Density is not { } d ? null
        : Phase == Phase.Gas ? (d * 1000).ToString("0.###", CultureInfo.InvariantCulture) + " g/L"
        : d.ToString(d < 10 ? "0.###" : "0.##", CultureInfo.InvariantCulture) + " g/cm³";

    public static string Kelvin(double? k) => k is not { } v ? "—"
        : $"{v.ToString("0.#", CultureInfo.InvariantCulture)} K ({(v - 273.15).ToString("0.#", CultureInfo.InvariantCulture)} °C)";
}

public static partial class Elements
{
    private static readonly Dictionary<string, Element> BySymbol = All.ToDictionary(e => e.Symbol, StringComparer.Ordinal);

    public static Element? Find(string symbol) => BySymbol.GetValueOrDefault(symbol);

    /// <summary>By symbol (exact case first), number, or the start of the name.</summary>
    public static List<Element> Search(string query)
    {
        query = query.Trim();
        if (query.Length == 0) return new();
        if (int.TryParse(query, out int z)) return All.Where(e => e.Z == z).ToList();
        var exact = All.Where(e => string.Equals(e.Symbol, query, StringComparison.OrdinalIgnoreCase));
        var named = All.Where(e => e.Name.StartsWith(query, StringComparison.OrdinalIgnoreCase));
        return exact.Concat(named).Distinct().ToList();
    }
}

/// <summary>A formula's molar mass and makeup, e.g. "CuSO4·5H2O" or "Ca(OH)2".</summary>
public sealed record MolarMassResult(double Mass, List<(Element Element, double Count, double Mass, double Percent)> Parts);

public static class MolarMass
{
    /// <summary>
    /// Parses a formula: element symbols with counts, nested ( ) and [ ], hydrates after "·", "*" or "." with a
    /// leading count (CuSO4·5H2O), and a charge at the end is ignored (SO4^2-, NH4+). Null when it isn't a formula.
    /// </summary>
    public static MolarMassResult? Of(string formula)
    {
        if (string.IsNullOrWhiteSpace(formula)) return null;
        string f = formula.Trim().Replace(" ", "");
        // Drop a trailing charge: ^2-, 2-, +, -.
        int caret = f.IndexOf('^');
        if (caret > 0) f = f[..caret];
        f = f.TrimEnd('+', '-', '−');
        var counts = new Dictionary<Element, double>();
        foreach (var part in f.Split('·', '*', '•'))
        {
            if (part.Length == 0) return null;
            int i = 0;
            double mult = ReadNumber(part, ref i) ?? 1;
            if (!ParseGroup(part, ref i, mult, counts) || i != part.Length) return null;
        }
        if (counts.Count == 0) return null;
        double total = counts.Sum(kv => kv.Key.MassValue * kv.Value);
        var parts = counts.OrderBy(kv => kv.Key.Symbol == "C" ? 0 : kv.Key.Symbol == "H" ? 1 : 2).ThenBy(kv => kv.Key.Symbol, StringComparer.Ordinal)
            .Select(kv => (kv.Key, kv.Value, kv.Key.MassValue * kv.Value, 100 * kv.Key.MassValue * kv.Value / total)).ToList();
        return new MolarMassResult(total, parts);
    }

    private static bool ParseGroup(string s, ref int i, double mult, Dictionary<Element, double> counts)
    {
        bool any = false;
        while (i < s.Length && s[i] is not (')' or ']'))
        {
            if (s[i] is '(' or '[')
            {
                char close = s[i] == '(' ? ')' : ']';
                i++;
                var inner = new Dictionary<Element, double>();
                if (!ParseGroup(s, ref i, 1, inner) || i >= s.Length || s[i] != close) return false;
                i++;
                double n = ReadNumber(s, ref i) ?? 1;
                foreach (var (e, c) in inner) counts[e] = counts.GetValueOrDefault(e) + c * n * mult;
                any = true;
                continue;
            }
            if (!char.IsUpper(s[i])) return false;
            int start = i++;
            while (i < s.Length && char.IsLower(s[i])) i++;
            var el = Elements.Find(s[start..i]);
            if (el is null) return false;
            double count = ReadNumber(s, ref i) ?? 1;
            counts[el] = counts.GetValueOrDefault(el) + count * mult;
            any = true;
        }
        return any;
    }

    private static double? ReadNumber(string s, ref int i)
    {
        int start = i;
        while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.' && i + 1 < s.Length && char.IsDigit(s[i + 1]))) i++;
        if (i == start) return null;
        return double.Parse(s[start..i], CultureInfo.InvariantCulture);
    }
}
