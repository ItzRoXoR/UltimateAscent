using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// Crabs, snakes and goats stay at least 40 m away from campfires (the user, 2027-01-02): where they live, where they go by themselves, after a scout who
/// goes to one, past one that is in their way, and back out from one they got near to (dropped or knocked there).
/// </summary>
internal sealed partial class Runner
{
    private const float FireRoom = 40f;

    /// <summary>The whole scene's campfires, whatever part they belong to (looked for apart from the mod's own list; every map has four: read from the 208 maps' files), and the crashed plane's burning wing.</summary>
    private static Vector3[] SceneFires() => UnityEngine.Object.FindObjectsByType<Campfire>(FindObjectsInactive.Include, FindObjectsSortMode.None)
        .Where(c => c.nameOverride != A14_Items.StoveName && c.nameOverride != "Flame").Select(c => c.transform.position).ToArray();

    private static Campfire BurningWing() => UnityEngine.Object.FindObjectsByType<Campfire>(FindObjectsSortMode.None).FirstOrDefault(c => c.nameOverride == "Flame");

    /// <summary>
    /// How creatures came over the edge of a campfire's 40 m, from a hand's breadth or more outside it: how often on foot, how often
    /// flung or fallen, and each one's last second and a half before its first time; and how much the heading of those on foot
    /// trembles by that edge, and elsewhere (how often a minute they turn by a degree or more one way and back within a few
    /// frames: which of them, doing what, by how much), and that of the body one sees, which follows it on a spring.
    /// </summary>
    private sealed class EdgeLog
    {
        private sealed class One
        {
            internal readonly List<(float at, string what)> Was = new List<(float at, string what)>();
            internal float Yaw, TurnedAt;
            internal bool Outside, Inside;
            internal int Walked, Flung, Turned, SeenTurned;
            internal float SeenYaw = float.NaN, SeenTurnedAt, LastTurn, MostSeen;
            internal readonly Dictionary<string, (int times, float most)> Flips = new Dictionary<string, (int times, float most)>();
            internal readonly List<string> Frames = new List<string>();
            internal string Trace;
        }

        private readonly Dictionary<object, One> all = new Dictionary<object, One>();
        private readonly Vector3 fire;
        private readonly List<string> over = new List<string>();
        private float by, elsewhere;
        private int flips, flipsElsewhere, seen, seenElsewhere;

        internal EdgeLog(Vector3 fire) => this.fire = fire;

        internal int Walked => all.Values.Sum(o => o.Walked);
        internal int Flung => all.Values.Sum(o => o.Flung);
        internal int StillInside => all.Values.Count(o => o.Inside);
        internal float FlipsAMinute => by > 0f ? flips / by * 60f : 0f;
        internal float FlipsElsewhere => elsewhere > 0f ? flipsElsewhere / elsewhere * 60f : 0f;
        internal float SeenAMinute => by > 0f ? seen / by * 60f : 0f;
        internal float SeenElsewhere => elsewhere > 0f ? seenElsewhere / elsewhere * 60f : 0f;

        internal void Look(object who, Vector3 at, float yaw, bool onFoot, string doing, float seenYaw = float.NaN, string state = "", string frame = null)
        {
            float now = Vector3.Distance(at, fire);
            if (!all.TryGetValue(who, out One one))
            {
                all[who] = one = new One { Yaw = yaw };
            }
            if (one.Was.Count == 0 || Time.time - one.Was[one.Was.Count - 1].at >= 0.2f)
            {
                one.Was.Add((Time.time, $"{now:0.00} m ({at.y - fire.y:+0.0;-0.0} high) {doing}"));
                if (one.Was.Count > 8)
                {
                    one.Was.RemoveAt(0);
                }
            }
            one.Inside = now < FireRoom;
            if (one.Inside && one.Outside)
            {
                one.Outside = false;
                one.Walked += onFoot ? 1 : 0;
                one.Flung += onFoot ? 0 : 1;
                if (one.Walked + one.Flung == 1 && over.Count < 8)
                {
                    over.Add($"{doing}{(NewMobs.UnderTheMap(at) ? ", under the map" : "")} [{string.Join("; ", one.Was.Select(w => w.what))}]");
                }
            }
            one.Outside |= now > FireRoom + 0.1f;
            float turn = Mathf.DeltaAngle(one.Yaw, yaw);
            one.Yaw = yaw;
            if (!onFoot)
            {
                one.Turned = 0;
                return;
            }
            bool byIt = Mathf.Abs(now - FireRoom) <= 1.5f;
            by += byIt ? Time.deltaTime : 0f;
            elsewhere += byIt ? 0f : Time.deltaTime;
            if (!float.IsNaN(seenYaw))
            {
                float moved = float.IsNaN(one.SeenYaw) ? 0f : Mathf.DeltaAngle(one.SeenYaw, seenYaw);
                one.SeenYaw = seenYaw;
                if (Mathf.Abs(moved) >= 1f)
                {
                    int way = moved > 0f ? 1 : -1;
                    if (one.SeenTurned == -way && Time.time - one.SeenTurnedAt < 0.1f)
                    {
                        seen += byIt ? 1 : 0;
                        seenElsewhere += byIt ? 0 : 1;
                        one.MostSeen = Mathf.Max(one.MostSeen, Mathf.Abs(moved));
                    }
                    one.SeenTurned = way;
                    one.SeenTurnedAt = Time.time;
                }
            }
            if (frame != null)
            {
                one.Frames.Add($"{now:0.000} m, {yaw:0.0}, {frame}");
                if (one.Frames.Count > 14)
                {
                    one.Frames.RemoveAt(0);
                }
            }
            if (Mathf.Abs(turn) < 1f)
            {
                return;
            }
            int side = turn > 0f ? 1 : -1;
            if (one.Turned == -side && Time.time - one.TurnedAt < 0.1f)
            {
                flips += byIt ? 1 : 0;
                flipsElsewhere += byIt ? 0 : 1;
                if (byIt)
                {
                    (int times, float most) was = one.Flips.TryGetValue(state, out (int times, float most) had) ? had : (0, 0f);
                    float least = Mathf.Min(Mathf.Abs(turn), Mathf.Abs(one.LastTurn));
                    one.Flips[state] = (was.times + 1, Mathf.Max(was.most, least));
                    if (one.Flips.Values.Sum(f => f.times) == 12)
                    {
                        one.Trace = string.Join("; ", one.Frames);
                    }
                }
            }
            one.Turned = side;
            one.TurnedAt = Time.time;
            one.LastTurn = turn;
        }

        /// <summary>Who of them turned to and fro by the edge the most, doing what, and the frames of one of them as it did.</summary>
        internal string Tremblers => $"the seen body {SeenAMinute:0.0} a minute there, {SeenElsewhere:0.0} elsewhere, by {all.Values.Select(o => o.MostSeen).DefaultIfEmpty().Max():0.0} degrees at most; "
            + string.Join(" | ", all.Values.Where(o => o.Flips.Count > 0).OrderByDescending(o => o.Flips.Values.Sum(f => f.times)).Take(4)
                .Select(o => string.Join(", ", o.Flips.Select(f => $"{f.Key} {f.Value.times} times, by {f.Value.most:0.0} degrees at most")) + (o.Trace != null ? $" [{o.Trace}]" : "")));

