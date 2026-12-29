using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UltimateAscent.Compat;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;

namespace UltimateAscent.SmokeTest;

/// <summary>How long the game stands still as the host lights a campfire and the next part of the map begins.</summary>
internal sealed partial class Runner
{
    /// <summary>A search never stops for the frame: all of it in one go, as before.</summary>
    private static bool NeverStops(ref bool __result)
    {
        __result = false;
        return false;
    }

    private readonly HashSet<Component> laidEarlier = new HashSet<Component>();

    /// <summary>
    /// This part's crabs, stones and sticks lying about far from the scout. (As the climb moves on the game leaves what is
    /// within 60 m of one, for good: what was there at the campfire before does not count again.)
    /// </summary>
    private List<Component> LaidFarOff()
    {
        Vector3 here = Local.Center;
        List<Component> now = BeachCrabs().Cast<Component>().Concat(GroundItems.Placed.Values.SelectMany(laid => laid).Where(item => item != null && item.itemState == ItemState.Ground))
            .Where(thing => !laidEarlier.Contains(thing)).ToList();
        laidEarlier.UnionWith(now);
        return now.Where(thing => Vector3.Distance(thing.transform.position, here) > 75f).ToList();
    }

    private IEnumerator LeftWithItsPart(string name, List<Component> laid)
    {
        if (laid.Count == 0)
        {
            yield break;
        }
        // (Where one of the Builder's blocks begins another of the game's own segments, True Final Ascent sets the old loot
        // aside first and clears it once the new part is up.)
        float from = Time.time;
        while (laid.Any(thing => thing != null) && Time.time - from < 20f)
        {
            yield return new WaitForSeconds(0.25f);
        }
        Check($"{name}: the crabs, stones and sticks of the part before are cleared away with its loot", laid.All(thing => thing == null),
            $"{laid.Count} of them lay far from the scout, {laid.Count(thing => thing != null)} left after {Time.time - from:0.0} s: {string.Join(", ", laid.Where(thing => thing != null).Take(5).Select(thing => thing.name))}");
    }

