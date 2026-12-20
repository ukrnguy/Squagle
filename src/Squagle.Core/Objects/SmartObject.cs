using System.Numerics;
using System.Text;
using System.Text.Json;
using Squagle.Precision;

namespace Squagle.Objects;

public enum DashStyle { Solid, Dashed, Dotted, CentreLine }
public enum FillStyle { None, Solid, Hatch }

/// <summary>How a smart object is drawn, beyond the stroke's own colour and width.</summary>
/// <remarks>
/// <see cref="Construction"/> (v0.17): a faint helper line (a centre line, a guide sketched before the real shape),
/// drawn thin and dashed; exports leave it out unless the Export PDF dialog's switch includes it.
/// </remarks>
public sealed record SmartStyle(DashStyle Dash = DashStyle.Solid, FillStyle Fill = FillStyle.None, uint FillColor = 0,
    bool ArrowStart = false, bool ArrowEnd = false, bool Construction = false)
{
    public static readonly SmartStyle Default = new();
}

/// <summary>
/// A saved constraint. Coincident: this object's <see cref="Port"/> sits on <see cref="OtherPort"/> of
/// <see cref="Other"/>. OnCurve: this object's port lies on the other object's outline (OtherPort is empty).
/// Fixed values (length, radius, angle) hold <see cref="Value"/> and have no other object.
/// </summary>
public enum LinkKind { Coincident = 1, OnCurve = 2, FixedLength = 3, FixedRadius = 4, FixedAngle = 5 }

public sealed record SmartLink(LinkKind Kind, string Port, Guid Other, string OtherPort = "", float Value = 0);

/// <summary>
/// Everything that isn't plain ink or a typed block: a snapped shape, a curve, later library parts, dimensions and
/// plots. It keeps exact parameters (<see cref="Geometry"/>), not points, so it is never re-guessed from its outline.
/// <see cref="Id"/> stays the same when the object is edited (the stroke holding it is replaced), so constraints
/// that name it keep working through edits and undo.
/// </summary>
public sealed record SmartObject(Guid Id, string Kind, ShapeFit Geometry, SmartStyle Style, IReadOnlyList<SmartLink> Links,
    IReadOnlyList<string> Locks, string? Role = null, GraphSpec? Graph = null, CurveSpec? Curve = null)
{
    /// <summary>Kind of a merged outline (union, subtract, intersect): no vertex handles, area in the Inspector.</summary>
    public const string MergedKind = "region.merged";

    public static SmartObject For(ShapeFit geometry) =>
        new(Guid.NewGuid(), Registry.KindOf(geometry.Kind), geometry, SmartStyle.Default, [], []);

    /// <summary>The same object (same id and constraints) with new geometry.</summary>
    public SmartObject WithGeometry(ShapeFit g)
    {
        var o = this with { Geometry = g, Kind = Graph is not null || Curve is not null || Kind == MergedKind ? Kind : Registry.KindOf(g.Kind) };
        // A curve moved or scaled as a whole keeps its function; its frame follows the new geometry.
        return Curve is not null && g.Kind == ShapeKind.Curve ? o with { Curve = Curves.Reframe(o) } : o;
    }

    /// <summary>A copy for pasting: a new id and no constraints (they named the original's neighbours).</summary>
    public SmartObject Copy() => this with { Id = Guid.NewGuid(), Links = [] };

    public SmartObject Transformed(Matrix3x2 m) => WithGeometry(ShapeGeometry.Transform(Geometry, m));

    public IReadOnlyDictionary<string, Vector2> Ports => SmartPorts.Of(Geometry);
}

/// <summary>Versioned JSON for a smart object, stored in the element's content column (schema 4).</summary>
public static class SmartCodec
{
    public const int Version = 1;