        public override string ToString() => $"over the edge on foot {Walked} times, flung or fallen {Flung} times{(over.Count > 0 ? $": {string.Join(" | ", over)}" : "")}; {StillInside} inside at the end; "
            + $"{by:0} s on foot by that edge in all, {FlipsAMinute:0.0} turns to and fro a minute, elsewhere {FlipsElsewhere:0.0} (in {elsewhere:0} s)";
    }

    private static void Look(EdgeLog log, BeachCrab crab) => log.Look(crab, crab.transform.position, crab.transform.eulerAngles.y, crab.mobState == Mob.MobState.Walking && crab.hitGround, $"{crab.mobState}{(crab.hitGround ? "" : ", no ground")}",
        crab.mesh.eulerAngles.y, crab.makingOff ? "making off" : crab.Resting ? "resting" : crab.movementSpeed == 0f ? "held at the edge" : "crawling",
        $"{(crab.Resting ? "r" : crab.movementSpeed == 0f ? "h" : "c")} to {Mathf.Atan2(crab.targetPos.x - crab.transform.position.x, crab.targetPos.z - crab.transform.position.z) * Mathf.Rad2Deg:0.0} ({Goats.Flat(crab.targetPos, crab.transform.position):0.00} m), its spot {Goats.Flat(crab.patrolPos, crab.transform.position):0.00} m, ground {crab.normal:F2}");

    /// <summary>What the looks up into the sky from a place meet (those that tell whether it is under the map): the map's own ground or a rock, from its back or its front.</summary>
    private static string WhatIsOver(Vector3 at)
    {
        bool backs = Physics.queriesHitBackfaces;
        Physics.queriesHitBackfaces = true;
        try
        {
            List<string> met = new List<string>();
            int sky = 0;
            foreach (Vector3 look in NewMobs.SkyLooks)
            {
                if (!Physics.Raycast(at + Vector3.up * 0.3f, look, out RaycastHit hit, 400f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore))
                {
                    sky++;
                    continue;
                }
                met.Add($"{hit.collider.name}{(NewMobs.IsTerrain(hit.collider) ? " (ground)" : "")} {hit.distance:0.0} m {(Vector3.Dot(hit.normal, look) > 0f ? "from its back" : "from its front")}");
            }
            return $"sky {sky}, {string.Join(", ", met.GroupBy(m => m).Select(g => g.Key + (g.Count() > 1 ? $" x{g.Count()}" : "")))}";
        }
        finally
        {
            Physics.queriesHitBackfaces = backs;
        }
    }

    /// <summary>Nothing solid there but the map's ground (behind the beach's campfire stands the next part's fog wall, a box that pushes out what is put into it).</summary>
    private static bool OnlyGroundAt(Vector3 at) => Physics.OverlapSphere(at + Vector3.up * 0.3f, 0.35f, ~0, QueryTriggerInteraction.Ignore)
        .All(c => (HelperFunctions.terrainMapMask & (1 << c.gameObject.layer)) != 0);

    /// <summary>What solid things there are within a crab's reach of a place (on any layer).</summary>
    private static string WhatIsAt(Vector3 at) => string.Join(", ", Physics.OverlapSphere(at + Vector3.up * 0.3f, 0.35f, ~0, QueryTriggerInteraction.Ignore)
        .Select(c => $"{c.name} ({LayerMask.LayerToName(c.gameObject.layer)}, {c.GetType().Name}{(c is MeshCollider mesh && mesh.convex ? ", convex" : "")})").Distinct());

    /// <summary>The ground there is the topmost: where the mod looks for a creature's spot too (none in a rock, nor in the hollow behind one).</summary>
    private static bool Topmost(Vector3 at) => Physics.Raycast(at + Vector3.up * 200f, Vector3.down, out RaycastHit top, 201f, HelperFunctions.terrainMapMask) && top.point.y < at.y + 0.1f;

    private static float FromFires(Vector3 at, Vector3[] fires) => fires.Length == 0 ? float.MaxValue : fires.Min(f => Vector3.Distance(f, at));

    /// <summary>How near to a campfire creatures came while watched, and how far they went.</summary>
    private sealed class FireWatch
    {
        private sealed class One
        {
            internal float Nearest = float.MaxValue, Went, Now;
            internal Vector3 Last;
            internal int Inside;
        }

        private readonly Dictionary<object, One> all = new Dictionary<object, One>();
        private readonly Vector3[] fires;
        internal int Frames;

        internal FireWatch(Vector3[] fires) => this.fires = fires;

        internal void Look(object who, Vector3 at)
        {
            if (!all.TryGetValue(who, out One one))
            {
                all[who] = one = new One { Last = at };
            }
            one.Now = FromFires(at, fires);
            one.Nearest = Mathf.Min(one.Nearest, one.Now);
            one.Went += Vector3.Distance(one.Last, at);
            one.Last = at;
            one.Inside += one.Now < FireRoom ? 1 : 0;
        }

        internal float Nearest => all.Count == 0 ? float.MaxValue : all.Values.Min(o => o.Nearest);
        internal int AtTheEdge => all.Values.Count(o => o.Nearest < FireRoom + 1.5f);
        internal float Went => all.Values.Sum(o => o.Went);
        internal float Now(object who) => all.TryGetValue(who, out One one) ? one.Now : -1f;

        public override string ToString() => $"{all.Count} watched for {Frames} frames: nearest {Nearest:0.00} m from a campfire, {AtTheEdge} of them came within a metre and a half of the edge, {all.Values.Count(o => o.Inside > 0)} over it; "
            + $"they went {Went:0} m in all; each one's nearest: {string.Join(" ", all.Values.Select(o => o.Nearest.ToString("0.0")).OrderBy(n => n.Length).ThenBy(n => n))}";
    }

