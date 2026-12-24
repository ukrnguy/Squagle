using System.Text;
using System.Text.RegularExpressions;

namespace Squagle.Calc;

/// <summary>
/// Turns a LaTeX equation (typed, or read from handwriting) into calculator syntax a plot block can draw
/// (v0.17 part E): <c>y = \frac{1}{2}x^{2}</c> becomes <c>y = ((1)/(2))x^(2)</c>.
/// </summary>
public static class LatexToCalc
{
    private static readonly string[] Functions =
        ["sin", "cos", "tan", "arcsin", "arccos", "arctan", "sinh", "cosh", "tanh", "ln", "log", "exp", "sqrt"];

    private static readonly Dictionary<string, string> Symbols = new()
    {
        ["pi"] = "pi", ["cdot"] = "*", ["times"] = "*", ["div"] = "/", ["theta"] = "theta", ["alpha"] = "alpha",
        ["beta"] = "beta", ["omega"] = "omega", ["lambda"] = "lambda", ["mu"] = "mu", ["sigma"] = "sigma",
        ["rho"] = "rho", ["gamma"] = "gamma", ["epsilon"] = "epsilon", ["varepsilon"] = "epsilon", ["eta"] = "eta",
        ["tau"] = "tau", ["phi"] = "phi", ["varphi"] = "phi", ["delta"] = "delta", ["Delta"] = "Delta",
        ["infty"] = "inf", ["left"] = "", ["right"] = "", ["displaystyle"] = "", [","] = "", [";"] = "", ["!"] = "",
        ["quad"] = "", ["qquad"] = "", [" "] = "",
    };

    /// <summary>The equation in calculator syntax, or null when it uses something a plot can't draw.</summary>
    public static string? Convert(string latex)
    {
        try
        {
            var p = new P(latex.Trim());
            var s = p.Sequence(stopAt: '\0');
            s = Regex.Replace(s, @"\s+", " ").Trim();
            return s.Length == 0 ? null : s;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// A plot block's text for an equation: "y = ..." (or the right side when it isn't y or f(x)). An equation for z
    /// that uses both x and y keeps its "z = ...", for a 3D graph.
    /// </summary>
    public static string? PlotSource(string latex)
    {
        var expr = Convert(latex);
        if (expr is null) return null;
        int eq = expr.IndexOf('=');
        if (eq < 0) return "y = " + expr;
        string left = expr[..eq].Trim(), right = expr[(eq + 1)..].Trim();
        if (right.Length == 0 || right.Contains('=')) return null;
        var height = right == "z" ? left : left == "z" || Regex.IsMatch(left, @"^[A-Za-z_]\w*\(\s*x\s*,\s*y\s*\)$") ? right : null;
        if (height is not null && SurfaceSpec.UsesXAndY(height)) return "z = " + SurfaceSpec.Split(height);
        if (left == "y" || Regex.IsMatch(left, @"^[A-Za-z_]\w*\(\s*x\s*\)$")) return left + " = " + right;
        if (right == "y") return "y = " + left;
        return "y = " + right;
    }

    /// <summary>Whether a <see cref="PlotSource"/> text is a surface, drawn as a 3D graph.</summary>
    public static bool IsSurface(string plotSource) => plotSource.StartsWith("z = ", StringComparison.Ordinal);

    private sealed class P(string s)
    {
        private int _i;

        public string Sequence(char stopAt)
        {
            var sb = new StringBuilder();
            while (_i < s.Length && s[_i] != stopAt)
            {
                char c = s[_i];
                if (c == '\\') sb.Append(Command());
                else if (c == '{') { _i++; sb.Append('(').Append(Sequence('}')).Append(')'); Expect('}'); }
                else if (c == '}') throw new FormatException();
                else if (c == '(' && stopAt == ')') sb.Append(Bracketed());
                else if (c is '^') { _i++; sb.Append('^').Append(Argument()); }
                else if (c is '_') { _i++; sb.Append(Subscript()); }
                else if (c is '[') { sb.Append('('); _i++; }
                else if (c is ']') { sb.Append(')'); _i++; }
                else if (c == '&') _i++;
                else { sb.Append(c); _i++; }
            }
            return sb.ToString();
        }

        private void Expect(char c)
        {
            if (_i >= s.Length || s[_i] != c) throw new FormatException();
            _i++;
        }

        /// <summary>One argument: a braced group, a command, or one character.</summary>
        private string Argument()
        {
            while (_i < s.Length && s[_i] == ' ') _i++;
            if (_i >= s.Length) throw new FormatException();
            if (s[_i] == '{') { _i++; var inner = Sequence('}'); Expect('}'); return "(" + inner + ")"; }
            if (s[_i] == '\\') return "(" + Command() + ")";
            return s[_i++].ToString();
        }

        /// <summary>x_{1} becomes x1, so subscripted names stay names.</summary>
        private string Subscript()
        {
            var a = Argument().Trim('(', ')');
            return Regex.IsMatch(a, @"^\w+$") ? a : throw new FormatException();
        }

        private string Command()
        {
            _i++; // backslash
            int start = _i;
            if (_i < s.Length && char.IsLetter(s[_i])) while (_i < s.Length && char.IsLetter(s[_i])) _i++;
            else _i++;
            string name = s[start.._i];
            switch (name)
            {
                case "frac":
                case "dfrac":
                case "tfrac":
                    return "((" + Argument() + ")/(" + Argument() + "))";
                case "sqrt":
                {
                    while (_i < s.Length && s[_i] == ' ') _i++;
                    if (_i < s.Length && s[_i] == '[')
                    {
                        _i++;
                        var n = Sequence(']');
                        Expect(']');
                        return "(" + Argument() + ")^(1/(" + n + "))";
                    }
                    return "sqrt(" + Argument() + ")";
                }
                case "operatorname":
                case "mathrm":
                case "text":
                    return Argument().Trim('(', ')');
            }
            if (Functions.Contains(name))
            {
                string fn = name switch { "arcsin" => "asin", "arccos" => "acos", "arctan" => "atan", _ => name };
                // \sin^{2}x is (sin x)^2; \sin x has no brackets in LaTeX.
                string power = "";
                if (_i < s.Length && s[_i] == '^') { _i++; power = "^" + Argument(); }
                while (_i < s.Length && s[_i] == ' ') _i++;
                string arg = _i < s.Length && s[_i] == '(' ? Bracketed()
                    : _i < s.Length && s[_i] is '{' or '\\' ? Argument() : Operand();
                if (!arg.StartsWith('(')) arg = "(" + arg + ")";
                return power.Length > 0 ? "(" + fn + arg + ")" + power : fn + arg;
            }
            if (Symbols.TryGetValue(name, out var sym)) return sym.Length > 0 && char.IsLetter(sym[0]) ? " " + sym + " " : sym;
            throw new FormatException();
        }

        /// <summary>A whole (...) group, so the power in \sin^{2}(2x) lands after it.</summary>
        private string Bracketed()
        {
            _i++;
            var inner = Sequence(')');
            Expect(')');
            return "(" + inner + ")";
        }

        /// <summary>The operand of a bracketless function: a run of letters, digits and powers, like 2x or x^2.</summary>
        private string Operand()
        {
            var sb = new StringBuilder();
            while (_i < s.Length && (char.IsLetterOrDigit(s[_i]) || s[_i] == '.' || s[_i] == '^'))
            {
                if (s[_i] == '^') { _i++; sb.Append('^').Append(Argument()); }
                else sb.Append(s[_i++]);
            }
            if (sb.Length == 0) throw new FormatException();
            return sb.ToString();
        }
    }
}
