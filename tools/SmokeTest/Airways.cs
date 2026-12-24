using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Photon.Pun;
using UnityEngine;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// Ways through the open air of a level: from ball to ball of free room a few metres apart, close by the ground and the walls
/// as a scout would go, never through anything.
/// </summary>
internal sealed class Airways
{
    private readonly float cell, room, away;
    private readonly Dictionary<Vector3Int, bool> free = new Dictionary<Vector3Int, bool>();
    private readonly Dictionary<Vector3Int, bool> near = new Dictionary<Vector3Int, bool>();
    private static readonly int Solid = InAScoutsWay();
    private static readonly Vector3Int[] Around = Neighbours();
    private readonly Stopwatch slice = Stopwatch.StartNew();
    internal int Looked;

    /// <summary>A metre far from any ground or wall counts for so many (<paramref name="away"/>).</summary>
    internal Airways(float cell, float room, float away = 2.2f)
    {
        this.away = away;
        this.cell = cell;
        this.room = room;
    }

    /// <summary>Every layer a scout's body bumps into, but other scouts and things lying about.</summary>
    private static int InAScoutsWay()
    {
        int body = Character.localCharacter.refs.hip.Rig.gameObject.layer, mask = 0;
        for (int layer = 0; layer < 32; layer++)
        {
            string name = LayerMask.LayerToName(layer);
            if (layer != body && name != "" && name.IndexOf("Item", System.StringComparison.OrdinalIgnoreCase) < 0 && name.IndexOf("Character", System.StringComparison.OrdinalIgnoreCase) < 0 && !Physics.GetIgnoreLayerCollision(body, layer))
            {
                mask |= 1 << layer;
            }
        }
        return mask;
    }

    internal static string SolidLayers() => string.Join(", ", Enumerable.Range(0, 32).Where(layer => (Solid & 1 << layer) != 0).Select(LayerMask.LayerToName));

    private static Vector3Int[] Neighbours()
    {
        List<Vector3Int> all = new List<Vector3Int>();
        for (int x = -1; x <= 1; x++)
        {
            for (int y = -1; y <= 1; y++)
            {
                for (int z = -1; z <= 1; z++)
                {
                    if (x != 0 || y != 0 || z != 0)
                    {
                        all.Add(new Vector3Int(x, y, z));
                    }
                }
            }
        }
        return all.ToArray();
    }

    private Vector3Int CellAt(Vector3 at) => Vector3Int.RoundToInt(at / cell);
    private Vector3 Middle(Vector3Int at) => (Vector3)at * cell;

    private bool Free(Vector3Int at)
    {
        if (!free.TryGetValue(at, out bool open))
        {
            Looked++;
            free[at] = open = !Physics.CheckSphere(Middle(at), room, Solid, QueryTriggerInteraction.Ignore);
        }
        return open;
    }

    private bool Near(Vector3Int at)
    {
        if (!near.TryGetValue(at, out bool close))
        {
            near[at] = close = Physics.CheckSphere(Middle(at), 9f, Solid, QueryTriggerInteraction.Ignore);
        }
        return close;
    }

    private bool Clear(Vector3 from, Vector3 to, float wide) =>
        !Physics.SphereCast(from, wide, (to - from).normalized, out _, Vector3.Distance(from, to), Solid, QueryTriggerInteraction.Ignore);

    /// <summary>The free ball nearest to a point, and in sight of it if asked.</summary>
    private bool Nearest(Vector3 to, int most, bool inSight, out Vector3Int found)
    {
        Vector3Int middle = CellAt(to);
        found = middle;
        float best = float.MaxValue;
        for (int x = -most; x <= most; x++)
        {
            for (int y = -most; y <= most; y++)
            {
                for (int z = -most; z <= most; z++)
                {
                    Vector3Int at = middle + new Vector3Int(x, y, z);
                    float far = Vector3.Distance(Middle(at), to);
                    if (far < best && Free(at) && (!inSight || !Physics.Linecast(to, Middle(at), Solid, QueryTriggerInteraction.Ignore)))
                    {
                        best = far;
                        found = at;
                    }
                }
            }
        }
        return best < float.MaxValue;
    }

