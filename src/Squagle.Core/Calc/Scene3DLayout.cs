using System.Numerics;
using Squagle.Pages;

namespace Squagle.Calc;

/// <summary>What a line, face or word of a 3D picture is, so the app can pick its colour.</summary>
public enum Tone : byte { Axis, Drop, Position, Vector, Cross, Sum, Edge, Hidden, Face, FaceLight, Dimension, Guide, Handle, Old }

public enum Dash : byte { None, Dots, Dashes }

/// <summary>One thing to draw, in the block's own coordinates.</summary>
public abstract record Mark3D(Tone Tone);
public sealed record Line3D(Vector2[] Points, Tone Tone, float Width, Dash Dash = Dash.None) : Mark3D(Tone);
public sealed record Fill3D(Vector2[] Points, Tone Tone) : Mark3D(Tone);
public sealed record Word3D(string Text, Vector2 At, Tone Tone) : Mark3D(Tone);

/// <summary>
/// How space fits the picture: the point in its middle, its scale, and how long arrows with units of their own are
/// drawn. Kept while a tip is dragged, so the picture doesn't grow under the pen.
/// </summary>
public sealed class Frame3D
{
    /// <summary>The radius of the ball that holds everything, whichever way it is turned.</summary>
    private const float Radius = 5 * PageGeometry.GridSpacing;

    private readonly Dictionary<Dim, double> _arrows = new();

    public Vec3 Middle { get; }
    /// <summary>Block units for one unit of length at zoom 1.</summary>
    public double Scale { get; }
    /// <summary>The longest side of what is in the picture, in space.</summary>
    public double Extent { get; }
    /// <summary>Where each axis starts and ends, in space.</summary>
    public Vec3 AxisFrom { get; }
    public Vec3 AxisTo { get; }

    private Frame3D(IReadOnlyList<Scene3D> scenes)
    {
        var vectors = scenes.SelectMany(s => s.Vectors).ToList();
        var fixedPoints = scenes.SelectMany(s => s.Solids).SelectMany(Corners).Concat(vectors.Select(v => v.At)).ToList();
        // Lengths and plain numbers are drawn as they are; forces and moments get a scale of their own.
        fixedPoints.AddRange(vectors.Where(v => InSpace(v.Dim)).Select(v => v.At + v.V));
        double space = Span([default, .. fixedPoints]);
        foreach (var group in vectors.Where(v => !InSpace(v.Dim)).GroupBy(v => v.Dim))
        {
            double longest = group.Max(v => v.Size);
            _arrows[group.Key] = longest > 0 ? (space > 0 ? 0.8 * space : 1) / longest : 1;
        }

        var points = new List<Vec3> { default };
        points.AddRange(fixedPoints);
        points.AddRange(vectors.Select(Tip));
        Extent = Span(points) is > 0 and var span ? span : 1;
        double From(int axis) => Math.Min(0, points.Min(p => p[axis])) is < 0 and var lo ? lo - 0.05 * Extent : 0;
        double To(int axis) => Math.Max(points.Max(p => p[axis]) + 0.12 * Extent, 0.35 * Extent);
        AxisFrom = new(From(0), From(1), From(2));
        AxisTo = new(To(0), To(1), To(2));
        Middle = (AxisFrom + AxisTo) * 0.5;
        for (int axis = 0; axis < 3; axis++)
        {
            points.Add(default(Vec3).With(axis, AxisFrom[axis]));
            points.Add(default(Vec3).With(axis, AxisTo[axis]));
        }
        double reach = points.Max(p => (p - Middle).Length);
        Scale = Radius / reach;
    }

    /// <summary>A frame that holds one scene, or two to compare.</summary>
    public static Frame3D Around(params Scene3D[] scenes) => new(scenes);

    private static bool InSpace(Dim d) => d.IsNone || d == Scene3D.Meter;

    private static double Span(IReadOnlyList<Vec3> p) =>
        Enumerable.Range(0, 3).Max(axis => p.Max(v => v[axis]) - p.Min(v => v[axis]));

