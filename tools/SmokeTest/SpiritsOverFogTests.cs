using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Peak;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// The Gloom's small spirits out of its sleepy fog (17; the user, 2026-12-25): a scout's first check waits until they are in
/// the fog, the later ones come over it as well.
/// </summary>
internal sealed partial class Runner
{
    /// <summary>Everywhere a scout can stand well over the sleepy fog, around a point: on hills, roots, ruins and trees.</summary>
    private static List<Vector3> StandsOver(Vector3 around, float surface)
    {
        List<Vector3> stands = new List<Vector3>();
        for (float x = -100f; x <= 100f; x += 5f)
        {
            for (float z = -100f; z <= 100f; z += 5f)
            {
                Vector3 from = new Vector3(around.x + x, surface + 70f, around.z + z);
                foreach (RaycastHit ground in Physics.RaycastAll(from, Vector3.down, 67f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore))
                {
                    if (ground.normal.y > 0.7f && ground.collider.GetComponentInParent<Item>() == null
                        && !Physics.CheckCapsule(ground.point + Vector3.up * 0.6f, ground.point + Vector3.up * 1.6f, 0.35f, HelperFunctions.AllPhysicalExceptCharacter) && !InAShell(ground.point + Vector3.up * 0.8f))
                    {
                        stands.Add(ground.point + Vector3.up * 0.5f);
                    }
                }
            }
        }
        return stands;
    }

    /// <summary>Walls over the sleepy fog, around a point, with nothing to stand on for 8 m under a scout who hangs there: trunks, towers, cliffs.</summary>
    private static List<(Vector3 face, Vector3 normal, Vector3 hips)> HighWalls(Vector3 around, float surface, float up)
    {
        List<(Vector3, Vector3, Vector3)> walls = new List<(Vector3, Vector3, Vector3)>();
        for (float x = -120f; x <= 120f; x += 6f)
        {
            for (float z = -120f; z <= 120f; z += 6f)
            {
                Vector3 from = new Vector3(around.x + x, surface + up, around.z + z);
                for (int look = 0; look < 8; look++)
                {
                    if (Physics.Raycast(from, Quaternion.Euler(0f, 45f * look, 0f) * Vector3.forward, out RaycastHit wall, 5f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore) && Mathf.Abs(wall.normal.y) < 0.3f)
                    {
                        Vector3 hips = wall.point + wall.normal * 0.4f + Vector3.down * 0.35f;
                        if (!Physics.CheckCapsule(hips, hips + Vector3.up * 0.7f, 0.2f, HelperFunctions.terrainMapMask) && !Physics.SphereCast(hips + wall.normal * 0.5f, 0.3f, Vector3.down, out _, 8f, HelperFunctions.terrainMapMask) && !InAShell(hips + wall.normal * 0.5f))
                        {
                            walls.Add((wall.point, wall.normal, hips));
                        }
                    }
                }
            }
        }
        return walls;
    }

