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

namespace UltimateAscent.SmokeTest;

/// <summary>
/// The stairs from the Gloom up to the Citadel: whoever has reached them is left alone by the Gloom's small spirits (17) and
/// has no upper fog (18), until they come into the sleepy fog again.
/// </summary>
internal sealed partial class Runner
{
    /// <summary>What lies under a point, from the top down.</summary>
    private static RaycastHit[] Below(Vector3 from, float deep) =>
        Physics.RaycastAll(from, Vector3.down, deep, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance).ToArray();

    /// <summary>A spot on the middle of the stairs where their steps are this high, a scout's hips over it (null: nowhere).</summary>
    private static Vector3? OnTheStairs(GloomStairs.Flight flight, float height)
    {
        Vector3 low = flight.box.min, high = flight.box.max;
        for (float z = low.z; z <= high.z; z += 0.25f)
        {
            Vector3 from = flight.temple.TransformPoint(new Vector3(flight.box.center.x, high.y + 1f, z));
            RaycastHit[] under = Below(from, high.y - low.y + 4f);
            if (under.Length > 0 && under[0].transform == flight.steps && under[0].point.y >= height)
            {
                return under[0].point + Vector3.up * 1.1f;
            }
        }
        return null;
    }

    private static GloomStairs.Flight StairsHere(float surface) =>
        GloomStairs.Flights.FirstOrDefault(f => f.steps != null && f.steps.gameObject.activeInHierarchy && f.temple.TransformPoint(f.box.min).y < surface && f.temple.TransformPoint(f.box.max).y > surface);

    /// <summary>Whether the time until the next small spirit runs, over half a second.</summary>
    private static IEnumerator SpiritsDue(Action<bool> told)
    {
        GloomSpirits.Wait = 17f;
        yield return new WaitForSeconds(0.5f);
        told(GloomSpirits.Wait < 16.9f);
        GloomSpirits.Wait = 60f;
    }

    /// <summary>The ground in the sleepy fog, 8 m or more before the first step one sees (in a giant Gloom the ground there rises out of it), a scout's hips over it (null: none).</summary>
    private static Vector3? BeforeTheStairs(GloomStairs.Flight flight, float surface)
    {
        for (float before = 8f; before <= 80f; before += 4f)
        {
            Vector3 at = flight.temple.TransformPoint(new Vector3(flight.box.center.x, 0f, flight.box.min.z + GloomStairs.Buried - before));
            RaycastHit[] floor = Below(new Vector3(at.x, surface + 30f, at.z), 60f);
            if (floor.Length > 0 && floor[0].point.y < surface - 2f)
            {
                return floor[0].point + Vector3.up * 1.1f;
            }
        }
        return null;
    }

    /// <summary>The stairs of a Gloom block of a Builder chain, if it has any.</summary>
    private IEnumerator BlockStairs(string name)
    {
        if (!Rules.Enabled(Lvl.Hazards))
        {
            yield break;
        }
        float surface = GloomUpperFog.SleepyFogTop;
        string all = string.Join("; ", GloomStairs.Flights.Where(f => f.steps != null).Select(f => $"from {f.temple.TransformPoint(f.box.min):F0} to {f.temple.TransformPoint(f.box.max):F0}, there {f.steps.gameObject.activeInHierarchy}"));
        GloomStairs.Flight flight = StairsHere(surface);
        Vector3? low = flight != null ? BeforeTheStairs(flight, surface) : null, high = flight != null ? OnTheStairs(flight, surface + 3f) : null;
        if (low == null || high == null)
        {
            Info($"{name}: no stairs up to a Citadel rise out of its fog", $"its surface {surface:0.0}; stairs known: {(all.Length > 0 ? all : "none")}");
            yield break;
        }
        Vector3 back = Local.Center;
        bool before = GloomStairs.Reached(Local);
        GloomUpperFog.ForTests = true;
        try
        {
            yield return WarpOnto(high.Value);
            yield return new WaitForSeconds(3f);
            float drawnAbove = GloomUpperFog.Drawn;
            bool above = GloomStairs.Reached(Local);
            yield return WarpOnto(low.Value);
            yield return new WaitForSeconds(3f);
            Check($"{name}: its stairs end the upper fog for a scout on them, and back in the sleepy fog it is there again (18)", !before && above && drawnAbove <= 0f && !GloomStairs.Reached(Local) && (GloomUpperFog.Drawn >= 1f || !Rules.Enabled(Lvl.ExtremeWeather)),
                $"stairs known: {all}; before {before}, 3 m over the surface {above} (upper fog {drawnAbove:0.00}), back in the fog, {surface - Local.Center.y:0.0} m deep, {GloomStairs.Reached(Local)} ({GloomUpperFog.Drawn:0.00})");
            Screenshot("stairs-" + name.Replace(", ", "-").Replace(" ", ""));
            yield return null;
        }
        finally
        {
            GloomUpperFog.ForTests = null;
        }
        yield return WarpOnto(back);
    }