    private static IEnumerable<Vec3> Corners(Solid3D s)
    {
        var (lo, hi) = s.Kind switch
        {
            SolidKind.Box => (default(Vec3), new Vec3(s.A, s.B, s.H)),
            SolidKind.Sphere => (new Vec3(-s.A, -s.A, -s.A), new Vec3(s.A, s.A, s.A)),
            _ => (new Vec3(-s.A, -s.A, 0), new Vec3(s.A, s.A, s.H)),
        };
        for (int i = 0; i < 8; i++)
            yield return s.At + new Vec3((i & 1) == 0 ? lo.X : hi.X, (i & 2) == 0 ? lo.Y : hi.Y, (i & 4) == 0 ? lo.Z : hi.Z);
    }

    /// <summary>Length in space of one unit of an arrow.</summary>
    public double ArrowScale(Dim d) => InSpace(d) ? 1 : _arrows.GetValueOrDefault(d, 1);

    public Vec3 Tip(Vector3D v) => v.At + v.V * ArrowScale(v.Dim);

    public Vector2 At(View3D view, Vec3 p) => Graph3DLayout.Centre + view.Project(((p - Middle) * Scale).ToVector3());
}

/// <summary>
/// The lines, faces and words of a 3D picture of vectors and solids, and the ruled table under it (build 6). All of it
/// is worked out here; the app only puts it on the sheet.
/// </summary>
public static class Scene3DLayout
{
    private const float G = PageGeometry.GridSpacing;
    public const float Width = Graph3DLayout.Width, PictureHeight = Graph3DLayout.PictureHeight, Row = G;
    private const int Round = 48; // sides of a drawn circle

    public static float HeightFor(string source) => PictureHeight + Scene3D.Rows(source) * Row;

    // ------------------------------------------------------------------ the picture

    /// <param name="old">The scene before a number was tried: its arrows and edges stay as dashed lines.</param>
    /// <param name="awake">Shows the grips on tips that can be dragged.</param>
    /// <param name="held">The tip being dragged and its axis (-1 before one is picked).</param>
    public static List<Mark3D> Picture(Scene3D scene, View3D view, Frame3D frame, Scene3D? old = null, bool awake = false, (int Line, int Axis)? held = null)
    {
        var marks = new List<Mark3D>();
        Axes(marks, view, frame);
        if (old is not null)
        {
            foreach (var s in old.Solids)
                foreach (var (points, hidden) in Edges(s, view).Where(e => !e.Hidden)) Path(marks, view, frame, points, Tone.Old, 1, Dash.Dashes);
            foreach (var v in old.Vectors) Path(marks, view, frame, [v.At, frame.Tip(v)], Tone.Old, 1.2f, Dash.Dashes);
        }
        foreach (var s in scene.Solids.OrderByDescending(s => view.Depth(s.Centroid.ToVector3()))) Draw(marks, s, view, frame);
        foreach (var v in scene.Vectors.Where(v => v.Role is VectorRole.Given or VectorRole.Sum)) Drops(marks, v, view, frame);
        foreach (var v in scene.Vectors) Arrow(marks, v, view, frame, awake);
        if (held is { Axis: >= 0 } h && scene.Vectors.FirstOrDefault(v => v.Line == h.Line) is { } moving)
        {
            var tip = frame.Tip(moving);
            var along = default(Vec3).With(h.Axis, 0.6 * frame.Extent);
            Path(marks, view, frame, [tip - along, tip + along], Tone.Guide, 1, Dash.Dashes);
            marks.Add(new Word3D($"{"xyz"[h.Axis]} = {Show(new Quantity(moving.V[h.Axis], moving.Dim))}", new Vector2(3 * G, 0.8f * G), Tone.Guide));
        }
        return marks;
    }

