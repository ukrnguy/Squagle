using System.Globalization;

namespace Squagle.Calc;

/// <summary>Powers of the SI base units: metre, kilogram, second, ampere, kelvin, mole.</summary>
public readonly record struct Dim(sbyte M, sbyte Kg, sbyte S, sbyte A, sbyte K, sbyte Mol)
{
    public static readonly Dim None = default;
    public bool IsNone => this == None;

    public static Dim operator *(Dim a, Dim b) =>
        new((sbyte)(a.M + b.M), (sbyte)(a.Kg + b.Kg), (sbyte)(a.S + b.S), (sbyte)(a.A + b.A), (sbyte)(a.K + b.K), (sbyte)(a.Mol + b.Mol));

    public static Dim operator /(Dim a, Dim b) => a * b.Pow(-1);

    public Dim Pow(int n) =>
        new((sbyte)(M * n), (sbyte)(Kg * n), (sbyte)(S * n), (sbyte)(A * n), (sbyte)(K * n), (sbyte)(Mol * n));

    /// <summary>The n-th root, or null when a power doesn't divide (the root of metres isn't a unit).</summary>
    public Dim? Root(int n)
    {
        int[] p = [M, Kg, S, A, K, Mol];
        if (p.Any(x => x % n != 0)) return null;
        return new((sbyte)(M / n), (sbyte)(Kg / n), (sbyte)(S / n), (sbyte)(A / n), (sbyte)(K / n), (sbyte)(Mol / n));
    }
}

/// <summary>A number with units, stored in SI base units.</summary>
public readonly record struct Quantity(double Value, Dim Dim)
{
    public static Quantity Of(double v) => new(v, Dim.None);
}

/// <summary>
/// Units the calculator knows (v0.17 part E). A unit name is used only when no variable or constant has that name,
/// so <c>A = 2</c> still makes A a variable. SI is the default; inch, foot, pound-force, psi, kip and ksi are there
/// for the rare imperial problem. Results show three significant figures in an engineering unit (kN, MPa, mm).
/// </summary>
public static class Units
{
    private static readonly Dim Length = new(1, 0, 0, 0, 0, 0);
    private static readonly Dim Mass = new(0, 1, 0, 0, 0, 0);
    private static readonly Dim Time = new(0, 0, 1, 0, 0, 0);
    private static readonly Dim Current = new(0, 0, 0, 1, 0, 0);
    private static readonly Dim Temp = new(0, 0, 0, 0, 1, 0);
    private static readonly Dim Amount = new(0, 0, 0, 0, 0, 1);
    private static readonly Dim Force = Mass * Length / Time.Pow(2);
    private static readonly Dim Pressure = Force / Length.Pow(2);
    private static readonly Dim Energy = Force * Length;
    private static readonly Dim Power = Energy / Time;
    private static readonly Dim Charge = Current * Time;
    private static readonly Dim Voltage = Power / Current;
    private static readonly Dim Resistance = Voltage / Current;
    private static readonly Dim Frequency = Time.Pow(-1);
    private static readonly Dim Volume = Length.Pow(3);

    public static readonly IReadOnlyDictionary<string, Quantity> All = new Dictionary<string, Quantity>(StringComparer.Ordinal)
    {
        ["m"] = new(1, Length), ["cm"] = new(0.01, Length), ["mm"] = new(1e-3, Length), ["km"] = new(1e3, Length),
        ["um"] = new(1e-6, Length), ["μm"] = new(1e-6, Length), ["nm"] = new(1e-9, Length),
        ["kg"] = new(1, Mass), ["gram"] = new(1e-3, Mass), ["tonne"] = new(1e3, Mass),
        ["s"] = new(1, Time), ["ms"] = new(1e-3, Time), ["us"] = new(1e-6, Time), ["min"] = new(60, Time), ["hr"] = new(3600, Time),
        ["N"] = new(1, Force), ["kN"] = new(1e3, Force), ["MN"] = new(1e6, Force),
        ["Pa"] = new(1, Pressure), ["kPa"] = new(1e3, Pressure), ["MPa"] = new(1e6, Pressure), ["GPa"] = new(1e9, Pressure), ["bar"] = new(1e5, Pressure),
        ["J"] = new(1, Energy), ["kJ"] = new(1e3, Energy), ["MJ"] = new(1e6, Energy),
        ["W"] = new(1, Power), ["kW"] = new(1e3, Power), ["MW"] = new(1e6, Power),
        ["A"] = new(1, Current), ["mA"] = new(1e-3, Current),
        ["V"] = new(1, Voltage), ["kV"] = new(1e3, Voltage), ["mV"] = new(1e-3, Voltage),
        ["C"] = new(1, Charge), ["ohm"] = new(1, Resistance), ["Ω"] = new(1, Resistance), ["kohm"] = new(1e3, Resistance),
        ["Hz"] = new(1, Frequency), ["kHz"] = new(1e3, Frequency), ["MHz"] = new(1e6, Frequency),
        ["K"] = new(1, Temp), ["mol"] = new(1, Amount),
        ["L"] = new(1e-3, Volume), ["mL"] = new(1e-6, Volume),
        ["rad"] = new(1, Dim.None),
        // Imperial, for the rare problem that needs it.
        ["inch"] = new(0.0254, Length), ["ft"] = new(0.3048, Length), ["lbf"] = new(4.4482216152605, Force),
        ["kip"] = new(4448.2216152605, Force), ["psi"] = new(6894.757293168, Pressure), ["ksi"] = new(6894757.293168, Pressure),
        ["lb"] = new(0.45359237, Mass),
    };