    /// <summary>Places on the map's ground this far from a campfire, 3 m or more apart.</summary>
    private static List<Vector3> RoundTheFire(Vector3 fire, float from, float to, int count, Func<RaycastHit, bool> fits)
    {
        List<Vector3> spots = new List<Vector3>();
        for (int tries = 0; tries < 6000 && spots.Count < count; tries++)
        {
            Vector3 way = Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f) * Vector3.forward * UnityEngine.Random.Range(5f, to);
            foreach (RaycastHit hit in Goat.Surfaces(fire + way + Vector3.up * 45f, 90f))
            {
                float off = Vector3.Distance(hit.point, fire);
                if (off >= from && off <= to && spots.All(s => Vector3.Distance(s, hit.point) >= 3f) && !NewMobs.UnderTheMap(hit.point) && fits(hit))
                {
                    spots.Add(hit.point);
                    break;
                }
            }
        }
        return spots;
    }

    /// <summary>Ten draws of a kind's spots, and ten as they were drawn before, nobody minding the campfires: how many, how near to a campfire.</summary>
    private void DrawsAwayFromFires(string who, int want, Vector3[] fires, Func<List<Vector3>> draw)
    {
        List<int> counts = new List<int>();
        float nearest = float.MaxValue;
        int before = 0, drawn = 0;
        float nearestBefore = float.MaxValue;
        for (int i = 0; i < 10; i++)
        {
            List<Vector3> spots = draw();
            counts.Add(spots.Count);
            nearest = Mathf.Min(nearest, spots.Min(s => FromFires(s, fires)));
        }
        NewMobs.MindCampfires = false;
        try
        {
            for (int i = 0; i < 10; i++)
            {
                List<Vector3> spots = draw();
                drawn += spots.Count;
                before += spots.Count(s => FromFires(s, fires) < FireRoom);
                nearestBefore = Mathf.Min(nearestBefore, spots.Min(s => FromFires(s, fires)));
            }
        }
        finally
        {
            NewMobs.MindCampfires = true;
        }
        Check($"{who} live 40 m or more from every campfire, as many of them as before, every draw (17)", nearest >= FireRoom && counts.All(c => c == want),
            $"ten draws: {string.Join(" ", counts)} of {want}, the nearest {nearest:0.0} m from a campfire; as it was before, {before} of {drawn} lived within 40 m, the nearest {nearestBefore:0.0} m off");
    }

    /// <summary>The beach's crabs and its campfire, on the map's own ground.</summary>
    private IEnumerator CrabCampfireCheck()
    {
        Character local = Local;
        if (Map.CurrentPlace != Place.Shore)
        {
            Info("the crabs and the campfires are skipped", $"they need the beach (here {Map.CurrentPlace}); run them with -Only mobfire");
            yield break;
        }
        for (float until = Time.time + 10f; Time.time < until && (Piecemeal.Busy || BeachCrabs().Count == 0);)
        {
            yield return null;
        }
        MapHandler map = Singleton<MapHandler>.Instance;
        Vector3[] fires = Map.Campfires(), scene = SceneFires();
        Info("the map's campfires", string.Join(", ", fires.Select(f => f.ToString("F0"))) + $"; in the whole scene {scene.Length}: {string.Join(", ", scene.Select(f => f.ToString("F0")))}");
        Vector3 fire = map.segments[0].segmentCampfire.GetComponentInChildren<Campfire>(true).transform.position;
        Check("the map's four campfires are known from the start, also those of parts nobody is in yet, and nothing else is one", fires.Length == 4 && scene.Length == 4 && FromFires(fire, fires) < 0.1f && scene.All(f => FromFires(f, fires) < 0.1f),
            $"{fires.Length} known, {scene.Length} in the scene");

        List<BeachCrab> crabs = BeachCrabs();
        float homes = crabs.Min(c => FromFires(c.startPos, fires)), now = crabs.Min(c => FromFires(c.transform.position, fires));
        Check("the crabs out on the beach live 40 m or more from every campfire, all of them there (17)", crabs.Count == Crabs.MaxCrabs && homes >= FireRoom && now >= FireRoom,
            $"{crabs.Count} of {Crabs.MaxCrabs}; the nearest spot {homes:0.0} m from a campfire, the nearest crab {now:0.0} m");
        Transform beach = map.segments[0].segmentParent.transform;
        Campfire wing = BurningWing();
        int byWing = 0, inBoxes = 0;
        DrawsAwayFromFires("crabs", Crabs.MaxCrabs, fires, () =>
        {
            List<Vector3> spots = CrabSpots(beach);
            byWing += NewMobs.MindCampfires && wing != null ? spots.Count(s => Vector3.Distance(s, wing.transform.position) < FireRoom) : 0;
            inBoxes += NewMobs.MindCampfires ? spots.Count(s => !OnlyGroundAt(s)) : 0;
            return spots;
        });
        Info("the crashed plane's burning wing is no campfire to them", $"there: {wing != null}; in the ten draws {byWing} crabs live within 40 m of it");
        Info("crabs' spots with something solid there that is not the map's ground", $"{inBoxes} in the ten draws");
        yield return null;

        List<GameObject> made = new List<GameObject>();
        Protect(true);
        Action calm = CalmForMeasuring();
        try
        {
            Vector3 stand = StandNear(fire, 2f, 6f) ?? StandNear(fire, 2f, 9f, firm: false) ?? fire + Vector3.forward * 3f;
            yield return WarpOnto(stand + Vector3.up * 1.05f);
            yield return UntilUp(local);
            // A Portable Stove somebody sets up is no campfire of the map's.
            GameObject stove = PhotonNetwork.InstantiateRoomObject("PortableStovetop_Placed", stand + Vector3.forward * 1.5f, Quaternion.identity);
            made.Add(stove);
            yield return new WaitForSeconds(0.5f);
            Check("a Portable Stove somebody sets up is none of the campfires they keep away from", Map.Campfires().Length == fires.Length, $"{Map.Campfires().Length} campfires with it, {fires.Length} without");
            // (Away with it: a crab let go right at it is pushed through the ground.)
            PhotonNetwork.Destroy(stove);
            yield return null;

            // Twenty of them round the campfire just outside its 40 m, left to themselves; one dropped by it beside the scout.
            BeachCrab Drop(Vector3 at)
            {
                GameObject crab = PhotonNetwork.InstantiateItemRoom(Crabs.PrefabName, at + Vector3.up * 0.1f, Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f));
                made.Add(crab);
                return crab.GetComponent<BeachCrab>();
            }
            // (From a scout's hand: it falls a metre.)
            BeachCrab LetGo(Vector3 at) => Drop(at + Vector3.up * 0.9f);
            List<Vector3> spots = RoundTheFire(fire, FireRoom + 0.5f, FireRoom + 6f, 20, hit => hit.normal.y > 0.82f && Topmost(hit.point) && OnlyGroundAt(hit.point) && Crabs.LevelAround(hit.point) && Map.TryGetBiome(hit.collider, out Biome.BiomeType biome) && biome == Biome.BiomeType.Shore);
            // And all about the campfire, as if scouts had carried them there and dropped them.
            List<Vector3> dropped = RoundTheFire(fire, 4f, 34f, 40, hit => hit.normal.y > 0.8f && Topmost(hit.point) && Map.TryGetBiome(hit.collider, out Biome.BiomeType biome) && biome == Biome.BiomeType.Shore);
            List<BeachCrab> about = dropped.Select(LetGo).ToList();
            // How long each of those took to get out of the 40 m, and where those put back (under the map) had got to.
            float[] outs = new float[dropped.Count];
            Dictionary<BeachCrab, (Vector3 at, int put)> last = new Dictionary<BeachCrab, (Vector3 at, int put)>();
            List<(Vector3 at, string over)> under = new List<(Vector3 at, string over)>();
            Dictionary<BeachCrab, float> lastPut = new Dictionary<BeachCrab, float>();
            void Outs(float from)
            {
                for (int i = 0; i < about.Count; i++)
                {
                    // (Fallen deep under the map is not out.)
                    outs[i] = outs[i] == 0f && FromFires(about[i].transform.position, fires) >= FireRoom && !NewMobs.UnderTheMap(about[i].transform.position) ? Time.time - from : outs[i];
                }
            }
            void PutBackFrom(BeachCrab crab)
            {
                if (last.TryGetValue(crab, out (Vector3 at, int put) was) && crab.PutBacks > was.put)
                {
                    lastPut[crab] = Time.time;
                    if (under.Count < 4)
                    {
                        under.Add((was.at, WhatIsOver(was.at)));
                    }
                }
                last[crab] = (crab.transform.position, crab.PutBacks);
            }
            string Ways() => string.Join(", ", about.Select((c, i) => $"{FromFires(dropped[i], fires):0} m {(outs[i] > 0f ? $"{outs[i]:0} s" : $"now {FromFires(c.transform.position, fires):0} m at {c.transform.position:F0}, {c.mobState}")}{(c.PutBacks > 0 ? $", put back {c.PutBacks}, the last time {Time.time - lastPut[c]:0} s ago, now {FromFires(c.transform.position, fires):0} m, its spot {c.startPos:F1}" : "")}"));
            List<string> at0 = spots.Select(WhatIsAt).ToList();
            List<BeachCrab> round = spots.Select(Drop).ToList();
            BeachCrab beside = LetGo(GroundUnder(local.Center + local.data.lookDirection_Flat * 1.2f + Vector3.up * 0.5f));
            FireWatch watch = new FireWatch(fires);
            EdgeLog edge = new EdgeLog(fire);
            List<string> flung = null;
            bool went = false;
            float nearScout = 0f, outAt = -1f, began = Time.time;
            List<string> way = new List<string>();
            float nextNote = Time.time;
            for (float until = Time.time + 100f; Time.time < until;)
            {
                yield return null;
                watch.Frames++;
                foreach (BeachCrab crab in round.Where(c => c != null))
                {
                    watch.Look(crab, crab.transform.position);
                    Look(edge, crab);
                }
                Outs(began);
                about.ForEach(PutBackFrom);
                round.ForEach(PutBackFrom);
                PutBackFrom(beside);
                if (flung == null && Time.time > began + 1.2f)
                {
                    flung = round.Select((c, i) => (off: Vector3.Distance(c.transform.position, spots[i]), i)).Where(c => c.off > 1.5f).Select(c => $"{c.off:0.0} m off its spot {spots[c.i]:F1} after 1.2 s, where there was: {at0[c.i]}").ToList();
                }
                went |= beside.Target != null || about.Any(c => c.Target != null);
                nearScout += Vector3.Distance(beside.transform.position, local.Center) < 2.2f ? Time.deltaTime : 0f;
                outAt = outAt < 0f && FromFires(beside.transform.position, fires) >= FireRoom ? Time.time - began : outAt;
                if (Time.time >= nextNote)
                {
                    nextNote += 7.5f;
                    way.Add(FromFires(beside.transform.position, fires).ToString("0"));
                    LookAtPoint(local, beside.transform.position);
                }
            }
            Check("crabs right outside a campfire's 40 m never go over that edge on foot, a scout at the fire; any flung over it come out again (17)", spots.Count >= 6 && edge.Walked == 0 && edge.StillInside == 0 && watch.Went > 20f,
                $"{spots.Count} of 20 put round {fire:F0}; {edge}; {watch}; put back at their spots (got under the map) {round.Sum(c => c.PutBacks)} times");
            Info("those flung from their spots as they were put there", $"{flung?.Count ?? -1} of {round.Count}: {(flung != null ? string.Join(" | ", flung) : "")}");
            Check("crabs by the edge of a campfire's 40 m turn to and fro no more than elsewhere (17)", edge.FlipsAMinute < Mathf.Max(15f, edge.FlipsElsewhere * 1.5f), $"{edge.FlipsAMinute:0.0} a minute there, {edge.FlipsElsewhere:0.0} elsewhere; {edge.Tremblers}");
            Check("crabs dropped anywhere about a campfire go for nobody and find their way out of its 40 m (17)", !went && about.Count >= 20 && outs.Count(o => o > 0f) >= about.Count * 0.9f,
                $"{outs.Count(o => o > 0f)} of {about.Count} out within {Time.time - began:0} s, {outs.Where(o => o > 0f).DefaultIfEmpty().Average():0} s on average: {Ways()}");
            Info("crabs found under the map", $"{about.Concat(round).Append(beside).Sum(c => c.PutBacks)} times in all, the first of them: {string.Join(" | ", under.Select(u => $"at {u.at:F1}, {FromFires(u.at, fires):0} m from the campfire: {u.over}"))}");
            Check("a crab dropped beside a scout at a campfire goes for nobody and makes off from it (17)", !went && FromFires(beside.transform.position, fires) > 15f,
                $"went for a scout: {went}; within reach of them for {nearScout:0.0} s; its distance from the campfire, every 7.5 s: {string.Join(" ", way)}; outside the 40 m after {(outAt < 0f ? "more than 100" : outAt.ToString("0"))} s, its spot now {FromFires(beside.startPos, fires):0} m from it");

            // In a scout's hands by the campfire it pinches as anywhere.
            beside.Unaware = true;
            // (It may have pinched them, and fallen out of their hand, before the way into the hand is over.)
            int pinches = Crabs.PinchesTaken;
            yield return SpawnIntoHand(Crabs.Template);
            bool pinched = false;
            for (float until = Time.time + 8f; Time.time < until && !pinched;)
            {
                pinched = Crabs.PinchesTaken > pinches;
                yield return null;
            }
            Check("held by a campfire, a crab still pinches its holder (17)", pinched, $"{FromFires(local.Center, fires):0.0} m from the campfire; pinched {pinched}; in the hand now {(local.data.currentItem != null ? local.data.currentItem.name : "nothing")}");
            // (A look at where one of them was found under the map, on its way.)
            Vector3? hole = under.Where(u => FromFires(u.at, fires) > 12f).Select(u => (Vector3?)u.at).FirstOrDefault();
            Vector3? see = hole.HasValue ? StandNear(hole.Value, 2f, 9f, firm: false) : null;
            if (see.HasValue)
            {
                yield return WarpOnto(see.Value + Vector3.up * 1.05f);
                for (int i = 0; i < 20; i++)
                {
                    LookAtPoint(local, hole.Value);
                    yield return null;
                }
                Screenshot("mobfire-under-the-map");
                yield return new WaitForSeconds(0.5f);
                Info("the picture of it", $"from {local.Center:F1}, {Vector3.Distance(local.Center, hole.Value):0.0} m from {hole.Value:F1}");
            }
            if (wing != null)
            {
                Vector3 byIt = StandNear(wing.transform.position, 2f, 6f) ?? StandNear(wing.transform.position, 2f, 9f, firm: false) ?? wing.transform.position + Vector3.forward * 3f;
                yield return WarpOnto(byIt + Vector3.up * 1.05f);
                yield return UntilUp(local);
                Info("the fast-forward by the burning wing", $"{Vector3.Distance(local.Center, wing.transform.position):0.0} m from it: a fire for it {FastForward.FireOf(local) == wing}, burning {wing.Lit}");
            }
        }
        finally
        {
            foreach (GameObject each in made.Where(m => m != null))
            {
                PhotonNetwork.Destroy(each);
            }
            calm();
            Protect(false);
        }
    }

    /// <summary>The snakes and the goats by the campfire between the Tropics and the Alps, then all three kinds at the edge of a campfire's 40 m on a level floor.</summary>
    private IEnumerator MobCampfireCheck()
    {
        Character local = Local;
        MapHandler map = Singleton<MapHandler>.Instance;
        bool fresh = Snakes.All.Count == 0;
        yield return ToTheSnakes();
        Vector3[] fires = Map.Campfires();
        if (Snakes.All.Count == 0)
        {
            Info("the snakes, the goats and the campfires are skipped", $"no snakes ({Map.CurrentPlace}); a map with the Tropics and the Alps (14, 143)");
            yield break;
        }
        for (float until = Time.time + 20f; Time.time < until && Piecemeal.Busy;)
        {
            yield return null;
        }
        List<Snake> ground = Snakes.All.Where(s => s != null && !s.IsTree).ToList(), tree = Snakes.All.Where(s => s != null && s.IsTree).ToList();
        if (fresh)
        {
            // (Placed just now, by the rule as it is.)
            float homes = ground.Min(s => FromFires(s.Home, fires)), now = Snakes.All.Min(s => FromFires(s.Head, fires)), trees = tree.Count == 0 ? float.MaxValue : tree.Min(s => FromFires(s.Home, fires));
            Check("the snakes out in the Tropics live 40 m or more from every campfire, all of them there (17)", ground.Count + tree.Count == Snakes.GroundCount + Snakes.TreeCount && homes >= FireRoom && trees >= FireRoom && now >= FireRoom,
                $"{ground.Count} on the ground, {tree.Count} in trees; the nearest spot on the ground {homes:0.0} m from a campfire, in a tree {trees:0} m, the nearest snake {now:0.0} m");
        }
        Transform tropics = map.segments[(int)Segment.Tropics].segmentParent.transform;
        DrawsAwayFromFires("ground snakes", Snakes.GroundCount, fires, () => SnakeSpots(tropics));
        yield return null;

        MapHandler.JumpToSegment(Segment.Alpine);
        yield return new WaitForSeconds(8f);
        for (float until = Time.time + 15f; Time.time < until && (Piecemeal.Busy || Goats.All.Count == 0);)
        {
            yield return null;
        }
        fires = Map.Campfires();
        List<Goat> goats = Goats.All.Where(g => g != null).ToList();
        if (Map.CurrentPlace != Place.Alpine || goats.Count == 0)
        {
            Info("the goats and the campfires are skipped", $"no goats ({Map.CurrentPlace}); a map with the Tropics and the Alps (14, 143)");
            yield break;
        }
        float goatHomes = goats.Min(g => FromFires(g.Home, fires)), goatsNow = goats.Min(g => FromFires(g.Feet, fires));
        Check("the goats out in the Alps live 40 m or more from every campfire, all of them there (17)", goats.Count == Goats.MaxGoats && goatHomes >= FireRoom && goatsNow >= FireRoom,
            $"{goats.Count} of {Goats.MaxGoats}; the nearest spot {goatHomes:0.0} m from a campfire, the nearest goat {goatsNow:0.0} m");
        Transform alps = map.segments[(int)Segment.Alpine].segmentParent.transform;
        DrawsAwayFromFires("goats", Goats.MaxGoats, fires, () => GoatSpots(alps));
        yield return null;

        List<GameObject> made = new List<GameObject>();
        Protect(true);
        Action calm = CalmForMeasuring();
        try
        {
            // ---- Round the campfire between the two, just outside its 40 m: half of them told to go to it, the rest left to themselves.
            Vector3 fire = map.segments[(int)Segment.Tropics].segmentCampfire.GetComponentInChildren<Campfire>(true).transform.position;
            Vector3 stand = StandNear(fire, 2f, 6f) ?? StandNear(fire, 2f, 9f, firm: false) ?? fire + Vector3.forward * 3f;
            yield return WarpOnto(stand + Vector3.up * 1.05f);
            yield return UntilUp(local);
            List<Vector3> forSnakes = RoundTheFire(fire, FireRoom + 0.5f, FireRoom + 6f, 10, hit => hit.normal.y > 0.85f && Map.TryGetBiome(hit.collider, out Biome.BiomeType biome) && biome == Biome.BiomeType.Tropics && Goats.LevelAround(hit.point));
            List<Snake> nearSnakes = ground.Take(forSnakes.Count).ToList();
            List<Vector3> snakeHomes = nearSnakes.Select(s => s.home).ToList();
            for (int i = 0; i < nearSnakes.Count; i++)
            {
                nearSnakes[i].home = forSnakes[i];
                nearSnakes[i].PlaceAt(forSnakes[i], fire);
                nearSnakes[i].WanderAlone();
            }
            FireWatch snakesSeen = new FireWatch(fires);
            int putBack = NewMobs.PutBack, held = 0;
            float nextOrder = 0f;
            for (float until = Time.time + 45f; Time.time < until;)
            {
                if (Time.time >= nextOrder)
                {
                    nextOrder = Time.time + 12f;
                    for (int i = 0; i < nearSnakes.Count; i += 2)
                    {
                        nearSnakes[i].WanderTowards(fire);
                    }
                }
                yield return null;
                snakesSeen.Frames++;
                foreach (Snake snake in nearSnakes)
                {
                    snakesSeen.Look(snake, snake.Head);
                    held += snake.CrawlStop == "a campfire" ? 1 : 0;
                }
            }
            Check("snakes right outside a campfire's 40 m never go over that edge, also when they want to get to the fire (17)", nearSnakes.Count >= 4 && snakesSeen.Nearest >= FireRoom - 0.05f && snakesSeen.Went > 20f,
                $"{nearSnakes.Count} round {fire:F0}, held at the edge in {held} of their frames, put back at their spots {NewMobs.PutBack - putBack} times; {snakesSeen}");
            for (int i = 0; i < nearSnakes.Count; i++)
            {
                nearSnakes[i].home = snakeHomes[i];
                nearSnakes[i].PlaceAt(snakeHomes[i], fire);
            }

            // ---- The goats at the campfire on top of the Alps, whose ground reaches up to it (and at the one below as well, if it has room for them).
            foreach (int part in new[] { (int)Segment.Tropics, (int)Segment.Alpine })
            {
                Vector3 alpine = map.segments[part].segmentCampfire.GetComponentInChildren<Campfire>(true).transform.position;
                int level = 0, ofAlps = 0, roomy = 0;
                List<Vector3> forGoats = RoundTheFire(alpine, FireRoom + 0.5f, FireRoom + 8f, 8, hit =>
                {
                    bool flat = hit.normal.y > 0.8f, here = flat && Map.TryGetBiome(hit.collider, out Biome.BiomeType biome) && biome == Biome.BiomeType.Alpine, room = here && Goat.RoomAt(hit.point);
                    level += flat ? 1 : 0;
                    ofAlps += here ? 1 : 0;
                    roomy += room ? 1 : 0;
                    return room && Goats.LevelAround(hit.point);
                });
                if (forGoats.Count < 3)
                {
                    Info("no goats round this campfire", $"{alpine:F0}: {level} places level enough 40.5 to 48 m from it, {ofAlps} of them the Alps' ground, {roomy} with room for a goat, {forGoats.Count} taken");
                    continue;
                }
                Vector3 there = StandNear(alpine, 2f, 6f) ?? StandNear(alpine, 2f, 9f, firm: false) ?? alpine + Vector3.forward * 3f;
                yield return WarpOnto(there + Vector3.up * 1.05f);
                yield return UntilUp(local);
                List<Goat> nearGoats = goats.Take(forGoats.Count).ToList();
                List<Vector3> goatHomesWere = nearGoats.Select(g => g.Home).ToList();
                for (int i = 0; i < nearGoats.Count; i++)
                {
                    nearGoats[i].Unaware = true;
                    nearGoats[i].PlaceAt(forGoats[i], alpine);
                }
                FireWatch goatsSeen = new FireWatch(fires);
                EdgeLog goatEdge = new EdgeLog(alpine);
                putBack = NewMobs.PutBack;
                held = 0;
                nextOrder = 0f;
                for (float until = Time.time + 45f; Time.time < until;)
                {
                    if (Time.time >= nextOrder)
                    {
                        nextOrder = Time.time + 12f;
                        for (int i = 0; i < nearGoats.Count; i += 2)
                        {
                            nearGoats[i].RoamTo(alpine);
                        }
                    }
                    yield return null;
                    goatsSeen.Frames++;
                    foreach (Goat goat in nearGoats)
                    {
                        goatsSeen.Look(goat, goat.Feet);
                        goatEdge.Look(goat, goat.Feet, goat.transform.eulerAngles.y, !goat.leaping, $"{goat.Doing}{(goat.leaping ? ", in a leap" : "")}, {goat.Falls} falls");
                        held += goat.LastStop == "a campfire" ? 1 : 0;
                    }
                }
                Check("goats right outside a campfire's 40 m never go over that edge, also when they want to get to the fire (17)", goatsSeen.Nearest >= FireRoom - 0.05f && goatsSeen.Went > 20f,
                    $"{nearGoats.Count} round {alpine:F0}, last stopped by the campfire in {held} of their frames, put back at their spots {NewMobs.PutBack - putBack} times; {goatsSeen}; {goatEdge}");
                for (int i = 0; i < nearGoats.Count; i++)
                {
                    nearGoats[i].PlaceAt(goatHomesWere[i], alpine);
                }
            }
            yield return WarpOnto(stand + Vector3.up * 1.05f);
            yield return UntilUp(local);
            yield return AtTheEdge(made, ground.Last(), goats.Last());
        }
        finally
        {
            foreach (Snake snake in Snakes.All.Where(s => s != null))
            {
                snake.Unaware = false;
            }
            foreach (Goat goat in Goats.All.Where(g => g != null))
            {
                goat.Unaware = false;
                goat.Puppet = false;
            }
            foreach (GameObject each in made.Where(m => m != null))
            {
                PhotonView view = each.GetComponent<PhotonView>();
                if (view != null)
                {
                    PhotonNetwork.Destroy(each);
                }
                else
                {
                    UnityEngine.Object.Destroy(each);
                }
            }
            NewMobs.LookForCampfires();
            calm();
            Protect(false);
        }
    }

    /// <summary>A level floor in the open air and a campfire of the test's own (a Portable Stove under another name): each kind at the edge of its 40 m.</summary>
    private IEnumerator AtTheEdge(List<GameObject> made, Snake snake, Goat goat)
    {
        Character local = Local;
        GameObject floor = FloorInTheSky(local.Center, 64f, 20f, out Vector3 middle, out Vector3 along);
        if (floor == null)
        {
            Fail("room for a level floor of 64 × 20 m in the open air", "none over the campfire");
            yield break;
        }
        made.Add(floor);
        Vector3 aside = Vector3.Cross(Vector3.up, along);
        // Along the floor: 0 in its middle, the campfire's 40 m end at -4 (while it stands at -44).
        Vector3 On(float x, float across = 0f) => middle + along * x + aside * across;
        GameObject stove = PhotonNetwork.InstantiateRoomObject("PortableStovetop_Placed", On(-44f), Quaternion.identity);
        made.Add(stove);
        yield return null;
        Campfire campfire = stove.GetComponentInChildren<Campfire>(true);
        campfire.nameOverride = "";
        void FireAt(Vector3 at)
        {
            stove.transform.position = at;
            NewMobs.LookForCampfires();
        }
        FireAt(On(-44f));
        float FromFire(Vector3 at) => Vector3.Distance(at, campfire.transform.position);
        Info("the test's campfire", $"{campfire.transform.position:F1}, the floor's middle {middle:F1}; the floor at -4 m is {FromFire(On(-4f)):0.00} m from it; known to them: {Map.Campfires().Length} campfires; by it at 39.5 m: {NewMobs.ByCampfire(On(-4.5f))}, at 40.5 m: {NewMobs.ByCampfire(On(-3.5f))}");
        foreach (Snake other in Snakes.All.Where(s => s != null))
        {
            other.Ignore();
        }
        foreach (Goat other in Goats.All.Where(g => g != null))
        {
            other.Unaware = true;
        }
        Vector3 snakeHome = snake.home, goatHome = goat.Home;
        BeachCrab crab = null;
        float tall = 1.05f;
        IEnumerator Hop(Vector3 feet)
        {
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, feet + Vector3.up * tall, false);
            yield return null;
            // (A scout in the middle of a warp is nobody to a goat.)
            for (float until = Time.time + 3f; Time.time < until && (local.warping || Vector3.Distance(local.Center, feet + Vector3.up * tall) > 1f);)
            {
                yield return null;
            }
        }
        IEnumerator Watch(float seconds, FireWatch log, object who, Func<Vector3> at, Action each = null)
        {
            for (float until = Time.time + seconds; Time.time < until;)
            {
                yield return null;
                log.Frames++;
                log.Look(who, at());
                LookAtPoint(local, at());
                each?.Invoke();
            }
        }
        Vector3[] fires() => new[] { campfire.transform.position };

        yield return WarpOnto(On(20f) + Vector3.up * tall);
        yield return UntilUp(local);
        tall = local.Center.y - middle.y;

        // ---- A ground snake after a scout who goes in.
        snake.home = On(12f);
        snake.PlaceAt(On(8.5f), On(0f));
        yield return Hop(On(-1f));
        snake.Unaware = false;
        FireWatch log = new FireWatch(fires());
        bool chased = false;
        for (float until = Time.time + 6f; Time.time < until && !chased;)
        {
            chased = snake.Target == local && snake.Doing == "Chasing";
            yield return null;
        }
        yield return Watch(1f, log, snake, () => snake.Head);
        float gap = Vector3.Distance(snake.Head, local.Center);
        bool still = snake.Target == local;
        yield return Hop(On(-8f));
        float gaveUp = -1f, hopped = Time.time;
        bool again = false;
        yield return Watch(10f, log, snake, () => snake.Head, () =>
        {
            gaveUp = gaveUp < 0f && snake.Target == null ? Time.time - hopped : gaveUp;
            again |= gaveUp >= 0f && snake.Target != null;
        });
        Check("a snake after a scout who goes within 40 m of a campfire gives up at once and stays outside (17)", chased && still && gaveUp >= 0f && gaveUp < 0.3f && !again && log.Nearest >= FireRoom - 0.05f,
            $"after them {chased}, {gap:0.0} m behind them as they went in to {FromFire(local.Center):0.0} m from the campfire (still after them then: {still}); gave up {(gaveUp < 0f ? "never" : $"{gaveUp:0.00} s later")}, went for them again there: {again}; {log}");
        snake.home = On(4f);
        snake.PlaceAt(On(-2.5f), On(-10f));
        bool noticed = false;
        FireWatch calmLog = new FireWatch(fires());
        float closest = float.MaxValue;
        yield return Watch(8f, calmLog, snake, () => snake.Head, () =>
        {
            noticed |= snake.Target != null;
            closest = Mathf.Min(closest, Vector3.Distance(snake.Head, local.Center));
        });
        snake.PlaceAt(On(4f), On(-10f));
        yield return Hop(On(-2f));
        bool outside = false;
        for (float until = Time.time + 4f; Time.time < until && !outside;)
        {
            outside = snake.Target == local;
            yield return null;
        }
        Check("a snake leaves a scout within 40 m of a campfire alone, and goes for them once they are out of there (17)", !noticed && outside && calmLog.Nearest >= FireRoom - 0.05f,
            $"for 8 s as near as {closest:0.0} m to them, noticed: {noticed}; at {FromFire(local.Center):0.0} m from the campfire: gone for {outside}; {calmLog}");
        snake.Ignore();
        snake.home = On(28f, 8f);
        snake.PlaceAt(snake.home, On(0f));
        snake.Puppet = true;

        // ---- A goat's charge at a scout who goes in.
        goat.PlaceAt(On(15f), On(0f));
        yield return Hop(On(-1.5f));
        int rams = Goats.RamsTaken, misses = Goats.Misses;
        goat.Puppet = true;
        goat.ChargeAt(local);
        for (float until = Time.time + 4f; Time.time < until && !(goat.Doing == "Charging" && Vector3.Distance(goat.Feet, On(15f)) > 4f);)
        {
            yield return null;
        }
        string doing = goat.Doing;
        FireAt(On(-36f));
        FireWatch run = new FireWatch(fires());
        float reachedEdge = -1f, top = 0f;
        float ran = Time.time;
        yield return Watch(5f, run, goat, () => goat.Feet, () =>
        {
            top = Mathf.Max(top, goat.Speed);
            reachedEdge = reachedEdge < 0f && goat.Doing != "Charging" ? Time.time - ran : reachedEdge;
        });
        Check("a goat charging a scout who goes within 40 m of a campfire stops at the edge (17)", doing == "Charging" && goat.LastStop == "a campfire" && Goats.Misses == misses + 1 && Goats.RamsTaken == rams && run.Nearest >= FireRoom - 0.05f && run.Nearest < FireRoom + 1f,
            $"{doing} as they went in to {FromFire(local.Center):0.0} m; its charge ended {reachedEdge:0.0} s later: {goat.LastStop}; up to {top:0.0} m/s; rams {Goats.RamsTaken - rams}, misses {Goats.Misses - misses}; {run}");
        FireAt(On(-44f));
        yield return Hop(On(-9f));
        goat.Puppet = false;
        goat.PlaceAt(On(-2f), On(-9f));
        goat.GrazeNow(30f);
        goat.Unaware = false;
        bool sees = false, decided = false;
        int decisions = Goats.DecidedAt.Count;
        for (float until = Time.time + 4f; Time.time < until;)
        {
            goat.DecideSoon();
            Goats.NextRoll = 0.99f;
            sees |= goat.Noticed() != null;
            yield return null;
        }
        decided = Goats.DecidedAt.Count > decisions;
        float insideBy = Vector3.Distance(goat.Feet, local.Center);
        yield return Hop(On(5f));
        bool seesOutside = goat.Noticed() == local;
        goat.Unaware = true;
        Goats.NextRoll = null;
        Check("a goat takes no notice of a scout within 40 m of a campfire, and does of one outside (17)", !sees && !decided && seesOutside, $"{insideBy:0.0} m from it: noticed {sees}, decided about them {decided}; outside, at {FromFire(local.Center):0.0} m from the campfire: noticed {seesOutside}");
        goat.PlaceAt(On(28f, -8f), On(0f));
        goat.Puppet = true;

        // ---- A crab.
        IEnumerator FreshCrab(Vector3 at)
        {
            if (crab != null)
            {
                PhotonNetwork.Destroy(crab.gameObject);
            }
            crab = PhotonNetwork.InstantiateItemRoom(Crabs.PrefabName, at + Vector3.up * 0.1f, Quaternion.identity).GetComponent<BeachCrab>();
            crab.Unaware = crab.Still = true;
            made.Add(crab.gameObject);
            for (float until = Time.time + 8f; Time.time < until && crab.mobState != Mob.MobState.Walking;)
            {
                yield return null;
            }
            yield return new WaitForSeconds(0.5f);
        }
        yield return FreshCrab(On(-0.5f));
        yield return Hop(On(-2.3f));
        yield return new WaitForSeconds(5.5f);
        crab.Still = crab.Unaware = false;
        bool after = false;
        for (float until = Time.time + 4f; Time.time < until && !after;)
        {
            after = crab.Target == local;
            yield return null;
        }
        float since = Time.time;
        yield return new WaitForSeconds(0.5f);
        float crabGap = Vector3.Distance(crab.transform.position, local.Center);
        // (A snap it has begun it ends first, wherever they are.)
        bool snapping = crab.Striking;
        yield return Hop(On(-7f));
        FireWatch crabLog = new FireWatch(fires());
        float let = -1f;
        hopped = Time.time;
        float letSince = 0f;
        yield return Watch(10f, crabLog, crab, () => crab.transform.position, () =>
        {
            if (let < 0f && crab.Target == null)
            {
                let = Time.time - hopped;
                letSince = Time.time - since;
            }
        });
        Check("a crab after a scout who goes within 40 m of a campfire gives up at once and stays outside (17)", after && let >= 0f && let < (snapping ? 1.5f : 0.3f) && letSince < Crabs.MinChaseSeconds && crabLog.Nearest >= FireRoom - 0.05f,
            $"after them {after}, {crabGap:0.0} m from them as they went in, in the middle of a snap {snapping}; gave up {(let < 0f ? "never" : $"{let:0.00} s later, {letSince:0.0} s into the chase")}; {crabLog}");
        yield return FreshCrab(On(-3.2f));
        yield return Hop(On(-4.7f));
        yield return new WaitForSeconds(5.5f);
        float crabNear = Vector3.Distance(crab.transform.position, local.Center);
        crab.Still = crab.Unaware = false;
        bool crabNoticed = false;
        for (float until = Time.time + 3f; Time.time < until;)
        {
            crabNoticed |= crab.Target != null;
            yield return null;
        }
        Check("a crab leaves a scout within 40 m of a campfire alone (17)", !crabNoticed, $"{Goats.Flat(On(-3.2f), On(-4.7f)):0.0} m from them ({crabNear:0.0} m from their middle), they {FromFire(local.Center):0.0} m from the campfire: gone for {crabNoticed}");

        // ---- Past a campfire beside their way: round it.
        FireAt(On(0f, 37f));
        snake.Puppet = false;
        snake.PlaceAt(On(-17f), On(17f));
        yield return Hop(On(17f));
        snake.Unaware = false;
        snake.GoFor(local);
        snake.state = Snake.State.Chasing;
        FireWatch past = new FireWatch(fires());
        float arrived = -1f, started = Time.time;
        for (float until = Time.time + 16f; Time.time < until && arrived < 0f;)
        {
            yield return null;
            past.Frames++;
            past.Look(snake, snake.Head);
            LookAtPoint(local, snake.Head);
            arrived = Vector3.Distance(snake.Head, local.Center) < 3f ? Time.time - started : arrived;
        }
        Check("a snake whose way to a scout leads past a campfire goes round it, 40 m off, and gets to them (17)", arrived > 0f && past.Nearest >= FireRoom - 0.05f,
            $"34 m apart, the straight way 37 m from the campfire at its nearest: {(arrived < 0f ? $"not there after 16 s, {Vector3.Distance(snake.Head, local.Center):0.0} m off, {snake.Doing}, {snake.LastSearch}" : $"there after {arrived:0.0} s")}; {past}");
        snake.Ignore();
        snake.PlaceAt(On(28f, 8f), On(0f));
        snake.Puppet = true;

        FireAt(On(0f, 39f));
        yield return Hop(On(24f, -6f));
        yield return FreshCrab(On(-14f, -0.5f));
        goat.PlaceAt(On(-14f, 0.5f), On(14f));
        goat.RoamTo(On(14f, 0.5f));
        crab.Still = false;
        crab.Unaware = true;
        crab.patrolPos = On(14f, -0.5f);
        crab.untilNextPatrolPos = 1000f;
        FireWatch goatPast = new FireWatch(fires()), crabPast = new FireWatch(fires());
        float goatThere = -1f, crabThere = -1f;
        started = Time.time;
        for (float until = Time.time + 45f; Time.time < until && (goatThere < 0f || crabThere < 0f);)
        {
            yield return null;
            goatPast.Frames++;
            crabPast.Frames++;
            goatPast.Look(goat, goat.Feet);
            crabPast.Look(crab, crab.transform.position);
            LookAtPoint(local, crab.transform.position);
            goatThere = goatThere < 0f && Goats.Flat(goat.Feet, On(14f, 0.5f)) < 1f ? Time.time - started : goatThere;
            crabThere = crabThere < 0f && Goats.Flat(crab.transform.position, On(14f, -0.5f)) < 1f ? Time.time - started : crabThere;
        }
        Check("goats and crabs whose way leads past a campfire go round it, 40 m off, and get there (17)", goatThere > 0f && crabThere > 0f && goatPast.Nearest >= FireRoom - 0.05f && crabPast.Nearest >= FireRoom - 0.05f,
            $"28 m, the straight way 38,5 m (goat) and 39,5 m (crab) from the campfire at its nearest: the goat there after {goatThere:0.0} s ({goat.Doing}, last stopped by {goat.LastStop}), the crab after {crabThere:0.0} s; goat: {goatPast}; crab: {crabPast}");

        // ---- Too near to one (knocked, fallen or dropped there): out again.
        FireAt(On(-44f));
        yield return Hop(On(22f));
        yield return FreshCrab(On(-10f, -6f));
        snake.Puppet = false;
        snake.home = On(8f);
        snake.PlaceAt(On(-8f), On(-20f));
        snake.WanderAlone();
        goat.Puppet = false;
        goat.Unaware = true;
        goat.PlaceAt(On(-10f, 6f), On(-20f));
        goat.home = On(8f, 4f);
        crab.Still = false;
        FireWatch outLog = new FireWatch(fires());
        float[] outAfter = { -1f, -1f, -1f };
        float[] furthest = new float[3];
        float backIn = 0f;
        started = Time.time;
        for (float until = Time.time + 60f; Time.time < until && outAfter.Any(o => o < 0f);)
        {
            yield return null;
            outLog.Frames++;
            Vector3[] at = { crab.transform.position, snake.Head, goat.Feet };
            for (int i = 0; i < 3; i++)
            {
                float off = FromFire(at[i]);
                outLog.Look(i, at[i]);
                outAfter[i] = outAfter[i] < 0f && off >= FireRoom ? Time.time - started : outAfter[i];
                furthest[i] = Mathf.Max(furthest[i], off);
                backIn = Mathf.Max(backIn, Mathf.Min(furthest[i], FireRoom) - off);
            }
            LookAtPoint(local, crab.transform.position);
        }
        yield return new WaitForSeconds(3f);
        Check("a crab, a snake and a goat within 40 m of a campfire go out of there, never nearer to it (17)", outAfter.All(o => o > 0f) && backIn < 0.3f && FromFire(crab.startPos) >= FireRoom,
            $"from 34, 36 and 34 m off: the crab out after {outAfter[0]:0.0} s (its spot now {FromFire(crab.startPos):0.0} m from it), the snake after {outAfter[1]:0.0} s, the goat after {outAfter[2]:0.0} s; at most {backIn:0.00} m nearer to it than they had been");
        snake.Unaware = true;
        snake.home = snakeHome;
        snake.PlaceAt(snakeHome, middle);
        goat.PlaceAt(goatHome, middle);
    }
}