    private static void Path(List<Mark3D> marks, View3D view, Frame3D frame, IEnumerable<Vec3> points, Tone tone, float width, Dash dash = Dash.None) =>
        marks.Add(new Line3D(points.Select(p => frame.At(view, p)).ToArray(), tone, width, dash));

    private static void Axes(List<Mark3D> marks, View3D view, Frame3D frame)
    {
        for (int axis = 0; axis < 3; axis++)
        {
            var from = default(Vec3).With(axis, frame.AxisFrom[axis]);
            var to = default(Vec3).With(axis, frame.AxisTo[axis]);
            Path(marks, view, frame, [from, to], Tone.Axis, 1);
            Vector2 a = frame.At(view, from), b = frame.At(view, to);
            if (Vector2.Distance(a, b) < G) continue; // seen end on
            Head(marks, a, b, Tone.Axis, 0.35f * G);
            marks.Add(new Word3D("xyz"[axis].ToString(), b + Vector2.Normalize(b - a) * 0.55f * G, Tone.Axis));
        }
    }

    /// <summary>Dotted lines from the tip down to the level of the tail, and from there to lines along x and y: the axes for an arrow from the origin.</summary>
    private static void Drops(List<Mark3D> marks, Vector3D v, View3D view, Frame3D frame)
    {
        Vec3 tail = v.At, tip = frame.Tip(v), foot = tip with { Z = tail.Z };
        double least = 1e-6 * frame.Extent;
        bool x = Math.Abs(tip.X - tail.X) > least, y = Math.Abs(tip.Y - tail.Y) > least, z = Math.Abs(tip.Z - tail.Z) > least;
        void Dotted(params Vec3[] p) => Path(marks, view, frame, p, Tone.Drop, 1, Dash.Dots);
        if (z && (x || y)) Dotted(tip, foot);
        if (x && y)
        {
            Dotted(tail with { X = tip.X }, foot, tail with { Y = tip.Y });
            if (z) Dotted(tail, foot);
        }
        // Away from the origin there is no axis to reach, so the box is closed at the tail.
        if (tail != default && (x || y)) Dotted(tail with { X = tip.X }, tail, tail with { Y = tip.Y });
    }

    private static Tone ToneOf(VectorRole role) => role switch
    {
        VectorRole.Position => Tone.Position,
        VectorRole.Cross => Tone.Cross,
        VectorRole.Sum => Tone.Sum,
        _ => Tone.Vector,
    };

    private static void Arrow(List<Mark3D> marks, Vector3D v, View3D view, Frame3D frame, bool awake)
    {
        var tone = ToneOf(v.Role);
        Vec3 tip3 = frame.Tip(v);
        Vector2 tail = frame.At(view, v.At), tip = frame.At(view, tip3);
        float length = Vector2.Distance(tail, tip);
        var dir = length > 0.5f ? (tip - tail) / length : -Vector2.UnitY;
        marks.Add(new Line3D([tail, tip - dir * MathF.Min(length, 0.4f * G)], tone, v.Role == VectorRole.Position ? 1.4f : 2));
        if (length > 2)
        {
            Head(marks, tail, tip, tone, 0.6f * G);
            // A moment has two heads.
            if (v.CrossOf is not null && v.Dim == MomentDim && length > 1.4f * G) Head(marks, tail, tip - dir * 0.5f * G, tone, 0.6f * G);
        }
        if (v.CrossOf is { } of) RightAngles(marks, v, of, view, frame, tone);
        marks.Add(new Word3D(v.Name, tip + dir * 0.7f * G + new Vector2(0, MathF.Abs(dir.Y) < 0.3f ? -0.35f * G : 0), tone));
        if (!awake || !v.HasTip) return;
        const float half = 0.18f * G;
        marks.Add(new Fill3D([tip + new Vector2(-half, -half), tip + new Vector2(half, -half), tip + new Vector2(half, half), tip + new Vector2(-half, half)], Tone.Handle));
    }

    private static readonly Dim MomentDim = Units.All["N"].Dim * Units.All["m"].Dim;