    private sealed class Heap
    {
        private readonly List<(float key, Vector3Int at)> all = new List<(float, Vector3Int)>();
        internal int Count => all.Count;

        internal void Add(float key, Vector3Int at)
        {
            all.Add((key, at));
            int i = all.Count - 1;
            while (i > 0 && all[(i - 1) / 2].key > all[i].key)
            {
                (all[i], all[(i - 1) / 2]) = (all[(i - 1) / 2], all[i]);
                i = (i - 1) / 2;
            }
        }

        internal Vector3Int Take()
        {
            Vector3Int first = all[0].at;
            all[0] = all[all.Count - 1];
            all.RemoveAt(all.Count - 1);
            for (int i = 0; ;)
            {
                int least = i;
                for (int child = 2 * i + 1; child <= 2 * i + 2 && child < all.Count; child++)
                {
                    least = all[child].key < all[least].key ? child : least;
                }
                if (least == i)
                {
                    return first;
                }
                (all[i], all[least]) = (all[least], all[i]);
                i = least;
            }
        }
    }

    /// <summary>What stands round a closed space: the solid things next to its outermost places.</summary>
    private IEnumerable<string> ClosedInBy(HashSet<Vector3Int> inside)
    {
        Dictionary<string, int> named = new Dictionary<string, int>();
        Collider[] hits = new Collider[16];
        foreach (Vector3Int at in inside.Where(at => Around.Any(step => !Free(at + step))).Take(600))
        {
            int count = Physics.OverlapSphereNonAlloc(Middle(at), room + cell, hits, Solid, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                string name = $"{hits[i].name} ({LayerMask.LayerToName(hits[i].gameObject.layer)}, {hits[i].GetType().Name}, {hits[i].bounds.size:F0} m)";
                named[name] = named.TryGetValue(name, out int now) ? now + 1 : 1;
            }
        }
        return named.OrderByDescending(p => p.Value).Take(5).Select(p => $"{p.Key} x{p.Value}");
    }

    internal List<Vector3> Found;

    /// <summary>Why there was none.</summary>
    internal string Why;

    /// <summary>A way from one point to another, or none (<see cref="Found"/>), looked for some milliseconds a frame.</summary>
    internal IEnumerator Find(Vector3 from, Vector3 to, int most)
    {
        Found = null;
        bool backs = Physics.queriesHitBackfaces;
        Physics.queriesHitBackfaces = true;
        bool ends = Nearest(from, 2, true, out Vector3Int start) | Nearest(from, 1, false, out Vector3Int touching);
        bool there = Nearest(to, 3, true, out Vector3Int goal);
        Physics.queriesHitBackfaces = backs;
        if (!ends || !there)
        {
            Why = ends ? "no room at the sight" : "no room where the scout is";
            yield break;
        }
        start = Free(start) ? start : touching;
        Dictionary<Vector3Int, float> cost = new Dictionary<Vector3Int, float> { [start] = 0f };
        Dictionary<Vector3Int, Vector3Int> before = new Dictionary<Vector3Int, Vector3Int>();
        HashSet<Vector3Int> done = new HashSet<Vector3Int>();
        Heap open = new Heap();
        open.Add(0f, start);
        slice.Restart();
        bool reached = false;
        while (open.Count > 0 && done.Count < most)
        {
            Vector3Int at = open.Take();
            if (!done.Add(at))
            {
                continue;
            }
            if (at == goal)
            {
                reached = true;
                break;
            }
            foreach (Vector3Int step in Around)
            {
                Vector3Int next = at + step;
                if (done.Contains(next) || !Free(next))
                {
                    continue;
                }
                float far = cost[at] + ((Vector3)step).magnitude * cell * (away == 1f || Near(next) ? 1f : away);
                if (cost.TryGetValue(next, out float known) && known <= far)
                {
                    continue;
                }
                Physics.queriesHitBackfaces = true;
                bool clear = Clear(Middle(at), Middle(next), room * 0.6f);
                Physics.queriesHitBackfaces = backs;
                if (clear)
                {
                    cost[next] = far;
                    before[next] = at;
                    // (A little greedy: not the very shortest way, but found in a wide open part of the map too.)
                    open.Add(far + 1.5f * Vector3.Distance(Middle(next), Middle(goal)), next);
                }
            }
            if (slice.ElapsedMilliseconds >= 12)
            {
                yield return null;
                slice.Restart();
            }
        }
        if (!reached)
        {
            Why = $"{done.Count} places looked at{(done.Count >= most ? ", which is as many as allowed" : $", closed in by {string.Join(", ", ClosedInBy(done))}")}";
            yield break;
        }
        List<Vector3> way = new List<Vector3>();
        for (Vector3Int at = goal; ; at = before[at])
        {
            way.Add(Middle(at));
            if (at == start)
            {
                break;
            }
        }
        way.Reverse();
        // Corners it needs not go round are cut.
        List<Vector3> straight = new List<Vector3> { way[0] };
        Physics.queriesHitBackfaces = true;
        for (int i = 0; i < way.Count - 1;)
        {
            int next = Mathf.Min(i + 5, way.Count - 1);
            while (next > i + 1 && !Clear(way[i], way[next], room * 0.8f))
            {
                next--;
            }
            straight.Add(way[next]);
            i = next;
        }
        Physics.queriesHitBackfaces = backs;
        Found = straight;
    }
}