    public static byte[] Encode(SmartObject o)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteNumber("v", Version);
            w.WriteString("id", o.Id);
            w.WriteString("kind", o.Kind);
            var g = o.Geometry;
            w.WriteStartObject("geo");
            w.WriteString("shape", g.Kind.ToString());
            if (g.Vertices.Count > 0)
            {
                w.WriteStartArray("pts");
                foreach (var p in g.Vertices) { w.WriteNumberValue(p.X); w.WriteNumberValue(p.Y); }
                w.WriteEndArray();
            }
            if (g.Kind is ShapeKind.Circle or ShapeKind.Ellipse or ShapeKind.Arc)
            {
                w.WriteNumber("cx", g.Center.X); w.WriteNumber("cy", g.Center.Y);
                w.WriteNumber("rx", g.RadiusX); w.WriteNumber("ry", g.RadiusY);
                if (g.Rotation != 0) w.WriteNumber("rot", g.Rotation);
                if (g.Kind == ShapeKind.Arc) { w.WriteNumber("start", g.StartAngle); w.WriteNumber("sweep", g.Sweep); }
            }
            if (g.Holes is { Count: > 0 } holes)
            {
                w.WriteStartArray("holes");
                foreach (var h in holes)
                {
                    w.WriteStartArray();
                    foreach (var p in h) { w.WriteNumberValue(p.X); w.WriteNumberValue(p.Y); }
                    w.WriteEndArray();
                }
                w.WriteEndArray();
            }
            w.WriteEndObject();
            var s = o.Style;
            if (s != SmartStyle.Default)
            {
                w.WriteStartObject("style");
                if (s.Dash != DashStyle.Solid) w.WriteString("dash", s.Dash.ToString());
                if (s.Fill != FillStyle.None) { w.WriteString("fill", s.Fill.ToString()); w.WriteNumber("fillColor", s.FillColor); }
                if (s.ArrowStart) w.WriteBoolean("arrowStart", true);
                if (s.ArrowEnd) w.WriteBoolean("arrowEnd", true);
                if (s.Construction) w.WriteBoolean("construction", true);
                w.WriteEndObject();
            }
            if (o.Links.Count > 0)
            {
                w.WriteStartArray("links");
                foreach (var l in o.Links)
                {
                    w.WriteStartObject();
                    w.WriteString("kind", l.Kind.ToString());
                    w.WriteString("port", l.Port);
                    if (l.Other != Guid.Empty) w.WriteString("other", l.Other);
                    if (l.OtherPort.Length > 0) w.WriteString("otherPort", l.OtherPort);
                    if (l.Value != 0) w.WriteNumber("value", l.Value);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
            }
            if (o.Locks.Count > 0)
            {
                w.WriteStartArray("locks");
                foreach (var l in o.Locks) w.WriteStringValue(l);
                w.WriteEndArray();
            }
            if (o.Role is not null) w.WriteString("role", o.Role);
            if (o.Graph is { } gs)
            {
                w.WriteStartObject("graph");
                w.WriteString("axes", gs.Axes.ToString());
                w.WriteNumber("tick", gs.Tick);
                if (gs.Grid) w.WriteBoolean("grid", true);
                w.WriteEndObject();
            }
            if (o.Curve is { } cs)
            {
                w.WriteStartObject("curve");
                w.WriteString("family", cs.Family.ToString());
                w.WriteStartArray("c");
                foreach (var c in cs.C) w.WriteNumberValue(c);
                w.WriteEndArray();
                w.WriteNumber("x0", cs.X0); w.WriteNumber("x1", cs.X1);
                w.WriteNumber("ox", cs.Origin.X); w.WriteNumber("oy", cs.Origin.Y);
                w.WriteNumber("unit", cs.Unit);
                w.WriteEndObject();
            }
            w.WriteEndObject();
        }
        return ms.ToArray();
    }

    /// <summary>Null when the bytes aren't a smart object this version understands (the stroke then falls back to its outline).</summary>
    public static SmartObject? Decode(byte[] bytes)
    {
        try
        {
            using var doc = JsonDocument.Parse(bytes);
            var r = doc.RootElement;
            if (r.GetProperty("v").GetInt32() > Version) return null;
            var geo = r.GetProperty("geo");
            if (!Enum.TryParse<ShapeKind>(geo.GetProperty("shape").GetString(), out var kind)) return null;
            var pts = new List<Vector2>();
            if (geo.TryGetProperty("pts", out var arr))
            {
                var nums = arr.EnumerateArray().Select(e => e.GetSingle()).ToArray();
                for (int i = 0; i + 1 < nums.Length; i += 2) pts.Add(new Vector2(nums[i], nums[i + 1]));
            }
            float F(string name) => geo.TryGetProperty(name, out var e) ? e.GetSingle() : 0;
            List<IReadOnlyList<Vector2>>? holes = null;
            if (geo.TryGetProperty("holes", out var ha))
            {
                holes = [];
                foreach (var h in ha.EnumerateArray())
                {
                    var n = h.EnumerateArray().Select(e => e.GetSingle()).ToArray();
                    var ring = new List<Vector2>();
                    for (int i = 0; i + 1 < n.Length; i += 2) ring.Add(new Vector2(n[i], n[i + 1]));
                    holes.Add(ring);
                }
            }
            var fit = new ShapeFit(kind, pts, new Vector2(F("cx"), F("cy")), F("rx"), F("ry"), F("rot"), F("start"), F("sweep"), holes);
            if (!Valid(fit)) return null;

            var style = SmartStyle.Default;
            if (r.TryGetProperty("style", out var st))
            {
                style = new SmartStyle(
                    st.TryGetProperty("dash", out var d) && Enum.TryParse<DashStyle>(d.GetString(), out var dash) ? dash : DashStyle.Solid,
                    st.TryGetProperty("fill", out var f) && Enum.TryParse<FillStyle>(f.GetString(), out var fill) ? fill : FillStyle.None,
                    st.TryGetProperty("fillColor", out var fc) ? fc.GetUInt32() : 0,
                    st.TryGetProperty("arrowStart", out var a0) && a0.GetBoolean(),
                    st.TryGetProperty("arrowEnd", out var a1) && a1.GetBoolean(),
                    st.TryGetProperty("construction", out var cl) && cl.GetBoolean());
            }
            var links = new List<SmartLink>();
            if (r.TryGetProperty("links", out var la))
            {
                foreach (var l in la.EnumerateArray())
                {
                    if (!Enum.TryParse<LinkKind>(l.GetProperty("kind").GetString(), out var lk)) continue;
                    links.Add(new SmartLink(lk, l.GetProperty("port").GetString() ?? "",
                        l.TryGetProperty("other", out var o) ? o.GetGuid() : Guid.Empty,
                        l.TryGetProperty("otherPort", out var op) ? op.GetString() ?? "" : "",
                        l.TryGetProperty("value", out var v) ? v.GetSingle() : 0));
                }
            }
            var locks = r.TryGetProperty("locks", out var lo) ? lo.EnumerateArray().Select(e => e.GetString() ?? "").ToList() : new List<string>();
            GraphSpec? graph = null;
            if (r.TryGetProperty("graph", out var gr))
            {
                graph = new GraphSpec(
                    gr.TryGetProperty("axes", out var ax) && Enum.TryParse<GraphAxes>(ax.GetString(), out var axes) ? axes : GraphAxes.FourQuadrants,
                    gr.TryGetProperty("tick", out var tk) ? tk.GetSingle() : 2 * Squagle.Pages.PageGeometry.GridSpacing,
                    gr.TryGetProperty("grid", out var gd) && gd.GetBoolean());
            }
            CurveSpec? curve = null;
            if (r.TryGetProperty("curve", out var cv) && Enum.TryParse<CurveFamily>(cv.GetProperty("family").GetString(), out var fam))
            {
                var cs = cv.GetProperty("c").EnumerateArray().Select(e => e.GetDouble()).ToArray();
                if (cs.Length == 4)
                    curve = new CurveSpec(fam, cs, cv.GetProperty("x0").GetDouble(), cv.GetProperty("x1").GetDouble(),
                        new Vector2(cv.GetProperty("ox").GetSingle(), cv.GetProperty("oy").GetSingle()), cv.GetProperty("unit").GetSingle());
            }
            return new SmartObject(r.GetProperty("id").GetGuid(), r.GetProperty("kind").GetString() ?? Registry.KindOf(kind), fit, style, links,
                locks, r.TryGetProperty("role", out var role) ? role.GetString() : null, graph, curve);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    private static bool Valid(ShapeFit f) => f.Kind switch
    {
        ShapeKind.Circle or ShapeKind.Ellipse or ShapeKind.Arc => f.RadiusX > 0 && f.RadiusY > 0,
        ShapeKind.Line or ShapeKind.Arrow => f.Vertices.Count == 2,
        ShapeKind.Curve => f.Vertices.Count >= 4 && (f.Vertices.Count - 1) % 3 == 0,
        ShapeKind.Rectangle => f.Vertices.Count == 4,
        ShapeKind.Triangle => f.Vertices.Count == 3,
        _ => f.Vertices.Count >= 2,
    };

    public static string ToJson(SmartObject o) => Encoding.UTF8.GetString(Encode(o));
}
