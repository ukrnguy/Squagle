using System.Numerics;
using Squagle.Objects;

namespace Squagle.Precision;

/// <summary>
/// Saved bindings between smart objects. <see cref="Detect"/> turns what a new shape snapped onto into constraints;
/// <see cref="Solve"/> keeps them true after an edit by moving the neighbours' free ends (a local propagation
/// solver over the edited object's connected cluster). v0.13 handles Coincident and OnCurve; fixed values are saved
/// but enforced from the properties panel in a later part.
/// </summary>
public static class Constraints
{
    /// <summary>A constraint is released (removed) when the edit takes its ends further apart than this, in page DIPs at 100%.</summary>
    public const float ReleaseDistance = 24;

    /// <summary>How many objects one edit may ripple through.</summary>
    public const int MaxCluster = 200;

    /// <summary>
    /// Constraints for a new object: each of its ends and corners that sits exactly on another object's port
    /// (Coincident) or outline (OnCurve), within <paramref name="tolerance"/>.
    /// </summary>
    public static List<SmartLink> Detect(SmartObject created, IEnumerable<SmartObject> others, float tolerance)
    {
        var links = new List<SmartLink>();
        var otherList = others.Where(o => o.Id != created.Id).ToList();
        foreach (var (port, at) in created.Ports)
        {
            if (!SmartPorts.IsEndOrVertex(port)) continue;
            SmartLink? best = null;
            float bestD = tolerance;
            foreach (var o in otherList)
            {
                foreach (var (op, p) in o.Ports)
                {
                    float d = Vector2.Distance(at, p);
                    if (d <= bestD) { bestD = d; best = new SmartLink(LinkKind.Coincident, port, o.Id, op); }
                }
            }
            if (best is null)
            {
                foreach (var o in otherList)
                {
                    float d = Vector2.Distance(at, ShapeGeometry.Nearest(o.Geometry, at));
                    if (d <= bestD) { bestD = d; best = new SmartLink(LinkKind.OnCurve, port, o.Id); }
                }
            }
            if (best is not null) links.Add(best);
        }
        return links;
    }

    /// <summary>The result of an edit: objects whose geometry or links changed, by id.</summary>
    public sealed record Result(IReadOnlyDictionary<Guid, SmartObject> Changed);