    /// <summary>The engineering units each kind of quantity is shown in, smallest first.</summary>
    private static readonly (Dim Dim, (string Name, double Scale)[] Steps)[] Display =
    [
        (Length, [("mm", 1e-3), ("m", 1), ("km", 1e3)]),
        (Mass, [("g", 1e-3), ("kg", 1), ("t", 1e3)]),
        (Time, [("ms", 1e-3), ("s", 1)]),
        (Force, [("N", 1), ("kN", 1e3), ("MN", 1e6)]),
        (Pressure, [("Pa", 1), ("kPa", 1e3), ("MPa", 1e6), ("GPa", 1e9)]),
        (Energy, [("N·m", 1), ("kN·m", 1e3), ("MN·m", 1e6)]),
        (Energy, [("J", 1), ("kJ", 1e3), ("MJ", 1e6)]),
        (Power, [("W", 1), ("kW", 1e3), ("MW", 1e6)]),
        (Current, [("mA", 1e-3), ("A", 1)]),
        (Voltage, [("mV", 1e-3), ("V", 1), ("kV", 1e3)]),
        (Charge, [("C", 1)]),
        (Resistance, [("Ω", 1), ("kΩ", 1e3)]),
        (Frequency, [("Hz", 1), ("kHz", 1e3), ("MHz", 1e6)]),
        (Temp, [("K", 1)]),
        (Amount, [("mol", 1)]),
        (Length.Pow(2), [("mm²", 1e-6), ("m²", 1)]),
        (Volume, [("mm³", 1e-9), ("L", 1e-3), ("m³", 1)]),
        (Length / Time, [("m/s", 1)]),
        (Length / Time.Pow(2), [("m/s²", 1)]),
        (Force / Length, [("N/m", 1), ("kN/m", 1e3)]),
        (Mass / Volume, [("kg/m³", 1)]),
        (Length.Pow(4), [("mm⁴", 1e-12), ("m⁴", 1)]),
    ];

    /// <summary>
    /// Three significant figures in the engineering unit that keeps the number between 1 and 1000 (or the nearest
    /// one). Unnamed combinations are written in SI base units.
    /// </summary>
    public static string Format(Quantity q, bool energy = false)
    {
        if (q.Dim.IsNone) return Calculator.Format(q.Value);
        foreach (var (dim, steps) in Display)
        {
            if (dim != q.Dim) continue;
            // N·m and J are the same units: a moment unless the calculation speaks of energy.
            if (dim == Energy && steps[0].Name == "J" != energy) continue;
            var pick = steps[0];
            foreach (var step in steps)
                if (Math.Abs(q.Value) >= step.Scale * 0.9995 || q.Value == 0 && step.Scale == 1) pick = step;
            return Sig3(q.Value / pick.Scale) + " " + pick.Name;
        }
        return Sig3(q.Value) + " " + BaseName(q.Dim);
    }

    /// <summary>Shows a quantity in the unit asked for (<c>x -> kN</c>), or explains why it can't.</summary>
    public static string FormatIn(Quantity q, Quantity unit, string unitName)
    {
        if (q.Dim != unit.Dim) throw new CalcException($"Can't show {BaseName(q.Dim)} in {unitName}");
        return Sig3(q.Value / unit.Value) + " " + unitName;
    }

    public static string Sig3(double v)
    {
        if (double.IsNaN(v) || double.IsInfinity(v) || v == 0) return Calculator.Format(v);
        double a = Math.Abs(v);
        if (a >= 1e6 || a < 1e-3) return v.ToString("0.##e+0", CultureInfo.InvariantCulture).Replace('-', '−');
        int digits = Math.Max(0, 2 - (int)Math.Floor(Math.Log10(a)));
        return Math.Round(v, digits).ToString("0.##########", CultureInfo.InvariantCulture).Replace('-', '−');
    }

    public static string BaseName(Dim d)
    {
        if (d.IsNone) return "no units";
        var parts = new List<string>();
        void Add(string name, int p) { if (p != 0) parts.Add(p == 1 ? name : $"{name}^{p}"); }
        Add("kg", d.Kg); Add("m", d.M); Add("s", d.S); Add("A", d.A); Add("K", d.K); Add("mol", d.Mol);
        return string.Join("·", parts).Replace("^-", "^−");
    }
}
