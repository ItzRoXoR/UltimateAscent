using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Peak;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;

namespace UltimateAscent.SmokeTest;

/// <summary>The peak's zombies and the statue the gems go in; the zombies' bodies, worked out more cheaply ("Smoother Game").</summary>
internal sealed partial class Runner
{
    private static List<MushroomZombie> PeakOnes() => FindObjectsByType<MushroomZombie>(FindObjectsSortMode.None).Where(z => z != null && z.character != null && PeakZombies.IsPeakZombie(z, out _)).ToList();

    private static bool Hunts(MushroomZombie zombie) => zombie.currentState == MushroomZombie.State.Chasing || zombie.currentState == MushroomZombie.State.Lunging || zombie.currentState == MushroomZombie.State.LungeRecovery;

    private static string States(IEnumerable<MushroomZombie> zombies) => string.Join(", ", zombies.GroupBy(z => z.currentState).OrderBy(g => g.Key).Select(g => $"{g.Count()} {g.Key}"));

    /// <summary>In the air, 5 m over the ground: 14 m from the statue the gems go in, and 7.5 m from it.</summary>
    private static bool ByTheStatue(Vector3 summit, out Vector3 at, out Vector3 away, out Vector3 near)
    {
        away = near = at = Vector3.zero;
        ScoutStatue statue = FindObjectsByType<ScoutStatue>(FindObjectsSortMode.None).Where(s => s != null).OrderBy(s => Vector3.Distance(s.transform.position, summit)).FirstOrDefault();
        if (statue == null)
        {
            return false;
        }
        Vector3 foot = at = statue.transform.position;
        bool Floor(int k, float off, out Vector3 floor)
        {
            Vector3 above = foot + Quaternion.Euler(0f, k * 15f, 0f) * Vector3.forward * off + Vector3.up * 7f;
            bool hit = Physics.Raycast(above, Vector3.down, out RaycastHit ground, 14f, HelperFunctions.terrainMapMask) && Mathf.Abs(ground.point.y - foot.y) < 4f && Snakes.RoomForScout(ground.point);
            floor = ground.point;
            return hit;
        }

        for (int k = 0; k < 24; k++)
        {
            if (Floor(k, 14f, out Vector3 far) && Floor(k, 7.5f, out Vector3 close))
            {
                away = far + Vector3.up * 5f;
                near = close + Vector3.up * 5f;
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// "statuewakes" (17): 14 m from the statue the gems go in and looking at the sky, the scout wakes none of the peak's zombies;
    /// one is looked at until it chases the scout; then the scout goes on to 9 m, and all fifteen wake up, wherever they are, and
    /// come for the scout, while the one that already did goes on. The scout hangs in the air, out of their reach.
    /// </summary>
    private IEnumerator StatueWakesCheck()
    {
        if (!Rules.Enabled(Lvl.Hazards))
        {
            Info("the check of the statue that wakes the zombies is skipped", $"testing ascent {target}");
            yield break;
        }
        Character local = Local;
        Vector3 home = local.Center;
        Vector2 look = local.data.lookValues;
        Transform summit = PeakHill.Summit();
        if (summit == null)
        {
            Fail("the summit (the game's flare boxes at the peak)");
            yield break;
        }
        Protect(true);
        if (Singleton<MapHandler>.Instance.GetCurrentSegment() < Segment.TheKiln)
        {
            MapHandler.JumpToSegment(Segment.TheKiln);
            yield return new WaitForSeconds(8f);
        }
        if (!ByTheStatue(summit.position, out Vector3 at, out Vector3 away, out Vector3 near))
        {
            Fail("the statue the gems go in, on the peak, with ground 14 m and 7.5 m from it", $"at {at:F1}");
            yield break;
        }
        try
        {
            // From high above (further from them than they wake), so that none is looked at as the scout gets there.
            void LookUp() => local.data.lookValues = new Vector2(local.data.lookValues.x, 85f);
            LookUp();
            Vector3 high = away + Vector3.up * 22f;
            wings = local.gameObject.AddComponent<Wings>();
            wings.Scout = local;
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, high, false);
            wings.Take(new List<Vector3> { high, high + Vector3.down * 0.5f, away }, 3f);
            for (float until = Time.time + 16f; Time.time < until;)
            {
                LookUp();
                yield return null;
            }
            float Off() => Vector3.Distance(local.Center, at);
            List<MushroomZombie> there = PeakOnes();
            Info("the peak's zombies' places", $"{PeakZombies.Places.Count}: {string.Join(", ", PeakZombies.Places.Select(p => $"{Vector3.Distance(p, at):0}"))} m from the statue (at {at:F0}, {Vector3.Distance(at, summit.position):0} m from the summit); one is put there with a scout within {PeakZombies.SpawnRange():0} m; "
                + (there.Count > 0 ? $"it wakes within {there[0].distanceBeforeWakeup:0} m of a scout's look, takes {there[0].initialWakeUpTime:0.0} s to get up, sees scouts from {there[0].distanceBeforeChase:0} m, lives for {there[0].lifetime:0} s" : "none is there"));
            Check("a scout 14 m from the statue who looks at the sky wakes none of the peak's zombies (17)", there.Count >= PeakZombies.ByStatue && there.All(z => z.currentState == MushroomZombie.State.Sleeping),
                $"the scout {Off():0.0} m from the statue; {there.Count} zombies there: {States(there)}");

            // (Those that died or fell off in an earlier check do not come back.)
            int expected = PeakZombies.Count - PeakZombies.dead.Count;

            // One of them is looked at, until it is after the scout.
            MushroomZombie first = there.Where(z => z.currentState == MushroomZombie.State.Sleeping).OrderBy(z => Vector3.Distance(z.character.Center, local.Center)).FirstOrDefault();
            for (float until = Time.time + 25f; Time.time < until && first != null && !(Hunts(first) && first.currentTarget == local);)
            {
                local.data.lookValues = HelperFunctions.DirectionToLook(first.character.Center - MainCamera.instance.transform.position);
                yield return null;
            }
            Dictionary<MushroomZombie, Character> already = PeakOnes().Where(z => Hunts(z) && z.currentTarget != null).ToDictionary(z => z, z => z.currentTarget);
            Dictionary<MushroomZombie, int> asleep = PeakOnes().Where(z => z.currentState == MushroomZombie.State.Sleeping).ToDictionary(z => z, z => 0);
            Info("before the scout goes nearer", $"{Off():0.0} m from the statue; {States(PeakOnes())}; {already.Count} after the scout");

            LookUp();
            wings.Take(new List<Vector3> { away, near }, 5f);
            float crossed = -1f, allUp = -1f, allAfter = -1f;
            int most = 0;
            HashSet<MushroomZombie> gaveUp = new HashSet<MushroomZombie>();
            Dictionary<MushroomZombie, float> up = new Dictionary<MushroomZombie, float>(), after = new Dictionary<MushroomZombie, float>();
            // Each one's place, and where it was and how fast it fell when last seen: some fall off the mountain on their way.
            Dictionary<MushroomZombie, (int place, float under, float falls, float at, MushroomZombie.State state)> seenLast = new Dictionary<MushroomZombie, (int, float, float, float, MushroomZombie.State)>();
            void See(List<MushroomZombie> now)
            {
                foreach (MushroomZombie zombie in now)
                {
                    int place = seenLast.TryGetValue(zombie, out var before) ? before.place : PeakZombies.standing.FirstOrDefault(s => s.Value == zombie).Key;
                    seenLast[zombie] = (place, PeakZombies.Places[place].y - zombie.character.Center.y, -zombie.character.refs.hip.Rig.linearVelocity.y, Time.time, zombie.currentState);
                }
            }

            for (float until = Time.time + 40f; Time.time < until && (allAfter < 0f || Time.time < allAfter + 3f);)
            {
                LookUp();
                if (crossed < 0f && Off() <= PeakZombies.StatueWakes)
                {
                    crossed = Time.time;
                }
                List<MushroomZombie> now = PeakOnes();
                See(now);
                most = Mathf.Max(most, now.Count);
                foreach (MushroomZombie zombie in now)
                {
                    if (zombie.currentState != MushroomZombie.State.Sleeping && !up.ContainsKey(zombie))
                    {
                        up[zombie] = Time.time;
                    }
                    if (Hunts(zombie) && zombie.currentTarget != null && !after.ContainsKey(zombie))
                    {
                        after[zombie] = Time.time;
                    }
                }
                foreach (KeyValuePair<MushroomZombie, Character> each in already)
                {
                    if (each.Key != null && each.Key.currentState != MushroomZombie.State.Dead && (!Hunts(each.Key) || each.Key.currentTarget != each.Value))
                    {
                        gaveUp.Add(each.Key);
                    }
                }
                if (crossed >= 0f && now.Count == expected && allUp < 0f && now.All(up.ContainsKey))
                {
                    allUp = Time.time;
                }
                if (crossed >= 0f && now.Count == expected && allAfter < 0f && now.All(after.ContainsKey))
                {
                    allAfter = Time.time;
                }
                yield return null;
            }
            List<MushroomZombie> last = PeakOnes();
            string Since(float moment) => moment < 0f ? "never" : $"{moment - crossed:0.0} s";
            Check("a scout within 10 m of the statue the gems go in: all fifteen of the peak's zombies wake up (17)", crossed >= 0f && allUp >= 0f && allUp - crossed < 6f,
                $"{(crossed < 0f ? "never got within 10 m" : $"{Off():0.0} m from the statue at the end")}; {asleep.Count} were asleep, {already.Count} after the scout; {most} of {expected} there at most; all awake after {Since(allUp)}; now {States(last)}; the farthest place {PeakZombies.Places.Max(p => Vector3.Distance(p, at)):0} m from the statue");
            Check("and all of them come for the scout, seen or not (17)", allAfter >= 0f && allAfter - crossed < 15f,
                $"all after the scout after {Since(allAfter)}; the first of those woken after {(after.Count(a => !already.ContainsKey(a.Key)) == 0 ? "never" : Since(after.Where(a => !already.ContainsKey(a.Key)).Min(a => a.Value)))}; not after anyone: {States(last.Where(z => !after.ContainsKey(z)))}");
            Check("one that was already after the scout just goes on (17)", already.Count > 0 && gaveUp.Count == 0, $"{already.Count} of them, {gaveUp.Count} let go of the scout meanwhile");
            Screenshot("statue-wakes");
            for (float until = Time.time + 12f; Time.time < until;)
            {
                See(PeakOnes());
                yield return null;
            }
            last = PeakOnes();
            List<string> lost = seenLast.Where(s => s.Key == null).Select(s => $"that of place {s.Value.place} {s.Value.at - crossed:0.0} s after, {s.Value.state}, {s.Value.under:0} m under it, falling at {s.Value.falls:0} m/s").ToList();
            Check("each comes once (17)", seenLast.GroupBy(s => s.Value.place).All(g => g.Count() == 1),
                $"{seenLast.Count} zombies at {seenLast.Values.Select(s => s.place).Distinct().Count()} places; lost on the way: {(lost.Count == 0 ? "none" : string.Join("; ", lost))}; places left empty: {string.Join(", ", PeakZombies.dead)}");
            Info("twelve seconds later", $"{last.Count} of them: {States(last)}; {string.Join(", ", last.Select(z => $"{Vector3.Distance(z.character.Center, local.Center):0}").OrderBy(d => d.Length).ThenBy(d => d))} m from the scout");
            local.data.lookValues = HelperFunctions.DirectionToLook(at + Vector3.up - local.Center);
            yield return new WaitForSeconds(0.5f);
            Screenshot("statue-wakes-later");

            // One is put over the edge: it falls past the hill, the game takes it away, and none comes in its place, with the scout still by the statue.
            // (It runs for the scout in the air too, some 25 m on its way down: there is nothing under it from 120 m out to 60 m.)
            Vector3 lowest = PeakZombies.Places.OrderBy(p => p.y).First();
            Vector3? edge = null;
            for (int k = 0; k < 48 && edge == null; k++)
            {
                Vector3 outward = Quaternion.Euler(0f, k * 7.5f, 0f) * Vector3.forward, sideways = Vector3.Cross(Vector3.up, outward);
                bool free = true;
                for (float off = 60f; off <= 120f && free; off += 4f)
                {
                    for (int side = -1; side <= 1 && free; side++)
                    {
                        free = !Physics.Raycast(at + outward * off + sideways * (side * 4f) + Vector3.up * 60f, Vector3.down, 60f + at.y - lowest.y + 200f, ~0, QueryTriggerInteraction.Ignore);
                    }
                }
                edge = free ? at + outward * 115f : (Vector3?)null;
            }
            MushroomZombie falls = last.Where(z => z != null).OrderBy(z => z.character.data.isClimbing).ThenByDescending(z => Vector3.Distance(z.character.Center, local.Center)).FirstOrDefault();
            if (edge == null || falls == null)
            {
                Fail("an edge to put a zombie over", $"{last.Count} zombies");
            }
            else
            {
                int place = PeakZombies.standing.First(s => s.Value == falls).Key;
                // (One that climbs would be pulled back to its hold, the harder the further it is: it lets go first. Moved the way the game warps a scout.)
                bool climbed = falls.character.data.isClimbing;
                if (climbed)
                {
                    falls.character.refs.climbing.StopClimbing();
                }
                yield return new WaitForFixedUpdate();
                CharacterRagdoll limbs = falls.character.refs.ragdoll;
                int tries = 0;
                for (; tries < 10 && falls != null && Vector3.Distance(falls.character.Center, edge.Value) > 3f; tries++)
                {
                    limbs.HaltBodyVelocity();
                    limbs.MoveAllRigsInDirection(edge.Value - falls.character.Center);
                    limbs.HaltBodyVelocity();
                    yield return new WaitForFixedUpdate();
                }
                Info("the zombie put over the edge", falls == null ? "gone meanwhile" : $"after {tries} moves {Vector3.Distance(falls.character.Center, edge.Value):0.0} m from where it was to go, {Vector3.Distance(falls.character.Center, at):0} m from the statue; it was climbing {climbed}; {falls.currentState}");
                float began = Time.time, gone = -1f, deepest = 0f, fastest = 0f;
                Vector3 seenAt = Vector3.zero;
                for (float until = Time.time + 20f; Time.time < until && (gone < 0f || Time.time < gone + 6f);)
                {
                    LookUp();
                    if (falls != null)
                    {
                        seenAt = falls.character.Center;
                        deepest = Mathf.Max(deepest, lowest.y - seenAt.y);
                        fastest = Mathf.Max(fastest, -falls.character.refs.hip.Rig.linearVelocity.y);
                    }
                    gone = gone < 0f && falls == null ? Time.time : gone;
                    yield return null;
                }
                bool again = PeakZombies.standing.TryGetValue(place, out MushroomZombie other) && other != null;
                Check("one that falls off the mountain is gone for good (17)", gone >= 0f && !again && PeakZombies.dead.Contains(place), $"{(gone < 0f ? "not gone" : $"gone after {gone - began:0.0} s")}, {deepest:0} m under the lowest place, at up to {fastest:0} m/s, last seen {Vector3.Distance(seenAt, local.Center):0} m from the scout; another in its place: {again}; the scout {Off():0.0} m from the statue");
            }
        }
        finally
        {
            LandFlight();
            local.data.lookValues = look;
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, home + Vector3.up, false);
        }
        yield return new WaitForSeconds(2f);
        ClearStatuses(Afflictions);
    }

    /// <summary>
    /// "peakrules" (17): the peak's zombies go by ascent 17's rules, like the map's own. One that a scout looks at from 33 m sleeps
    /// on; from 26 m it sleeps on with the game's own number (20 m), and with ascent 17's (30 m) it wakes up and comes for the scout.
    /// Knocked over 150 s after it was put there it gets up again (the game's own last 120 s), after 301 s it stays down. The scout
    /// hangs in the air, only a little higher than the zombie: a zombie goes by where the scout's head points, which hardly bends down.
    /// </summary>
    private IEnumerator PeakRulesCheck()
    {
        if (!Rules.Enabled(Lvl.Hazards))
        {
            Info("the check of the peak zombies' rules is skipped", $"testing ascent {target}");
            yield break;
        }
        Character local = Local;
        Vector3 home = local.Center;
        Vector2 look = local.data.lookValues;
        Transform summit = PeakHill.Summit();
        if (summit == null)
        {
            Fail("the summit (the game's flare boxes at the peak)");
            yield break;
        }
        Protect(true);
        if (Singleton<MapHandler>.Instance.GetCurrentSegment() < Segment.TheKiln)
        {
            MapHandler.JumpToSegment(Segment.TheKiln);
            yield return new WaitForSeconds(8f);
        }
        string Numbers(MushroomZombie z) => $"wakes within {z.distanceBeforeWakeup:0} m, chases from {z.distanceBeforeChase:0} m, lasts {z.lifetime:0} s";
        bool Right(MushroomZombie z) => z.distanceBeforeWakeup == A17_Hazards.ZombieWakeDistance && z.distanceBeforeChase == 0f && z.lifetime == A17_Hazards.ZombieLifetime;

        // One from a spawner like the map's own (the Roots'), to compare with.
        MushroomZombie prefab = Resources.Load<GameObject>("MushroomZombie").GetComponent<MushroomZombie>();
        MushroomZombieSpawner spawner = new GameObject("a zombie spawner of the test").AddComponent<MushroomZombieSpawner>();
        spawner.transform.position = local.Center + Vector3.up * 2f;
        spawner.mushroomZombiePrefab = prefab;
        spawner.Spawn();
        MushroomZombie mapsOwn = spawner.spawnedZombie;
        string own = Numbers(mapsOwn), games = Numbers(prefab);
        bool ownRight = Right(mapsOwn), gamesOther = !Right(prefab);
        yield return new WaitForSeconds(0.4f);
        PhotonNetwork.Destroy(mapsOwn.gameObject);
        if (spawner != null)
        {
            Destroy(spawner.gameObject);
        }
        try
        {
            // High above the summit first: near enough for their places to be picked, too far for a zombie to be put there.
            void LookUp() => local.data.lookValues = new Vector2(local.data.lookValues.x, 85f);
            LookUp();
            Vector3 high = summit.position + Vector3.up * 75f;
            wings = local.gameObject.AddComponent<Wings>();
            wings.Scout = local;
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, high, false);
            wings.Take(new List<Vector3> { high }, 4f);
            for (float until = Time.time + 25f; Time.time < until && PeakZombies.Places.Count < PeakZombies.Count;)
            {
                LookUp();
                yield return null;
            }

            // A place that can be seen from 33 m and from 26 m off in the open air, over the hill and away from the statue.
            ScoutStatue statue = FindObjectsByType<ScoutStatue>(FindObjectsSortMode.None).Where(s => s != null).OrderBy(s => Vector3.Distance(s.transform.position, summit.position)).FirstOrDefault();
            bool Clear(Vector3 spot, Vector3 lies) => !Physics.CheckSphere(spot, 2.5f, ~0, QueryTriggerInteraction.Ignore) && !Physics.Linecast(spot, lies + Vector3.up, HelperFunctions.terrainMapMask)
                && Physics.Raycast(spot, Vector3.down, 45f, HelperFunctions.terrainMapMask) && (statue == null || Vector3.Distance(spot, statue.transform.position) > 40f);
            int chosen = -1, fewest = int.MaxValue;
            Vector3 far = Vector3.zero, near = Vector3.zero;
            for (int i = 0; i < PeakZombies.Places.Count; i++)
            {
                Vector3 lies = PeakZombies.Places[i] + Vector3.up * 0.4f;
                for (int k = 0; k < 72; k++)
                {
                    Vector3 way = Quaternion.Euler(-(6f + k / 24 * 6f), k % 24 * 15f, 0f) * Vector3.forward, off33 = lies + way * 33f, off26 = lies + way * 26f;
                    if (!Clear(off33, lies) || !Clear(off26, lies))
                    {
                        continue;
                    }
                    // (The fewer others the scout has in sight there, the more are left for the next check.)
                    int others = PeakZombies.Places.Where((o, j) => j != i && Vector3.Distance(o, off26) < 31f && Vector3.Angle(lies - off26, o - off26) < 35f).Count();
                    if (others < fewest)
                    {
                        (fewest, chosen, far, near) = (others, i, off33, off26);
                    }
                }
            }
            if (chosen < 0)
            {
                Fail("a place on the peak that can be seen from 33 m and 26 m in the open air", $"{PeakZombies.Places.Count} places");
                yield break;
            }
            LookUp();
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, far, false);
            wings.Take(new List<Vector3> { far }, 4f);
            MushroomZombie it = null;
            for (float until = Time.time + 14f, shown = -1f; Time.time < until && (shown < 0f || Time.time < shown + 2f);)
            {
                LookUp();
                it = PeakZombies.standing.TryGetValue(chosen, out MushroomZombie put) ? put : null;
                shown = shown < 0f && it != null && it.visible ? Time.time : shown;
                yield return null;
            }
            if (it == null)
            {
                Fail("the zombie of that place", $"place {chosen}, {Vector3.Distance(local.Center, PeakZombies.Places[chosen]):0.0} m from the scout");
                yield break;
            }
            List<MushroomZombie> there = PeakOnes();
            Check("the peak's zombies have ascent 17's numbers, as one from the map's own spawners has (17)", ownRight && gamesOther && there.All(Right),
                $"{there.Count} there: {string.Join(" / ", there.Select(Numbers).Distinct())}; from a spawner: {own}; the game's: {games}");

            float Off() => Vector3.Distance(local.Center, it.character.Center);
            float Aside() => Vector3.Angle(local.refs.head.transform.forward, it.character.Center - local.refs.head.transform.position);
            void LookAtIt() => local.data.lookValues = HelperFunctions.DirectionToLook(it.character.Center - MainCamera.instance.transform.position);
            float nearest = Off(), straightest = 180f;
            bool slept = true;
            for (float until = Time.time + 3f; Time.time < until;)
            {
                LookAtIt();
                slept &= it.currentState == MushroomZombie.State.Sleeping;
                nearest = Mathf.Min(nearest, Off());
                straightest = Mathf.Min(straightest, Aside());
                yield return null;
            }
            Check("looked at from 33 m one of them sleeps on (17)", slept && nearest > 30.5f && straightest < 25f, $"3 s from {nearest:0.0} m, {straightest:0} degrees off the middle of the scout's sight; {it.currentState}");

            // Nearer with the scout's back to it (looking at the sky is not enough: the head hardly bends up either).
            void TurnAway() => local.data.lookValues = HelperFunctions.DirectionToLook(local.Center - it.character.Center);
            for (float until = Time.time + 12f, turned = Time.time + 1.5f, came = -1f; Time.time < until && (came < 0f || Time.time < came + 1f);)
            {
                TurnAway();
                if (turned > 0f && Time.time > turned)
                {
                    turned = 0f;
                    wings.Take(new List<Vector3> { far, near }, 5f);
                }
                came = came < 0f && turned == 0f && wings.Done && Off() < 27.5f ? Time.time : came;
                yield return null;
            }
            // From the same spot first with the game's own number, for comparison, then with ascent 17's.
            bool asleepThere = it.currentState == MushroomZombie.State.Sleeping, asleepStill = asleepThere;
            float seen = 0f;
            it.distanceBeforeWakeup = prefab.distanceBeforeWakeup;
            for (float until = Time.time + 3.5f; Time.time < until;)
            {
                LookAtIt();
                asleepStill &= it.currentState == MushroomZombie.State.Sleeping;
                seen += Aside() < 25f ? Time.deltaTime : 0f;
                yield return null;
            }
            it.distanceBeforeWakeup = A17_Hazards.ZombieWakeDistance;
            float began = Time.time, woke = -1f, chased = -1f, from = Off();
            for (float until = Time.time + 15f; Time.time < until && chased < 0f;)
            {
                LookAtIt();
                if (woke < 0f && it.currentState != MushroomZombie.State.Sleeping)
                {
                    woke = Time.time;
                    from = Off();
                }
                chased = Hunts(it) && it.currentTarget == local ? Time.time : -1f;
                yield return null;
            }
            Check("looked at from 26 m it wakes up (the game: from 20 m) and comes for the scout (17)", asleepStill && seen > 1.5f && woke >= 0f && woke - began < 0.5f && chased >= 0f && from > 22f && from < 30f,
                $"asleep as the scout came, its back to it: {asleepThere}; looked at for {seen:0.0} s with the game's {prefab.distanceBeforeWakeup:0} m, it slept on: {asleepStill}; with {A17_Hazards.ZombieWakeDistance:0} m {(woke < 0f ? "it never woke" : $"it was awake {woke - began:0.00} s later, from {from:0.0} m")}, {(chased < 0f ? "it never came" : $"after the scout {chased - woke:0.0} s after that")}");
            Screenshot("peak-rules");

            // Its time, counted from when it was put there: knocked over after 150 s, and after 301 s.
            it.timeAwoke = Time.time - 150f;
            it.character.Fall(1f);
            yield return null;
            MushroomZombie.State fell = it.currentState;
            float again = -1f, knocked = Time.time;
            for (float until = Time.time + 16f; Time.time < until && again < 0f && it != null && it.currentState != MushroomZombie.State.Dead;)
            {
                LookUp();
                again = it.currentState == MushroomZombie.State.Chasing ? Time.time : -1f;
                yield return null;
            }
            string end = "gone";
            bool died = false;
            if (it != null)
            {
                it.timeAwoke = Time.time - 301f;
                it.character.Fall(1f);
                yield return null;
                died = it.currentState == MushroomZombie.State.Dead;
                end = it.currentState.ToString();
            }
            Check("knocked over after 150 s it gets up again (the game's last 120 s), after 301 s it stays down (17)", again >= 0f && died,
                $"after 150 s: {fell}, {(again < 0f ? "never after the scout again" : $"after the scout again {again - knocked:0.0} s later")}; after 301 s: {end}");

            // Those it woke with it go too: the next check wants only sleeping ones.
            List<MushroomZombie> awake = PeakOnes().Where(z => z.currentState != MushroomZombie.State.Sleeping && z.currentState != MushroomZombie.State.Dead).ToList();
            foreach (MushroomZombie zombie in awake)
            {
                zombie.timeAwoke = Time.time - 1000f;
                zombie.character.Fall(1f);
            }
            for (float until = Time.time + 14f; Time.time < until && PeakOnes().Any(z => z.currentState == MushroomZombie.State.Dead);)
            {
                LookUp();
                yield return null;
            }
            Info("after the check of the peak zombies' rules", $"{awake.Count} more were awake and are gone; left: {States(PeakOnes())}; places left empty: {string.Join(", ", PeakZombies.dead)}");
        }
        finally
        {
            LandFlight();
            local.data.lookValues = look;
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, home + Vector3.up, false);
        }
        yield return new WaitForSeconds(2f);
        ClearStatuses(Afflictions);
    }

    /// <summary>A straight stretch of level, open ground: three lanes of so many metres.</summary>
    private static bool LevelStretch(Vector3 round, float length, float within, out Vector3 from, out Vector3 along)
    {
        WaterZone[] water = Map.Water();
        bool Open(Vector3 above, ref float height)
        {
            if (!Physics.Raycast(above, Vector3.down, out RaycastHit hit, 40f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore) || hit.normal.y < 0.94f || (!float.IsNaN(height) && Mathf.Abs(hit.point.y - height) > 0.3f)
                || Physics.CheckSphere(hit.point + Vector3.up * 1.1f, 0.6f, ~0, QueryTriggerInteraction.Ignore) || GroundItems.InWater(hit.point, water))
            {
                return false;
            }
            height = hit.point.y;
            return true;
        }

        foreach (Vector2Int cell in Enumerable.Range(-20, 41).SelectMany(x => Enumerable.Range(-20, 41).Select(z => new Vector2Int(x, z))).OrderBy(c => c.sqrMagnitude))
        {
            Vector3 start = round + new Vector3(cell.x, 0f, cell.y) * (within / 20f) + Vector3.up * 15f;
            for (int k = 0; k < 12; k++)
            {
                Vector3 way = Quaternion.Euler(0f, k * 30f, 0f) * Vector3.forward, side = Vector3.Cross(Vector3.up, way);
                bool open = true;
                for (int lane = -1; lane <= 1 && open; lane++)
                {
                    float height = float.NaN;
                    for (float metre = 0f; metre <= length && open; metre += 1f)
                    {
                        open = Open(start + side * (lane * 3f) + way * metre, ref height);
                    }
                }
                if (open)
                {
                    Physics.Raycast(start, Vector3.down, out RaycastHit ground, 40f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore);
                    from = ground.point;
                    along = way;
                    return true;
                }
            }
        }
        from = along = Vector3.zero;
        return false;
    }

    /// <summary>
    /// "zombiebodies": the zombies' bodies as "Smoother Game" has them against the game's own way, in turns. Six zombies run to
    /// and fro after the scout along a level stretch: as fast, as upright, as firmly on the ground. One lies asleep: at rest to
    /// the engine after a moment, thrown as far by the same push, up and after the scout as soon.
    /// </summary>
    private IEnumerator ZombieBodiesCheck()
    {
        Character local = Local;
        Vector3 home = local.Center;
        Protect(true);
        const float Length = 26f;
        if (!LevelStretch(local.Center, Length, 160f, out Vector3 from, out Vector3 along))
        {
            Fail("a level stretch of 26 m for the zombies to run on", $"none within 160 m of {local.Center:F0}");
            yield break;
        }
        Vector3 across = Vector3.Cross(Vector3.up, along);
        Info("the zombies' stretch", $"from {from:F1}, {Length:0} m to {from + along * Length:F1}");
        List<MushroomZombie> zombies = new List<MushroomZombie>();
        Action calm = CalmForMeasuring();
        try
        {
            wings = local.gameObject.AddComponent<Wings>();
            wings.Scout = local;
            Vector3 High(float metre) => from + along * metre + Vector3.up * 5f;
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, High(Length + 6f), false);
            wings.Take(new List<Vector3> { High(Length + 6f) }, 5f);
            yield return new WaitForSeconds(1f);
            for (int i = 0; i < 6; i++)
            {
                Vector3 spot = from + across * ((i - 2.5f) * 1.2f);
                MushroomZombie zombie = PhotonNetwork.Instantiate("MushroomZombie", spot + Vector3.up * 0.9f, Quaternion.LookRotation(along), 0).GetComponent<MushroomZombie>();
                zombie.zombieLungeDistance = 0f;
                zombie.lifetime = 1000f;
                zombie.distanceBeforeWakeup = 0f;
                zombies.Add(zombie);
                yield return new WaitForSeconds(0.2f);
            }
            yield return RestingBody(zombies[0]);
            foreach (MushroomZombie zombie in zombies)
            {
                zombie.initialWakeUpTime = 1f;
                if (zombie.currentState == MushroomZombie.State.Sleeping)
                {
                    zombie.WakeUpFromSleep();
                }
            }
            for (float until = Time.time + 25f; Time.time < until && !zombies.All(z => Hunts(z) && z.character.data.currentRagdollControll > 0.99f);)
            {
                yield return null;
            }
            Info("the zombies are up", States(zombies));
            // To and fro: the scout goes to the other end, they come after.
            Dictionary<bool, List<float>> speeds = new Dictionary<bool, List<float>> { [true] = new List<float>(), [false] = new List<float>() };
            Dictionary<bool, List<float>> heads = new Dictionary<bool, List<float>> { [true] = new List<float>(), [false] = new List<float>() };
            Dictionary<bool, List<float>> hips = new Dictionary<bool, List<float>> { [true] = new List<float>(), [false] = new List<float>() };
            Dictionary<bool, int> steps = new Dictionary<bool, int> { [true] = 0, [false] = 0 }, grounded = new Dictionary<bool, int> { [true] = 0, [false] = 0 }, limp = new Dictionary<bool, int> { [true] = 0, [false] = 0 };
            HashSet<bool> pictured = new HashSet<bool>();
            for (int lap = 0; lap < 14; lap++)
            {
                bool far = lap % 2 == 0;
                // (Two laps one way, two laps the other: each way of working them out goes in both directions.)
                bool cheap = lap / 2 % 2 == 0;
                ZombieBodies.Off = !cheap;
                float end = far ? Length + 6f : -6f;
                local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, High(end), false);
                wings.Take(new List<Vector3> { High(end) }, 5f);
                Dictionary<MushroomZombie, (float metre, float at)> last = new Dictionary<MushroomZombie, (float, float)>();
                Dictionary<MushroomZombie, (float metres, float seconds)> run = new Dictionary<MushroomZombie, (float, float)>();
                for (float until = Time.time + 14f; Time.time < until;)
                {
                    yield return new WaitForFixedUpdate();
                    bool arrived = true;
                    foreach (MushroomZombie zombie in zombies.Where(z => z != null))
                    {
                        Character body = zombie.character;
                        float metre = Vector3.Dot(body.refs.hip.Rig.position - from, along);
                        bool within = metre >= 6f && metre <= 20f;
                        if (last.TryGetValue(zombie, out (float metre, float at) before) && within && Hunts(zombie))
                        {
                            (float metres, float seconds) so = run.TryGetValue(zombie, out var r) ? r : (0f, 0f);
                            run[zombie] = (so.metres + (metre - before.metre) * (far ? 1f : -1f), so.seconds + Time.fixedTime - before.at);
                            steps[cheap]++;
                            grounded[cheap] += body.data.isGrounded ? 1 : 0;
                            limp[cheap] += body.data.currentRagdollControll < 0.9f ? 1 : 0;
                            if (body.data.isGrounded && body.data.currentRagdollControll > 0.99f)
                            {
                                heads[cheap].Add(body.data.currentHeadHeight);
                                hips[cheap].Add(body.refs.hip.Rig.position.y - body.data.groundPos.y);
                            }
                        }
                        last[zombie] = (metre, Time.fixedTime);
                        arrived &= far ? metre > 21f : metre < 5f;
                    }
                    if (!pictured.Contains(cheap) && lap >= 2 && zombies.Any(z => z != null && Mathf.Abs(Vector3.Dot(z.character.Center - from, along) - 13f) < 1f))
                    {
                        pictured.Add(cheap);
                        local.data.lookValues = HelperFunctions.DirectionToLook(from + along * 13f + Vector3.up - MainCamera.instance.transform.position);
                        Screenshot(cheap ? "zombies-run-smoother" : "zombies-run-game");
                    }
                    if (arrived)
                    {
                        break;
                    }
                }
                speeds[cheap].AddRange(run.Values.Where(r => r.metres > 10f).Select(r => r.metres / r.seconds));
            }
            ZombieBodies.Off = false;
            string Told(List<float> all) => all.Count == 0 ? "none" : $"{all.Average():0.000} (+-{Mathf.Sqrt(all.Average(v => (v - all.Average()) * (v - all.Average()))):0.000}, {all.Count})";
            float Apart(Dictionary<bool, List<float>> of) => of[true].Count == 0 || of[false].Count == 0 ? 1f : Mathf.Abs(of[true].Average() / of[false].Average() - 1f);
            Check("zombies run as fast with their animation worked out in every other step (Smoother Game) as in each", Apart(speeds) < 0.03f,
                $"m/s: {Told(speeds[true])} against {Told(speeds[false])}: {Apart(speeds) * 100f:0.0}% apart");
            Check("and as upright, and as much on the ground", Apart(heads) < 0.02f && Apart(hips) < 0.03f && Mathf.Abs(grounded[true] / (float)Mathf.Max(1, steps[true]) - grounded[false] / (float)Mathf.Max(1, steps[false])) < 0.05f,
                $"heads {Told(heads[true])} m up against {Told(heads[false])}; hips {Told(hips[true])} against {Told(hips[false])}; on the ground in {100f * grounded[true] / Mathf.Max(1, steps[true]):0}% of {steps[true]} steps against {100f * grounded[false] / Mathf.Max(1, steps[false]):0}% of {steps[false]}; limp in {limp[true]} against {limp[false]}");
        }
        finally
        {
            ZombieBodies.Off = false;
            LandFlight();
            calm();
            foreach (MushroomZombie zombie in zombies.Where(z => z != null))
            {
                PhotonNetwork.Destroy(zombie.gameObject);
            }
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, home + Vector3.up, false);
        }
        yield return new WaitForSeconds(2f);
        ClearStatuses(Afflictions);
    }

    /// <summary>One zombie asleep: at rest after a moment, thrown by a push as in the game, asleep again.</summary>
    private IEnumerator RestingBody(MushroomZombie zombie)
    {
        Character body = zombie.character;
        Rigidbody hip = body.refs.ragdoll.partList[0].Rig;
        float Fastest() => body.refs.ragdoll.partList.Max(p => p.Rig.linearVelocity.magnitude);
        IEnumerator ToRest(float most, float[] took)
        {
            float began = Time.time;
            while (Time.time - began < most && !(ZombieBodies.AtRest(zombie) && hip.IsSleeping()))
            {
                yield return null;
            }
            took[0] = Time.time - began;
        }

        float[] rested = new float[1];
        yield return ToRest(12f, rested);
        Check("a sleeping zombie lies still and is left alone by the physics (Smoother Game)", ZombieBodies.AtRest(zombie) && hip.IsSleeping() && zombie.currentState == MushroomZombie.State.Sleeping,
            $"after {rested[0]:0.0} s: at rest {ZombieBodies.AtRest(zombie)}, its body asleep to the engine {hip.IsSleeping()}, {zombie.currentState}, on the ground {body.data.isGrounded}, its fastest part {Fastest():0.00} m/s");
        Vector3 lay = body.Center;
        yield return new WaitForSeconds(3f);
        Check("and stays where it lies", Vector3.Distance(lay, body.Center) < 0.05f && ZombieBodies.AtRest(zombie), $"moved {Vector3.Distance(lay, body.Center):0.000} m in 3 s");
        // The same push (an explosion's way), with the body at rest and as the game has it.
        Dictionary<bool, List<(float up, float seconds)>> thrown = new Dictionary<bool, List<(float, float)>> { [true] = new List<(float, float)>(), [false] = new List<(float, float)>() };
        for (int turn = 0; turn < 6; turn++)
        {
            bool cheap = turn % 2 == 0;
            ZombieBodies.Off = !cheap;
            yield return cheap ? ToRest(10f, rested) : (IEnumerator)Seconds(3f);
            float from = body.Center.y, highest = from, began = Time.time;
            body.AddForce(Vector3.up * 400f);
            for (float until = Time.time + 2.5f; Time.time < until;)
            {
                yield return new WaitForFixedUpdate();
                highest = Mathf.Max(highest, body.Center.y);
            }
            thrown[cheap].Add((highest - from, Time.time - began));
        }
        ZombieBodies.Off = false;
        float High(bool cheap) => thrown[cheap].Average(t => t.up);
        Check("a push throws a zombie at rest as high as in the game", High(false) > 0.2f && Mathf.Abs(High(true) / High(false) - 1f) < 0.15f && zombie.currentState == MushroomZombie.State.Sleeping,
            $"{string.Join(", ", thrown[true].Select(t => t.up.ToString("0.00")))} m against {string.Join(", ", thrown[false].Select(t => t.up.ToString("0.00")))} m; {zombie.currentState}");
        yield return ToRest(12f, rested);
        Info("asleep again", $"at rest after {rested[0]:0.0} s: {ZombieBodies.AtRest(zombie)}");
    }

    private static IEnumerator Seconds(float so)
    {
        yield return new WaitForSeconds(so);
    }
}