    /// <summary>The square corner between a cross product and each of its two vectors that starts at the same place.</summary>
    private static void RightAngles(List<Mark3D> marks, Vector3D m, (Vec3 A, Vec3 B) of, View3D view, Frame3D frame, Tone tone)
    {
        if (m.Size == 0) return;
        double side = Math.Min(0.09 * frame.Extent, 0.5 * m.Size * frame.ArrowScale(m.Dim));
        var up = m.V * (side / m.Size);
        foreach (var v in new[] { of.A, of.B })
        {
            var along = v * (side / v.Length);
            Path(marks, view, frame, [m.At + along, m.At + along + up, m.At + up], tone, 1);
        }
    }

    private static void Head(List<Mark3D> marks, Vector2 tail, Vector2 tip, Tone tone, float size)
    {
        var d = tip - tail;
        float length = d.Length();
        if (length < 1) return;
        d /= length;
        size = MathF.Min(size, length);
        var side = new Vector2(-d.Y, d.X) * size * 0.32f;
        marks.Add(new Fill3D([tip, tip - d * size + side, tip - d * size - side], tone));
    }

    // ------------------------------------------------------------------ solids

    private static void Draw(List<Mark3D> marks, Solid3D s, View3D view, Frame3D frame)
    {
        var edges = Edges(s, view);
        foreach (var (points, _) in edges.Where(e => e.Hidden)) Path(marks, view, frame, points, Tone.Hidden, 1, Dash.Dashes);
        foreach (var (points, light) in Faces(s, view))
            marks.Add(new Fill3D(points.Select(p => frame.At(view, p)).ToArray(), light ? Tone.FaceLight : Tone.Face));
        foreach (var (points, _) in edges.Where(e => !e.Hidden)) Path(marks, view, frame, points, Tone.Edge, 1.6f);
        Sizes(marks, s, view, frame);
    }

    private static Vec3 Rim(Solid3D s, double radius, double angle, double z) =>
        s.At + new Vec3(radius * Math.Cos(angle), radius * Math.Sin(angle), z);

    private static Vec3[] Arc(Solid3D s, double radius, double from, double to, double z)
    {
        int n = Math.Max(2, (int)Math.Ceiling(Round * Math.Abs(to - from) / (2 * Math.PI)));
        return Enumerable.Range(0, n + 1).Select(i => Rim(s, radius, from + (to - from) * i / n, z)).ToArray();
    }

    /// <summary>
    /// The part of a cylinder's or cone's side that faces the reader, as two angles; null for a cone seen from so high
    /// that all of its side does.
    /// </summary>
    private static (double From, double To)? Facing(Solid3D s, View3D view)
    {
        double ax = view.Depth(Vector3.UnitX), ay = view.Depth(Vector3.UnitY), az = view.Depth(Vector3.UnitZ);
        double slope = s.Kind == SolidKind.Cone ? s.A / s.H : 0;
        double c = -slope * az / Math.Sqrt(ax * ax + ay * ay);
        if (c >= 1) return null;
        double away = Math.Atan2(ay, ax), half = Math.Acos(c);
        return (away + half, away + 2 * Math.PI - half);
    }

