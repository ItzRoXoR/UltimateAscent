using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Peak;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UltimateAscent.Features.Weather;
using UnityEngine;
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.SmokeTest;

/// <summary>The room's clock moved on by so much for the mod, so that a check need not wait for its fogs.</summary>
[HarmonyPatch(typeof(Net), "get_" + nameof(Net.Clock))]
internal static class ClockShift
{
    internal static double By;

    private static void Postfix(ref double __result) => __result += By;
}

/// <summary>
/// "-Only strays" (25): the upper fog in every place but the Gloom, where only its own is up, and from the stairs to the Citadel
/// on again; and the Caldera's eruptions in every place but the Caldera and the Kiln.
/// </summary>
internal sealed partial class Runner
{
    private const float Faster = 2.5f;

    /// <summary>The flames, their parts and what they show, as text.</summary>
    private static string PartsOf(GameObject eruption) => string.Join("; ", eruption.GetComponentsInChildren<Transform>(true).Select(part =>
    {
        List<string> has = new List<string>();
        foreach (Renderer drawn in part.GetComponents<Renderer>())
        {
            Material look = drawn.sharedMaterial;
            has.Add($"{drawn.GetType().Name} [{(look == null ? "no material" : $"{look.name}, shader {(look.shader != null ? look.shader.name + (look.shader.isSupported ? "" : " NOT SUPPORTED") : "none")}, queue {look.renderQueue}, "
                + string.Join(", ", look.GetTexturePropertyNames().Select(t => $"{t} {(look.GetTexture(t) != null ? look.GetTexture(t).name : "-")}")))}]");
        }
        foreach (AudioSource sound in part.GetComponents<AudioSource>())
        {
            has.Add($"sound {(sound.clip != null ? $"{sound.clip.name} {sound.clip.length:0.0} s, {sound.clip.loadState}" : "NONE")}, to {(sound.outputAudioMixerGroup != null ? sound.outputAudioMixerGroup.name : "no group")}");
        }
        foreach (SFX_PlayOneShot shot in part.GetComponents<SFX_PlayOneShot>())
        {
            has.Add("bursts " + string.Join(", ", (shot.sfxs ?? Array.Empty<SFX_Instance>()).Select(s => s == null ? "NONE" : $"{s.name} ({string.Join(", ", s.clips.Select(c => c != null ? $"{c.name} {c.loadState}" : "NONE"))})")));
        }
        foreach (Animator mover in part.GetComponents<Animator>())
        {
            has.Add($"animator {(mover.runtimeAnimatorController != null ? $"{mover.runtimeAnimatorController.name} ({string.Join(", ", mover.runtimeAnimatorController.animationClips.Select(c => $"{c.name} {c.length:0.00} s"))})" : "WITHOUT A CONTROLLER")}");
        }
        foreach (StatusEmitter zone in part.GetComponents<StatusEmitter>())
        {
            has.Add($"{zone.statusType} {zone.amount:0.###} within {zone.radius:0.#}+{zone.outerFade:0.#}");
        }
        return $"{part.name}{(part.gameObject.activeSelf ? "" : " (off)")}{(has.Count > 0 ? ": " + string.Join(", ", has) : "")}";
    }));

    /// <summary>
    /// What an eruption 4 m away puts on the bar in each second of its life, with pictures of it from the side as it begins and at its height.
    /// </summary>
    private IEnumerator BarFrom(string name, Func<GameObject> breaksOut, Vector3 spot, Vector3 eye, Action<float[], float[]> done)
    {
        foreach (GameObject old in EruptionsNow())
        {
            Destroy(old);
        }
        yield return null;
        yield return null;
        Protect(false);
        HeldSky.Spares = true;
        ClearStatuses(Afflictions);
        GameObject lookout = new GameObject("UltimateAscentFixedEye");
        FixedEye look = lookout.AddComponent<FixedEye>();
        look.At = eye;
        look.To = spot + Vector3.up * 14f;
        List<float> hot = new List<float>(), cold = new List<float>();
        try
        {
            GameObject eruption = breaksOut();
            float started = Time.time, second = 1f, hotSum = 0f, coldSum = 0f;
            int picture = 0;
            float[] when = { 6f, 24f, 31f };
            while (Time.time - started < 38f)
            {
                yield return null;
                // (Cleared as they come: each second for itself, and nobody passes out.)
                hotSum += Afflictions.GetCurrentStatus(Status.Hot);
                coldSum += Afflictions.GetCurrentStatus(Status.Cold);
                ClearStatuses(Afflictions);
                float now = Time.time - started;
                if (now >= second)
                {
                    second += 1f;
                    hot.Add(hotSum * 100f);
                    cold.Add(coldSum * 100f);
                    hotSum = coldSum = 0f;
                }
                if (picture < when.Length && now >= when[picture])
                {
                    Screenshot($"stray-{name}-{when[picture]:0}s");
                    picture++;
                }
            }
            Info($"an eruption 4 m away, {name}, second by second", $"heat {string.Join(" ", hot.Select(h => h.ToString("0.0")))} | cold {string.Join(" ", cold.Select(c => c.ToString("0.0")))}; {(eruption == null ? "gone" : $"still there, {eruption.GetComponent<RemoveAfterSeconds>().seconds:0.0} s left")}");
        }
        finally
        {
            Destroy(lookout);
            Protect(true);
        }
        done(hot.ToArray(), cold.ToArray());
    }

    /// <summary>What four eruptions in view cost: the longest frame as each begins and as they shoot up, and at their height by turns with and without them drawn.</summary>
    private IEnumerator StrayCost(Vector3 scout)
    {
        foreach (GameObject old in EruptionsNow())
        {
            Destroy(old);
        }
        yield return null;
        List<Vector3> spots = new List<Vector3>();
        for (int i = 0; i < 4000 && spots.Count < 4; i++)
        {
            Vector2 aside = UnityEngine.Random.insideUnitCircle.normalized * UnityEngine.Random.Range(28f, 65f);
            if ((spots.Count == 0 || Vector2.Angle(aside, new Vector2(spots[0].x - scout.x, spots[0].z - scout.z)) < 40f) && StrayEruptions.TrySpot(scout, aside, out Vector3 spot))
            {
                spots.Add(spot);
            }
        }
        if (spots.Count < 4)
        {
            Info("what eruptions cost is skipped", $"{spots.Count} places in view");
            yield break;
        }
        GameObject lookout = new GameObject("UltimateAscentFixedEye");
        FixedEye look = lookout.AddComponent<FixedEye>();
        look.At = scout + Vector3.up * 5f;
        look.To = spots.Aggregate(Vector3.zero, (sum, s) => sum + s) / spots.Count + Vector3.up * 10f;
        float savedScale = Time.timeScale;
        Time.timeScale = 1f;
        try
        {
            yield return new WaitForSeconds(1f);
            float still = 0f, begins = 0f, shoots = 0f;
            for (float until = Time.time + 2f; Time.time < until; still = Mathf.Max(still, Time.unscaledDeltaTime))
            {
                yield return null;
            }
            float started = Time.time;
            foreach (Vector3 spot in spots)
            {
                Net.SendAll("stray eruption", spot);
                for (float until = Time.time + 0.6f; Time.time < until; begins = Mathf.Max(begins, Time.unscaledDeltaTime))
                {
                    yield return null;
                }
            }
            Time.timeScale = Faster;
            while (Time.time - started < 18.5f)
            {
                yield return null;
            }
            Time.timeScale = 1f;
            yield return null;
            while (Time.time - started < 23.5f)
            {
                yield return null;
                shoots = Mathf.Max(shoots, Time.unscaledDeltaTime);
            }
            Screenshot("stray-four-at-once");
            yield return null;
            yield return null;
            Renderer[] parts = StrayEruptions.Burning.SelectMany(f => f.eruption.GetComponentsInChildren<Renderer>(true)).ToArray();
            float[] all = new float[2], longest = new float[2];
            int[] frames = new int[2];
            for (int turn = 0; Time.time - started < 28.5f; turn++)
            {
                int without = turn % 2;
                foreach (Renderer part in parts)
                {
                    part.enabled = without == 0;
                }
                yield return null;
                yield return null;
                for (float until = Time.time + 0.4f; Time.time < until;)
                {
                    yield return null;
                    all[without] += Time.unscaledDeltaTime * 1000f;
                    longest[without] = Mathf.Max(longest[without], Time.unscaledDeltaTime * 1000f);
                    frames[without]++;
                }
            }
            Info("what four eruptions in view cost, at normal speed", $"at their height a frame takes {all[0] / frames[0]:0.00} ms with them and {all[1] / frames[1]:0.00} without (by turns, {frames[0]}+{frames[1]} frames; the longest {longest[0]:0} and {longest[1]:0} ms); "
                + $"the longest frame before them {still * 1000f:0} ms, as each begins {begins * 1000f:0}, as they shoot up {shoots * 1000f:0}");
        }
        finally
        {
            Destroy(lookout);
            Time.timeScale = savedScale;
        }
    }

    private static List<GameObject> EruptionsNow() => FindObjectsByType<RemoveAfterSeconds>(FindObjectsSortMode.None).Select(r => r.gameObject).Where(g => g.name.StartsWith("Eruption", StringComparison.Ordinal)).ToList();

    /// <summary>
    /// Flat, open ground 12 to 60 m from the scout for an eruption, with room to stand 4 m beside it, and a place some 45 m away from
    /// which the whole of it is seen.
    /// </summary>
    private static bool PlaceForOne(Vector3 near, out Vector3 spot, out Vector3 stand, out Vector3 eye)
    {
        spot = stand = eye = Vector3.zero;
        for (float distance = 0f; distance <= 60f; distance += 6f)
        {
            for (int turn = 0; turn < 16; turn++)
            {
                Vector3 at = near + Quaternion.Euler(0f, turn * 22.5f, 0f) * Vector3.forward * distance;
                if (!Physics.Raycast(at + Vector3.up * 40f, Vector3.down, out RaycastHit ground, 80f, HelperFunctions.terrainMapMask) || ground.normal.y < 0.9f
                    || GroundItems.InWater(ground.point) || !NewMobs.InTheOpen(ground.point))
                {
                    continue;
                }
                Vector3? beside = null;
                for (int side = 0; side < 8 && beside == null; side++)
                {
                    beside = FlatOpen(ground.point + Quaternion.Euler(0f, side * 45f, 0f) * Vector3.forward * 4f);
                    if (beside != null && (Mathf.Abs(beside.Value.y - ground.point.y) > 1f || GroundItems.InWater(beside.Value)))
                    {
                        beside = null;
                    }
                }
                for (int round = 0; beside != null && round < 24; round++)
                {
                    Vector3 from = ground.point + Quaternion.Euler(0f, round * 15f, 0f) * Vector3.forward * 45f + Vector3.up * 14f;
                    if (new[] { 3f, 14f, 26f }.All(up => !Physics.Linecast(from, ground.point + Vector3.up * up, HelperFunctions.terrainMapMask))
                        && !Physics.CheckSphere(from, 1f, HelperFunctions.terrainMapMask))
                    {
                        spot = ground.point;
                        stand = beside.Value;
                        eye = from;
                        return true;
                    }
                }
            }
        }
        return false;
    }

    /// <summary>How many random places in reach of here will do, and on what they lie.</summary>
    private void PlacesFrom(string where, Vector3 scout)
    {
        const int Tries = 600;
        int good = 0;
        List<float> far = new List<float>(), up = new List<float>();
        Dictionary<string, int> on = new Dictionary<string, int>();
        System.Diagnostics.Stopwatch took = System.Diagnostics.Stopwatch.StartNew();
        List<Vector3> spots = new List<Vector3>();
        for (int i = 0; i < Tries; i++)
        {
            if (StrayEruptions.TrySpot(scout, UnityEngine.Random.insideUnitCircle * StrayEruptions.Reach, out Vector3 spot))
            {
                good++;
                spots.Add(spot);
            }
        }
        took.Stop();
        foreach (Vector3 spot in spots)
        {
            far.Add(Vector3.Distance(spot, scout));
            up.Add(spot.y - scout.y);
            if (Physics.Raycast(spot + Vector3.up * 0.5f, Vector3.down, out RaycastHit ground, 2f, HelperFunctions.terrainMapMask))
            {
                string name = ground.collider.name + (ground.collider.transform.parent != null ? " in " + ground.collider.transform.parent.name : "");
                on.TryGetValue(name, out int count);
                on[name] = count + 1;
            }
        }
        double share = good * 100.0 / Tries;
        Info($"places for an eruption around {where}", $"{share:0.0} % of the looks ({took.Elapsed.TotalMilliseconds / Tries:0.000} ms each; {(1.0 - Math.Pow(1.0 - good / (double)Tries, 12)) * 100.0:0} % of the eruptions due find one)"
            + (good > 0 ? $"; {far.Min():0}-{far.Max():0} m away, {up.Min():0} to {up.Max():+0;-0} m up; on {string.Join(", ", on.OrderByDescending(o => o.Value).Take(10).Select(o => $"{o.Key} x{o.Value}"))}" : ""));
        Check($"no place for an eruption is farther than {StrayEruptions.Reach:0} m, {where}", far.Count == 0 || far.Max() <= StrayEruptions.Reach + 0.5f, far.Count == 0 ? "none found" : $"the farthest {far.Max():0.0} m");
    }

    /// <summary>The two clocks at every pairing of theirs: which fog is up here for the scout.</summary>
    private IEnumerator FogsHere(string where, bool gloomsOwn, bool everywhere, bool above)
    {
        List<string> told = new List<string>();
        bool right = true;
        // Both up; the Gloom's still, the other one (15 s, not 25) gone; only the Gloom's; only the one of the other places; neither.
        foreach (double wanted in new[] { 8.0, 17.0, 68.0, 88.0, 48.0 })
        {
            ClockShift.By = 0.0;
            // (240 s: both begin anew then.)
            ClockShift.By = (wanted - Net.Clock % 240.0 + 240.0) % 240.0 + 240.0;
            yield return new WaitForSeconds(3.2f);
            bool gloom = Net.Clock % 60.0 < 25.0, elsewhere = Net.Clock % 80.0 < 15.0, up = gloomsOwn && gloom || everywhere && elsewhere;
            bool same = GloomUpperFog.Drawn == (up ? 1f : 0f);
            right &= same;
            told.Add($"at {Net.Clock % 60.0:0} of 60 s and {Net.Clock % 80.0:0} of 80 s {GloomUpperFog.Drawn:0.00}{(same ? "" : " (WRONG)")}");
            if (up && same)
            {
                bool floor = above ? Mathf.Abs(GloomUpperFog.Floor - GloomUpperFog.SleepyFogSurface) < 0.5f : float.IsNegativeInfinity(GloomUpperFog.Floor);
                right &= floor && Mathf.Abs(GloomUpperFog.Radius - Mathf.Lerp(GloomUpperFog.Sight, GloomUpperFog.LampSight, GloomUpperFog.Light(Local.Center))) < 0.3f;
                told.Add($"sight {GloomUpperFog.Radius:0.0} m (light {GloomUpperFog.Light(Local.Center):0.00}), it starts at {GloomUpperFog.Floor:0.0}, the lower fog's surface {GloomUpperFog.SleepyFogSurface:0.0}, the eye {MainCamera.instance.transform.position.y:0.0}");
                if (told.Count == 2)
                {
                    Screenshot("strayfog-" + where.Replace(" ", "-"));
                    yield return null;
                    yield return null;
                }
            }
        }
        ClockShift.By = 0.0;
        Check($"the upper fog, {where}: {(gloomsOwn ? "the Gloom's own" : everywhere ? "ascent 25's" : "none")} (25)", right, $"{Map.CurrentPlace}; {string.Join("; ", told)}");
    }

    private IEnumerator StrayWeatherCheck()
    {
        Character local = Local;
        if (!Rules.Enabled(Lvl.AllWeather))
        {
            Info("ascent 25's fog and eruptions are skipped", $"testing ascent {target}");
            yield break;
        }
        Harmony clock = new Harmony("UltimateAscent.SmokeTest.strayclock");
        clock.CreateClassProcessor(typeof(ClockShift)).Patch();
        float savedScale = Time.timeScale, savedTime = DayNightManager.instance.timeOfDay;
        List<(float at, float real, Vector3 where, Vector3 scout)> came = new List<(float, float, Vector3, Vector3)>();
        List<(double at, bool up)> fogs = new List<(double, bool)>();
        int fewest = 99, most = 0;
        float worst = 0f, emptyFor = 0f, emptyMost = 0f, lastMade = 0f, fogMoved = 0f;
        List<(float ms, string when)> slow = new List<(float, string)>();
        bool watching = true, counting = false, held = false;
        IEnumerator Watch()
        {
            int made = StrayEruptions.Made;
            bool fog = GloomUpperFog.Drawn > 0f;
            while (watching)
            {
                yield return null;
                if (held)
                {
                    DayNightManager.instance.timeOfDay = Mathf.Clamp(DayNightManager.instance.timeOfDay, 9f, 15f);
                }
                if (StrayEruptions.Made > made && StrayEruptions.Burning.Count > 0)
                {
                    came.Add((Time.time, Time.realtimeSinceStartup, StrayEruptions.Burning[StrayEruptions.Burning.Count - 1].eruption.transform.position, local.Center));
                }
                lastMade = StrayEruptions.Made > made ? Time.realtimeSinceStartup : lastMade;
                made = StrayEruptions.Made;
                if (counting && Time.unscaledDeltaTime > 0.03f)
                {
                    slow.Add((Time.unscaledDeltaTime * 1000f, $"{(Time.realtimeSinceStartup - lastMade) * Time.timeScale:0.0} s after eruption {made} broke out, {Time.realtimeSinceStartup - fogMoved:0.0} s after the fog came or went"));
                }
                if (counting && came.Count > 0)
                {
                    int now = StrayEruptions.Burning.Count(f => f.eruption != null);
                    fewest = Mathf.Min(fewest, now);
                    most = Mathf.Max(most, now);
                    emptyFor = now == 0 ? emptyFor + Time.deltaTime : 0f;
                    emptyMost = Mathf.Max(emptyMost, emptyFor);
                    worst = Mathf.Max(worst, Time.unscaledDeltaTime);
                }
                bool there = GloomUpperFog.Drawn > 0f;
                if (there != fog)
                {
                    fogs.Add((Net.Clock, there));
                    fogMoved = Time.realtimeSinceStartup;
                }
                fog = there;
            }
        }
        Coroutine watch = StartCoroutine(Watch());
        try
        {
            Protect(true);
            yield return UntilUp(local);

            // The eruption itself: the map's own, or fetched from the game's own files.
            EruptionSpawner spawner = Resources.FindObjectsOfTypeAll<EruptionSpawner>().FirstOrDefault(s => s != null && s.gameObject.scene.IsValid());
            for (float until = Time.time + 10f; Time.time < until && StrayEruptions.Prefab() == null;)
            {
                yield return null;
            }
            GameObject prefab = StrayEruptions.Prefab();
            Check($"the game's eruption is there ({(spawner != null ? "the map's own" : "from the game's own files")}, 25)", prefab != null && (spawner == null || prefab == spawner.eruption), prefab != null ? prefab.name : "none");
            if (prefab == null)
            {
                yield break;
            }
            string parts = PartsOf(prefab);
            Info("the eruption's parts", parts);
            Renderer[] drawn = prefab.GetComponentsInChildren<Renderer>(true);
            Animator mover = prefab.GetComponentInChildren<Animator>(true);
            Check("it is whole: its flames, its glow, its six zones, its sounds and its movement (25)", drawn.Length == 2 && drawn.All(d => d.sharedMaterial != null && d.sharedMaterial.shader != null && d.sharedMaterial.shader.isSupported)
                && prefab.GetComponentsInChildren<StatusEmitter>(true).Length == 6 && prefab.GetComponentsInChildren<AudioSource>(true).Count(a => a.clip != null) >= 3
                && mover != null && mover.runtimeAnimatorController != null && mover.runtimeAnimatorController.animationClips.Length > 0 && mover.runtimeAnimatorController.animationClips[0].length > 30f && !parts.Contains("NONE") && !parts.Contains("NOT SUPPORTED"),
                $"{drawn.Length} drawn parts; the warm-up: {string.Join("; ", WarmUp.Said.Where(s => s.Contains("eruption")))}");

            // A climb's first 30 s: nothing. Then the fog by the room's clock, and one to six eruptions at any time.
            bool early = false;
            StrayEruptions.Held = false;
            GloomUpperFog.ElsewhereForTests = null;
            float waited = 0f;
            while (WeatherGrace.Blocking)
            {
                early |= StrayEruptions.Burning.Count > 0 || GloomUpperFog.Drawn > 0f;
                waited += Time.deltaTime;
                yield return null;
            }
            Check("neither comes in a climb's first 30 s (25)", !early, $"watched for the last {waited:0.0} s of them");
            float opened = Time.time;
            int before = came.Count;
            for (float until = Time.time + 5f; Time.time < until && came.Count == before;)
            {
                yield return null;
            }
            Check("then the first eruption comes at once (25)", came.Count > before && came[before].at - opened < 2f, came.Count > before ? $"after {came[before].at - opened:0.00} s, {Vector3.Distance(came[before].where, came[before].scout):0} m away" : "none within 5 s");
            held = true;
            PlacesFrom("where the climb begins", local.Center);
            Time.timeScale = Faster;
            counting = true;
            float gameFrom = Time.time, realFrom = Time.realtimeSinceStartup;
            // (The fog's clock is real time: a whole round of it and its next beginning.)
            double clockFrom = Net.Clock;
            while (Time.realtimeSinceStartup - realFrom < 108f)
            {
                yield return null;
            }
            counting = false;
            Time.timeScale = savedScale;
            Info("frames of more than 30 ms meanwhile", slow.Count == 0 ? "none" : $"{slow.Count}, the longest: {string.Join("; ", slow.OrderByDescending(f => f.ms).Take(14).Select(f => $"{f.ms:0} ms {f.when}"))}");
            List<(float at, float real, Vector3 where, Vector3 scout)> all = came.Skip(before).ToList();
            List<float> gaps = all.Skip(1).Select((c, i) => c.at - all[i].at).ToList();
            float farthest = all.Max(c => Vector3.Distance(c.where, c.scout));
            float nearestFire = all.Min(c => Campfire.ALL_CAMPFIRES.Where(f => f != null).Select(f => Flat(f.transform.position, c.where)).DefaultIfEmpty(999f).Min());
            Info("ascent 25's eruptions on the Shore", $"{all.Count} in {Time.time - gameFrom:0} s of the game's time, {gaps.DefaultIfEmpty().Min():0.0}-{gaps.DefaultIfEmpty().Max():0.0} s apart, {gaps.DefaultIfEmpty().Average():0.0} on average; "
                + string.Join(", ", all.Select(c => $"{Vector3.Distance(c.where, c.scout):0} m ({c.where.y - c.scout.y:+0;-0} up)")) + $"; the longest frame {worst * 1000f:0.0} ms");
            Check("one to six eruptions burn at any time (25)", fewest >= 1 && most <= 6 && most >= 3, $"{fewest} to {most} at a time; none for {emptyMost:0.00} s at most");
            Check($"each within {StrayEruptions.Reach:0} m of the scout, and 20 m or more from a campfire (25)", farthest <= StrayEruptions.Reach + 0.5f && nearestFire >= 19.9f, $"the farthest {farthest:0.0} m, the nearest to a campfire {nearestFire:0.0} m");
            List<(double at, bool up)> seen = fogs.Where(f => f.at >= clockFrom).ToList();
            string rounds = string.Join(", ", seen.Select(f => $"{(f.up ? "comes" : "is gone")} at {f.at % GloomUpperFog.PeriodElsewhere:0.0} s"));
            // (If the 30 s after waking up end in the middle of it, it comes right then.)
            int midway = seen.Count > 0 && seen[0].up && seen[0].at - clockFrom < 5.0 ? 1 : 0;
            Check("the upper fog comes by itself for 15 s of every 80 s (25)", Mathf.Abs(GloomUpperFog.PeriodElsewhere - 80f) < 0.01f && seen.Count >= 2
                && seen.Skip(midway).All(f => f.up ? f.at % 80.0 < 0.3 : f.at % 80.0 > 15.0 && f.at % 80.0 < 16.5), $"in {Net.Clock - clockFrom:0} s of the room's clock: {rounds}");

            // What one does to a scout: the Caldera's, this one by day, this one by night.
            StrayEruptions.Held = true;
            GloomUpperFog.ElsewhereForTests = false;
            yield return StrayCost(local.Center);
            if (PlaceForOne(local.Center, out Vector3 spot, out Vector3 stand, out Vector3 eye))
            {
                yield return WarpOnto(stand + Vector3.up * 1.2f);
                float[] calderas = null, day = null, night = null, unused = null, dayCold = null, nightHot = null;
                GameObject Ours()
                {
                    int had = StrayEruptions.Burning.Count;
                    Net.SendAll("stray eruption", spot);
                    return StrayEruptions.Burning.Count > had ? StrayEruptions.Burning[StrayEruptions.Burning.Count - 1].eruption : null;
                }
                DayNightManager.instance.timeOfDay = 12f;
                Time.timeScale = Faster;
                yield return BarFrom("caldera's", () => Instantiate(prefab, spot, Quaternion.LookRotation(Vector3.up)), spot, eye, (h, c) => { calderas = h; unused = c; });
                yield return BarFrom("day", Ours, spot, eye, (h, c) => { day = h; dayCold = c; });
                held = false;
                DayNightManager.instance.timeOfDay = 23f;
                yield return new WaitForSeconds(1f);
                IEnumerator StaysNight()
                {
                    while (watching && !held)
                    {
                        DayNightManager.instance.timeOfDay = 23f;
                        yield return null;
                    }
                }
                StartCoroutine(StaysNight());
                yield return BarFrom("night", Ours, spot, eye, (h, c) => { nightHot = h; night = c; });
                float High(float[] each) => each.OrderByDescending(e => e).Skip(1).Take(4).DefaultIfEmpty().Average();
                float Whole(float[] each) => each.Sum();
                Check("by day they burn three quarters as hard as the Caldera's (25)", Mathf.Abs(High(calderas) - 20f) < 1.3f && Mathf.Abs(High(day) - 15f) < 1.3f && Mathf.Abs(Whole(day) / Whole(calderas) - 0.75f) < 0.03f && Whole(dayCold) < 0.5f,
                    $"at the height {High(day):0.0} heat a second against {High(calderas):0.0}; over its life {Whole(day):0} against {Whole(calderas):0} ({Whole(day) / Whole(calderas):0.000}); cold {Whole(dayCold):0.0}");
                Check("by night they chill as much as they burn by day (25)", Mathf.Abs(High(night) - High(day)) < 1.3f && Mathf.Abs(Whole(night) / Whole(day) - 1f) < 0.03f && Whole(nightHot) < 0.5f,
                    $"at the height {High(night):0.0} cold a second; over its life {Whole(night):0} against {Whole(day):0}; heat {Whole(nightHot):0.0}");

                // The change at dusk, with one burning; and how the materials differ from the game's.
                foreach (GameObject old in EruptionsNow())
                {
                    Destroy(old);
                }
                held = true;
                Time.timeScale = 1f;
                DayNightManager.instance.timeOfDay = 12f;
                yield return new WaitForSeconds(0.5f);
                GameObject one = Ours();
                yield return new WaitForSeconds(1f);
                string by = Looks(one);
                float dayShare = StrayEruptions.Night;
                held = false;
                DayNightManager.instance.timeOfDay = DayNightManager.instance.dayEnd - 0.02f;
                List<string> turning = new List<string>();
                float turnedAt = float.NaN, whole = float.NaN;
                for (float from = Time.time; Time.time - from < 9f;)
                {
                    yield return null;
                    if (float.IsNaN(turnedAt) && StrayEruptions.Night > 0f)
                    {
                        turnedAt = Time.time;
                    }
                    if (float.IsNaN(whole) && StrayEruptions.Night >= 1f)
                    {
                        whole = Time.time;
                    }
                }
                Check("at dusk the flames turn blue within 4 s (25)", dayShare == 0f && Mathf.Abs(whole - turnedAt - 4f) < 0.3f, $"by day {by} | by night {Looks(one)}; it took {whole - turnedAt:0.0} s; the game's own: {Looks(prefab)}");
                held = true;
                DayNightManager.instance.timeOfDay = 12f;
            }
            else
            {
                Fail("a flat, open place for an eruption near the scout");
            }

            // Every place of the map (null: the Peak, which to the game is the last part's top).
            foreach (Segment? segment in new Segment?[] { Segment.Beach, Segment.Tropics, Segment.Alpine, Segment.Caldera, Segment.TheKiln, null })
            {
                StrayEruptions.Held = true;
                GloomUpperFog.ElsewhereForTests = null;
                if (segment == null)
                {
                    Transform summit = PeakHill.Summit();
                    if (summit == null || !Physics.Raycast(summit.position + Vector3.up * 80f, Vector3.down, out RaycastHit top, 200f, HelperFunctions.terrainMapMask))
                    {
                        Fail("the Peak's summit");
                        continue;
                    }
                    yield return WarpOnto(top.point + Vector3.up * 1.5f);
                    Info("on the Peak", $"at {local.Center:F0}, to the game still in the {Map.CurrentPlace}; over the Kiln's lava: {KilnAsh.InKiln(local.Center)}, above its top: {KilnAsh.AtTop(local.Center)}");
                }
                else if (segment != Segment.Beach)
                {
                    MapHandler.JumpToSegment(segment.Value);
                    yield return new WaitForSeconds(8f);
                    yield return UntilUp(local);
                    Protect(true);
                }
                string where = segment == null ? "on the Peak" : "in the " + Map.CurrentPlace;
                bool own = Map.CurrentPlace == Place.Caldera || segment != null && Map.CurrentPlace == Place.Kiln;
                foreach (GameObject old in EruptionsNow())
                {
                    Destroy(old);
                }
                yield return null;
                if (!own && segment != Segment.Beach)
                {
                    PlacesFrom(where, local.Center);
                }
                int made = StrayEruptions.Made;
                StrayEruptions.Held = false;
                float from = Time.time, first = float.NaN, without = 0f, longest = 0f;
                Time.timeScale = Faster;
                // (Longer than one burns: the last one's end is seen.)
                while (Time.time - from < 60f)
                {
                    if (float.IsNaN(first) && StrayEruptions.Made > made)
                    {
                        first = Time.time - from;
                    }
                    without = !float.IsNaN(first) && StrayEruptions.Burning.Count == 0 ? without + Time.deltaTime : 0f;
                    longest = Mathf.Max(longest, without);
                    yield return null;
                }
                Time.timeScale = savedScale;
                int more = StrayEruptions.Made - made;
                Check($"ascent 25's eruptions {(own ? "leave the place to its own" : "come, one burning at any time,")} {where} (25)", own ? more == 0 : more >= 1 && first < 6f && longest < 0.5f,
                    $"{more} in 60 s{(more > 0 ? $", none burning for {longest:0.0} s at most, the first after {first:0.00} s; at {string.Join(", ", came.Skip(Math.Max(0, came.Count - more)).Select(c => $"{Vector3.Distance(c.where, c.scout):0} m ({c.where.y - c.scout.y:+0;-0} up)"))}" : "")}");
                StrayEruptions.Held = true;
                if (Map.CurrentPlace == Place.Gloom)
                {
                    float surface = GloomUpperFog.SleepyFogTop;
                    GloomStairs.Flight flight = StairsHere(surface);
                    Vector3? swamp = flight != null ? BeforeTheStairs(flight, surface) : null, over = flight != null ? OnTheStairs(flight, surface + 9f) : null;
                    if (swamp == null || over == null)
                    {
                        Fail("spots before the stairs to the Citadel and on them");
                        continue;
                    }
                    GloomSpirits.Wait = 600f;
                    yield return WarpOnto(swamp.Value);
                    yield return FogsHere("in the Gloom before the stairs", true, false, true);
                    yield return WarpOnto(over.Value);
                    yield return FogsHere("on the stairs to the Citadel", false, true, true);
                }
                else
                {
                    yield return FogsHere(where, false, true, Map.CurrentPlace == Place.Citadel);
                }
                if (segment == Segment.Beach)
                {
                    // An eruption at its height 25 m ahead: nothing of it shows through the fog; and the same view without.
                    Vector3 ahead = local.Center + Vector3.ProjectOnPlane(MainCamera.instance.transform.forward, Vector3.up).normalized * 25f;
                    Net.SendAll("stray eruption", Physics.Raycast(ahead + Vector3.up * 40f, Vector3.down, out RaycastHit there, 80f, HelperFunctions.terrainMapMask) ? there.point : ahead);
                    GloomUpperFog.ElsewhereForTests = true;
                    Time.timeScale = Faster;
                    yield return new WaitForSeconds(24f);
                    Time.timeScale = 1f;
                    Screenshot("strayfog-hides-eruption");
                    yield return null;
                    yield return null;
                    GloomUpperFog.ElsewhereForTests = false;
                    yield return new WaitForSeconds(2.7f);
                    Screenshot("strayfog-gone-eruption");
                    yield return null;
                    yield return null;
                    Time.timeScale = savedScale;
                }
                // How it looks by night.
                if (segment == Segment.Beach || Map.CurrentPlace == Place.Gloom)
                {
                    held = false;
                    float then = DayNightManager.instance.timeOfDay;
                    GloomUpperFog.ElsewhereForTests = true;
                    for (float until = Time.time + 6f; Time.time < until;)
                    {
                        DayNightManager.instance.timeOfDay = 23f;
                        yield return null;
                    }
                    Screenshot("strayfog-night-" + Map.CurrentPlace);
                    yield return null;
                    yield return null;
                    GloomUpperFog.ElsewhereForTests = null;
                    DayNightManager.instance.timeOfDay = then;
                    held = true;
                }
            }
        }
        finally
        {
            watching = false;
            StopCoroutine(watch);
            ClockShift.By = 0.0;
            clock.UnpatchSelf();
            Time.timeScale = savedScale;
            DayNightManager.instance.timeOfDay = savedTime;
            StrayEruptions.Held = true;
            GloomUpperFog.ElsewhereForTests = false;
            HeldSky.Spares = false;
            Protect(true);
        }
    }

    /// <summary>"-Only straycolours": one eruption by night at its height, in one blue after another, from 45 m and from 20 m away.</summary>
    private IEnumerator StrayColours()
    {
        if (!Rules.Enabled(Lvl.AllWeather))
        {
            yield break;
        }
        Protect(true);
        yield return UntilUp(Local);
        StrayEruptions.Held = true;
        float savedTime = DayNightManager.instance.timeOfDay;
        GameObject lookout = new GameObject("UltimateAscentFixedEye");
        FixedEye look = lookout.AddComponent<FixedEye>();
        look.enabled = false;
        bool going = true;
        IEnumerator StaysNight()
        {
            while (going)
            {
                DayNightManager.instance.timeOfDay = 23f;
                yield return null;
            }
        }
        try
        {
            if (!PlaceForOne(Local.Center, out Vector3 spot, out Vector3 stand, out Vector3 eye))
            {
                Fail("a flat, open place for an eruption near the scout");
                yield break;
            }
            StartCoroutine(StaysNight());
            // (Red, green and blue against the red of the day's.)
            Vector3[] blues =
            {
                new Vector3(0.033f, 0.34f, 1f), new Vector3(0f, 0.118f, 1f), new Vector3(0f, 0.17f, 0.65f), new Vector3(0f, 0.10f, 0.5f), new Vector3(0.01f, 0.13f, 0.4f),
                new Vector3(0.01f, 0.07f, 0.3f), new Vector3(0f, 0.05f, 0.2f), new Vector3(0.01f, 0.08f, 0.15f),
            };
            foreach (float far in new[] { 45f, 22f })
            {
                foreach (GameObject old in EruptionsNow())
                {
                    Destroy(old);
                }
                yield return new WaitForSeconds(0.5f);
                Vector3 from = Vector3.ProjectOnPlane(eye - spot, Vector3.up).normalized;
                look.At = spot + from * far + Vector3.up * (far > 30f ? 14f : 3f);
                look.To = spot + Vector3.up * (far > 30f ? 14f : 9f);
                look.enabled = true;
                int had = StrayEruptions.Burning.Count;
                Net.SendAll("stray eruption", spot);
                GameObject one = StrayEruptions.Burning[StrayEruptions.Burning.Count - 1].eruption;
                Renderer[] drawn = one.GetComponentsInChildren<Renderer>(true);
                Dictionary<(Renderer, string), Color> day = new Dictionary<(Renderer, string), Color>();
                foreach (Renderer part in StrayEruptions.Prefab().GetComponentsInChildren<Renderer>(true))
                {
                    foreach (string which in new[] { "_BaseColor", "_Color1", "_Color2" }.Where(part.sharedMaterial.HasProperty))
                    {
                        day[(drawn.First(d => d.name == part.name), which)] = part.sharedMaterial.GetColor(which);
                    }
                }
                Time.timeScale = Faster;
                yield return new WaitForSeconds(21.5f);
                Time.timeScale = 1f;
                for (int i = 0; i < blues.Length; i++)
                {
                    foreach (KeyValuePair<(Renderer part, string which), Color> each in day)
                    {
                        Color red = each.Value;
                        each.Key.part.sharedMaterial.SetColor(each.Key.which, new Color(blues[i].x * red.r, blues[i].y * red.r, blues[i].z * red.r, red.a));
                    }
                    yield return new WaitForSeconds(0.35f);
                    Screenshot($"blue-{far:0}m-{i}");
                    yield return new WaitForSeconds(0.35f);
                }
            }
        }
        finally
        {
            going = false;
            Destroy(lookout);
            Time.timeScale = 1f;
            DayNightManager.instance.timeOfDay = savedTime;
        }
    }

    /// <summary>The colours an eruption's materials have now.</summary>
    private static string Looks(GameObject eruption) => eruption == null ? "gone" : string.Join("; ", eruption.GetComponentsInChildren<Renderer>(true).Select(drawn =>
        $"{drawn.sharedMaterial.name}: " + string.Join(", ", new[] { "_BaseColor", "_Color1", "_Color2" }.Where(drawn.sharedMaterial.HasProperty).Select(p => $"{p} {drawn.sharedMaterial.GetColor(p):0.00}"))));
}
