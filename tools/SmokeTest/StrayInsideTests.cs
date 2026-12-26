using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// "-Only strayinside" (25, on a map with a Citadel): ascent 25's eruptions on the Citadel's floors, inside its tower too: how
/// many of the random places will do and where they are, what the eruptions look like in there, and that neither their flames
/// nor their heat go through a ceiling or a wall.
/// </summary>
internal sealed partial class Runner
{
    /// <summary>A place to look at this one from: as far away as told (the first that will do), with nothing in between.</summary>
    private static bool EyeFor(Vector3 spot, float[] distances, out Vector3 eye)
    {
        foreach (float far in distances)
        {
            foreach (float high in new[] { 3f, 6f, 1.8f })
            {
                for (int turn = 0; turn < 24; turn++)
                {
                    eye = spot + Quaternion.Euler(0f, turn * 15f, 0f) * Vector3.forward * far + Vector3.up * high;
                    if (!Physics.CheckSphere(eye, 0.6f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore)
                        && !Physics.Linecast(eye, spot + Vector3.up * 2f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore)
                        && !Physics.Linecast(eye, spot + Vector3.up * 5f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore))
                    {
                        return true;
                    }
                }
            }
        }
        eye = Vector3.zero;
        return false;
    }

    /// <summary>"-Only straypeak" (25): straight to the top of the map's last part: above the Kiln they come again, too.</summary>
    private IEnumerator StrayPeak()
    {
        Character local = Local;
        if (!Rules.Enabled(Lvl.AllWeather))
        {
            Info("ascent 25's eruptions on the Peak are skipped", $"testing ascent {target}");
            yield break;
        }
        HeldWeather.Hold(true);
        MapHandler.JumpToSegment(Segment.TheKiln);
        yield return new WaitForSeconds(8f);
        yield return UntilUp(local);
        Protect(true);
        foreach (LavaRising rising in LavaRising.ALL_LAVA.ToArray())
        {
            rising.enabled = false;
        }
        Transform summit = PeakHill.Summit();
        if (summit == null || !Physics.Raycast(summit.position + Vector3.up * 80f, Vector3.down, out RaycastHit top, 200f, HelperFunctions.terrainMapMask))
        {
            Fail("the Peak's summit");
            yield break;
        }
        yield return WarpOnto(top.point + Vector3.up * 1.5f);
        Info("on the Peak", $"at {local.Center:F0}, to the game still in the {Map.CurrentPlace}; over the Kiln's lava: {KilnAsh.InKiln(local.Center)}, above its top: {KilnAsh.AtTop(local.Center)}");
        PlacesFrom("on the Peak", local.Center);
        // (None comes in the first 30 s after waking up.)
        float calmFrom = Time.realtimeSinceStartup;
        while (UltimateAscent.Features.Weather.WeatherGrace.Blocking)
        {
            yield return null;
        }
        Info("the calm after waking up", $"went on for {Time.realtimeSinceStartup - calmFrom:0.0} s more");
        float savedScale = Time.timeScale;
        int made = StrayEruptions.Made, seen = 0;
        List<string> came = new List<string>();
        float from = Time.time, first = float.NaN, without = 0f, longest = 0f;
        try
        {
            StrayEruptions.Held = false;
            Time.timeScale = 2.5f;
            while (Time.time - from < 80f)
            {
                if (StrayEruptions.Made - made > seen && StrayEruptions.Burning.Count > 0)
                {
                    seen = StrayEruptions.Made - made;
                    first = float.IsNaN(first) ? Time.time - from : first;
                    Vector3 at = StrayEruptions.Burning[StrayEruptions.Burning.Count - 1].eruption.transform.position;
                    came.Add($"{Vector3.Distance(at, local.Center):0} m ({at.y - local.Center.y:+0;-0} up)");
                }
                without = !float.IsNaN(first) && StrayEruptions.Burning.Count == 0 ? without + Time.deltaTime : 0f;
                longest = Mathf.Max(longest, without);
                yield return null;
            }
        }
        finally
        {
            Time.timeScale = savedScale;
            StrayEruptions.Held = true;
        }
        Check("ascent 25's eruptions come, one burning at any time, on the Peak (25)", came.Count >= 2 && first < 6f && longest < 0.5f, $"{Map.CurrentPlace}: {came.Count} in 80 s, none burning for {longest:0.00} s at most, the first after {first:0.00} s: {string.Join(", ", came)}");
        // One near by, at its height.
        List<Vector3> near = new List<Vector3>();
        for (int i = 0; i < 2000; i++)
        {
            if (StrayEruptions.TrySpot(local.Center, UnityEngine.Random.insideUnitCircle * 60f, out Vector3 spot) && Vector3.Distance(spot, local.Center) > 22f)
            {
                near.Add(spot);
            }
        }
        if (near.Count == 0)
        {
            Info("an eruption near the summit", "no place for one within 60 m");
            yield break;
        }
        foreach (GameObject old in EruptionsNow())
        {
            Destroy(old);
        }
        Vector3 shown = near.OrderBy(s => Mathf.Abs(s.y - local.Center.y) * 2f + Vector3.Distance(s, local.Center)).First();
        Net.SendAll("stray eruption", shown);
        Time.timeScale = 2.5f;
        yield return new WaitForSeconds(23f);
        Time.timeScale = savedScale;
        GameObject lookout = new GameObject("UltimateAscentFixedEye");
        FixedEye look = lookout.AddComponent<FixedEye>();
        look.At = local.Head + Vector3.up * 3f;
        look.To = shown + Vector3.up * 6f;
        yield return new WaitForSeconds(0.35f);
        Screenshot("stray-on-the-peak");
        Info("an eruption near the summit", $"{Vector3.Distance(shown, local.Center):0} m away, {shown.y - local.Center.y:+0;-0} up; places within 60 m: {near.Count} of 2000 looks");
        yield return null;
        yield return null;
        Destroy(lookout);
    }