    /// <summary>The edges, and whether each is behind the solid. The picture is always seen from above, so tops show and bases don't.</summary>
    internal static List<(Vec3[] Points, bool Hidden)> Edges(Solid3D s, View3D view)
    {
        var edges = new List<(Vec3[], bool)>();
        const double turn = 2 * Math.PI;
        switch (s.Kind)
        {
            case SolidKind.Box:
            {
                var c = BoxCorners(s);
                bool farX = view.Depth(Vector3.UnitX) > 0, farY = view.Depth(Vector3.UnitY) > 0;
                // The corner nobody sees: furthest along x and y, on the floor. Its three edges are hidden.
                int unseen = (farX ? 1 : 0) + (farY ? 2 : 0);
                for (int i = 0; i < 8; i++)
                    foreach (int bit in new[] { 1, 2, 4 })
                        if ((i & bit) == 0) edges.Add(([c[i], c[i | bit]], i == unseen || (i | bit) == unseen));
                break;
            }
            case SolidKind.Sphere:
            {
                // The outline, and the equator with its far half hidden.
                Vec3 right = new(view.Right.X, view.Right.Y, view.Right.Z), up = new(view.Up.X, view.Up.Y, view.Up.Z);
                edges.Add((Enumerable.Range(0, Round + 1).Select(i => turn * i / Round)
                    .Select(a => s.At + right * (s.A * Math.Cos(a)) + up * (s.A * Math.Sin(a))).ToArray(), false));
                double away = Math.Atan2(view.Depth(Vector3.UnitY), view.Depth(Vector3.UnitX));
                edges.Add((Arc(s, s.A, away + Math.PI / 2, away + 3 * Math.PI / 2, 0), false));
                edges.Add((Arc(s, s.A, away - Math.PI / 2, away + Math.PI / 2, 0), true));
                break;
            }
            default:
            {
                bool cone = s.Kind == SolidKind.Cone;
                var apex = s.At + new Vec3(0, 0, s.H);
                if (Facing(s, view) is { } f)
                {
                    edges.Add((Arc(s, s.A, f.From, f.To, 0), false));
                    edges.Add((Arc(s, s.A, f.To, f.From + turn, 0), true));
                    foreach (double a in new[] { f.From, f.To }) edges.Add(([Rim(s, s.A, a, 0), cone ? apex : Rim(s, s.A, a, s.H)], false));
                }
                else
                {
                    edges.Add((Arc(s, s.A, 0, turn, 0), false));
                }
                if (!cone) edges.Add((Arc(s, s.A, 0, turn, s.H), false));
                if (s.Kind == SolidKind.Tube)
                {
                    edges.Add((Arc(s, s.B, 0, turn, s.H), false));
                    foreach (double a in new[] { Facing(s, view)!.Value.From, Facing(s, view)!.Value.To })
                        edges.Add(([Rim(s, s.B, a, 0), Rim(s, s.B, a, s.H)], true));
                    InnerRim(edges, s, view);
                }
                break;
            }
        }
        return edges;
    }

    /// <summary>The bottom of a tube's hole, seen only where it shows through the top.</summary>
    private static void InnerRim(List<(Vec3[], bool)> edges, Solid3D s, View3D view)
    {
        double ax = view.Depth(Vector3.UnitX), ay = view.Depth(Vector3.UnitY), az = view.Depth(Vector3.UnitZ);
        bool Shows(double angle)
        {
            // Along the line towards the reader, up to the level of the top.
            double k = s.H / az, x = s.B * Math.Cos(angle) + ax * k, y = s.B * Math.Sin(angle) + ay * k;
            return x * x + y * y < s.B * s.B;
        }
        const double step = 2 * Math.PI / Round;
        int from = 0;
        bool shows = Shows(step / 2);
        for (int i = 1; i <= Round; i++)
        {
            bool next = i < Round && Shows((i + 0.5) * step);
            if (i < Round && next == shows) continue;
            edges.Add((Arc(s, s.B, from * step, i * step, 0), !shows));
            (from, shows) = (i, next);
        }
    }

    private static Vec3[] BoxCorners(Solid3D s) => Enumerable.Range(0, 8)
        .Select(i => s.At + new Vec3((i & 1) == 0 ? 0 : s.A, (i & 2) == 0 ? 0 : s.B, (i & 4) == 0 ? 0 : s.H)).ToArray();

