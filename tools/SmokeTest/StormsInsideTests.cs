using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UltimateAscent.Features.Weather;
using UnityEngine;
using Zorro.Core;
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// No arrow trap shoots: a scout who hangs still in front of one is dead in seconds. (Switching the traps off beforehand is not enough: those far from
/// the scout are asleep then, and the game wakes each as the scout comes near.)
/// </summary>
[HarmonyPatch(typeof(ArrowShooter), "FixedUpdate")]
internal static class NoArrowTraps
{
    [HarmonyPriority(Priority.First)]
    private static bool Prefix() => false;
}

internal sealed partial class Runner
{
    private sealed class PlaceInside
    {
        internal Vector3 at;
        internal string kind;
        internal bool inside;
        internal float[] was, now;
        internal float open;
    }

    /// <summary>
    /// "-Only stormsinside" (25): ascent 25's storms blow inside the Citadel (a map with the Gloom) or the Kiln (one with the Caldera): at thousands of
    /// places how much of each storm reaches them, before and now; at one place of each kind every storm for real: how far the scout is out in it, how
    /// often it pushes, how slippery it is, what it looks and sounds like; the wind's needles; the shelter close to a wall; the corridor's draught.
    /// </summary>
    private IEnumerator StormsInsideCheck()
    {
        if (!Rules.Enabled(Lvl.AllWeather))
        {
            Info("ascent 25's storms inside are skipped", $"testing ascent {target}");
            yield break;
        }
        Character local = Local;
        bool citadel = Singleton<MapHandler>.Instance.BiomeIsPresent(Biome.BiomeType.Swamp);
        if (citadel)
        {
            bool there = false;
            yield return ToTheCitadel(t => there = t);
        }
        else if (Map.CurrentPlace != Place.Kiln)
        {
            MapHandler.JumpToSegment(Segment.TheKiln);
            yield return new WaitForSeconds(8f);
        }
        yield return UntilUp(local);
        Protect(true);
        foreach (LavaRising rising in LavaRising.ALL_LAVA.ToArray())
        {
            rising.enabled = false;
        }
        while (WeatherGrace.Blocking)
        {
            yield return null;
        }
        RealCalm(true);
        Vector3 middle;
        float upper;
        bool known = citadel ? ArrowRain.Tower(out middle, out upper) : KilnAsh.Shaft(out middle, out upper);
        string whole = citadel ? "the Citadel" : "the Kiln";
        Check($"the mod knows where {whole} is (25)", known, $"its middle {middle:F1}, {(citadel ? "the top room's floor" : "the lava's highest")} at {upper:0.0} m; the scouts are in the {Map.CurrentPlace}");
        if (!known)
        {
            yield break;
        }
        float Far(Vector3 at) => Vector3.ProjectOnPlane(at - middle, Vector3.up).magnitude;
        Campfire last = Campfire.ALL_CAMPFIRES.Where(c => c != null).OrderBy(c => Far(c.transform.position)).FirstOrDefault();
        Info("the last campfire", last == null ? "none" : $"{last.transform.position:F0}, {Far(last.transform.position):0} m from the middle, inside {StormsInside.Here(last.transform.position + Vector3.up)}; "
            + $"the scout {local.Center:F0}, {Far(local.Center):0} m, inside {StormsInside.Here(local.Center)}");
        WindChillZone[] storms = FindObjectsByType<WindChillZone>(FindObjectsSortMode.None).Where(z => z.isActiveAndEnabled && WeatherPhases.IsStorm(z)).OrderBy(z => z.name).ToArray();
        string Kind(Vector3 at)
        {
            float far = Far(at);
            if (citadel)
            {
                return at.y > upper + 12f ? "on top of the mountain" : CitadelCorridor.Within(at, out _, out _) ? "in the corridor" : far < 19f ? at.y > upper - 2f ? "in the top room" : "inside the tower"
                    : far < 39f ? "in the ring round the tower" : far < 75f ? "past the outer walls" : "by the last campfire";
            }
            // (Under the lava's height at the start nobody ever stands, and outside the walls neither: there the way of the sky's light is open.)
            Vector3 fire = last != null ? last.transform.position : local.Center;
            int walls = Enumerable.Range(0, 8).Count(t => Physics.Raycast(at + Vector3.up, Quaternion.Euler(0f, t * 45f, 0f) * Vector3.forward, 90f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore));
            return at.y > upper + 5f ? "on top of the mountain" : at.y < fire.y - 6f || walls < 6 ? "out over the lava"
                : Mathf.Abs(at.x - fire.x) < 12f && Mathf.Abs(at.y - fire.y) < 10f && at.z < fire.z + 48f && at.z > fire.z - 25f ? "in the tunnel"
                : new Vector2(at.x - fire.x, at.z - (fire.z + 88f)).magnitude < 46f ? "in the shaft" : "in the rock's hollows";
        }

        // Where a scout can stand, all over it.
        List<PlaceInside> places = new List<PlaceInside>();
        float round = citadel ? 125f : 100f;
        float foot = (last != null ? last.transform.position.y : local.Center.y) - (citadel ? 5f : 30f);
        for (int i = 0; i < 60000; i++)
        {
            if (i % 600 == 599)
            {
                yield return null;
            }
            Vector2 aside = UnityEngine.Random.insideUnitCircle * round;
            // (A third of them where the corridor or the tunnel leads in, which is small.)
            if (i % 3 == 0)
            {
                aside = new Vector2(UnityEngine.Random.Range(-8f, 8f), UnityEngine.Random.Range(-round, 0f));
            }
            Vector3 from = new Vector3(middle.x + aside.x, i % 3 == 0 ? foot + UnityEngine.Random.Range(2f, 40f) : UnityEngine.Random.Range(foot, upper + 45f), middle.z + aside.y);
            if (Physics.CheckSphere(from, 0.5f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore)
                || !Physics.Raycast(from, Vector3.down, out RaycastHit floor, 25f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore) || floor.normal.y < 0.7f
                || Physics.CheckSphere(floor.point + Vector3.up * 1.2f, 0.5f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore))
            {
                continue;
            }
            Vector3 stands = floor.point + Vector3.up * 1.1f;
            places.Add(new PlaceInside { at = stands, kind = Kind(stands), inside = StormsInside.Here(stands) });
        }
        foreach (bool off in new[] { true, false })
        {
            StormsInside.Off = off;
            yield return null;
            for (int i = 0; i < places.Count; i++)
            {
                if (i % 1500 == 1499)
                {
                    yield return null;
                }
                float[] reaches = storms.Select(z => Reaches(z, places[i].at)).ToArray();
                if (off)
                {
                    places[i].was = reaches;
                }
                else
                {
                    places[i].now = reaches;
                    // (In the corridor it blows along it.)
                    Vector3 blows = CitadelCorridor.Within(places[i].at, out Vector3 along, out float deep) && deep > 4f ? along : Vector3.Lerp(Vector3.right, Vector3.forward, 0.2f);
                    places[i].open = SnowstormShelter.Openness(places[i].at + Vector3.up * 0.5f, blows);
                }
            }
        }
        foreach (IGrouping<string, PlaceInside> group in places.GroupBy(p => p.kind).OrderBy(g => g.Key))
        {
            PlaceInside[] all = group.ToArray();
            string Share(Func<PlaceInside, bool> which) => $"{all.Count(which) * 100f / all.Length:0} %";
            Info($"places {group.Key}", $"{all.Length}, from {all.Min(p => p.at.y):0} to {all.Max(p => p.at.y):0} m, counted as inside {Share(p => p.inside)}; "
                + string.Join("; ", storms.Select((z, k) => $"{z.name}: some of it reached {Share(p => p.was[k] > 0f)} before, all of it reaches {Share(p => p.now[k] >= 1f)} now, none {Share(p => p.now[k] <= 0f)}"))
                + $"; with the wind from one side: out in it {Share(p => p.open >= 0.999f)}, sheltered {Share(p => p.open <= 0.2f)}, on average {all.Average(p => p.open):0.00}");
        }
        PlaceInside[] within = places.Where(p => p.inside).ToArray(), without = places.Where(p => !p.inside).ToArray();
        Check($"inside {whole} every place is open to the storms (25)", within.Length > 500 && within.All(p => p.now.All(n => n >= 1f)), $"{within.Length} places, {within.Count(p => p.was.Any(w => w > 0f))} of them reached by any storm before");
        Check($"on top of the mountain nothing changes (25)", without.All(p => p.now.Zip(p.was, (n, w) => Mathf.Abs(n - w)).All(d => d < 0.001f)), $"{without.Length} places");
        PlaceInside[] shut = without.Where(p => p.now.All(n => n <= 0f)).ToArray();
        Info("places near it no storm reaches", $"{shut.Length}: {string.Join("; ", shut.OrderBy(_ => UnityEngine.Random.value).Take(5).Select(p => $"{p.at:F0} {p.kind}"))}");

        costEye = gameObject.AddComponent<FixedEye>();
        costEye.enabled = false;
        float savedTime = DayNightManager.instance.timeOfDay, hour = 12f;
        bool going = true;
        IEnumerator Clock()
        {
            while (going)
            {
                DayNightManager.instance.timeOfDay = hour;
                yield return null;
            }
        }
        StartCoroutine(Clock());
        Action calm = CalmForMeasuring();
        Harmony watching = new Harmony("UltimateAscent.SmokeTest.stormsinside");
        watching.CreateClassProcessor(typeof(ForceCalls)).Patch();
        watching.CreateClassProcessor(typeof(NoArrowTraps)).Patch();
        watching.CreateClassProcessor(typeof(DebrisWatchMove)).Patch();
        WindDebris.OnlySent = true;
        WindChillZone Zone(string which) => storms.First(z => z.name == (which == "rain" ? "RainStorm" : which == "wind" ? "WindStorm" : "SnowStorm"));
        Vector3 across = Vector3.Lerp(Vector3.right, Vector3.forward, 0.2f).normalized;
        try
        {
            string[] kinds = citadel ? new[] { "in the corridor", "inside the tower", "in the ring round the tower", "in the top room" } : new[] { "in the tunnel", "in the shaft, low", "in the shaft, halfway", "in the shaft, high" };
            foreach (string kind in kinds)
            {
                float low = kind.EndsWith("low") ? 0f : kind.EndsWith("halfway") ? 0.4f : kind.EndsWith("high") ? 0.75f : 0f, high = kind.EndsWith("low") ? 0.18f : kind.EndsWith("halfway") ? 0.6f : 1f;
                float base0 = citadel || last == null ? places.Min(p => p.at.y) : last.transform.position.y - 6f;
                PlaceInside[] such = within.Where(p => kind.StartsWith(p.kind) && p.at.y >= base0 + (upper - base0) * low && (citadel || p.at.y <= base0 + (upper - base0) * high)).ToArray();
                // Well out in it: the farthest from any wall near by, but in the corridor its very middle.
                PlaceInside spot = kind == "in the corridor" ? such.OrderByDescending(p => CitadelCorridor.Within(p.at, out _, out float deep) ? deep : 0f).FirstOrDefault()
                    : such.Where(p => p.open >= 0.999f).OrderByDescending(p => kind != "in the tunnel" && !Physics.Raycast(p.at + Vector3.up, -across, 14f, HelperFunctions.terrainMapMask))
                        // (With a wall 4 to 5 m off on the storm's side the wind still reaches a scout, but no needle has the room to come from there.)
                        .ThenByDescending(p => Mathf.Min(12f, Enumerable.Range(0, 8).Min(t => Physics.Raycast(p.at + Vector3.up, Quaternion.Euler(0f, t * 45f, 0f) * Vector3.forward, out RaycastHit wall, 12f,
                        HelperFunctions.terrainMapMask) ? wall.distance : 12f)) + UnityEngine.Random.value * 0.1f).FirstOrDefault();
                if (spot == null)
                {
                    Fail($"a place {kind}");
                    continue;
                }
                Vector3 toward = kind == "in the corridor" || kind == "in the tunnel" ? Vector3.forward + Vector3.up * 0.08f : Vector3.ProjectOnPlane(middle - spot.at, Vector3.up).normalized + Vector3.up * 0.15f;
                yield return HangAt(spot.at + Vector3.up * 0.6f, toward);
                // (A needle takes 5 m of room on the storm's side: on a ledge right by the wall there hardly any has it.)
                float room = kind == "in the corridor" || !Physics.Raycast(spot.at + Vector3.up, -across, out RaycastHit back, 40f, HelperFunctions.terrainMapMask) ? 40f : back.distance;
                Info($"a scout {kind}", $"at {local.Center:F0}, {Far(local.Center):0} m from the middle, {(room < 40f ? $"a wall {room:0.0} m off" : "no wall within 40 m")} on the storm's side");
                foreach ((string name, string which, float at) in new[] { ("rain", "rain", 12f), ("wind", "wind", 12f), ("sandstorm", "snow", 12f), ("snowstorm", "snow", 23f) })
                {
                    hour = at;
                    WindChillZone zone = Zone(which);
                    Blow(which, true, which == "wind" ? 14f + UnityEngine.Random.value * 0.1f : 300f);
                    // (The wind swells for some seconds; the haze and the sound come in over 3 to 5.)
                    yield return new WaitForSeconds(6.5f);
                    Protect(false);
                    ClearStatuses(Afflictions);
                    Meter hot = new Meter(Status.Hot), cold = new Meter(Status.Cold);
                    ForceCalls.Clear();
                    float factor = 0f, slippy = 0f, began = Time.time, grip = 0f;
                    int looks = 0;
                    while (Time.time - began < 1.5f)
                    {
                        factor += zone.windPlayerFactor;
                        slippy = Mathf.Max(slippy, local.data.slippy);
                        grip = Mathf.Max(grip, local.refs.climbing.climbingStamMinimumMultiplier);
                        looks++;
                        yield return null;
                    }
                    hot.Stop();
                    cold.Stop();
                    Protect(true);
                    factor /= Mathf.Max(looks, 1);
                    long pushes = ForceCalls.All - ForceCalls.Empty;
                    StormAudio sound = local.refs.animations.stormAudio;
                    Vector3 way = zone.currentWindDirection;
                    CitadelCorridor.Within(local.Center, out Vector3 along, out float inIt);
                    bool draught = inIt > 4f;
                    float heard = which == "rain" ? sound.loopRainHeavy.volume : which == "wind" ? sound.loopWind.volume : sound.loopStorm.volume;
                    Check($"the {name} blows {kind} (25)", zone.windActive && factor >= 0.95f && heard > 0.15f && slippy >= 0.99f && (which == "rain" || pushes > 30) && Vector3.Dot(way, draught ? along : across) > 0.99f,
                        $"{factor:0.00} of it reaches the scout, {pushes} pushes in 1.5 s, slippery {slippy:0.00}, a grip on a wall costs {grip:0.0} times; it blows {way:F2}{(draught ? ", along the corridor" : "")}; "
                        + $"heat {hot.Total * 100f / hot.Seconds:0.00} and cold {cold.Total * 100f / cold.Seconds:0.00} a second; "
                        + $"the fog sees {StormsInside.HazeLight:0.00} of the sky's light ({Shader.GetGlobalFloat("_AmbienceMin"):0.00} elsewhere), weather {Shader.GetGlobalFloat("_WeatherBlend"):0.00}; "
                        + $"heard: storm {sound.loopStorm.volume:0.000}, wind {sound.loopWind.volume:0.000}, rain {sound.loopRainHeavy.volume:0.000} and {sound.loopRainSoft.volume:0.000}, shut in {sound.aM.obstruction:0.00}");
                    float Streaks() => StormsInside.PictureOf(zone)?.part.FirstOrDefault(p => p != null)?.transform.localScale.x ?? 0f;
                    float size = Streaks();
                    string picture = $"inside-{kind.Replace(",", "").Replace(' ', '-')}-{name}";
                    Screenshot(picture + "-now");
                    yield return null;
                    yield return null;
                    StormsInside.Off = true;
                    yield return new WaitForSeconds(1.5f);
                    Info($"the {name} {kind}, as it was", $"{zone.windPlayerFactor:0.00} of it reaches the scout");
                    if (which == "wind")
                    {
                        Check($"the wind's streaks fit the rooms {kind}, and are as big as ever elsewhere (25)", Mathf.Abs(size * 4f - Streaks()) < 0.01f && Streaks() > 1f, $"{size:0.00} inside, {Streaks():0.00} outside");
                    }
                    Screenshot(picture + "-was");
                    yield return null;
                    yield return null;
                    StormsInside.Off = false;
                    Blow(which, false, 100000f);
                    yield return new WaitForSeconds(4.5f);
                }

                // A gust's needles.
                hour = 12f;
                DebrisWatch.crossings.Clear();
                DebrisWatch.crossed.Clear();
                DebrisWatch.starts.Clear();
                int sent = WindDebris.Sent[0], passed = WindDebris.PassedBy[0], hits = WindDebris.Hits[0], dropped = WindDebris.Dropped, near = WindDebris.CameNear, behind = WindDebris.BehindWalls;
                Coroutine care = StartCoroutine(NoNeedlesLeft());
                WindDebris.OnlySent = false;
                DebrisWatch.On = true;
                // (A gust is told from the last one by its length.)
                Blow("wind", true, 11.3f + UnityEngine.Random.value * 0.1f);
                yield return new WaitForSeconds(4f);
                Screenshot($"inside-{kind.Replace(",", "").Replace(' ', '-')}-needles");
                yield return new WaitForSeconds(9.5f);
                DebrisWatch.On = false;
                WindDebris.OnlySent = true;
                StopCoroutine(care);
                Blow("wind", false, 100000f);
                sent = WindDebris.Sent[0] - sent;
                passed = WindDebris.PassedBy[0] - passed;
                hits = WindDebris.Hits[0] - hits;
                dropped = WindDebris.Dropped - dropped;
                behind = WindDebris.BehindWalls - behind;
                Check($"the wind brings its needles {kind} (25)", (sent > 100 || kind == "in the tunnel" || room < 8f) && sent + behind + dropped >= 195 && dropped <= 20 && DebrisWatch.crossings.Count == 0,
                    $"{WindDebris.Planned[0]} due: {sent} came, {sent - passed} of them at the scout and {hits} hit, {WindDebris.CameNear - near} came within 2.5 m; {behind} would have passed behind a wall, {dropped} found no way; "
                    + $"through something solid {DebrisWatch.crossings.Count}{(DebrisWatch.crossings.Count > 0 ? ": " + string.Join("; ", DebrisWatch.crossings.Take(4).Select(c => $"{c.what}, {c.fromScout:0} m from the scout")) : "")}");
                yield return new WaitForSeconds(2f);
            }

            // Close to a wall on the storm's side.
            PlaceInside lee = within.Where(p => p.open <= 0.01f && (p.kind == "inside the tower" || p.kind == "in the ring round the tower" || p.kind == "in the shaft")).OrderBy(_ => UnityEngine.Random.value).FirstOrDefault();
            if (lee != null)
            {
                yield return HangAt(lee.at + Vector3.up * 0.2f, across);
                foreach (string which in new[] { "wind", "snow" })
                {
                    Blow(which, true, which == "wind" ? 14f : 300f);
                    yield return new WaitForSeconds(5f);
                    float factor = Zone(which).windPlayerFactor;
                    Physics.Raycast(local.Head, -across, out RaycastHit wall, 60f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore);
                    Check($"close to a wall inside a scout is sheltered from the {which} (25)", factor < 0.25f, $"{lee.kind}, a wall {wall.distance:0.0} m away on the storm's side: {factor:0.00} of it reaches the scout");
                    Blow(which, false, 100000f);
                    yield return new WaitForSeconds(3f);
                }
            }
            for (float until = Time.time + 20f; Time.time < until && Shader.GetGlobalFloat("_WeatherBlend") > 0.002f;)
            {
                yield return null;
            }
            yield return null;
            Check("no storm, no picture of one: the game's fog is as it was (25)", StormsInside.HazeLight <= Shader.GetGlobalFloat("_AmbienceMin") + 0.001f, $"the fog sees {StormsInside.HazeLight:0.000} of the sky's light, weather {Shader.GetGlobalFloat("_WeatherBlend"):0.000}");
        }
        finally
        {
            going = false;
            StormsInside.Off = false;
            WindDebris.OnlySent = false;
            DebrisWatch.On = false;
            watching.UnpatchSelf();
            DayNightManager.instance.timeOfDay = savedTime;
            calm();
            LandFlight();
            Destroy(costEye);
            RealCalm(false);
            Protect(true);
        }
    }
}