    private IEnumerator StrayInside()
    {
        bool there = false;
        if (Rules.Enabled(Lvl.AllWeather))
        {
            yield return ToTheCitadel(t => there = t);
        }
        if (!there)
        {
            Info("ascent 25's eruptions inside the Citadel are skipped", $"testing ascent {target}, {Map.CurrentPlace}");
            yield break;
        }
        Character local = Local;
        Protect(true);
        HeldWeather.Hold(true);
        StrayEruptions.Held = true;
        GloomUpperFog.ElsewhereForTests = false;
        foreach (LavaRising rising in LavaRising.ALL_LAVA.ToArray())
        {
            rising.enabled = false;
        }
        float savedScale = Time.timeScale, savedTime = DayNightManager.instance.timeOfDay;
        GameObject lookout = new GameObject("UltimateAscentFixedEye");
        FixedEye look = lookout.AddComponent<FixedEye>();
        look.enabled = false;
        bool day = true;
        IEnumerator StaysDay()
        {
            while (day)
            {
                DayNightManager.instance.timeOfDay = 12f;
                yield return null;
            }
        }
        StartCoroutine(StaysDay());
        try
        {
            Vector3 axis = FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None).First(t => t.name == "Central Tower Exit").position;
            ArrowRain.Tower(out Vector3 tower, out float topRoom);
            string Zone(Vector3 at) => Flat(at, axis) < 19f ? "tower" : Flat(at, axis) < 39.5f ? "ring" : "outside";
            Vector3 At(float aside, float high) => new Vector3(axis.x + aside, high, axis.z);
            Info("the tower", $"its axis at {axis:F0} (to the mod {tower:F0}), its top room's floor at {topRoom:0.0} m");

            // Where the random places that will do are, for a scout here and there.
            System.Random dice = new System.Random(7);
            List<Vector3> known = new List<Vector3>();
            foreach ((string where, Vector3 scout) in new[] { ("low in the tower", At(0f, 870f)), ("high in the tower", At(0f, 1060f)), ("in the ring", At(29f, 950f)), ("in the top room", At(0f, topRoom + 1.1f)), ("at the entrance", local.Center) })
            {
                const int Tries = 3000;
                List<Vector3> spots = new List<Vector3>();
                System.Diagnostics.Stopwatch took = new System.Diagnostics.Stopwatch(), slice = System.Diagnostics.Stopwatch.StartNew();
                for (int i = 0; i < Tries; i++)
                {
                    took.Start();
                    bool found = StrayEruptions.TrySpot(scout, UnityEngine.Random.insideUnitCircle * StrayEruptions.Reach, out Vector3 spot);
                    took.Stop();
                    if (found)
                    {
                        spots.Add(spot);
                    }
                    if (slice.ElapsedMilliseconds > 10)
                    {
                        yield return null;
                        slice.Restart();
                    }
                }
                known.AddRange(spots);
                Dictionary<string, int> on = new Dictionary<string, int>();
                foreach (Vector3 spot in spots)
                {
                    if (Physics.Raycast(spot + Vector3.up * 0.3f, Vector3.down, out RaycastHit ground, 1f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore))
                    {
                        string name = $"{Zone(spot)}: {ground.collider.name}";
                        on[name] = on.TryGetValue(name, out int had) ? had + 1 : 1;
                    }
                }
                float far = spots.Count == 0 ? 0f : spots.Max(s => Vector3.Distance(s, scout));
                Info($"places for an eruption in the Citadel, the scout {where}", $"{spots.Count * 100f / Tries:0.0} % of the looks ({took.Elapsed.TotalMilliseconds / Tries:0.000} ms each; {(1.0 - Math.Pow(1.0 - spots.Count / (double)Tries, StrayEruptions.LooksAtFloors)) * 100.0:0} % of the eruptions due find one): {string.Join(", ", spots.GroupBy(Zone).Select(g => $"{g.Key} {g.Count()}"))}; "
                    + $"up from the scout {string.Join(", ", spots.GroupBy(s => Mathf.FloorToInt((s.y - scout.y) / 25f)).OrderBy(g => g.Key).Select(g => $"{g.Key * 25}: {g.Count()}"))}; on {string.Join(", ", on.OrderByDescending(o => o.Value).Take(16).Select(o => $"{o.Key} x{o.Value}"))}");
                Check($"eruptions can break out inside the Citadel's tower and round it, none farther than {StrayEruptions.Reach:0} m, the scout {where} (25)", spots.Any(s => Zone(s) == "tower") && spots.Any(s => Zone(s) == "ring") && far <= StrayEruptions.Reach + 0.5f, $"the farthest {far:0.0} m");
            }

            // Eight of them at their height: four in the tower, three in the ring, one farther out.
            List<(Vector3 spot, Vector3 eye, StrayEruptions.Fire fire)> shown = new List<(Vector3, Vector3, StrayEruptions.Fire)>();
            foreach ((string zone, int many) in new[] { ("tower", 4), ("ring", 3), ("outside", 1) })
            {
                int got = 0;
                foreach (Vector3 spot in known.Where(s => Zone(s) == zone).OrderBy(_ => dice.Next()).ToList())
                {
                    if (got < many && shown.All(s => Vector3.Distance(s.spot, spot) > 30f) && EyeFor(spot, new[] { 24f, 18f, 14f, 11f }, out Vector3 eye))
                    {
                        Net.SendAll("stray eruption", spot);
                        shown.Add((spot, eye, StrayEruptions.Burning[StrayEruptions.Burning.Count - 1]));
                        got++;
                    }
                }
            }
            ParticleSystem flames = shown[0].fire.eruption.GetComponentInChildren<ParticleSystem>(true);
            Info("the flames", $"at most {flames.main.maxParticles}, each lives {flames.main.startLifetime.constantMin:0.0}-{flames.main.startLifetime.constantMax:0.0} s, {flames.main.startSize.constantMin:0.0}-{flames.main.startSize.constantMax:0.0} m wide, "
                + $"starts with {flames.main.startSpeed.constantMin:0.0}-{flames.main.startSpeed.constantMax:0.0} m/s, scaling {flames.main.scalingMode}, space {flames.main.simulationSpace}, its shape {flames.shape.shapeType} {flames.shape.radius:0.0} m x {flames.shape.scale}, "
                + $"in the game's own eruption they collide: {StrayEruptions.Prefab().GetComponentInChildren<ParticleSystem>(true).collision.enabled}");
            Time.timeScale = 2.5f;
            yield return new WaitForSeconds(21f);
            Time.timeScale = 1f;
            for (int i = 0; i < shown.Count; i++)
            {
                (Vector3 spot, Vector3 eye, StrayEruptions.Fire fire) = shown[i];
                look.At = eye;
                look.To = spot + Vector3.up * 5f;
                look.enabled = true;
                yield return new WaitForSeconds(0.35f);
                Screenshot($"inside-{i}-{Zone(spot)}");
                Info($"inside, picture {i}", $"{Zone(spot)}, at {spot:F0}, {Flat(spot, axis):0} m from the axis, its ceiling {fire.ceiling - spot.y:0.0} m over it, its walls {string.Join(", ", fire.walls.Select(w => $"{w.GetDistanceToPoint(spot):0.0} m"))}; from {Vector3.Distance(eye, spot):0} m; "
                    + $"the glow's size {string.Join(", ", fire.eruption.GetComponentsInChildren<MeshRenderer>(true).Select(r => $"{r.sharedMaterial.GetVector("_DistanceMult"):F2} from {r.transform.position - spot:F1}"))}");
                yield return null;
                yield return null;
            }
            // The same at night, from the last one in the tower.
            StrayEruptions.NightForTests = true;
            yield return new WaitForSeconds(4.3f);
            look.At = shown[3].eye;
            look.To = shown[3].spot + Vector3.up * 5f;
            yield return null;
            yield return null;
            Screenshot("inside-night-tower");
            yield return null;
            yield return null;
            StrayEruptions.NightForTests = false;
            Info("the glow's size in the game's own eruption", string.Join(", ", StrayEruptions.Prefab().GetComponentsInChildren<MeshRenderer>(true).Select(r => $"{r.sharedMaterial.GetVector("_DistanceMult"):F2}")));

            // Through a floor? One in the ring with the next floor less than 30 m over it, seen from up there and from below; kept in its room, and not.
            StrayEruptions.Fire under = null;
            Vector3 low = Vector3.zero, upstairs = Vector3.zero, upEye = Vector3.zero, underEye = Vector3.zero;
            // From below the floor, up at its underside.
            bool Under(Vector3 spot)
            {
                foreach (float far in new[] { 15f, 11f, 8f })
                {
                    for (int turn = 0; turn < 24; turn++)
                    {
                        underEye = spot + Quaternion.Euler(0f, turn * 15f, 0f) * Vector3.forward * far + Vector3.down * 9f;
                        if (!Physics.CheckSphere(underEye, 0.6f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore)
                            && !Physics.Linecast(underEye, spot + Vector3.down * 3f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore)
                            && Physics.Linecast(underEye, spot + Vector3.up * 3f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore))
                        {
                            return true;
                        }
                    }
                }
                return false;
            }
            foreach (Vector3 spot in known.Where(s => Zone(s) != "outside").OrderBy(_ => dice.Next()))
            {
                // (A floor for the eruption too, not a ledge that its flames go round.)
                if (Physics.Raycast(spot + Vector3.up, Vector3.up, out RaycastHit over, 30f, LayerMask.GetMask("Terrain"), QueryTriggerInteraction.Ignore) && over.distance > 8f
                    && Mathf.Abs(StrayEruptions.CeilingOver(spot) - over.point.y) < 2f
                    && Physics.Raycast(over.point + Vector3.up * 6f, Vector3.down, out RaycastHit floor, 6f, LayerMask.GetMask("Terrain"), QueryTriggerInteraction.Ignore) && floor.normal.y > 0.8f && floor.point.y - over.point.y < 4f
                    && EyeFor(floor.point, new[] { 16f, 12f }, out upEye) && Under(spot))
                {
                    low = spot;
                    upstairs = floor.point;
                    break;
                }
            }
            Check("a floor over an eruption's to look from", low != Vector3.zero, $"{low:F0} under {upstairs:F0}");

            // And one with a wall close by, seen from behind that.
            Vector3 beyond = Vector3.zero, behind = Vector3.zero, behindEye = Vector3.zero;
            foreach (Vector3 spot in known.Where(s => Zone(s) != "outside" && Vector3.Distance(s, low) > 50f).OrderBy(_ => dice.Next()))
            {
                StrayEruptions.Fire probe = new StrayEruptions.Fire();
                StrayEruptions.FindWalls(probe, spot);
                foreach (Plane wall in probe.walls)
                {
                    float off = wall.GetDistanceToPoint(spot);
                    Vector3 eye = spot - wall.normal * (off + 13f) + Vector3.up * 3f, there3 = spot - wall.normal * (off + 3f) + Vector3.up * 3f;
                    if (behind == Vector3.zero && off < 9f && !Physics.CheckSphere(eye, 0.6f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore) && !Physics.CheckSphere(there3, 1f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore)
                        && !Physics.Linecast(eye, there3, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore) && Physics.Linecast(there3, spot + Vector3.up * 3f, LayerMask.GetMask("Terrain"), QueryTriggerInteraction.Ignore))
                    {
                        behind = spot;
                        beyond = there3;
                        behindEye = eye;
                    }
                }
                if (behind != Vector3.zero)
                {
                    break;
                }
            }
            Check("a wall by an eruption to look from behind", behind != Vector3.zero, $"{behind:F0}, seen from {behindEye:F0}");
            foreach (bool kept in new[] { true, false })
            {
                if (low == Vector3.zero)
                {
                    break;
                }
                foreach (GameObject old in EruptionsNow())
                {
                    Destroy(old);
                }
                yield return null;
                yield return null;
                StrayEruptions.NoRooms = !kept;
                if (behind != Vector3.zero)
                {
                    Net.SendAll("stray eruption", behind);
                }
                Net.SendAll("stray eruption", low);
                StrayEruptions.NoRooms = false;
                under = StrayEruptions.Burning[StrayEruptions.Burning.Count - 1];
                look.At = upEye;
                look.To = upstairs + Vector3.up * 4f;
                Time.timeScale = 2.5f;
                yield return new WaitForSeconds(23f);
                Time.timeScale = 1f;
                float Reaches(Vector3 feet) => StrayEruptions.Reaching(feet + Vector3.up * 1.1f, feet + Vector3.up * 1.7f) * 100f;
                float beside = 0f;
                for (int turn = 0; turn < 8; turn++)
                {
                    beside = Mathf.Max(beside, Reaches(low + Quaternion.Euler(0f, turn * 45f, 0f) * Vector3.forward * 4f));
                }
                float above = Reaches(upstairs), below = Reaches(low + Vector3.down * 8f), past = behind == Vector3.zero ? 0f : Reaches(beyond + Vector3.down * 1.5f);
                string told = $"4 m beside it {beside:0.0} a second, on the floor {upstairs.y - low.y:0} m over it {above:0.0}, 8 m under its own floor {below:0.0}, 3 m behind a wall by another {past:0.0}";
                if (kept)
                {
                    Check("in the Citadel an eruption's heat stays in its room (25)", beside > 12f && above == 0f && below == 0f && past == 0f, told);
                }
                else
                {
                    Info("the same without that", told);
                }
                Screenshot($"inside-upstairs-{(kept ? "kept" : "plain")}");
                yield return null;
                yield return null;
                if (behind != Vector3.zero)
                {
                    look.At = behindEye;
                    look.To = behind + Vector3.up * 5f;
                    yield return new WaitForSeconds(0.35f);
                    Screenshot($"inside-behind-{(kept ? "kept" : "plain")}");
                    yield return null;
                    yield return null;
                }
                if (EyeFor(low, new[] { 20f, 14f, 11f }, out Vector3 beneath))
                {
                    look.At = beneath;
                    look.To = low + Vector3.up * 9f;
                    yield return new WaitForSeconds(0.35f);
                    Screenshot($"inside-same-floor-{(kept ? "kept" : "plain")}");
                    yield return null;
                    yield return null;
                }
                look.At = underEye;
                look.To = low;
                yield return new WaitForSeconds(0.35f);
                Screenshot($"inside-under-{(kept ? "kept" : "plain")}");
                yield return null;
                yield return null;
            }
            look.enabled = false;

            // By themselves, with the scout in the tower.
            foreach (GameObject old in EruptionsNow())
            {
                Destroy(old);
            }
            costEye = look;
            yield return HangAt(At(0f, 1060f), Vector3.forward);
            int made = StrayEruptions.Made, seen = 0, most = 0;
            float burnt = 0f;
            List<string> came = new List<string>();
            float from = Time.time, first = float.NaN, without = 0f, longest = 0f;
            StrayEruptions.Held = false;
            Time.timeScale = 2.5f;
            while (Time.time - from < 100f)
            {
                if (StrayEruptions.Made - made > seen && StrayEruptions.Burning.Count > 0)
                {
                    seen = StrayEruptions.Made - made;
                    first = float.IsNaN(first) ? Time.time - from : first;
                    Vector3 at = StrayEruptions.Burning[StrayEruptions.Burning.Count - 1].eruption.transform.position;
                    came.Add($"{(at.y > topRoom + 8f ? "on top" : Zone(at))} ({at.y - local.Center.y:+0;-0} up)");
                }
                burnt += StrayEruptions.Burning.Count * Time.deltaTime;
                most = Mathf.Max(most, StrayEruptions.Burning.Count);
                without = !float.IsNaN(first) && StrayEruptions.Burning.Count == 0 ? without + Time.deltaTime : 0f;
                longest = Mathf.Max(longest, without);
                yield return null;
            }
            Time.timeScale = 1f;
            Check("with a scout in the Citadel's tower eruptions break out by themselves, one burning at any time, most of them inside and none on top (25)", came.Count >= 4 && first < 3f && longest == 0f
                && came.Count(c => c.StartsWith("tower") || c.StartsWith("ring")) * 2 > came.Count && !came.Any(c => c.StartsWith("on top")),
                $"{came.Count} in 100 s, {burnt / 100f:0.0} at a time and {most} at most, the first after {first:0.00} s, none burning for {longest:0.00} s at most: {string.Join(", ", came)}");
        }
        finally
        {
            day = false;
            StrayEruptions.NightForTests = null;
            costEye = null;
            Destroy(lookout);
            LandFlight();
            StrayEruptions.NoRooms = false;
            StrayEruptions.Held = true;
            Time.timeScale = savedScale;
            DayNightManager.instance.timeOfDay = savedTime;
            Protect(true);
        }
    }
}