    /// <summary>The faces that can be seen; the top is lighter.</summary>
    private static IEnumerable<(Vec3[] Points, bool Light)> Faces(Solid3D s, View3D view)
    {
        const double turn = 2 * Math.PI;
        switch (s.Kind)
        {
            case SolidKind.Box:
            {
                var c = BoxCorners(s);
                int x = view.Depth(Vector3.UnitX) > 0 ? 0 : 1, y = view.Depth(Vector3.UnitY) > 0 ? 0 : 2;
                yield return ([c[x], c[x | 2], c[x | 6], c[x | 4]], false);
                yield return ([c[y], c[y | 1], c[y | 5], c[y | 4]], false);
                yield return ([c[4], c[5], c[7], c[6]], true);
                break;
            }
            case SolidKind.Sphere:
                yield return (Edges(s, view)[0].Points, false);
                break;
            case SolidKind.Cone:
                yield return (Facing(s, view) is { } g ? [.. Arc(s, s.A, g.From, g.To, 0), s.At + new Vec3(0, 0, s.H)] : Arc(s, s.A, 0, turn, 0), false);
                break;
            default:
            {
                var f = Facing(s, view)!.Value;
                yield return ([.. Arc(s, s.A, f.From, f.To, 0), .. Arc(s, s.A, f.To, f.From, s.H)], false);
                // A tube's top is a ring: around the outside, then back around the hole.
                yield return (s.Kind == SolidKind.Tube ? [.. Arc(s, s.A, 0, turn, s.H), .. Arc(s, s.B, turn, 0, s.H)] : Arc(s, s.A, 0, turn, s.H), true);
                break;
            }
        }
    }

    /// <summary>The sizes, on lines beside the solid; the words are always level, whichever way it is turned.</summary>
    private static void Sizes(List<Mark3D> marks, Solid3D s, View3D view, Frame3D frame)
    {
        string Text(double v) => Show(new Quantity(v, s.Dim));

        void Beside(Vec3 a, Vec3 b, Vector2 outward, string text)
        {
            Vector2 from = frame.At(view, a), to = frame.At(view, b);
            if (Vector2.Distance(from, to) < 0.8f * G || outward.Length() < 1e-3f) return; // seen end on
            outward = Vector2.Normalize(outward);
            var off = outward * 0.6f * G;
            marks.Add(new Line3D([from + off * 0.25f, from + off * 1.25f], Tone.Dimension, 1));
            marks.Add(new Line3D([to + off * 0.25f, to + off * 1.25f], Tone.Dimension, 1));
            Between(from + off, to + off);
            marks.Add(new Word3D(text, (from + to) / 2 + off + outward * (0.6f + 0.25f * MathF.Abs(outward.X) * text.Length * 0.6f) * G, Tone.Dimension));
        }

        void Between(Vector2 from, Vector2 to)
        {
            marks.Add(new Line3D([from, to], Tone.Dimension, 1));
            Head(marks, from, to, Tone.Dimension, 0.35f * G);
            Head(marks, to, from, Tone.Dimension, 0.35f * G);
        }

        void Radius(Vec3 middle, double radius, double angle, string text, bool inside = false)
        {
            var rim = middle + new Vec3(radius * Math.Cos(angle), radius * Math.Sin(angle), 0);
            Vector2 from = frame.At(view, middle), to = frame.At(view, rim);
            if (Vector2.Distance(from, to) < 0.4f * G) return;
            marks.Add(new Line3D([from, to], Tone.Dimension, 1));
            Head(marks, from, to, Tone.Dimension, 0.35f * G);
            // Outside the rim, where no edge or axis runs through it.
            marks.Add(new Word3D(text, inside ? (from + to) / 2 + new Vector2(0, -0.45f * G) : to + new Vector2((0.5f + 0.17f * text.Length) * G, 0), Tone.Dimension));
        }

        double right = view.Turn * Math.PI / 180; // the direction in the floor that runs to the right on the picture
        var h = new Vec3(0, 0, s.H);
        switch (s.Kind)
        {
            case SolidKind.Box:
            {
                var c = BoxCorners(s);
                int nearX = view.Depth(Vector3.UnitX) > 0 ? 0 : 1, nearY = view.Depth(Vector3.UnitY) > 0 ? 0 : 2;
                Beside(c[nearY], c[nearY | 1], view.Project(new Vector3(0, nearY == 0 ? -1 : 1, 0)), Text(s.A));
                Beside(c[nearX], c[nearX | 2], view.Project(new Vector3(nearX == 0 ? -1 : 1, 0, 0)), Text(s.B));
                int left = Enumerable.Range(0, 4).MinBy(i => frame.At(view, c[i]).X);
                Beside(c[left], c[left | 4], -Vector2.UnitX, Text(s.H));
                break;
            }
            case SolidKind.Sphere:
                Radius(s.At, s.A, right, "r " + Text(s.A));
                break;
            case SolidKind.Cone:
                Radius(s.At, s.A, right, "r " + Text(s.A));
                Beside(Rim(s, s.A, right + Math.PI, 0), Rim(s, s.A, right + Math.PI, s.H), -Vector2.UnitX, Text(s.H));
                break;
            default:
                Radius(s.At + h, s.A, right, (s.Kind == SolidKind.Tube ? "R " : "r ") + Text(s.A));
                if (s.Kind == SolidKind.Tube) Radius(s.At + h, s.B, right + Math.PI, "r " + Text(s.B), inside: true);
                Beside(Rim(s, s.A, right + Math.PI, 0), Rim(s, s.A, right + Math.PI, s.H), -Vector2.UnitX, Text(s.H));
                break;
        }
    }