    private IEnumerator StairsCheck()
    {
        Character local = Local;
        int climbed = Ascents._currentAscent;
        Action calm = CalmForMeasuring();
        Protect(true);
        DeathWatch watch = null;
        Harmony keys = new Harmony("UltimateAscent.SmokeTest.stairkeys");
        keys.Patch(AccessTools.Method(typeof(CharacterInput), "Sample"), postfix: new HarmonyMethod(typeof(Runner), nameof(ForceInput)));
        bool running = true;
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
                yield return null;
            }
        }
        void On(int ascent)
        {
            Ascents._currentAscent = ascent;
            HostOptions.Invalidate();
        }
        try
        {
            On(18);
            GloomSpirits.Sure = true;
            yield return UntilUp(local);
            yield return ToTheGloom();
            if (!Map.InGloom)
            {
                Info("the stairs' checks are skipped", $"no Gloom on this map ({Map.CurrentPlace}); run with -Biome MS");
                yield break;
            }
            StartCoroutine(NoGhosts());
            GloomSpirits.Wait = 60f;
            GloomStairs.Reset();
            System.Diagnostics.Stopwatch took = System.Diagnostics.Stopwatch.StartNew();
            GloomStairs.Tick();
            double looking = took.Elapsed.TotalMilliseconds;
            took.Restart();
            for (int i = 0; i < 100; i++)
            {
                GloomStairs.Tick();
            }
            double following = took.Elapsed.TotalMilliseconds / 100.0;
            float surface = GloomUpperFog.SleepyFogTop;
            GloomStairs.Flight flight = StairsHere(surface);
            Check("the stairs up to the Citadel are found (17)", flight != null && GloomStairs.Flights.Count == 1, $"{GloomStairs.Flights.Count} found in {looking:0.00} ms, then {following:0.000} ms a frame; the sleepy fog's surface {surface:0.0}");
            if (flight == null)
            {
                yield break;
            }
            Vector3 low = flight.box.min, high = flight.box.max, up = flight.temple.forward;
            Info("the stairs' box", $"from {flight.temple.TransformPoint(low):F1} to {flight.temple.TransformPoint(high):F1}");
            List<string> feet = new List<string>();
            float firstStep = float.PositiveInfinity;
            for (float x = -9f; x <= 9f; x += 3f)
            {
                for (float z = low.z; z <= high.z; z += 0.25f)
                {
                    RaycastHit[] under = Below(flight.temple.TransformPoint(new Vector3(flight.box.center.x + x, high.y + 1f, z)), high.y - low.y + 4f);
                    if (under.Length > 0 && under[0].transform == flight.steps)
                    {
                        feet.Add($"{x:0} m beside their middle {z - low.z:0.0} m in, {under[0].point.y - surface:+0.0;-0.0} m from the surface");
                        firstStep = Mathf.Min(firstStep, z - low.z);
                        break;
                    }
                }
            }
            Check("the first step one sees is where the rule has it (17)", Mathf.Abs(firstStep - GloomStairs.Buried) < 1.3f, $"{firstStep:0.0} m into the stairs, by the rule {GloomStairs.Buried:0}: {string.Join("; ", feet)}");
            Vector3? swamp = BeforeTheStairs(flight, surface), over = OnTheStairs(flight, surface + 6f);
            if (swamp == null || over == null)
            {
                Fail("spots before the stairs, and on them over the fog");
                yield break;
            }
            Vector3 before = swamp.Value;
            float Along(Vector3 at) => flight.temple.InverseTransformPoint(at).z - low.z - GloomStairs.Buried;

            // From the swamp up the stairs on foot, the upper fog up all the time.
            GloomUpperFog.ForTests = true;
            yield return WarpOnto(before);
            yield return new WaitForSeconds(GloomUpperFog.FadeSeconds + 0.5f);
            bool due = false;
            yield return SpiritsDue(d => due = d);
            Check("before the stairs, in the sleepy fog, all is as ever: spirits come, the upper fog is there (18)", !GloomStairs.Reached(local) && due && GloomUpperFog.Drawn >= 1f && local.Center.y < surface, $"{Along(local.Center):0.0} m from the first step, {surface - local.Center.y:0.0} m under the surface: reached {GloomStairs.Reached(local)}, spirits due {due}, upper fog {GloomUpperFog.Drawn:0.00}");
            Screenshot("stairs-before");
            yield return null;
            // (Their first check is made here: from then on nothing but the stairs keeps the spirits away over the fog.)
            GloomSpirits.Wait = 0f;
            yield return null;
            yield return null;
            Check("their first spirit comes for them there (17)", GloomSpirits.Around.Count == 1, $"{GloomSpirits.Around.Count} came");
            SpiritsGone();
            GloomSpirits.BlindUntil = 0f;
            GloomSpirits.Wait = 60f;
            yield return Steady(local);
            float yaw = Quaternion.LookRotation(up).eulerAngles.y, reachedAt = float.NaN, reachedUnder = 0f, goneAfter = float.NaN, since = 0f, most = 0f, got = Along(local.Center), gotAt = Time.time;
            int came = 0, again = 0, jumps = 0;
            IEnumerator Walk(float turn, Func<bool> until, float seconds)
            {
                forcedMove = new Vector2(0f, 1f);
                forcedSprint = false;
                forcingInput = true;
                got = Along(local.Center);
                gotAt = Time.time;
                for (float end = Time.time + seconds; Time.time < end && !until();)
                {
                    local.data.lookValues = new Vector2(yaw + turn, 5f);
                    float now = Along(local.Center);
                    if (Mathf.Abs(now - got) > 0.4f)
                    {
                        got = now;
                        gotAt = Time.time;
                    }
                    else if (Time.time - gotAt > 0.7f)
                    {
                        gotAt = Time.time;
                        jumps++;
                        local.refs.movement.TryToJump();
                    }
                    bool there = GloomStairs.Reached(local);
                    if (there && float.IsNaN(reachedAt))
                    {
                        reachedAt = now;
                        reachedUnder = surface - local.Center.y;
                        since = Time.time;
                    }
                    if (there && turn != 0f)
                    {
                        // (Not the very moment they are back in the fog: it would carry them off.)
                        GloomSpirits.Wait = 60f;
                    }
                    else if (there)
                    {
                        // One is due every moment from now on.
                        GloomSpirits.Wait = Mathf.Min(GloomSpirits.Wait ?? 0.01f, 0.01f);
                        came += GloomSpirits.Around.Count;
                        if (float.IsNaN(goneAfter) && GloomUpperFog.Drawn <= 0f)
                        {
                            goneAfter = Time.time - since;
                        }
                        else if (!float.IsNaN(goneAfter))
                        {
                            most = Mathf.Max(most, GloomUpperFog.Drawn);
                        }
                    }
                    else if (!float.IsNaN(reachedAt))
                    {
                        again++;
                    }
                    yield return null;
                }
                forcingInput = false;
            }
            yield return Walk(0f, () => local.Center.y > surface + 6f, 40f);
            Check("a scout who walks up to the stairs has reached them at their foot, as they come out of the sleepy fog (17)", !float.IsNaN(reachedAt) && reachedAt > -1.5f && reachedAt < 0.5f && Mathf.Abs(reachedUnder) < 2f, $"{reachedAt:0.0} m from the first step, {reachedUnder:0.0} m under the surface; {jumps} jumps on the way");
            Check("from there on no spirit comes, and the upper fog clears within 2.5 s and stays away, over the sleepy fog too (18)", came == 0 && again == 0 && goneAfter > 0f && goneAfter < 2.8f && most <= 0f && local.Center.y > surface + 5f && !GloomUpperFog.WallShown,
                $"{came} spirits; the upper fog gone after {goneAfter:0.0} s, then at most {most:0.00}; now {local.Center.y - surface:0.0} m over the surface; taken back in {again} frames");
            Screenshot("stairs-above");
            yield return new WaitForSeconds(0.5f);

            // Back down them, off them and into the fog again.
            float backAt = float.NaN;
            GloomSpirits.Wait = 60f;
            reachedAt = float.NaN;
            yield return Walk(180f, () => !GloomStairs.Reached(local), 25f);
            backAt = surface - local.Center.y;
            float offAt = Along(local.Center);
            // (On some maps the ground before the stairs lies right at the fog's surface: on, until they stand in it.)
            yield return Walk(180f, () => local.Center.y < surface - 0.5f, 8f);
            yield return new WaitForSeconds(1.5f);
            yield return SpiritsDue(d => due = d);
            yield return new WaitForSeconds(GloomUpperFog.FadeSeconds);
            Check("coming back down into the sleepy fog, all is as ever again at once (18)", backAt >= -0.05f && backAt < GloomStairs.Under + 0.4f && due && GloomUpperFog.Drawn >= 1f && !GloomStairs.Reached(local), $"{backAt:0.00} m under the surface, {offAt:0.0} m from the first step; then standing {surface - local.Center.y:0.00} m under it; spirits due {due}, upper fog {GloomUpperFog.Drawn:0.00}");
            Screenshot("stairs-back-in-the-fog");
            yield return null;
            GloomSpirits.Wait = 0f;
            yield return null;
            yield return null;
            Check("and a spirit does come for them there (17)", GloomSpirits.Around.Count == 1 && GloomSpirits.Around[0].Scout == local, $"{GloomSpirits.Around.Count} came");
            SpiritsGone();
            GloomSpirits.BlindUntil = 0f;
            GloomSpirits.Wait = 60f;
            // The ways to get there that are no walk.
            yield return WarpOnto(before);
            bool off = GloomStairs.Reached(local);
            yield return WarpOnto(over.Value);
            bool onTop = GloomStairs.Reached(local);
            Vector3 fire = flight.temple.TransformPoint(new Vector3(flight.box.center.x, high.y + 1f, high.z + 40f));
            RaycastHit[] hall = Below(fire, 12f);
            bool inside = false;
            if (hall.Length > 0)
            {
                yield return WarpOnto(before);
                yield return WarpOnto(hall[0].point + Vector3.up * 1.1f);
                inside = GloomStairs.Reached(local);
            }
            Check("a scout dropped onto them, or into the temple behind them, has reached them too (17)", !off && onTop && inside,
                $"before them {off}, on them {onTop}, in the temple's hall {inside} ({(hall.Length > 0 ? hall[0].transform.name : "no floor")})");

            // Not on 16.
            yield return WarpOnto(over.Value);
            On(16);
            yield return null;
            yield return null;
            bool sixteen = GloomStairs.Reached(local);
            On(18);
            yield return null;
            yield return null;
            Check("on 16 nothing of this runs", !sixteen && GloomStairs.Reached(local), $"on 16 {sixteen}, on 18 {GloomStairs.Reached(local)}");

            // Another scout on the stairs, seen through by a player whose own scout died in the fog.
            yield return WarpOnto(before);
            watch = new DeathWatch(local);
            yield return MakeStandIn(watch.Other, watch.Place);
            yield return watch.Wait(3f);
            bool othersFar = GloomStairs.Reached(watch.Other.Scout);
            float mineBefore = GloomUpperFog.Drawn;
            expectingDeath = true;
            Protect(false);
            watch.Die();
            yield return watch.WatchOther();
            float watchedFar = GloomUpperFog.Drawn;
            watch.Other.Put(over.Value);
            yield return watch.Wait(GloomUpperFog.FadeSeconds + 1f);
            float watchedOn = GloomUpperFog.Drawn;
            bool othersOn = GloomStairs.Reached(watch.Other.Scout);
            Screenshot("stairs-watching");
            yield return watch.Wait(0.3f);
            Vector3 deep = before + up * -3f;
            watch.Other.Put(new Vector3(deep.x, Mathf.Min(deep.y, surface - 1f), deep.z));
            yield return watch.Wait(GloomUpperFog.FadeSeconds + 1f);
            Check("whoever watches another scout sees the upper fog as that one does (18)", watch.Watching && !othersFar && othersOn && mineBefore >= 1f && watchedFar >= 1f && watchedOn <= 0f && GloomUpperFog.Drawn >= 1f,
                $"watching {watch.Watching}; upper fog with one's own scout before the stairs {mineBefore:0.00}, watching another there {watchedFar:0.00}, with that one on the stairs {watchedOn:0.00} (reached {othersOn}), back in the fog {GloomUpperFog.Drawn:0.00}");
            yield return watch.Revive();
        }
        finally
        {
            running = false;
            forcingInput = false;
            keys.UnpatchSelf();
            watch?.End();
            GloomUpperFog.ForTests = null;
            GloomSpirits.Sure = false;
            GloomSpirits.BlindUntil = 0f;
            SpiritsGone();
            Ascents._currentAscent = climbed;
            HostOptions.Invalidate();
            Protect(true);
            expectingDeath = false;
            calm();
        }
        yield return UntilUp(local);
    }
}