/// <summary>
/// Flies a scout along a way: the whole body gets the speed that keeps it there, whatever else moves it, and looks along the
/// way and about. Held up for a moment it flies through what is there; that is counted.
/// </summary>
[DefaultExecutionOrder(20000)]
internal sealed class Wings : MonoBehaviour
{
    internal Character Scout;
    private readonly List<Vector3> way = new List<Vector3>();
    private readonly List<float> reached = new List<float>();
    private float along, total, last, stoodFor, freeUntil, speed;
    internal readonly List<string> HeldUp = new List<string>();
    internal float Longest;
    internal bool Done => along >= total - 0.01f;
    internal float Along => along;
    internal float Total => total;

    internal void Take(List<Vector3> points, float metresPerSecond)
    {
        way.Clear();
        reached.Clear();
        total = 0f;
        foreach (Vector3 point in points)
        {
            total += way.Count > 0 ? Vector3.Distance(way[way.Count - 1], point) : 0f;
            way.Add(point);
            reached.Add(total);
        }
        along = last = stoodFor = 0f;
        speed = metresPerSecond;
    }

    private Vector3 At(float metres)
    {
        metres = Mathf.Clamp(metres, 0f, total);
        int i = reached.BinarySearch(metres);
        i = i >= 0 ? i : ~i;
        return i <= 0 ? way[0] : i >= way.Count ? way[way.Count - 1] : Vector3.Lerp(way[i - 1], way[i], Mathf.InverseLerp(reached[i - 1], reached[i], metres));
    }

    /// <summary>The way with its corners rounded.</summary>
    private Vector3 Smooth(float metres) => (At(metres - 2.5f) + At(metres - 1.2f) + At(metres) + At(metres + 1.2f) + At(metres + 2.5f)) / 5f;

