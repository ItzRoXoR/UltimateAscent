using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features.Fixes;
using UnityEngine;
using Zorro.Core;

namespace UltimateAscent.Features;

/// <summary>
/// As a campfire is lit, the fog closes round the scouts, and a second later the game switches the last part of the map off
/// and the next one on, each with its tens of thousands of things at once; then the host clears the old items away and puts
/// all of the new ones there, in one go as well. The game stood still for each of these, up to a third of a second.
/// With "Smoother Game" on the same is done in small steps, behind the same fog, and is there at the same moment:
/// <list type="bullet">
/// <item>While the fog closes, the next part is looked through and split: what only minds itself comes in pieces, what needs
/// everything else there (what would fall, what looks about as it wakes, whatever this mod does not know) comes last.</item>
/// <item>In the second the game waits then, piece after piece is switched on. The game waits a little longer if need be.</item>
/// <item>At the game's own moment what is near the scouts comes, then the rest; after it the last part goes, piece by piece.</item>
/// <item>The old items go and the new ones come a few each frame.</item>
/// </list>
/// Not in True Final Ascent's own climbs, which has its own way of going on to the next part.
/// </summary>
internal static class SmoothArrival
{
    /// <summary>A frame's share (ms): a third of the frame, at least and at most so much; while the game waits for it; and at least, while the fog still closes.</summary>
    private const double Least = 5.0, Most = 9.0, Held = 12.0, Ahead = 3.0;

    /// <summary>The game waits for the pieces so much longer at most (s), and for what has to come last.</summary>
    private const float HoldAtMost = 1.5f, HoldForLast = 0.5f;

    /// <summary>The game's own way on has come to grief if it takes this long from the fog's closing (s).</summary>
    private const float Lost = 10f;

    /// <summary>A piece holds so many things at most (what takes longer than plain scenery counts for more).</summary>
    private const int PieceAtMost = 200;

    /// <summary>What a shape of its own to bump into counts for: the engine takes five times as long for a thing with one.</summary>
    private const int ShapeWeight = 4;

    /// <summary>What a piece takes for each unit it weighs (ms), as long as nothing is known of this computer.</summary>
    private const double PerUnit = 0.02;

    /// <summary>What is this near the campfire (m) can be seen in the fog, or stood on: it comes and goes at the game's own moment.</summary>
    private const float Near = 40f;

    /// <summary>The next part is on its way: some of it is there already, some is not.</summary>
    internal static bool UnderWay => now != null;

    /// <summary>The next part is on its way, or its items are.</summary>
    internal static bool Busy => now != null || gone.Count > 0 || filling.Count > 0;

    /// <summary>From the campfire's lighting until all of it is there and the last part gone; and the moment that was so (unscaled time).</summary>
    internal static bool Coming { get; private set; }
    internal static float ThereAt { get; private set; } = -100f;

    /// <summary>For the tests: the game's own way, whatever the option says; what the last one was made of.</summary>
    internal static bool Off;
    internal static string Said { get; private set; } = "";
    internal static int Made { get; private set; }

    /// <summary>How a thing may wake.</summary>
    private enum Kind : byte
    {
        /// <summary>What is in it may come later than itself.</summary>
        Open,

        /// <summary>Together with all that is in it.</summary>
        Whole,

        /// <summary>Once everything else is there.</summary>
        Last
    }

    private struct Script
    {
        internal Kind kind;
        internal int weight;
        internal bool fills;
    }

    private struct Thing
    {
        internal Transform it;

        /// <summary>The thing it is in, and the first after all that is in it.</summary>
        internal int parent, end;

        /// <summary>Its own, and with all that is in it.</summary>
        internal int own, weight;
        internal Kind kind;
        internal bool near, nearInIt, lastInIt;
    }

    /// <summary>The pieces of a part, each to be switched on or off by itself, those that hold others (<see cref="holders"/>) before them.</summary>
    private sealed class Pieces
    {
        internal GameObject ground;

        /// <summary>The campfire it is seen from as it comes or goes.</summary>
        internal Vector3 fire;
        internal readonly List<GameObject> early = new List<GameObject>(), near = new List<GameObject>(), last = new List<GameObject>();
        internal readonly HashSet<GameObject> holders = new HashSet<GameObject>();

        /// <summary>What each of the <see cref="early"/> ones weighs, waking by itself.</summary>
        internal readonly List<int> weights = new List<int>();

        /// <summary>How many things it is made of, and whether it can be split at all (what is on the ground itself must not need the rest).</summary>
        internal int things;
        internal bool whole;
    }

