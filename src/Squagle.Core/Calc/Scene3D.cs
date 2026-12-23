using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;

namespace Squagle.Calc;

/// <summary>A point or direction in space, in SI units.</summary>
public readonly record struct Vec3(double X, double Y, double Z)
{
    public double this[int axis] => axis switch { 0 => X, 1 => Y, _ => Z };
    public Vec3 With(int axis, double v) => axis switch { 0 => this with { X = v }, 1 => this with { Y = v }, _ => this with { Z = v } };
    public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);
    public bool Finite => double.IsFinite(X) && double.IsFinite(Y) && double.IsFinite(Z);

    public static Vec3 operator +(Vec3 a, Vec3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vec3 operator -(Vec3 a, Vec3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static Vec3 operator *(Vec3 a, double k) => new(a.X * k, a.Y * k, a.Z * k);

    public static Vec3 Cross(Vec3 a, Vec3 b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
    public Vector3 ToVector3() => new((float)X, (float)Y, (float)Z);
}

public enum VectorRole : byte { Given, Position, Cross, Sum }

/// <summary>One vector of a 3D picture. <paramref name="Line"/> is its line in the text.</summary>
/// <param name="At">Where its tail is.</param>
/// <param name="Unit">The size of the unit its components are written in, for writing a dragged one back.</param>
/// <param name="Slides">For x, y and z: whether that component is a plain written number a drag can change.</param>
/// <param name="CrossOf">The two vectors a cross product is made of.</param>
public sealed record Vector3D(int Line, string Name, Vec3 V, Dim Dim, Vec3 At, VectorRole Role, double Unit,
    (bool X, bool Y, bool Z) Slides, (Vec3 A, Vec3 B)? CrossOf = null)
{
    public double Size => V.Length;
    public bool CanSlide(int axis) => axis switch { 0 => Slides.X, 1 => Slides.Y, _ => Slides.Z };
    public bool HasTip => Slides.X || Slides.Y || Slides.Z;

    /// <summary>The angles to the x, y and z axes in degrees; null for a vector of no length.</summary>
    public (double X, double Y, double Z)? Angles
    {
        get
        {
            double size = Size;
            if (size == 0) return null;
            double To(double c) => Math.Acos(Math.Clamp(c / size, -1, 1)) * 180 / Math.PI;
            return (To(V.X), To(V.Y), To(V.Z));
        }
    }
}

public enum SolidKind : byte { Box, Cylinder, Cone, Sphere, Tube }

/// <summary>
/// One basic solid. A box has a corner at <paramref name="At"/>, a cylinder, cone and tube the middle of their base,
/// and a sphere its middle.
/// </summary>
/// <param name="A">Box: along x. Others: the (outer) radius.</param>
/// <param name="B">Box: along y. Tube: the inner radius.</param>
/// <param name="H">The height.</param>
public sealed record Solid3D(int Line, string Name, SolidKind Kind, double A, double B, double H, Dim Dim, Vec3 At)
{
    public double Volume => Kind switch
    {
        SolidKind.Box => A * B * H,
        SolidKind.Cylinder => Math.PI * A * A * H,
        SolidKind.Cone => Math.PI * A * A * H / 3,
        SolidKind.Sphere => 4 * Math.PI * A * A * A / 3,
        _ => Math.PI * (A * A - B * B) * H,
    };

    /// <summary>All of the outside, with the ends and the inside of a tube.</summary>
    public double Area => Kind switch
    {
        SolidKind.Box => 2 * (A * B + B * H + A * H),
        SolidKind.Cylinder => 2 * Math.PI * A * (A + H),
        SolidKind.Cone => Math.PI * A * (A + Math.Sqrt(A * A + H * H)),
        SolidKind.Sphere => 4 * Math.PI * A * A,
        _ => 2 * Math.PI * (A + B) * (H + A - B),
    };

    public Vec3 Centroid => At + Kind switch
    {
        SolidKind.Box => new Vec3(A / 2, B / 2, H / 2),
        SolidKind.Cone => new Vec3(0, 0, H / 4),
        SolidKind.Sphere => default,
        _ => new Vec3(0, 0, H / 2),
    };
}

/// <summary>
/// The vectors and solids of a 3D picture, read from its text (build 6), one a line: <c>F = 3i + 4j + 5k kN at
/// (0, 0, 2)</c> or <c>(3, 4, 5)</c>, <c>M = r x F</c>, <c>sum</c>, <c>box 2 1 1</c>, <c>cylinder r=1 h=3</c>,
/// <c>cone</c>, <c>sphere</c>, <c>tube R=1 r=0.8 h=2</c>, plain names like <c>a = 2 m</c>, and # notes.
/// </summary>
public sealed class Scene3D
{
    private const string Id = @"[\p{L}_]\w*";
    private static readonly Regex Words = new(@"(?<![\p{L}_])" + Id);
    private static readonly Regex Named = new($@"^(?<name>{Id})\s*=\s*(?<rest>.*)$");
    private static readonly Regex Solid = new(@"^(?<kind>box|cylinder|cone|sphere|tube)\b(?!\s*=)(?<args>.*)$", RegexOptions.IgnoreCase);
    private static readonly Regex Placed = new(@"^(?<body>.*?)\s*\bat\b\s*(?<at>.*)$");
    private static readonly Regex Product = new(@"^(?<a>.+)(?:\s+(?:x|cross)\s+|\s*×\s*)(?<b>.+)$");
    private static readonly Regex Key = new(@"(?<![\w.])(?<key>[A-Za-z])\s*=\s*");
    private static readonly Regex LastDirection = new(@"^(?<body>.*(?<![A-Za-z_])[ijk])\s+(?<unit>[^+\-−]+)$");
    private static readonly Regex Terms = new(@"^\s*(?<first>[+\-−]?\s*[\d.]*\s*\*?\s*[ijk])(?:\s*(?<more>[+\-−]\s*[\d.]*\s*\*?\s*[ijk]))*\s*$");
    private static readonly Regex Number = new(@"^[+\-−]?\s*(?:\d+\.?\d*|\.\d+)$");

    public List<Vector3D> Vectors { get; } = new();
    public List<Solid3D> Solids { get; } = new();
    public List<string> Errors { get; } = new();
    /// <summary>The lines that make a row in the table, vectors first and then solids, also those with a mistake.</summary>
    public List<(int Line, string Name)> VectorRows { get; } = new();
    public List<(int Line, string Name)> SolidRows { get; } = new();

    // ------------------------------------------------------------------ what a line is

    private enum LineKind { Nothing, Plain, Vector, Solid }

    /// <summary>A line taken apart. <c>BodyAt</c> is where the body starts in the line.</summary>
    private readonly record struct Parts(LineKind Kind, string? Name, string Body, int BodyAt, string? At);

    /// <param name="vectors">The vectors named so far; a line that uses one is a vector itself.</param>
    private static Parts Split(string raw, HashSet<string> vectors)
    {
        string line = raw.TrimEnd();
        int start = line.Length - line.TrimStart().Length;
        string text = line[start..];
        if (text.Length == 0 || text[0] == '#') return default;
        string? name = null;
        if (Named.Match(text) is { Success: true } m)
        {
            name = m.Groups["name"].Value;
            start += m.Groups["rest"].Index;
            text = m.Groups["rest"].Value;
        }
        bool solid = Solid.IsMatch(text);
        string? at = null;
        if (Placed.Match(text) is { Success: true } p) (text, at) = (p.Groups["body"].Value, p.Groups["at"].Value.Trim());
        var kind = solid ? LineKind.Solid : at is not null || text.Trim() == "sum" || IsVector(text, vectors) ? LineKind.Vector : LineKind.Plain;
        if (kind == LineKind.Vector && name is not null) vectors.Add(name);
        return new Parts(kind, name, text, start, at);
    }

    private static bool IsVector(string text, HashSet<string> vectors) =>
        Tuple(text) is not null || Words.Matches(text).Any(w => w.Value is "i" or "j" or "k" || vectors.Contains(w.Value));

    /// <summary>The parts of (a, b, c) and what follows the bracket, or null when it isn't one.</summary>
    private static (List<(int Start, string Text)> Parts, string After)? Tuple(string text)
    {
        int open = text.Length - text.TrimStart().Length;
        if (open >= text.Length || text[open] != '(') return null;
        var parts = new List<(int, string)>();
        int depth = 0, from = open + 1;
        for (int i = open; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '(') depth++;
            else if (c == ')') depth--;
            if (depth == 1 && c == ',' || depth == 0)
            {
                parts.Add((from, text[from..i]));
                from = i + 1;
            }
            if (depth == 0) return parts.Count > 1 ? (parts, text[(i + 1)..].Trim()) : null;
        }
        return null;
    }

    /// <summary>How many rows the table under the picture has, from the text alone, so the block's size never depends on the page.</summary>
    public static int Rows(string source)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        int vectors = 0, solids = 0;
        foreach (var raw in Lines(source))
        {
            var kind = Split(raw, names).Kind;
            if (kind == LineKind.Vector) vectors++;
            else if (kind == LineKind.Solid) solids++;
        }
        return Math.Max(1, (vectors > 0 ? vectors + 1 : 0) + (solids > 0 ? solids + 1 : 0));
    }

    private static string[] Lines(string source) => source.Replace("\r\n", "\n").Split('\n');

    /// <summary>The page names one line may read, and the one it defines. A few too many only means drawing once more.</summary>
    internal static Calculator.LineNames NamesOf(string raw)
    {
        var p = Split(raw, new HashSet<string>(StringComparer.Ordinal));
        if (p.Kind == LineKind.Nothing) return Calculator.LineNames.None;
        if (p.Kind == LineKind.Plain) return Calculator.NamesOf(raw);
        string body = p.Kind == LineKind.Solid ? Key.Replace(Solid.Match(p.Body).Groups["args"].Value, " ") : p.Body;
        var uses = Words.Matches(body + " " + p.At).Select(w => w.Value).Where(w => w is not ("i" or "j" or "k")).ToHashSet(StringComparer.Ordinal);
        return new(p.Kind == LineKind.Vector ? p.Name : null, false, uses);
    }

    // ------------------------------------------------------------------ reading

    /// <param name="scope">What the page defined above; names in the text itself win.</param>
    public static Scene3D Parse(string source, Calculator? scope = null)
    {
        var scene = new Scene3D();
        var reader = new Reader(scene, scope?.Clone() ?? new Calculator());
        string[] lines = Lines(source);
        for (int i = 0; i < lines.Length; i++) reader.Read(i, lines[i]);
        reader.Finish();
        if (scene.VectorRows.Count + scene.SolidRows.Count == 0 && scene.Errors.Count == 0)
            scene.Errors.Add("Write a vector, like F = 3i + 4j + 5k, or a solid, like box 2 1 1");
        return scene;
    }

    private readonly record struct Value3(Vec3 V, Dim Dim, double Unit = 1, (Vec3, Vec3)? Cross = null, Vec3? Tail = null);

    private sealed class Reader(Scene3D scene, Calculator calc)
    {
        private readonly HashSet<string> _names = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Vector3D> _vectors = new(StringComparer.Ordinal);
        private readonly HashSet<string> _placedAt = new(StringComparer.Ordinal), _arms = new(StringComparer.Ordinal);
        private readonly List<(int Line, string Name, string? At)> _sums = new();

        public void Read(int n, string raw)
        {
            var p = Split(raw, _names);
            if (p.Kind == LineKind.Nothing) return;
            string row = p.Name ?? (p.Body.Trim() is { Length: < 14 } s ? s : "vector");
            if (p.Kind == LineKind.Vector) scene.VectorRows.Add((n, row));
            else if (p.Kind == LineKind.Solid) scene.SolidRows.Add((n, p.Name ?? Solid.Match(p.Body).Groups["kind"].Value.ToLowerInvariant()));
            try
            {
                if (p.Name is "i" or "j" or "k") throw new CalcException($"{p.Name} is a direction here; pick another name");
                switch (p.Kind)
                {
                    case LineKind.Plain:
                        if (p.Name is null) throw new CalcException("write a vector, like 3i + 4j + 5k, or a solid, like box 2 1 1");
                        if (calc.RunLine(raw).Error is { } error) throw new CalcException(error);
                        break;
                    case LineKind.Solid: scene.Solids.Add(ReadSolid(n, p)); break;
                    case LineKind.Vector when p.Body.Trim() == "sum": _sums.Add((n, row, p.At)); break;
                    default:
                    {
                        var v = Read(p.Body);
                        if (!v.V.Finite) throw new CalcException("this doesn't give a number");
                        bool cross = v.Cross is not null;
                        var vector = new Vector3D(n, row, v.V, v.Dim, p.At is null ? v.Tail ?? default : Place(p.At),
                            cross ? VectorRole.Cross : VectorRole.Given, v.Unit, cross ? default : SlidesOf(p.Body), v.Cross);
                        scene.Vectors.Add(vector);
                        if (p.Name is not null) _vectors[p.Name] = vector;
                        break;
                    }
                }
            }
            catch (CalcException ex) { scene.Errors.Add($"{raw.Trim()}: {ex.Message}"); }
        }

        /// <summary>Marks the positions, then adds up the rest: a sum counts every vector in the text.</summary>
        public void Finish()
        {
            bool others = scene.Vectors.Any(v => v.Role == VectorRole.Given && !IsLength(v.Dim));
            for (int i = 0; i < scene.Vectors.Count; i++)
            {
                var v = scene.Vectors[i];
                if (v.Role == VectorRole.Given && (_placedAt.Contains(v.Name) || _arms.Contains(v.Name) || others && !v.Dim.IsNone && IsLength(v.Dim)))
                    scene.Vectors[i] = v with { Role = VectorRole.Position };
            }
            foreach (var (line, name, at) in _sums)
            {
                try
                {
                    var parts = scene.Vectors.Where(v => v.Role == VectorRole.Given).ToList();
                    if (parts.Count == 0) throw new CalcException("there is nothing to add yet");
                    if (parts.Any(v => v.Dim != parts[0].Dim)) throw new CalcException("the vectors need the same units");
                    var total = parts.Aggregate(default(Vec3), (t, v) => t + v.V);
                    // Components that cancel leave dust behind, which would get a size and a direction.
                    double dust = parts.Max(v => v.Size) * 1e-12;
                    double Clean(double c) => Math.Abs(c) < dust ? 0 : c;
                    total = new Vec3(Clean(total.X), Clean(total.Y), Clean(total.Z));
                    var tail = at is not null ? Place(at) : parts.All(v => v.At == parts[0].At) ? parts[0].At : default;
                    scene.Vectors.Add(new Vector3D(line, name, total, parts[0].Dim, tail, VectorRole.Sum, 1, default));
                }
                catch (CalcException ex) { scene.Errors.Add($"{name}: {ex.Message}"); }
            }
        }

        private static bool IsLength(Dim d) => d.IsNone || d == Meter;

        private Vec3 Place(string text)
        {
            if (text.Length == 0) throw new CalcException("write where, like at (0, 0, 2)");
            if (_vectors.ContainsKey(text)) _placedAt.Add(text);
            if (!IsVector(text, _names)) throw new CalcException("write where, like at (0, 0, 2)");
            var v = Read(text);
            if (!IsLength(v.Dim)) throw new CalcException("a place needs lengths, like (0, 0, 2) m");
            if (!v.V.Finite) throw new CalcException("the place doesn't give a number");
            return v.V;
        }

        // -------------------------------------------------------------- vectors

        private Value3 Read(string text)
        {
            if (Product.Match(text) is { Success: true } m && IsVector(m.Groups["a"].Value, _names) && IsVector(m.Groups["b"].Value, _names))
            {
                string left = m.Groups["a"].Value.Trim();
                Value3 a = Read(left), b = Read(m.Groups["b"].Value);
                // r x F: a name starting with r is an arm, not something to add up.
                if (left.StartsWith('r') && _vectors.ContainsKey(left)) _arms.Add(left);
                var tail = _vectors.TryGetValue(left, out var arm) ? arm.At : (Vec3?)null;
                return new Value3(Vec3.Cross(a.V, b.V), a.Dim * b.Dim, 1, (a.V, b.V), tail);
            }
            return Tuple(text) is { } t ? ReadTuple(t.Parts, t.After) : ReadDirections(text);
        }

        private Value3 ReadTuple(List<(int Start, string Text)> parts, string after)
        {
            if (parts.Count != 3) throw new CalcException("a vector needs three numbers, like (3, 4, 5)");
            var q = parts.Select(p => p.Text.Trim().Length == 0 ? throw new CalcException("a vector needs three numbers, like (3, 4, 5)") : calc.Measure(p.Text)).ToArray();
            var dim = q.Select(c => c.Dim).FirstOrDefault(d => !d.IsNone);
            // A plain 0 fits any unit: (2 m, 0, 0).
            if (q.Any(c => c.Dim != dim && !(c.Dim.IsNone && c.Value == 0))) throw new CalcException("the three numbers need the same units");
            var unit = Quantity.Of(1);
            if (after.Length > 0)
            {
                if (!dim.IsNone || !IsUnit(after)) throw new CalcException($"didn't expect \"{after}\" here");
                unit = calc.Measure(after);
            }
            return new Value3(new Vec3(q[0].Value, q[1].Value, q[2].Value) * unit.Value, dim * unit.Dim, unit.Value);
        }

        /// <summary>
        /// 3i + 4j + 5k, with other vectors, names and units in it: worked out once for each axis, with i, j, k and
        /// the vectors standing for their part along it.
        /// </summary>
        private Value3 ReadDirections(string text)
        {
            if (LastDirection.Match(text) is { Success: true } m && IsUnit(m.Groups["unit"].Value))
            {
                // A unit at the end belongs to all three parts, unless they have their own.
                var plain = Along(m.Groups["body"].Value);
                if (plain.Dim.IsNone)
                {
                    var unit = calc.Measure(m.Groups["unit"].Value);
                    return new Value3(plain.V * unit.Value, unit.Dim, unit.Value);
                }
            }
            return Along(text);
        }

        private Value3 Along(string text)
        {
            var locals = new Dictionary<string, Quantity>(StringComparer.Ordinal);
            Quantity At(double x, double y, double z)
            {
                (locals["i"], locals["j"], locals["k"]) = (Quantity.Of(x), Quantity.Of(y), Quantity.Of(z));
                foreach (var (name, v) in _vectors) locals[name] = new Quantity(v.V.X * x + v.V.Y * y + v.V.Z * z, v.Dim);
                return calc.Measure(text, locals);
            }
            Quantity a = At(1, 0, 0), b = At(0, 1, 0), c = At(0, 0, 1), none = At(0, 0, 0), all = At(2, 2, 2);
            double size = Math.Abs(a.Value) + Math.Abs(b.Value) + Math.Abs(c.Value);
            // Adding a number to a vector, or multiplying two, doesn't give a vector.
            if (none.Value != 0 || !(Math.Abs(all.Value - 2 * (a.Value + b.Value + c.Value)) <= size * 1e-9))
                throw new CalcException("write it like 3i + 4j + 5k");
            return new Value3(new Vec3(a.Value, b.Value, c.Value), a.Dim);
        }

        /// <summary>Whether a text is only units, like kN or kN*m, and none of them is a name on the page.</summary>
        private bool IsUnit(string text) =>
            Regex.IsMatch(text, @"^\s*[A-Za-zμΩ][\w/*·^()μΩ ]*$") &&
            Regex.Matches(text, @"[A-Za-zμΩ]+").All(w => Units.All.ContainsKey(w.Value) && !calc.IsDefined(w.Value) && !_names.Contains(w.Value));

        // -------------------------------------------------------------- solids

        private Solid3D ReadSolid(int n, Parts p)
        {
            var m = Solid.Match(p.Body);
            var kind = Enum.Parse<SolidKind>(m.Groups["kind"].Value, ignoreCase: true);
            string[] wanted = kind switch
            {
                SolidKind.Box => ["a", "b", "h"],
                SolidKind.Sphere => ["r"],
                SolidKind.Tube => ["R", "r", "h"],
                _ => ["r", "h"],
            };
            string example = kind switch
            {
                SolidKind.Box => "box 2 1 1",
                SolidKind.Sphere => "sphere r=1",
                SolidKind.Tube => "tube R=1 r=0.8 h=2",
                _ => $"{kind.ToString().ToLowerInvariant()} r=1 h=3",
            };
            var need = new CalcException($"write it like {example}");
            string args = m.Groups["args"].Value.Trim();
            var given = new Dictionary<string, Quantity>(StringComparer.Ordinal);
            var keys = Key.Matches(args);
            if (keys.Count > 0)
            {
                if (keys[0].Index > 0) throw need;
                for (int i = 0; i < keys.Count; i++)
                {
                    int from = keys[i].Index + keys[i].Length, to = i + 1 < keys.Count ? keys[i + 1].Index : args.Length;
                    string key = keys[i].Groups["key"].Value;
                    var value = calc.Measure(args[from..to].Trim().TrimEnd(','));
                    // A diameter is as good as a radius.
                    if (key is "d" or "D") (key, value) = (key == "d" ? "r" : "R", value with { Value = value.Value / 2 });
                    if (key is "R" && !wanted.Contains("R")) key = "r";
                    if (!wanted.Contains(key) || !given.TryAdd(key, value)) throw need;
                }
            }
            else
            {
                var values = SizesOf(args);
                if (values.Count != wanted.Length) throw need;
                for (int i = 0; i < wanted.Length; i++) given[wanted[i]] = calc.Measure(values[i]);
            }
            if (given.Count != wanted.Length) throw need;

            var q = wanted.Select(w => given[w]).ToArray();
            // box 2 1 1 m: the unit at the end belongs to all of them.
            if (IsLength(q[^1].Dim) && q[..^1].All(v => v.Dim.IsNone) && TrailingUnit(args) is { } unit)
                q = [.. q[..^1].Select(v => new Quantity(v.Value * unit.Value, unit.Dim)), q[^1]];
            if (q.Any(v => !IsLength(v.Dim))) throw new CalcException("the sizes need to be lengths");
            if (q.Any(v => v.Dim != q[0].Dim)) throw new CalcException("the sizes need the same units");
            if (q.Any(v => !(v.Value > 0) || !double.IsFinite(v.Value))) throw new CalcException("the sizes need to be more than 0");
            if (kind == SolidKind.Tube && q[0].Value <= q[1].Value) throw new CalcException("R is the outside, so it needs to be more than r");
            double a = q[0].Value, b = kind is SolidKind.Box or SolidKind.Tube ? q[1].Value : 0, h = kind == SolidKind.Sphere ? 0 : q[^1].Value;
            return new Solid3D(n, p.Name ?? kind.ToString().ToLowerInvariant(), kind, a, b, h, q[0].Dim, p.At is null ? default : Place(p.At));
        }

        private Quantity? TrailingUnit(string args)
        {
            var m = Regex.Match(args, @"(?<![A-Za-z_])([A-Za-zμ]+)\s*$");
            return m.Success && IsUnit(m.Groups[1].Value) ? calc.Measure(m.Groups[1].Value) : null;
        }

        /// <summary>The sizes of "2 1 1", "2 m, 1 m, 1 m" or "2 x 1 x 1". A unit belongs to the number before it.</summary>
        private List<string> SizesOf(string args)
        {
            if (args.Contains(',')) return args.Split(',', StringSplitOptions.TrimEntries).ToList();
            var sizes = new List<string>();
            foreach (var word in args.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (word is "x" or "×") continue;
                if (sizes.Count > 0 && IsUnit(word)) sizes[^1] += " " + word;
                else sizes.Add(word);
            }
            return sizes;
        }
    }

    internal static readonly Dim Meter = Units.All["m"].Dim;

    // ------------------------------------------------------------------ writing a dragged tip back

    /// <summary>Which components of a vector's text are plain written numbers.</summary>
    private static (bool, bool, bool) SlidesOf(string body)
    {
        if (Tuple(body) is { Parts: { Count: 3 } parts })
            return (Number.IsMatch(parts[0].Text.Trim()), Number.IsMatch(parts[1].Text.Trim()), Number.IsMatch(parts[2].Text.Trim()));
        bool all = Written(body) is not null;
        return (all, all, all);
    }

    /// <summary>The numbers of a body like 3i - 4j + k, or null when it has anything else in it. Its length leaves out a unit at the end.</summary>
    private static (double[] V, int Length)? Written(string body)
    {
        string text = LastDirection.Match(body) is { Success: true } u ? u.Groups["body"].Value : body.TrimEnd();
        if (Terms.Match(text) is not { Success: true } m) return null;
        var v = new double[3];
        foreach (var term in m.Groups["more"].Captures.Prepend(m.Groups["first"]).Select(c => c.Value.Replace(" ", "").Replace("*", "").Replace('−', '-')))
        {
            string number = term[..^1];
            double c = number switch { "" or "+" => 1, "-" => -1, _ => double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : double.NaN };
            if (double.IsNaN(c)) return null;
            v[term[^1] - 'i'] += c;
        }
        return (v, text.Length);
    }

    /// <summary>The text with one component of a vector replaced. <paramref name="value"/> is in the unit it is written in.</summary>
    public static string WithComponent(string source, Vector3D vector, int axis, double value)
    {
        string[] lines = source.Replace("\r\n", "\n").Split('\n');
        var names = new HashSet<string>(StringComparer.Ordinal);
        var p = default(Parts);
        for (int i = 0; i <= vector.Line; i++) p = Split(lines[i], names);
        string line = lines[vector.Line], body = p.Body, written = Text(value);
        if (Tuple(body) is { Parts: { Count: 3 } parts })
        {
            var (start, old) = parts[axis];
            int lead = old.Length - old.TrimStart().Length;
            body = body[..(start + lead)] + written + body[(start + old.TrimEnd().Length)..];
        }
        else if (Written(body) is { } was)
        {
            was.V[axis] = value;
            var terms = new System.Text.StringBuilder();
            for (int i = 0; i < 3; i++)
            {
                if (was.V[i] == 0) continue;
                string size = Math.Abs(was.V[i]) == 1 ? "" : Text(Math.Abs(was.V[i]));
                terms.Append(terms.Length == 0 ? was.V[i] < 0 ? "-" : "" : was.V[i] < 0 ? " - " : " + ").Append(size).Append("ijk"[i]);
            }
            body = (terms.Length == 0 ? "0i" : terms.ToString()) + body[was.Length..];
        }
        else return source;
        lines[vector.Line] = line[..p.BodyAt] + body + line[(p.BodyAt + p.Body.Length)..];
        return string.Join('\n', lines);
    }

    private static string Text(double v) => Math.Round(v, 10).ToString("0.##########", CultureInfo.InvariantCulture);
}