    private void FixedUpdate()
    {
        if (Scout == null || Scout.data == null || way.Count == 0)
        {
            return;
        }
        float step = Time.fixedDeltaTime, mass = 0f;
        Vector3 middle = Vector3.zero, moves = Vector3.zero;
        foreach (Bodypart part in Scout.refs.ragdoll.partList)
        {
            Rigidbody rig = part.Rig;
            if (!rig.isKinematic)
            {
                mass += rig.mass;
                middle += rig.worldCenterOfMass * rig.mass;
                moves += (rig.linearVelocity + (rig.useGravity ? Physics.gravity * step : Vector3.zero)) * rig.mass + rig.GetAccumulatedForce(step) * step;
            }
        }
        if (mass <= 0f)
        {
            return;
        }
        middle /= mass;
        Vector3 now = Smooth(along);
        float off = Vector3.Distance(now, middle);
        float pace = speed * Mathf.Clamp01(1f - (off - 1.5f) / 3f);
        float next = Mathf.Min(total, along + pace * step);
        Vector3 wanted = (Smooth(next) - now) / step + Vector3.ClampMagnitude((now - middle) * 6f, speed + 6f);
        Vector3 change = Vector3.ClampMagnitude(wanted - moves / mass, 40f);
        along = next;
        foreach (Bodypart part in Scout.refs.ragdoll.partList)
        {
            if (!part.Rig.isKinematic)
            {
                part.Rig.AddForce(change, ForceMode.VelocityChange);
            }
        }
        Item held = Scout.data.currentItem;
        if (held != null && held.rig != null && !held.rig.isKinematic)
        {
            held.rig.AddForce(change, ForceMode.VelocityChange);
        }
        Scout.data.sinceGrounded = Mathf.Min(Scout.data.sinceGrounded, 0.3f);
        // Held up: through what is there for a moment, or straight on to the way.
        bool free = Time.time < freeUntil;
        if (!free && freeUntil > 0f)
        {
            freeUntil = 0f;
            Scout.refs.ragdoll.ToggleCollision(true);
        }
        stoodFor = Done || along - last > 0.6f ? 0f : stoodFor + step;
        last = stoodFor == 0f ? along : last;
        Longest = Mathf.Max(Longest, stoodFor);
        if (stoodFor > 0.8f && !free)
        {
            Collider[] by = Physics.OverlapSphere(middle, 1.6f, ~0, QueryTriggerInteraction.Ignore).Where(c => c.transform.root != Scout.transform.root).ToArray();
            HeldUp.Add($"at {middle:F0}, {off:0.0} m off its way, by {(by.Length == 0 ? "nothing solid" : string.Join("/", by.Take(3).Select(c => c.name)))}{(Scout.data.fallSeconds > 0f ? $", limp for {Scout.data.fallSeconds:0.0} s" : "")}");
            Scout.refs.ragdoll.ToggleCollision(false);
            freeUntil = Time.time + 0.7f;
            if (off > 25f)
            {
                Scout.photonView.RPC("WarpPlayerRPC", RpcTarget.All, now, false);
            }
            stoodFor = 0f;
            last = along;
        }
    }

    private void Update()
    {
        if (Scout == null || Scout.data == null || way.Count < 2 || Time.timeScale == 0f)
        {
            return;
        }
        Vector3 ahead = Smooth(Mathf.Min(total, along + 12f)) - Smooth(Mathf.Max(0f, Mathf.Min(along, total - 4f)));
        if (ahead.sqrMagnitude < 0.01f)
        {
            return;
        }
        float yaw = Mathf.Atan2(ahead.x, ahead.z) * Mathf.Rad2Deg, pitch = Mathf.Atan2(ahead.y, new Vector2(ahead.x, ahead.z).magnitude) * Mathf.Rad2Deg;
        // Looking about: from side to side, and up and down, by how far it has come (so every flight sees the same).
        yaw += 55f * Mathf.Sin(along * Mathf.PI * 2f / 75f);
        pitch = Mathf.Clamp(pitch * 0.55f + 16f * Mathf.Sin(along * Mathf.PI * 2f / 47f), -55f, 55f);
        Vector2 look = Scout.data.lookValues;
        float turn = 220f * Time.deltaTime;
        Scout.data.lookValues = new Vector2(Mathf.MoveTowardsAngle(look.x, yaw, turn), Mathf.MoveTowards(look.y, pitch, turn * 0.6f));
    }

    private void OnDestroy()
    {
        if (freeUntil > 0f && Scout != null)
        {
            Scout.refs.ragdoll.ToggleCollision(true);
        }
    }
}