    private sealed class Arrival
    {
        /// <summary>The game's own going on to the next part, as the engine runs it.</summary>
        internal object way;
        internal Pieces pieces;
        internal IEnumerator splitting;

        /// <summary>The first part never came in pieces: it is split now, before it goes, if there is the time.</summary>
        internal IEnumerator splittingOld;
        internal readonly List<ISpawner> spawners = new List<ISpawner>();
        internal RespawnChest[] statues;

        internal bool split, closed, awake, over, nearThere, there;
        internal int nextEarly, nextLast;
        internal float holdUntil, closedAt;

        /// <summary>What the pieces woken so far weighed together, and took.</summary>
        internal double woken, wokenMs;

        internal int frames;
        internal float began;
        internal bool held;
        internal double splitMs, wakeMs, nearMs, lastMs, dearestMs;
        internal string dearest = "";
    }

    /// <summary>The last part, on its way out.</summary>
    private sealed class Leaving
    {
        internal GameObject ground;
        internal readonly List<GameObject> pieces = new List<GameObject>(), off = new List<GameObject>();
        internal int next;
        internal bool groundOff;
    }

    private static Arrival now;
    private static Leaving leaving;

    /// <summary>What the last part came in; the way it leaves too.</summary>
    private static Pieces last;

    /// <summary>The old items still to go, and what still has to make its items.</summary>
    private static readonly Queue<PhotonView> gone = new Queue<PhotonView>();
    private static readonly Queue<ISpawner> filling = new Queue<ISpawner>();
    private static int cleared, filled;
    private static double clearMs, fillMs;

    private static readonly Stopwatch thisFrame = new Stopwatch();
    private static double share = Least;
    private static bool UsedUp => thisFrame.Elapsed.TotalMilliseconds > share;

    private static Thing[] things = Array.Empty<Thing>();
    private static int count;
    private static readonly List<Behaviour> behaviours = new List<Behaviour>();

    /// <summary>The game's code is as this was written for (see <see cref="Into"/>).</summary>
    private static bool wired;
    private static object lastWay;
    private static FieldInfo current;

    /// <summary>A new scene: nothing is on its way any more.</summary>
    internal static void Reset()
    {
        now = null;
        leaving = null;
        last = null;
        lastWay = null;
        Coming = false;
        gone.Clear();
        filling.Clear();
        Array.Clear(things, 0, count);
        count = 0;
    }