    /// <summary>
    /// "-Only campfirehitch": the Shore's campfire is lit, then the Tropics', each as a scout does it; every frame of the
    /// 20 s after it is timed, and when the part's snakes and goats came. "-Only campfirehitchbefore": the same with the
    /// searches for their places done all at once. "-Only campfirehitchwho": every campfire of the map, and which of the
    /// mod's methods took longest within one frame (the timers themselves make the game slower).
    /// </summary>
    private IEnumerator CampfireHitch(bool before, bool who = false)
    {
        Character local = Local;
        Harmony atOnce = new Harmony("ultimateascent.smoketest.campfirehitch");
        if (before)
        {
            atOnce.Patch(AccessTools.PropertyGetter(typeof(Piecemeal), nameof(Piecemeal.FrameUsedUp)), prefix: new HarmonyMethod(typeof(Runner), nameof(NeverStops)));
        }
        Protect(true);
        if (who)
        {
            PerfMeter.Whole.Clear();
            PerfMeter.Whole.AddRange(new[] { typeof(UltimateAscent.Features.Weather.WeatherPhases), typeof(UltimateAscent.Features.Weather.WeatherRotation), typeof(UltimateAscent.Features.Weather.WeatherGrace), typeof(A25_AllWeather), typeof(Net), typeof(Photon.Realtime.Room) });
            PerfMeter.Install(typeof(Plugin).Assembly, out int timed, out int not, typeof(MapHandler), typeof(Campfire));
            Info("timers", $"on {timed} methods ({not} can't be timed)");
        }
        try
        {
            for (int part = 0; part < (who ? Singleton<MapHandler>.Instance.segments.Length - 1 : 2); part++)
            {
                MapHandler map = Singleton<MapHandler>.Instance;
                Campfire fire = map.segments[part].segmentCampfire != null ? map.segments[part].segmentCampfire.GetComponentInChildren<Campfire>(true) : null;
                if (fire == null || map.currentSegment != part)
                {
                    Info("the campfire is not lit", $"part {part}: campfire {fire != null}, the climb at {map.currentSegment}");
                    break;
                }
                yield return WarpOnto(fire.transform.position + Vector3.back * 1.6f + Vector3.up * 1.2f);
                yield return new WaitForSeconds(4f);
                LayoutTimes.Seen.Clear();
                LayoutTimes.Asked.Clear();
                PerfMeter.Clear();
                Dictionary<int, float> seconds = new Dictionary<int, float>();
                List<(float at, float ms, bool cleaned)> frames = new List<(float, float, bool)>();
                int collections = System.GC.CollectionCount(0), begunWith = collections;
                PerfMeter.Memory memory = new PerfMeter.Memory();
                float lit = Time.realtimeSinceStartup, begun = -1f, first = -1f, last = -1f;
                int came = 0;
                List<Component> laid = LaidFarOff();
                Step($"light campfire {part + 1}", () => fire.Interact_CastFinished(local));
                while (Time.realtimeSinceStartup - lit < 25f)
                {
                    yield return null;
                    float now = Time.realtimeSinceStartup - lit;
                    seconds[Time.frameCount] = now;
                    frames.Add((now, Time.unscaledDeltaTime * 1000f, System.GC.CollectionCount(0) != collections));
                    collections = System.GC.CollectionCount(0);
                    memory.Frame();
                    begun = begun < 0f && map.currentSegment == part + 1 && map.segments[part + 1].segmentParent.activeInHierarchy ? now : begun;
                    int count = part == 0 ? Snakes.All.Count : Goats.All.Count;
                    if (count > came)
                    {
                        came = count;
                        first = first < 0f ? now : first;
                        last = now;
                    }
                }
                string longest = string.Join(", ", frames.OrderByDescending(f => f.ms).Take(8).Select(f => $"{f.ms:0} ms at {f.at:0.0} s{(f.cleaned ? " (memory cleaned up)" : "")}"));
                Info($"campfire {part + 1}: the game's memory", $"cleaned up {collections - begunWith} times in the 25 s, each at {string.Join(", ", frames.Where(f => f.cleaned).Select(f => $"{f.at:0.0} s ({f.ms:0} ms)"))}; a little at a time: {UnityEngine.Scripting.GarbageCollector.isIncremental}; {memory.Said}, of that by the mod's laying out: {LayoutTimes.Memory()}; "
                    + $"{UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong() / 1048576} of {UnityEngine.Profiling.Profiler.GetMonoHeapSizeLong() / 1048576} MB used");
                Info($"campfire {part + 1} lit ({Map.CurrentPlace}), {(before ? "the searches all at once, as before" : "the searches a little every frame")}",
                    $"the longest frames: {longest}; over 50 ms: {frames.Count(f => f.ms > 50f)}, together {frames.Where(f => f.ms > 50f).Sum(f => f.ms):0} ms; the next part there after {begun:0.0} s; "
                    + $"{came} animals came, the first after {first:0.0} s, the last after {last:0.0} s; the layouts: {LayoutTimes.Report()}");
                if (begun >= 0f)
                {
                    // (A Builder climb's last campfire leads nowhere: nothing is cleared away.)
                    yield return LeftWithItsPart($"campfire {part + 1}", laid);
                }
                if (who)
                {
                    Rigidbody[] bodies = Object.FindObjectsByType<Rigidbody>(FindObjectsSortMode.None);
                    Info($"campfire {part + 1}: a frame's length second by second ({Map.CurrentPlace}{(PerfVanilla ? ", the mod switched off" : "")})",
                        $"{string.Join("/", frames.GroupBy(f => (int)f.at).OrderBy(g => g.Key).Select(g => $"{g.Average(f => f.ms):0}"))} ms; things still moving after them: {bodies.Count(b => !b.isKinematic && !b.IsSleeping())} of {bodies.Length}: "
                        + string.Join(", ", bodies.Where(b => !b.isKinematic && !b.IsSleeping()).GroupBy(b => b.name.Replace("(Clone)", "")).OrderByDescending(g => g.Count()).Take(8).Select(g => $"{g.Key} x{g.Count()}")));
                    Info($"campfire {part + 1}: what took over 5 ms again and again", PerfMeter.Often());
                    Info($"campfire {part + 1}: what took longest within one frame", PerfMeter.Worst(45, frame => seconds.TryGetValue(frame, out float at) ? $"at {at:0.0} s" : "as it was lit"));
                    // Ten seconds more, with all of the part there: the mean frame, and the mod's dearest methods in it.
                    float shown = Time.realtimeSinceStartup;
                    int counted = 0;
                    PerfMeter.Clear();
                    while (Time.realtimeSinceStartup - shown < 10f)
                    {
                        yield return null;
                        counted++;
                    }
                    Info($"campfire {part + 1}: a frame there ({Map.CurrentPlace})", $"{(Time.realtimeSinceStartup - shown) * 1000f / counted:0.0} ms, with the timers on; {PerfMeter.Report(counted, 16)}");
                    // And ten for the new memory: how much the whole game asks for, and which of the mod's methods most of it.
                    shown = Time.realtimeSinceStartup;
                    PerfMeter.Clear();
                    PerfMeter.CountMemory = true;
                    memory = new PerfMeter.Memory();
                    while (Time.realtimeSinceStartup - shown < 10f)
                    {
                        yield return null;
                        memory.Frame();
                    }
                    PerfMeter.CountMemory = false;
                    Info($"campfire {part + 1}: new memory there ({Map.CurrentPlace})", $"{memory.Said}; by the mod, a second: {PerfMeter.Askers(Time.realtimeSinceStartup - shown, 20)}");
                }
                else if (!before && Map.CurrentPlace != (part == 0 ? Place.Tropics : Place.Alpine))
                {
                    Info("no animals live here", $"{Map.CurrentPlace}");
                }
                else if (!before)
                {
                    NeverHeldUp(part == 0 ? "the snakes" : "the goats");
                    int most = part == 0 ? Snakes.GroundCount + Snakes.TreeCount : Goats.MaxGoats;
                    most += NewMobs.More(most, Tfa.CurrentStage?.Terrain != null ? Tfa.CurrentStage.Terrain.transform : null);
                    Check($"campfire {part + 1}: the part's animals are out within 10 s of its beginning (17)", came == most && last - begun < 10f,
                        $"{came} came, the last {last - begun:0.0} s after it began");
                }
            }
        }
        finally
        {
            atOnce.UnpatchSelf();
            if (who)
            {
                PerfMeter.Uninstall();
            }
        }
    }
}