    private IEnumerator SpiritsOverTheFog()
    {
        Character local = Local;
        int climbed = Ascents._currentAscent;
        GameObject tower = null;
        Action calm = CalmForMeasuring();
        Protect(true);
        bool running = true, rested = false;
        Harmony mouse = new Harmony("UltimateAscent.SmokeTest.stillmouse3");
        mouse.Patch(AccessTools.Method(typeof(CharacterInput), "Sample"), postfix: new HarmonyMethod(typeof(Runner), nameof(StillMouse)));
        IEnumerator NoGhosts()
        {
            while (running)
            {
                if (GhostBallSpawner.Instance != null)
                {
                    GhostBallSpawner.Instance.tick = 0f;
                    if (GhostBallSpawner.Instance.currentGhostBall != null)
                    {
                        PhotonNetwork.Destroy(GhostBallSpawner.Instance.currentGhostBall.gameObject);
                    }
                }
                if (rested)
                {
                    local.data.currentStamina = local.GetMaxStamina();
                }
                yield return null;
            }
        }
        void On(int ascent)
        {
            Ascents._currentAscent = ascent;
            HostOptions.Invalidate();
        }
        // Whether the time until the next one runs where the scout is.
        bool runs = false;
        IEnumerator Runs() => SpiritsDue(due => runs = due);
        // Every spirit and its white fog gone, and none due.
        void Quiet()
        {
            SpiritsGone();
            GloomSpirits.BlindUntil = 0f;
            GloomSpirits.Wait = 60f;
        }
        try
        {
            On(17);
            GloomSpirits.Sure = true;
            yield return UntilUp(local);
            yield return NewToTheGloom();
            if (!Map.InGloom)
            {
                Info("the spirits over the fog are skipped", $"no Gloom on this map ({Map.CurrentPlace}); run with -Biome MS");
                yield break;
            }
            StartCoroutine(NoGhosts());
            float surface = GloomUpperFog.SleepyFogTop;
            yield return Runs();
            bool arriving = runs;
            float arrived = local.Center.y - surface;
            Vector3 floor = Vector3.zero, way = Vector3.zero;
            IEnumerable<Vector3> spots = FindObjectsByType<StatusFieldGloom>(FindObjectsSortMode.None).Where(f => f.isActiveAndEnabled).Select(f => f.transform.position);
            if (!spots.Any(near => GhostLane(near, 6f, out floor, out way, out _, at => at.y + 3f < surface)))
            {
                Fail("open ground in the sleepy fog");
                yield break;
            }
            yield return WarpOnto(floor + Vector3.up * 1.1f);

            // Where scouts can be over the fog, and whether a spirit finds a way for them there.
            List<Vector3> stands = StandsOver(floor, surface);
            yield return null;
            List<(Vector3 spot, float drop)> flown = new List<(Vector3, float)>();
            int still = 0;
            foreach (Vector3 stand in stands)
            {
                SpiritFlight planned = SpiritFlight.Plan(local, stand, 3.5f, 14f);
                if (planned != null)
                {
                    flown.Add((stand, stand.y - planned.End.y));
                }
                still += planned == null ? 1 : 0;
                if ((flown.Count + still) % 8 == 0)
                {
                    yield return null;
                }
            }
            Info("places to stand over the sleepy fog", $"{stands.Count}, {(stands.Count > 0 ? $"{stands.Min(s => s.y) - surface:0}-{stands.Max(s => s.y) - surface:0}" : "0")} m over it; from {flown.Count} a spirit finds a way to fly a scout, which ends at most {(flown.Count > 0 ? flown.Max(f => f.drop) : 0f):0.0} m lower");
            if (flown.Count < 3)
            {
                Fail("places over the sleepy fog a spirit can fly a scout from");
                yield break;
            }
            Vector3 over = flown.OrderBy(f => f.spot.y).First().spot, top = flown.OrderByDescending(f => f.spot.y).First().spot, between = flown.OrderBy(f => f.spot.y).ElementAt(flown.Count / 2).spot;

            // The first check waits for the fog; from it on the time runs over the fog too.
            yield return WarpOnto(over + Vector3.up * 0.6f);
            yield return Runs();
            bool overFirst = runs;
            yield return WarpOnto(floor + Vector3.up * 1.1f);
            yield return Runs();
            bool under = runs;
            yield return WarpOnto(over + Vector3.up * 0.6f);
            yield return Runs();
            bool overYet = runs;
            yield return WarpOnto(floor + Vector3.up * 1.1f);
            GloomSpirits.Wait = 0f;
            yield return null;
            yield return null;
            int came = GloomSpirits.Around.Count;
            Quiet();
            yield return WarpOnto(over + Vector3.up * 0.6f);
            yield return Runs();
            bool overThen = runs;
            tower = new GameObject("UltimateAscent Test Tower");
            tower.transform.position = local.Center + Vector3.right * 3f;
            GloomSafeZone zone = tower.AddComponent<GloomSafeZone>();
            zone.statusProtectionRadius = 11f;
            zone.isLit = true;
            yield return Runs();
            bool byTower = runs;
            zone.isLit = false;
            DestroyImmediate(tower);
            Check("a scout's first check waits until they are in the sleepy fog; after it the time runs over the fog too, but not by a lit tower (17)", !arriving && !overFirst && under && !overYet && came == 1 && overThen && !byTower,
                $"as they come into the Gloom, {arrived:0} m over the fog: {arriving}; {over.y - surface:0} m over it {overFirst}, in it {under}, over it again before that check {overYet}; {came} came in the fog; then over it {overThen}, by a lit tower there {byTower}");

            // They come up there by themselves, and do what they do below.
            Protect(false);
            int turn = 0;
            foreach (Vector3 spot in new[] { over, between, top })
            {
                Quiet();
                yield return WarpOnto(spot + Vector3.up * 0.6f);
                yield return Steady(local);
                ClearStatuses(Afflictions);
                float cold = Afflictions.GetCurrentStatus(Status.Cold);
                GloomSpirits.Wait = 0.1f;
                for (float until = Time.time + 2f; Time.time < until && GloomSpirits.Around.Count == 0;)
                {
                    yield return null;
                }
                GloomSpirits.Spirit spirit = GloomSpirits.Around.LastOrDefault();
                Vector3 to = spirit?.Flight != null ? spirit.Flight.End : Vector3.zero;
                bool showed = spirit != null, fits = spirit?.Flight != null;
                FlightLog log = new FlightLog();
                yield return Follow(log, picture: "overfog-" + turn++);
                float white = GloomSpirits.Blind;
                cold = Afflictions.GetCurrentStatus(Status.Cold) - cold;
                Check($"one comes for a scout {spot.y - surface:0} m over the sleepy fog, flings them about and sets them down on their feet, unhurt, chilled and in the white fog (17)",
                    showed && fits && log.Took && log.Highest > 0.7f && log.Farthest < SpiritFlight.Within + 0.5f && Flat(log.Ends - to).magnitude < 1f && log.Grounded >= 0f && log.Grounded < 0.6f && log.FellMost <= 0f && log.Injured <= 0f && cold > 0.06f && white >= 1f,
                    $"came {showed}, a way {fits}; {log.Text}; {Flat(log.Ends - to).magnitude:0.00} m from the place picked, {to.y - spot.y:+0.0;-0.0} m up; cold {cold * 100f:0.0}, white fog {white:0.00}");
            }

            // Knocked out of its hold high over the ground.
            Quiet();
            yield return WarpOnto(top + Vector3.up * 0.6f);
            yield return Steady(local);
            ClearStatuses(Afflictions);
            float deepest = 0f;
            for (int tries = 0; tries < 60 && deepest < 9f; tries++)
            {
                SpiritsGone();
                GloomSpirits.Call(local);
                if (GloomSpirits.Around.LastOrDefault()?.Flight is SpiritFlight path)
                {
                    deepest = Physics.Raycast(path.At(1.3f), Vector3.down, out RaycastHit ground, 90f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore) ? ground.distance : 0f;
                }
            }
            FlightLog dropped = new FlightLog();
            yield return Follow(dropped, 1.3f, () => local.Fall(1.5f));
            for (float until = Time.time + 6f; Time.time < until && !local.data.isGrounded;)
            {
                yield return null;
            }
            yield return new WaitForSeconds(0.5f);
            float hurt = Afflictions.GetCurrentStatus(Status.Injury) * 100f;
            Check("a scout it has to let go of over a drop comes down unhurt (17)", dropped.Took && dropped.GaveUp > 1.2f && dropped.GaveUp < 1.6f && hurt <= 0f && !local.data.dead, $"the ground {deepest:0.0} m under them there; let go after {dropped.GaveUp:0.00} s, ended {dropped.Stood.y - local.refs.hip.Rig.position.y:0.0} m lower; injury {hurt:0.0}");

            // Hanging on a high wall: no place to put them down within reach, or one.
            rested = true;
            List<(Vector3 face, Vector3 normal, Vector3 hips)> walls = new List<(Vector3, Vector3, Vector3)>();
            for (float up = 9f; up <= 41f; up += 8f)
            {
                walls.AddRange(HighWalls(floor, surface, up));
                yield return null;
            }
            int reachable = 0, looked = 0;
            List<(Vector3 face, Vector3 normal, Vector3 hips)> held = new List<(Vector3, Vector3, Vector3)>(), taken = new List<(Vector3, Vector3, Vector3)>();
            foreach ((Vector3 face, Vector3 normal, Vector3 hips) wall in walls.OrderBy(_ => UnityEngine.Random.value).Take(300))
            {
                local.data.isClimbing = true;
                bool path = SpiritFlight.Plan(local, wall.hips, 3.5f, 14f) != null;
                local.data.isClimbing = false;
                (path ? taken : held).Add(wall);
                reachable += path ? 1 : 0;
                if (++looked % 8 == 0)
                {
                    yield return null;
                }
            }
            Info("walls over the fog with no ground for 8 m under them", $"{walls.Count}; of {looked} looked at a spirit finds a way down from {reachable}");
            foreach ((string kind, List<(Vector3 face, Vector3 normal, Vector3 hips)> some) in new[] { ("nowhere to put them down", held), ("a place to put them down", taken) })
            {
                bool hung = false;
                foreach ((Vector3 face, Vector3 normal, Vector3 hips) in some.Take(8))
                {
                    Quiet();
                    ClearStatuses(Afflictions);
                    local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, face + normal * 0.8f, false);
                    for (float until = Time.time + 4f; Time.time < until && local.warping;)
                    {
                        yield return null;
                    }
                    local.photonView.RPC("StartClimbRpc", RpcTarget.All, face, normal);
                    yield return new WaitForSeconds(1f);
                    hung = local.data.isClimbing && Vector3.Distance(local.Center, hips) < 2.5f && !local.warping;
                    if (hung)
                    {
                        break;
                    }
                }
                if (!hung)
                {
                    Info($"no scout hung on a wall with {kind}", $"{some.Count} such walls");
                    continue;
                }
                ClearStatuses(Afflictions);
                Vector3 before = local.Center;
                GloomSpirits.Wait = 0.05f;
                for (float until = Time.time + 1f; Time.time < until && GloomSpirits.Around.Count == 0;)
                {
                    yield return null;
                }
                bool carried = GloomSpirits.Around.LastOrDefault()?.Flight != null;
                FlightLog log = new FlightLog();
                if (carried)
                {
                    yield return Follow(log);
                    Check("a scout on a high wall over the fog is set down where they can stand, unhurt (17)", log.Took && log.Grounded >= 0f && log.Injured <= 0f && log.FellMost <= 0f, $"{before.y - surface:0} m over the fog; {log.Text}");
                }
                else
                {
                    float spun = 0f, last = local.data.lookValues.x;
                    while (GloomSpirits.Around.Count > 0)
                    {
                        yield return null;
                        spun += Mathf.Abs(local.data.lookValues.x - last);
                        last = local.data.lookValues.x;
                    }
                    yield return new WaitForSeconds(1f);
                    Check("a scout on a high wall with nowhere to be put down is only spun round and blinded, and holds on (17)", local.data.isClimbing && spun > 600f && Vector3.Distance(local.Center, before) < 1.5f && Afflictions.GetCurrentStatus(Status.Injury) <= 0f && GloomSpirits.Blind >= 1f,
                        $"{before.y - surface:0} m over the fog; spun {spun:0} degrees, still climbing {local.data.isClimbing}, {Vector3.Distance(local.Center, before):0.0} m from there; injury {Afflictions.GetCurrentStatus(Status.Injury) * 100f:0.0}, white fog {GloomSpirits.Blind:0.00}");
                    if (local.data.isClimbing)
                    {
                        local.refs.climbing.StopAnyClimbing();
                    }
                }
            }
            rested = false;
            Protect(true);

            // In the upper fog (18), which the scouts now stand in the middle of.
            On(18);
            GloomUpperFog.ForTests = true;
            Quiet();
            yield return WarpOnto(over + Vector3.up * 0.6f);
            yield return Steady(local);
            yield return new WaitForSeconds(GloomUpperFog.FadeSeconds + 0.5f);
            Screenshot("overfog-upper");
            yield return new WaitForSeconds(0.3f);
            GloomSpirits.Call(local);
            yield return Follow(new FlightLog(), picture: "overfog-both");
            yield return new WaitForSeconds(0.7f);
            Screenshot("overfog-white");
            yield return new WaitForSeconds(0.3f);
            Info("the white fog within the upper one", $"white {GloomSpirits.Blind:0.00}, upper {GloomUpperFog.Drawn:0.00}: see the pictures overfog-upper, overfog-both and overfog-white");
            GloomUpperFog.ForTests = null;
            On(17);

            // Another Gloom begins anew (a Builder's chain can have several).
            Quiet();
            yield return WarpOnto(over + Vector3.up * 0.6f);
            yield return Runs();
            bool same = runs;
            GloomStairs.Reset();
            yield return null;
            yield return null;
            yield return Runs();
            Check("in the next Gloom of a chain the first check waits for its fog again (17)", same && !runs, $"over the fog of the same Gloom {same}, of a new one {runs}");
        }
        finally
        {
            running = false;
            mouse.UnpatchSelf();
            if (tower != null)
            {
                DestroyImmediate(tower);
            }
            GloomUpperFog.ForTests = null;
            GloomSpirits.Sure = false;
            Quiet();
            Ascents._currentAscent = climbed;
            HostOptions.Invalidate();
            Protect(true);
            calm();
        }
        yield return UntilUp(local);
    }
}