    internal static void Tick()
    {
        if (now == null && leaving == null && gone.Count == 0 && filling.Count == 0)
        {
            if (Coming)
            {
                Coming = false;
                ThereAt = Time.unscaledTime;
            }
            return;
        }
        thisFrame.Restart();
        share = now != null && now.holdUntil > 0f ? Held : Math.Max(now != null && !now.closed ? Ahead : Least, Math.Min(Most, Time.unscaledDeltaTime * 1000.0 * (now != null && !now.closed ? 0.25 : 0.35)));
        if (now != null)
        {
            try
            {
                if (now.closed && Time.realtimeSinceStartup - now.closedAt > Lost)
                {
                    throw new TimeoutException("the game does not go on to it");
                }
                GoOn(now);
            }
            catch (Exception ex)
            {
                GiveUp(ex.ToString());
            }
        }
        if (now == null || now.there)
        {
            try
            {
                Leave();
                Fill();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"Going on to the next part of the map failed: {ex}");
                if (leaving != null && leaving.ground != null)
                {
                    leaving.ground.SetActive(false);
                }
                leaving = null;
                gone.Clear();
                filling.Clear();
            }
        }
    }

    /// <summary>Something is not as expected: all that is still missing at once, and the game goes on by itself.</summary>
    private static void GiveUp(string why)
    {
        Plugin.Log.LogWarning($"The next part of the map comes the game's own way: {why}");
        Arrival to = now;
        now = null;
        if (to != null)
        {
            All(to);
        }
    }

    // ------------------------------------------------------------------ the next part, in pieces

    private static void Begin(object way)
    {
        MapHandler map = Singleton<MapHandler>.Instance;
        if (Off || !wired || !Plugin.SmootherGame.Value || map == null || map.segments == null || Compat.Tfa.FinalAscentActive || Compat.Tfa.BuilderActive)
        {
            return;
        }
        // (Of the way before this one nothing should be left by now.)
        Finish();
        int part = map.currentSegment;
        if (part < 1 || part >= map.segments.Length)
        {
            return;
        }
        GameObject ground = map.segments[part].segmentParent, before = map.segments[part - 1].segmentCampfire;
        if (ground == null || ground.activeSelf || ground.transform.parent == null || !ground.transform.parent.gameObject.activeInHierarchy || before == null)
        {
            return;
        }
        Campfire fire = before.GetComponentInChildren<Campfire>(true);
        Vector3 at = fire != null ? fire.transform.position : before.transform.position;
        Arrival to = new Arrival { way = way, began = Time.realtimeSinceStartup, pieces = new Pieces { ground = ground, fire = at } };
        to.splitting = Split(to, part == (int)Segment.Caldera ? ground.transform.parent : null);
        GameObject old = map.segments[part - 1].segmentParent;
        if (last == null || last.ground != old)
        {
            last = null;
            to.splittingOld = SplitOld(new Pieces { ground = old, fire = at });
        }
        now = to;
        Coming = true;
    }

    /// <summary>Looks through the next part, asleep still, and marks its pieces to stay asleep as it wakes.</summary>
    private static IEnumerator Split(Arrival to, Transform biome)
    {
        if (biome != null)
        {
            // (The game looks for this part's statue in all of its biome.)
            to.statues = biome.GetComponentsInChildren<RespawnChest>(true);
            yield return null;
        }
        for (IEnumerator look = Look(to.pieces, to.spawners); look.MoveNext();)
        {
            yield return null;
        }
        if (to.pieces.whole)
        {
            yield break;
        }
        int asleep = 0;
        foreach (GameObject piece in to.pieces.early.Concat(to.pieces.near).Concat(to.pieces.last))
        {
            if ((asleep++ & 15) == 0 && UsedUp)
            {
                yield return null;
            }
            if (piece != null)
            {
                piece.SetActive(false);
            }
        }
    }

    private static IEnumerator SplitOld(Pieces old)
    {
        if (old.ground == null || !old.ground.activeInHierarchy)
        {
            yield break;
        }
        for (IEnumerator look = Look(old, new List<ISpawner>()); look.MoveNext();)
        {
            yield return null;
        }
        last = old;
    }

    /// <summary>Looks through a part of the map, all that is switched on in it, and cuts it into pieces.</summary>
    private static IEnumerator Look(Pieces to, List<ISpawner> spawners)
    {
        Stack<(Transform it, int parent)> open = new Stack<(Transform, int)>();
        open.Push((to.ground.transform, -1));
        count = 0;
        while (open.Count > 0)
        {
            if ((count & 31) == 0 && UsedUp)
            {
                yield return null;
            }
            (Transform it, int parent) = open.Pop();
            if (it == null)
            {
                continue;
            }
            int index = count;
            LookAt(it, parent, to.fire, spawners);
            for (int i = it.childCount - 1; i >= 0; i--)
            {
                Transform child = it.GetChild(i);
                if (child.gameObject.activeSelf)
                {
                    open.Push((child, index));
                }
            }
        }
        to.things = count;
        to.whole = count == 0 || things[0].kind != Kind.Open;
        yield return null;
        if (!to.whole)
        {
            AddUp();
            yield return null;
            Cut(to);
        }
        Array.Clear(things, 0, count);
        count = 0;
    }

    private static void LookAt(Transform it, int parent, Vector3 fire, List<ISpawner> spawners)
    {
        if (count == things.Length)
        {
            Array.Resize(ref things, Math.Max(1 << 14, count * 2));
        }
        ref Thing thing = ref things[count++];
        thing = new Thing { it = it, parent = parent, end = count, weight = 1 };
        it.GetComponents(behaviours);
        foreach (Behaviour behaviour in behaviours)
        {
            if (behaviour == null)
            {
                continue;
            }
            Script script = Of(behaviour.GetType());
            if (script.fills)
            {
                spawners.Add((ISpawner)behaviour);
            }
            if (behaviour.enabled)
            {
                thing.weight += script.weight;
                thing.kind = script.kind > thing.kind ? script.kind : thing.kind;
            }
        }
        // (Loose things need the ground under them; what hangs together, and sparks, wake as one.)
        bool body = it.TryGetComponent(out Rigidbody mass);
        if ((body && !mass.isKinematic) || it.TryGetComponent(out Joint _))
        {
            thing.kind = Kind.Last;
        }
        bool sparks = it.TryGetComponent(out ParticleSystem _);
        if (sparks)
        {
            thing.weight += 8;
        }
        if (thing.kind == Kind.Open && (body || sparks || it.TryGetComponent(out LODGroup _)))
        {
            thing.kind = Kind.Whole;
        }
        if (it.TryGetComponent(out MeshCollider _))
        {
            thing.weight += ShapeWeight;
        }
        thing.own = thing.weight;
        thing.near = (it.position - fire).sqrMagnitude < Near * Near && (behaviours.Count > 0 || it.TryGetComponent(out Renderer _) || it.TryGetComponent(out Collider _));
        thing.nearInIt = thing.near;
        thing.lastInIt = thing.kind == Kind.Last;
    }

    /// <summary>What is in each thing counts for the thing too (each comes after the one it is in).</summary>
    private static void AddUp()
    {
        for (int i = count - 1; i > 0; i--)
        {
            ref Thing thing = ref things[i];
            ref Thing holder = ref things[thing.parent];
            holder.weight += thing.weight;
            holder.end = Math.Max(holder.end, thing.end);
            holder.nearInIt |= thing.nearInIt;
            holder.lastInIt |= thing.lastInIt;
        }
    }

    private static void Cut(Pieces to)
    {
        for (int i = 1; i < count;)
        {
            ref Thing thing = ref things[i];
            if (thing.it == null)
            {
                i = thing.end;
                continue;
            }
            GameObject it = thing.it.gameObject;
            bool whole = thing.kind != Kind.Open, waits = thing.nearInIt || thing.lastInIt;
            if (whole && waits)
            {
                (thing.nearInIt ? to.near : to.last).Add(it);
                i = thing.end;
            }
            else if (!waits && (whole || thing.weight <= PieceAtMost))
            {
                to.early.Add(it);
                to.weights.Add(thing.weight);
                i = thing.end;
            }
            else
            {
                // By itself first, then what is in it.
                if (thing.near)
                {
                    to.near.Add(it);
                }
                else
                {
                    to.early.Add(it);
                    to.weights.Add(thing.own);
                }
                if (thing.end > i + 1)
                {
                    to.holders.Add(it);
                }
                i++;
            }
        }
    }

    private static void GoOn(Arrival to)
    {
        to.frames++;
        if (!to.split)
        {
            bool more = to.splitting.MoveNext();
            to.splitMs += thisFrame.Elapsed.TotalMilliseconds;
            if (more)
            {
                return;
            }
            to.split = true;
            if (to.pieces.whole)
            {
                GiveUp($"{to.pieces.ground.name} itself needs all that is in it.");
                return;
            }
        }
        if (!to.closed)
        {
            if (to.splittingOld != null && !UsedUp && !to.splittingOld.MoveNext())
            {
                to.splittingOld = null;
            }
            return;
        }
        double before = thisFrame.Elapsed.TotalMilliseconds;
        if (!to.awake)
        {
            to.awake = true;
            to.pieces.ground.SetActive(true);
        }
        for (bool first = true; to.nextEarly < to.pieces.early.Count && !UsedUp; first = false)
        {
            // (A heavy one is not begun at the end of a frame's share, but with the next one's.)
            double began = thisFrame.Elapsed.TotalMilliseconds, perUnit = to.woken > 500.0 ? to.wokenMs / to.woken : PerUnit;
            if (!first && began + to.pieces.weights[to.nextEarly] * perUnit > share * 1.25)
            {
                break;
            }
            to.woken += to.pieces.weights[to.nextEarly];
            Wake(to, to.pieces.early[to.nextEarly++]);
            to.wokenMs += thisFrame.Elapsed.TotalMilliseconds - began;
        }
        double after = thisFrame.Elapsed.TotalMilliseconds;
        to.wakeMs += after - before;
        if (to.nearThere)
        {
            while (to.nextLast < to.pieces.last.Count && !UsedUp)
            {
                Wake(to, to.pieces.last[to.nextLast++]);
            }
            to.lastMs += thisFrame.Elapsed.TotalMilliseconds - after;
        }
    }

    private static void Wake(Arrival to, GameObject piece)
    {
        if (piece == null)
        {
            return;
        }
        double before = thisFrame.Elapsed.TotalMilliseconds;
        piece.SetActive(true);
        double took = thisFrame.Elapsed.TotalMilliseconds - before;
        if (took > to.dearestMs)
        {
            to.dearestMs = took;
            to.dearest = piece.name;
        }
    }

    /// <summary>All that is missing yet, now (what never was put to sleep stays as it is).</summary>
    private static void All(Arrival to)
    {
        Early(to);
        if (!to.nearThere)
        {
            to.nearThere = true;
            foreach (GameObject piece in to.pieces.near)
            {
                Wake(to, piece);
            }
        }
        for (; to.nextLast < to.pieces.last.Count; to.nextLast++)
        {
            Wake(to, to.pieces.last[to.nextLast]);
        }
        to.there = true;
    }

    private static void Early(Arrival to)
    {
        for (; to.nextEarly < to.pieces.early.Count; to.nextEarly++)
        {
            Wake(to, to.pieces.early[to.nextEarly]);
        }
    }

    /// <summary>The game is about to go on: whether it has to wait another frame.</summary>
    private static bool HoldsUp(Arrival to)
    {
        float time = Time.realtimeSinceStartup;
        if (!to.over)
        {
            // It would switch the last part off now.
            if (to.split && to.awake && to.nextEarly >= to.pieces.early.Count)
            {
                to.holdUntil = 0f;
                return false;
            }
            if (to.holdUntil <= 0f)
            {
                to.holdUntil = time + HoldAtMost;
                to.held = true;
            }
            if (time < to.holdUntil)
            {
                return true;
            }
            if (!to.split)
            {
                GiveUp("this computer has not got through it in time.");
                return false;
            }
            // The rest of it at once.
            to.holdUntil = 0f;
            to.awake = true;
            to.pieces.ground.SetActive(true);
            Early(to);
            return false;
        }
        // The last part is gone: what the scouts stand on and can see is there at once.
        if (!to.nearThere)
        {
            to.nearThere = true;
            thisFrame.Restart();
            foreach (GameObject piece in to.pieces.near)
            {
                Wake(to, piece);
            }
            to.nearMs = thisFrame.Elapsed.TotalMilliseconds;
            to.holdUntil = time + HoldForLast;
        }
        if (to.nextLast < to.pieces.last.Count && time < to.holdUntil)
        {
            return true;
        }
        All(to);
        return false;
    }

    // ------------------------------------------------------------------ the last part, on its way out

    private static void Leave()
    {
        Leaving from = leaving;
        if (from == null)
        {
            return;
        }
        if (from.ground == null)
        {
            leaving = null;
            return;
        }
        while (from.next < from.pieces.Count && !UsedUp)
        {
            SwitchOff(from, from.pieces[from.next++]);
        }
        if (from.next < from.pieces.Count)
        {
            return;
        }
        if (!from.groundOff)
        {
            from.groundOff = true;
            from.ground.SetActive(false);
        }
        // (Asleep now with all of it: each as it was.)
        while (from.off.Count > 0 && !UsedUp)
        {
            GameObject piece = from.off[from.off.Count - 1];
            from.off.RemoveAt(from.off.Count - 1);
            if (piece != null)
            {
                piece.SetActive(true);
            }
        }
        if (from.off.Count == 0)
        {
            leaving = null;
        }
    }

    private static void SwitchOff(Leaving from, GameObject piece)
    {
        if (piece != null && piece.activeSelf)
        {
            piece.SetActive(false);
            from.off.Add(piece);
        }
    }

    // ------------------------------------------------------------------ the old items and the new ones

    private static readonly List<Vector3> scouts = new List<Vector3>();

    private static void Fill()
    {
        if (gone.Count == 0 && filling.Count == 0)
        {
            return;
        }
        MapHandler map = MapHandler.Exists ? Singleton<MapHandler>.Instance : null;
        if (map == null || !PhotonNetwork.IsMasterClient)
        {
            gone.Clear();
            filling.Clear();
            return;
        }
        double before = thisFrame.Elapsed.TotalMilliseconds;
        if (gone.Count > 0)
        {
            scouts.Clear();
            scouts.AddRange(PlayerHandler.GetAllPlayerCharacters().Where(scout => scout != null).Select(scout => scout.Center));
        }
        while (gone.Count > 0 && !UsedUp)
        {
            Clear(gone.Dequeue());
        }
        double after = thisFrame.Elapsed.TotalMilliseconds;
        clearMs += after - before;
        while (filling.Count > 0 && !UsedUp)
        {
            Make(map, filling.Dequeue());
        }
        fillMs += thisFrame.Elapsed.TotalMilliseconds - after;
        if (gone.Count == 0 && filling.Count == 0)
        {
            Said += $"; {cleared} old items cleared away in {clearMs:0} ms, {filled} new ones in {fillMs:0}";
            Plugin.Debug($"The next part of the map: {Said}.");
        }
    }

    /// <summary>An item of the last part: as the game does it, only if nobody is near.</summary>
    private static void Clear(PhotonView item)
    {
        try
        {
            if (item == null)
            {
                return;
            }
            Vector3 at = item.transform.position;
            foreach (Vector3 scout in scouts)
            {
                if (Vector3.Distance(at, scout) < 60f)
                {
                    return;
                }
            }
            if (item.ViewID == 55 && item.name.Contains("Kiln"))
            {
                return;
            }
            PhotonNetwork.Destroy(item);
            cleared++;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"Clearing an old item away failed: {ex}");
        }
    }

    private static void Make(MapHandler map, ISpawner spawner)
    {
        try
        {
            if (spawner is Component component && component == null)
            {
                return;
            }
            List<PhotonView> items = spawner.TrySpawnItems();
            if (items != null)
            {
                map.viewsToDestoryIfNotAlreadyWhenSwitchingSegments.AddRange(items);
                filled += items.Count;
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"Filling the next part of the map: {ex}");
        }
    }

    /// <summary>Everything still on its way, now: the scouts go somewhere else altogether.</summary>
    private static void Finish()
    {
        if (now != null)
        {
            Arrival to = now;
            now = null;
            All(to);
        }
        share = double.MaxValue;
        thisFrame.Restart();
        Leave();
        Fill();
    }

    // ------------------------------------------------------------------ the game's own way on

    /// <summary>The game's going on to the next part, step by step (see <see cref="HostLossCampfires"/> for the rest of it).</summary>
    [HarmonyPatch]
    private static class WayOn
    {
        private static MethodBase TargetMethod() => HostLossCampfires.WayOn();

        private static bool Prefix(object __instance, ref bool __result)
        {
            Arrival to = now;
            if (to == null || !to.closed || !ReferenceEquals(to.way, __instance))
            {
                return true;
            }
            try
            {
                if (HoldsUp(to))
                {
                    // (Asked again next frame.)
                    current.SetValue(__instance, null);
                    __result = true;
                    return false;
                }
                if (now == to && to.there)
                {
                    TakeOver();
                }
            }
            catch (Exception ex)
            {
                GiveUp(ex.ToString());
            }
            return true;
        }

        private static void Postfix(object __instance, bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return;
            }
            try
            {
                if (!ReferenceEquals(lastWay, __instance))
                {
                    lastWay = __instance;
                    current = AccessTools.Field(__instance.GetType(), "<>2__current");
                    if (current != null)
                    {
                        Begin(__instance);
                    }
                }
                Arrival to = now;
                if (to == null || !ReferenceEquals(to.way, __instance))
                {
                    return;
                }
                object waitsFor = current.GetValue(__instance);
                if (to.there)
                {
                    Arrived(to);
                }
                else if (waitsFor is WaitForSecondsRealtime)
                {
                    // The fog is round the scouts, and stays for a second before anything happens.
                    to.closed = true;
                    to.closedAt = Time.realtimeSinceStartup;
                }
                else if (to.closed)
                {
                    to.over = true;
                }
            }
            catch (Exception ex)
            {
                GiveUp(ex.ToString());
            }
        }
    }

    /// <summary>The old items, which the game would clear away now, all of them.</summary>
    private static void TakeOver()
    {
        cleared = filled = 0;
        clearMs = fillMs = 0.0;
        List<PhotonView> old = Singleton<MapHandler>.Instance.viewsToDestoryIfNotAlreadyWhenSwitchingSegments;
        if (PhotonNetwork.IsMasterClient)
        {
            old.ForEach(gone.Enqueue);
            old.Clear();
        }
    }

    private static void Arrived(Arrival to)
    {
        now = null;
        last = to.pieces;
        Made++;
        Said = $"{to.pieces.ground.name}: {to.pieces.things} things in {to.pieces.early.Count} pieces, {to.pieces.near.Count} near the campfire and {to.pieces.last.Count} last; split in {to.splitMs:0} ms, woken in {to.wakeMs:0}, {to.nearMs:0} and {to.lastMs:0} ms, "
            + $"the dearest {to.dearest} {to.dearestMs:0.0} ms; {to.frames} frames, {Time.realtimeSinceStartup - to.closedAt:0.0} s from the fog's closing{(to.held ? " (held up)" : "")}";
    }

    /// <summary>The changes to the game's own way on (one hand on that code: this mod's other change to it calls this).</summary>
    internal static void Into(List<CodeInstruction> code)
    {
        MethodInfo ground = AccessTools.PropertyGetter(typeof(MapHandler.MapSegment), nameof(MapHandler.MapSegment.segmentParent));
        MethodInfo set = AccessTools.Method(typeof(GameObject), nameof(GameObject.SetActive));
        MethodInfo statue = AccessTools.PropertyGetter(typeof(MapHandler), nameof(MapHandler.CurrentScoutStatue));
        List<int> steps = new List<int>(), fills = new List<int>(), leaves = new List<int>(), statues = new List<int>();
        for (int i = 2; i < code.Count; i++)
        {
            if (code[i].operand is MethodInfo called && called.Name == nameof(GameObject.GetComponentsInChildren) && called.IsGenericMethod && called.GetParameters().Length == 0 && called.DeclaringType == typeof(GameObject))
            {
                Type kind = called.GetGenericArguments()[0];
                (kind == typeof(EnablingSubstep) ? steps : kind == typeof(ISpawner) ? fills : new List<int>()).Add(i);
            }
            else if (code[i].Calls(set) && code[i - 1].opcode == OpCodes.Ldc_I4_0 && code[i - 2].Calls(ground))
            {
                leaves.Add(i);
            }
            else if (code[i].Calls(statue))
            {
                statues.Add(i);
            }
        }
        if (steps.Count != 1 || fills.Count != 2 || leaves.Count != 1)
        {
            Plugin.Log.LogWarning($"The game goes on to the next part of the map in another way now ({steps.Count}, {fills.Count}, {leaves.Count}): it comes all at once, as before.");
            return;
        }
        void Ask(int at, string instead)
        {
            code[at].opcode = OpCodes.Call;
            code[at].operand = AccessTools.Method(typeof(SmoothArrival), instead);
        }

        steps.ForEach(at => Ask(at, nameof(Steps)));
        fills.ForEach(at => Ask(at, nameof(Spawners)));
        statues.ForEach(at => Ask(at, nameof(Statue)));
        code[leaves[0] - 1].opcode = OpCodes.Nop;
        Ask(leaves[0], nameof(SwitchedOff));
        wired = true;
    }

    /// <summary>The game switches the last part off.</summary>
    private static void SwitchedOff(GameObject ground)
    {
        if (now == null || last == null || last.ground != ground)
        {
            ground.SetActive(false);
            return;
        }
        Leaving from = new Leaving { ground = ground };
        // The other way round than they came: what is in a thing before the thing itself. What is near goes now, but not the holders of more.
        foreach (GameObject piece in last.early.Concat(last.near).Concat(last.last).Reverse())
        {
            if (piece == null)
            {
                continue;
            }
            if ((piece.transform.position - now.pieces.fire).sqrMagnitude < Near * Near && !last.holders.Contains(piece))
            {
                SwitchOff(from, piece);
            }
            else
            {
                from.pieces.Add(piece);
            }
        }
        last = null;
        leaving = from;
    }

    /// <summary>What of the next part the game would switch off again, to bring it on a little later: all of it is there already.</summary>
    private static EnablingSubstep[] Steps(GameObject ground) => now != null && now.there ? Array.Empty<EnablingSubstep>() : ground.GetComponentsInChildren<EnablingSubstep>();

    /// <summary>What makes the next part's items, which the game would have make them now, all of it.</summary>
    private static ISpawner[] Spawners(GameObject from)
    {
        if (now == null || !now.there)
        {
            return from.GetComponentsInChildren<ISpawner>();
        }
        IEnumerable<ISpawner> found = from == now.pieces.ground ? now.spawners.Where(spawner => spawner is Component component && component != null && component.gameObject.activeInHierarchy) : from.GetComponentsInChildren<ISpawner>();
        foreach (ISpawner spawner in found)
        {
            filling.Enqueue(spawner);
        }
        return Array.Empty<ISpawner>();
    }

    private static int statueFrame = -1;
    private static RespawnChest statue;

    /// <summary>The next part's statue, asked for three times in a row (each time in all of its biome, for the Caldera and the Gloom).</summary>
    private static RespawnChest Statue()
    {
        if (statueFrame != Time.frameCount || statue == null)
        {
            statueFrame = Time.frameCount;
            statue = null;
            if (now != null && now.statues != null)
            {
                statue = Array.Find(now.statues, one => one != null && one.gameObject.activeInHierarchy);
            }
            statue = statue != null ? statue : MapHandler.CurrentScoutStatue;
        }
        return statue;
    }

    /// <summary>The scouts jump to another part of the map (the Nadir's portal, or a developer's command): what is on its way is there, or gone, before.</summary>
    [HarmonyPatch(typeof(MapHandler), nameof(MapHandler.JumpToSegmentLogic))]
    private static class Jumps
    {
        [HarmonyPriority(Priority.First)]
        private static void Prefix()
        {
            try
            {
                Finish();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"Finishing the way to the next part of the map failed: {ex}");
            }
        }
    }

    // ------------------------------------------------------------------ what wakes how

    private static readonly Dictionary<Type, Script> scripts = new Dictionary<Type, Script>();

    /// <summary>What does nothing as it wakes that has to do with anything else, not even with what is in it.</summary>
    private static readonly HashSet<string> Opens = new HashSet<string>
    {
        "MonoBehaviourPunCallbacks", "Singleton`1", "PhotonView", "TriggerRelay", "SetRockColors", "RockMaterialSwapper", "PeakHandler", "UniversalAdditionalLightData", "DecalProjector",
        "Light", "AudioSource", "AudioReverbZone", "ParticleSystemForceField",
    };

    /// <summary>What minds only itself and what is in it as it wakes.</summary>
    private static readonly HashSet<string> Alone = new HashSet<string>
    {
        "Animator", "AntlionSandRumbleSFX", "Antlion", "AudioLoop", "BerryBush", "BerryVine", "BreakableBridge", "BugPhobia", "Capybara", "ClimbHandle", "CollisionModifier", "DisableBasedOnRunSettings",
        "EnabledRandom", "EnvironmentLoopHelper", "EventOnItemCollision", "FakeItem", "FakeItemSticky", "GenericOptimizer", "GhostFire", "GloomSafeZone", "GrassRenderer", "GroundPlaceSpawner", "HotSun",
        "JungleVine", "Lava", "LavaRiverSFXPos", "LavaTides", "LightCuller", "Luggage", "MirageLuggage", "MovingSawBlade", "OrbThatMakesYouSleepy", "ParticleCuller", "ParticlePlatformSettings",
        "PhysicsSyncer", "PlayerTrackParticles", "RandomAnimatorSpeed", "Rotate", "SFX_PlayOneShot", "ShittyPiton", "SimpleDrawMesh", "SingleItemSpawner", "SpawnZone", "SpikeRoller", "SpikeTrap",
        "SplineAnimate", "SplineContainer", "SplineExtrude", "StatusEmitter", "StatusTrigger", "StickyCactus", "SwampMeshGen", "SwingingAxe", "SyncedAnimation", "TickTrigger", "TimeEvent", "TornadoSpawner",
        "TriggerEvent", "TriggerOnFakeItemPickedUp", "VenusFlyTrap", "WaterZone", "WindAffectedStatusEmitter", "WobbleSpinBounce",
    };

    private static readonly string[] Calls = { "Awake", "OnEnable", "Start", "Update", "FixedUpdate", "LateUpdate" };

    /// <summary>
    /// How something of this kind may wake: as listed (its own name's word counts before that of what it is made from); open if
    /// the engine calls none of its methods as it wakes or afterwards; last, whatever is not known.
    /// </summary>
    private static Script Of(Type type)
    {
        if (scripts.TryGetValue(type, out Script known))
        {
            return known;
        }
        Script script = new Script { kind = Kind.Open, fills = typeof(ISpawner).IsAssignableFrom(type) };
        bool plain = true;
        for (Type t = type; t != null && t != typeof(MonoBehaviour) && t != typeof(Behaviour); t = t.BaseType)
        {
            // (Another mod's script of the same name is another one.)
            bool trusted = t.Assembly == typeof(MapHandler).Assembly || t.Assembly == typeof(PhotonView).Assembly || t.Assembly == typeof(Singleton<>).Assembly || (t.Namespace != null && t.Namespace.StartsWith("UnityEngine", StringComparison.Ordinal));
            if (trusted && Opens.Contains(t.Name))
            {
                plain = false;
                break;
            }
            if (trusted && Alone.Contains(t.Name))
            {
                script.kind = Kind.Whole;
                plain = false;
                break;
            }
            if (!typeof(MonoBehaviour).IsAssignableFrom(t)
                || Calls.Any(name => t.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null) != null))
            {
                script.kind = Kind.Last;
                plain = false;
                break;
            }
        }
        script.weight = plain ? 0 : type.Name == "GrassRenderer" ? 40 : type.Name == "SplineExtrude" ? 100 : type.Name == "JungleVine" || type.Name == "AudioSource" ? 10 : type.Name == "Animator" ? 8 : 3;
        scripts[type] = script;
        return script;
    }
}