    /// <summary>
    /// The objects in <paramref name="edited"/> were just changed by the user (they win). Every constraint touching them
    /// is made true again: a neighbour's free end follows; a neighbour that can't follow (a closed shape, a centre)
    /// stays, and the edited object's end snaps back onto it when within <paramref name="release"/>, otherwise the
    /// constraint is released. Changes ripple through chains of connected objects.
    /// </summary>
    public static Result Solve(IReadOnlyCollection<SmartObject> all, IReadOnlyCollection<Guid> edited, float release = ReleaseDistance)
    {
        var objs = all.ToDictionary(o => o.Id);
        var changed = new Dictionary<Guid, SmartObject>();
        var settled = new HashSet<Guid>(edited);
        var queue = new Queue<Guid>(edited.Where(objs.ContainsKey));
        int visits = 0;

        SmartObject Get(Guid id) => changed.TryGetValue(id, out var c) ? c : objs[id];
        void Put(SmartObject o) => changed[o.Id] = o;

        while (queue.Count > 0 && visits++ < MaxCluster)
        {
            var a = Get(queue.Dequeue());
            // Constraints a holds, and constraints others hold on a.
            var touching = a.Links.Where(l => l.Other != Guid.Empty && objs.ContainsKey(l.Other)).Select(l => (Owner: a.Id, Link: l))
                .Concat(objs.Values.Where(o => o.Id != a.Id).SelectMany(o => Get(o.Id).Links.Where(l => l.Other == a.Id).Select(l => (Owner: o.Id, Link: l))))
                .ToList();
            foreach (var (ownerId, link) in touching)
            {
                bool aOwns = ownerId == a.Id;
                var b = Get(aOwns ? link.Other : ownerId);
                if (settled.Contains(b.Id) && !edited.Contains(a.Id)) continue;
                a = Get(a.Id);

                // Where b's end must go (b's port follows a), or where a's end must go (a's port onto b).
                if (!aOwns && SmartPorts.CanFollow(b.Geometry, link.Port) && !settled.Contains(b.Id))
                {
                    // b holds the link: its port follows a's port or a's outline.
                    var bAt = b.Ports[link.Port];
                    Vector2? target = link.Kind switch
                    {
                        LinkKind.Coincident when a.Ports.TryGetValue(link.OtherPort, out var p) => p,
                        LinkKind.OnCurve => ShapeGeometry.Nearest(a.Geometry, bAt),
                        _ => null,
                    };
                    if (target is not { } t) { Put(Drop(b, link)); continue; }
                    if (Vector2.DistanceSquared(t, bAt) > 1e-8f) Put(b.WithGeometry(SmartPorts.Move(b.Geometry, link.Port, t)));
                    settled.Add(b.Id);
                    queue.Enqueue(b.Id);
                    continue;
                }
                if (aOwns && link.Kind == LinkKind.Coincident && SmartPorts.CanFollow(b.Geometry, link.OtherPort) && !settled.Contains(b.Id))
                {
                    // a holds the link but b's end is free: b's end follows a's port.
                    var t = a.Ports[link.Port];
                    if (b.Ports.TryGetValue(link.OtherPort, out var bAt) && Vector2.DistanceSquared(t, bAt) > 1e-8f)
                        Put(b.WithGeometry(SmartPorts.Move(b.Geometry, link.OtherPort, t)));
                    settled.Add(b.Id);
                    queue.Enqueue(b.Id);
                    continue;
                }

                // b can't follow: keep a on b if a's end is close, otherwise release the constraint.
                string aPort = aOwns ? link.Port : link.OtherPort;
                if (!a.Ports.TryGetValue(aPort, out var aAt)) { Put(DropFrom(Get(ownerId), link)); continue; }
                Vector2 goal;
                if (link.Kind == LinkKind.Coincident)
                {
                    string bPort = aOwns ? link.OtherPort : link.Port;
                    if (!b.Ports.TryGetValue(bPort, out goal)) { Put(DropFrom(Get(ownerId), link)); continue; }
                }
                else if (link.Kind == LinkKind.OnCurve && aOwns)
                {
                    goal = ShapeGeometry.Nearest(b.Geometry, aAt);
                }
                else
                {
                    // b's port on a's outline, but b can't move: release when it has come off.
                    var bAt = b.Ports.GetValueOrDefault(link.Port);
                    if (Vector2.Distance(bAt, ShapeGeometry.Nearest(a.Geometry, bAt)) > 0.5f) Put(DropFrom(Get(ownerId), link));
                    continue;
                }
                float gap = Vector2.Distance(aAt, goal);
                if (gap <= 1e-4f) continue;
                if (gap > release || !SmartPorts.IsEndOrVertex(aPort)) { Put(DropFrom(Get(ownerId), link)); continue; }
                Put(a.WithGeometry(SmartPorts.Move(a.Geometry, aPort, goal)));
            }
        }
        return new Result(changed);
    }

    private static SmartObject Drop(SmartObject o, SmartLink l) => o with { Links = o.Links.Where(x => x != l).ToList() };
    private static SmartObject DropFrom(SmartObject owner, SmartLink l) => Drop(owner, l);

    /// <summary>Ids of the objects linked to <paramref name="o"/> either way.</summary>
    public static IEnumerable<Guid> Neighbours(SmartObject o, IEnumerable<SmartObject> all) =>
        o.Links.Where(l => l.Other != Guid.Empty).Select(l => l.Other)
            .Concat(all.Where(x => x.Links.Any(l => l.Other == o.Id)).Select(x => x.Id))
            .Distinct();
}