    // ------------------------------------------------------------------ the table

    /// <summary>Where the columns of the vector rows and of the solid rows start.</summary>
    private static readonly float[] VectorColumns = [0, 4 * G, 9 * G, 12 * G, 15 * G], SolidColumns = [0, 4 * G, 8 * G, 12 * G];

    /// <summary>One cell of the table; <see cref="Room"/> is how wide its text may be.</summary>
    public readonly record struct Cell(string Text, float X, float Room, int Row, bool Heading, VectorRole Role);

    /// <summary>The names, sizes and angles of the vectors, then the volumes, areas and centroids of the solids.</summary>
    public static List<Cell> Table(Scene3D scene)
    {
        var cells = new List<Cell>();
        int row = 0;
        void Add(float[] columns, bool heading, VectorRole role, params string[] texts)
        {
            for (int i = 0; i < texts.Length; i++)
                cells.Add(new Cell(texts[i], columns[i], (i + 1 < columns.Length ? columns[i + 1] : Width) - columns[i], row, heading, role));
            row++;
        }
        if (scene.VectorRows.Count > 0)
        {
            Add(VectorColumns, true, default, "Vector", "Size", "to x", "to y", "to z");
            foreach (var (line, name) in scene.VectorRows)
            {
                if (scene.Vectors.FirstOrDefault(v => v.Line == line) is not { } v) { Add(VectorColumns, false, default, name, "?"); continue; }
                string size = Show(new Quantity(v.Size, v.Dim));
                if (v.Angles is { } a) Add(VectorColumns, false, v.Role, name, size, Angle(a.X), Angle(a.Y), Angle(a.Z));
                else Add(VectorColumns, false, v.Role, name, size);
            }
        }
        if (scene.SolidRows.Count > 0)
        {
            Add(SolidColumns, true, default, "Solid", "Volume", "Surface", "Centroid");
            foreach (var (line, name) in scene.SolidRows)
            {
                if (scene.Solids.FirstOrDefault(s => s.Line == line) is not { } s) { Add(SolidColumns, false, default, name, "?"); continue; }
                Add(SolidColumns, false, default, name, Show(new Quantity(s.Volume, s.Dim.Pow(3))), Show(new Quantity(s.Area, s.Dim.Pow(2))), Show(s.Centroid, s.Dim));
            }
        }
        return cells;
    }

    private static string Angle(double degrees) => degrees.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "°";

    /// <summary>Three significant figures, with or without a unit.</summary>
    public static string Show(Quantity q) => q.Dim.IsNone ? Units.Sig3(q.Value) : Units.Format(q);

    /// <summary>A point as (1, 0.5, 0.5) m, in the unit its largest number is shown in.</summary>
    public static string Show(Vec3 p, Dim dim)
    {
        double largest = Math.Max(Math.Abs(p.X), Math.Max(Math.Abs(p.Y), Math.Abs(p.Z)));
        string unit = dim.IsNone ? "" : Units.Format(new Quantity(largest, dim)).Split(' ')[^1];
        double scale = unit.Length > 0 && Units.All.TryGetValue(unit, out var u) ? u.Value : 1;
        return $"({Units.Sig3(p.X / scale)}, {Units.Sig3(p.Y / scale)}, {Units.Sig3(p.Z / scale)}) {unit}".TrimEnd();
    }

    /// <summary>What a screen reader hears of a vector or the whole picture.</summary>
    public static string Say(Vector3D v)
    {
        string angles = v.Angles is { } a ? $", {Angle(a.X)} to x, {Angle(a.Y)} to y, {Angle(a.Z)} to z" : "";
        double u = v.Unit;
        return $"{v.Name}, x {Units.Sig3(v.V.X / u)}, y {Units.Sig3(v.V.Y / u)}, z {Units.Sig3(v.V.Z / u)}, size {Show(new Quantity(v.Size, v.Dim))}{angles}";
    }

    public static string Say(Scene3D scene) => string.Join(". ",
        scene.Vectors.Select(Say).Concat(scene.Solids.Select(s =>
            $"{s.Name}, volume {Show(new Quantity(s.Volume, s.Dim.Pow(3)))}, surface {Show(new Quantity(s.Area, s.Dim.Pow(2)))}, centroid {Show(s.Centroid, s.Dim)}"))
        .Concat(scene.Errors.Take(1).Select(e => "Worth another look: " + e)));

    // ------------------------------------------------------------------ dragging a tip

    /// <summary>The vector whose tip is under a point of the block, or null.</summary>
    public static Vector3D? TipAt(Scene3D scene, View3D view, Frame3D frame, Vector2 at, float within) =>
        scene.Vectors.Where(v => v.HasTip).Select(v => (v, d: Vector2.Distance(frame.At(view, frame.Tip(v)), at)))
            .Where(t => t.d <= within).OrderBy(t => t.d).Select(t => t.v).FirstOrDefault();

    /// <summary>The axis a drag follows best, of those that can change; -1 when none shows enough of itself.</summary>
    public static int AxisOf(Vector3D v, View3D view, Vector2 moved)
    {
        int best = -1;
        float most = 0;
        for (int axis = 0; axis < 3; axis++)
        {
            var d = view.Project(default(Vec3).With(axis, 1).ToVector3()) / view.Zoom;
            if (!v.CanSlide(axis) || d.Length() < 0.15f) continue;
            float along = MathF.Abs(Vector2.Dot(Vector2.Normalize(d), moved));
            if (along > most) (best, most) = (axis, along);
        }
        return best;
    }

    /// <summary>A step for components, in the unit they are written in: 1 or 5 times a power of ten, about a fiftieth of the picture.</summary>
    public static double StepOf(Vector3D v, Frame3D frame)
    {
        double least = frame.Extent / frame.ArrowScale(v.Dim) / v.Unit / 50;
        double ten = Math.Pow(10, Math.Floor(Math.Log10(least)));
        return least <= ten * 1.0001 ? ten : least <= 5 * ten ? 5 * ten : 10 * ten;
    }

    /// <summary>The component along an axis, in its written unit, after the tip slid over the picture by <paramref name="moved"/>.</summary>
    public static double Slid(Vector3D v, int axis, View3D view, Frame3D frame, Vector2 moved)
    {
        var one = view.Project((default(Vec3).With(axis, frame.Scale * frame.ArrowScale(v.Dim) * v.Unit)).ToVector3());
        double value = v.V[axis] / v.Unit + Vector2.Dot(moved, one) / one.LengthSquared(), step = StepOf(v, frame);
        return Math.Round(Math.Round(value / step) * step, 10);
    }
}
