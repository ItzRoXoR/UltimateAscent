using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using Peak;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;
using Object = UnityEngine.Object;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// "-Only flythrough": the scout flies through every part of the map, close by the ground and the walls, past its luggage and
/// bushes, lights each campfire, goes up to the summit and through the Nadir; every frame is timed on the way. With
/// "flytimers" the game's and the mod's methods are timed too (that makes it slower); "flymemory" counts the new memory they
/// ask for instead; "flytwice" flies each part a second time (what is slow only the first time it is seen); "perfvanilla"
/// takes the mod off at the airport; "flyweather" lets the weather come as it would; "flylook" takes pictures. For finding
/// causes: "flymoves" (what moves in slow frames), "flyworkers", "flyheap", "flygc", "flyheard" (sounds unpacked on the way);
/// "flyshort" ends after two campfires,
/// "flypeak" begins with the last part, up to the summit.
/// "flyplain" switches "Smoother Game" off before the game has loaded anything (also with "arrivalparts").
/// </summary>
internal sealed partial class Runner
{
    private bool AskedFor(string word) => only != null && only.Any(w => w.Equals(word, StringComparison.OrdinalIgnoreCase));

    /// <summary>As fast as this, along at most so many metres between the sights (as the crow flies), in at most so many seconds.</summary>
    private const float FlySpeed = 15f, FlyMetresAtMost = 700f, FlySecondsAtMost = 75f;

    private Wings wings;
    private int flyDowns;

    /// <summary>Points of a place worth going to: its luggage, bushes and other spawners, well apart, in the order that makes the shortest way.</summary>
    private static List<Vector3> SightsOf(List<Vector3> all, Vector3 start, Vector3 end, int count)
    {
        List<Vector3> picked = new List<Vector3>();
        Vector3 up = (end - start).normalized;
        List<Vector3> open = all.Where(p => Vector3.Distance(p, start) > 12f && Vector3.Distance(p, end) > 12f).Distinct().ToList();
        while (picked.Count < count && open.Count > 0)
        {
            Vector3 next = open.OrderByDescending(p => Mathf.Min(Vector3.Distance(p, start), Vector3.Distance(p, end), picked.Count > 0 ? picked.Min(q => Vector3.Distance(p, q)) : float.MaxValue)).First();
            picked.Add(next);
            open.RemoveAll(p => Vector3.Distance(p, next) < 14f);
        }
        List<Vector3> way = picked.OrderBy(p => Vector3.Dot(p - start, up)).Prepend(start).Append(end).ToList();
        for (Shorter(way); Length(way) > FlyMetresAtMost && way.Count > 5; Shorter(way))
        {
            // (What is farthest out of the way is left out.)
            int farthest = Enumerable.Range(1, way.Count - 2).OrderByDescending(i => Vector3.Distance(way[i - 1], way[i]) + Vector3.Distance(way[i], way[i + 1]) - Vector3.Distance(way[i - 1], way[i + 1])).First();
            way.RemoveAt(farthest);
        }
        return way.GetRange(1, way.Count - 2);
    }

    private static float Length(List<Vector3> way) => Enumerable.Range(1, way.Count - 1).Sum(i => Vector3.Distance(way[i - 1], way[i]));

    /// <summary>Stretches of the way are turned round as long as that makes it shorter; its ends stay.</summary>
    private static void Shorter(List<Vector3> way)
    {
        for (bool better = true; better;)
        {
            better = false;
            for (int i = 1; i < way.Count - 2; i++)
            {
                for (int k = i + 1; k < way.Count - 1; k++)
                {
                    float now = Vector3.Distance(way[i - 1], way[i]) + Vector3.Distance(way[k], way[k + 1]), turned = Vector3.Distance(way[i - 1], way[k]) + Vector3.Distance(way[i], way[k + 1]);
                    if (turned < now - 0.01f)
                    {
                        way.Reverse(i, k - i + 1);
                        better = true;
                    }
                }
            }
        }
    }

    /// <summary>Luggage and other spawners under these objects (not what this mod put there), or else their colliders.</summary>
    private static List<Vector3> SpawnersUnder(params GameObject[] parents)
    {
        List<Vector3> at = parents.Where(p => p != null).SelectMany(p => p.GetComponentsInChildren<ISpawner>().Cast<Component>())
            .Where(c => c != null && c.GetType().Assembly != typeof(Plugin).Assembly && !c.name.StartsWith("UA_")).Select(c => c.transform.position).ToList();
        if (at.Count < 6)
        {
            at.AddRange(parents.Where(p => p != null).SelectMany(p => p.GetComponentsInChildren<Collider>()).Where(c => c != null && c.enabled && !c.isTrigger).Select(c => c.bounds.center + Vector3.up * (c.bounds.extents.y + 1.5f)));
        }
        return at;
    }

    private List<Vector3> planned;
    private int sightsMissed;
    private bool endReached;

    /// <summary>The whole way through a place: from where the scout is past each of the points it can get to.</summary>
    private IEnumerator PlanFlight(List<Vector3> sights, Vector3 end, bool narrow, bool open = false)
    {
        Airways air = narrow ? new Airways(2.4f, 1f) : open ? new Airways(4.5f, 1.8f, 1f) : new Airways(3.6f, 1.5f);
        planned = new List<Vector3>();
        sightsMissed = 0;
        endReached = false;
        Vector3 from = Local.Center + Vector3.up * 1.5f;
        for (int i = 0; i <= sights.Count; i++)
        {
            Vector3 sight = i < sights.Count ? sights[i] : end, to = sight + Vector3.up * (narrow ? 1.6f : 3f);
            yield return air.Find(from, to, narrow ? 60000 : 90000);
            List<Vector3> found = air.Found;
            if (found == null)
            {
                Info(i < sights.Count ? "fly: a sight out of reach" : "fly: no way close by the ground to the end", $"from {from:F0} to {sight:F0}: {air.Why}");
                if (i < sights.Count)
                {
                    sightsMissed++;
                    continue;
                }
                // To the end it has to get: through the open air, then, however far from the ground.
                Airways high = narrow ? new Airways(2.4f, 0.9f, 1f) : new Airways(3.6f, 1.2f, 1f);
                yield return high.Find(from, to, 300000);
                found = high.Found;
                if (found == null)
                {
                    Info("fly: no way to the end at all", high.Why);
                    continue;
                }
            }
            planned.AddRange(found.Skip(planned.Count > 0 ? 1 : 0));
            from = planned[planned.Count - 1];
            endReached |= i == sights.Count;
        }
    }

    private IEnumerator Fly(string name, bool pictures)
    {
        if (planned.Count < 2)
        {
            Fail($"fly: a way through {name}", "none found");
            yield break;
        }
        float length = Enumerable.Range(1, planned.Count - 1).Sum(i => Vector3.Distance(planned[i - 1], planned[i]));
        float speed = Mathf.Max(FlySpeed, length / FlySecondsAtMost);
        if (wings == null)
        {
            wings = Local.gameObject.AddComponent<Wings>();
            wings.Scout = Local;
        }
        int heldBefore = wings.HeldUp.Count;
        wings.Longest = 0f;
        wings.Take(planned, speed);
        // (To the way's beginning, and a look about, before it counts.)
        yield return new WaitForSeconds(0.5f);
        FrameBook.Enter(name);
        float began = Time.time, limit = length / speed + 45f, nextPicture = pictures ? Time.time + 4f : float.MaxValue;
        int picture = 0;
        while (!wings.Done && Time.time - began < limit)
        {
            if (Local.data.dead || Local.data.fullyPassedOut || Local.data.passedOut)
            {
                flyDowns++;
                Info($"fly: the scout went down in {name}", $"after {Time.time - began:0} s at {Local.Center:F0}; dead {Local.data.dead}");
                break;
            }
            if (Time.time >= nextPicture)
            {
                nextPicture += 6f;
                Screenshot($"fly-{name.Replace(' ', '-').Replace(',', '-')}-{++picture}");
            }
            yield return null;
        }
        bool there = wings.Done;
        FrameBook.Leave();
        Check($"fly: through {name}, past what there is to see, to the end", there && endReached && wings.HeldUp.Count == heldBefore,
            $"{(endReached ? "" : "THE END IS NOT ON THE WAY; ")}{length:0} m at {speed:0} m/s in {Time.time - began:0} s, {planned.Count} points, {sightsMissed} sights out of reach; held up {wings.HeldUp.Count - heldBefore}x (longest stop {wings.Longest:0.0} s){(wings.HeldUp.Count > heldBefore ? ": " + string.Join(" | ", wings.HeldUp.Skip(heldBefore).Take(4)) : "")}");
    }

    private void LandFlight()
    {
        if (wings != null)
        {
            Object.Destroy(wings);
            wings = null;
        }
        if (Local != null)
        {
            Local.refs.ragdoll.HaltBodyVelocity(true);
        }
    }

    /// <summary>The airport too: from where the scout stands, past what there is.</summary>
    private IEnumerator FlyAirport()
    {
        GUIManager.instance.boardingPass.Close();
        yield return new WaitForSeconds(1f);
        if (AskedFor("flyjit"))
        {
            Info("fly: the mod's methods translated in advance", FirstTimes.Translate(typeof(Plugin).Assembly));
        }
        Info("fly: how the game's memory is cleaned up", $"a little at a time: {UnityEngine.Scripting.GarbageCollector.isIncremental} (slices of {UnityEngine.Scripting.GarbageCollector.incrementalTimeSliceNanoseconds / 1000000f:0.0} ms), mode {UnityEngine.Scripting.GarbageCollector.GCMode}; started with {string.Join(" ", Environment.GetCommandLineArgs().Where(a => a.StartsWith("-g")))}");
        TimeCleaning("at the airport");
        yield return BeginBook();
        FrameBook.Enter("Airport, standing");
        yield return new WaitForSeconds(8f);
        FrameBook.Leave();
        Vector3 start = Local.Center;
        List<Vector3> things = Object.FindObjectsByType<Collider>(FindObjectsSortMode.None)
            .Where(c => c.enabled && !c.isTrigger && c.transform.root != Local.transform.root && Vector3.Distance(c.bounds.center, start) < 70f && c.bounds.size.magnitude < 12f)
            .Select(c => c.bounds.center).ToList();
        yield return PlanFlight(SightsOf(things, start, start + Vector3.up * 2f, 10), start, true);
        yield return Fly("Airport", AskedFor("flylook"));
        LandFlight();
        yield return new WaitForSeconds(1f);
        EndBook("airport.");
        GUIManager.instance.boardingPass.Open();
        yield return new WaitForSeconds(1f);
    }

    /// <summary>"flygc": what cleaning up the game's memory takes here, three times one right after the other (so only the first finds much).</summary>
    private void TimeCleaning(string where)
    {
        if (!AskedFor("flygc"))
        {
            return;
        }
        List<string> times = new List<string>();
        for (int i = 0; i < 3; i++)
        {
            float before = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong() / 1048576f;
            System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
            CleanUpNow();
            times.Add($"{watch.Elapsed.TotalMilliseconds:0} ms ({before:0} -> {UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong() / 1048576f:0} MB in use)");
        }
        Info($"fly: cleaning up the memory, {where}", $"{string.Join(", ", times)}; {UnityEngine.Profiling.Profiler.GetMonoHeapSizeLong() / 1048576f:0} MB reserved for it");
    }

    /// <summary>"flyheap": what the memory is full of, and what letting go of the patching library's copies of the patched methods brings.</summary>
    private void CountMemory(string where)
    {
        if (!AskedFor("flyheap"))
        {
            return;
        }
        TimeCleaning($"{where}, before");
        int bodies = HeapCensus.PatchedBodies(true);
        TimeCleaning($"{where}, without the {bodies} copies of patched methods");
        if (AskedFor("flycensus"))
        {
            try
            {
                HeapCensus.Take((what, said) => Info($"fly: {what}", said), where);
            }
            catch (Exception ex)
            {
                Info("fly: counting what is in the memory failed", ex.Message);
            }
        }
    }

    /// <summary>"flyturns": all along the way another number of the engine's helpers every 1.2 s, in an order that changes; every frame's is noted.</summary>
    private IEnumerator HelpersInTurns()
    {
        int usual = Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobWorkerMaximumCount;
        int[] counts = { usual, 7, 6, 5, 4 };
        System.Random order = new System.Random(4711);
        while (true)
        {
            foreach (int count in counts.OrderBy(_ => order.Next()).ToArray())
            {
                Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobWorkerCount = Mathf.Min(count, usual);
                yield return new WaitForSecondsRealtime(1.2f);
            }
        }
    }

    /// <summary>How many of the peak's zombies are there and awake, and whether somebody has woken them all at the statue.</summary>
    private static string PeakZombiesNow()
    {
        List<MushroomZombie> there = FindObjectsByType<MushroomZombie>(FindObjectsSortMode.None).Where(z => z != null && PeakZombies.IsPeakZombie(z, out _)).ToList();
        int asleep = there.Count(z => z.currentState == MushroomZombie.State.Sleeping);
        return $"{there.Count} there, {there.Count - asleep} awake, {there.Count(PeakZombies.Roused)} of them woken at the statue";
    }

    private Coroutine helperTurns;

    /// <summary>"flyworkers": the same place with fewer of the engine's helpers at work, in turns.</summary>
    private IEnumerator WithFewerWorkers(string where)
    {
        if (!AskedFor("flyworkers"))
        {
            yield break;
        }
        int usual = Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobWorkerCount, most = Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobWorkerMaximumCount;
        Info("fly: the engine's helpers", $"{usual} at work, at most {most}, {SystemInfo.processorCount} threads in the processor");
        int[] counts = { usual, Mathf.Max(1, usual * 3 / 4), Mathf.Max(1, usual / 2), Mathf.Max(1, usual / 3), Mathf.Max(1, usual / 5) };
        for (int round = 1; round <= 3; round++)
        {
            foreach (int count in counts)
            {
                Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobWorkerCount = count;
                yield return new WaitForSeconds(0.5f);
                FrameBook.Enter($"{where}, {count} helpers, round {round}");
                yield return new WaitForSeconds(6f);
                FrameBook.Leave();
            }
        }
        Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobWorkerCount = usual;
    }

    /// <summary>The memory cleaned up at once, also while the mod keeps the engine from it.</summary>
    private static void CleanUpNow()
    {
        UnityEngine.Scripting.GarbageCollector.Mode mode = UnityEngine.Scripting.GarbageCollector.GCMode;
        UnityEngine.Scripting.GarbageCollector.GCMode = UnityEngine.Scripting.GarbageCollector.Mode.Enabled;
        GC.Collect();
        UnityEngine.Scripting.GarbageCollector.GCMode = mode;
    }

    private int flySavedRate, flySavedSync;

    private IEnumerator BeginBook()
    {
        flySavedRate = Application.targetFrameRate;
        flySavedSync = QualitySettings.vSyncCount;
        noFrameCap = true;
        Application.targetFrameRate = -1;
        QualitySettings.vSyncCount = 0;
        Protect(true);
        if ((AskedFor("flytimers") || AskedFor("flymemory")) && !MethodClock.On)
        {
            yield return MethodClock.Begin(said => Info("fly: methods timed", said), AskedFor("flymemory"));
            // (Half a gigabyte of garbage of our own: not the game's to clean up.)
            CleanUpNow();
        }
        if (AskedFor("flyfirst") && !FirstTimes.On)
        {
            FirstTimes.Patch(new HarmonyLib.Harmony("UltimateAscent.SmokeTest.FirstTimes"));
        }
        if (AskedFor("flyturns"))
        {
            helperTurns = StartCoroutine(HelpersInTurns());
        }
        FrameBook.Begin();
    }

    private void EndBook(string file)
    {
        FrameBook.End();
        if (helperTurns != null)
        {
            StopCoroutine(helperTurns);
            helperTurns = null;
            Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobWorkerCount = Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobWorkerMaximumCount;
        }
        if (FirstTimes.On)
        {
            foreach (string said in FirstTimes.Dearest(45))
            {
                Info($"fly: first times, {(file == "" ? "the climb" : "the airport")}", said);
            }
            FirstTimes.Clear();
        }
        noFrameCap = false;
        Application.targetFrameRate = flySavedRate;
        QualitySettings.vSyncCount = flySavedSync;
        for (int leg = 0; leg < FrameBook.Legs.Count; leg++)
        {
            string name = FrameBook.Legs[leg];
            Info($"fly: {name}", FrameBook.Smooth(leg));
            Info($"fly: {name}: the stages of a frame, ms", FrameBook.Stages(leg, 16));
            if (MethodClock.On)
            {
                Info($"fly: {name}: the dearest methods, {(MethodClock.Bytes ? "KB" : "ms")} a frame", FrameBook.Methods(leg, 25));
            }
            foreach (FrameBook.Long each in FrameBook.LongOnes.Where(l => FrameBook.Frames[l.frame].leg == leg).OrderByDescending(l => FrameBook.Frames[l.frame].ms).Take(8))
            {
                FrameBook.Frame frame = FrameBook.Frames[each.frame];
                Info($"fly: {name}: a long frame", $"{frame.ms:0} ms (usual {each.usual:0.0}){(frame.cleaned ? ", memory cleaned up" : "")}, at {frame.where:F0}, {frame.steps} physics steps; {each.stages}{(each.methods != "" ? $"; methods ({each.timed:0} ms, {each.born} births): {each.methods}" : "")}");
            }
        }
        Info("fly: the memory's cleanups so far", $"{QuietCleanup.Made} by the mod, the last {QuietCleanup.LastMoment}; {QuietCleanup.Others} by themselves since the scout came");
        if (FrameBook.Legs.Count > 1)
        {
            Info("fly: all of it", FrameBook.Smooth(-1));
            Info("fly: all of it: the stages of a frame, ms", FrameBook.Stages(-1, 24));
            if (MethodClock.On)
            {
                Info($"fly: all of it: the dearest methods, {(MethodClock.Bytes ? "KB" : "ms")} a frame", FrameBook.Methods(-1, 60));
                Info($"fly: all of it: the mod's dearest, {(MethodClock.Bytes ? "KB" : "ms")} a frame", FrameBook.OwnMethods(-1, 30));
            }
        }
        FrameBook.Save(Paths.BepInExRootPath, file);
    }

    private IEnumerator FlyThrough()
    {
        MapHandler map = Singleton<MapHandler>.Instance;
        bool pictures = AskedFor("flylook"), twice = AskedFor("flytwice");
        Info("fly: the computer", $"{SystemInfo.processorType}, {SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsDeviceType}), screen {UnityEngine.Screen.width}x{UnityEngine.Screen.height}, quality '{QualitySettings.names[QualitySettings.GetQualityLevel()]}'; "
            + $"memory cleaned up a little at a time: {UnityEngine.Scripting.GarbageCollector.isIncremental}, mode {UnityEngine.Scripting.GarbageCollector.GCMode}; the frame rate cap was {Application.targetFrameRate}, vsync {QualitySettings.vSyncCount}; physics every {Time.fixedDeltaTime * 1000f:0.0} ms, at most {Time.maximumDeltaTime * 1000f:0} ms a frame; solid for a scout: {Airways.SolidLayers()}");
        Info("fly: Smoother Game", $"{(UltimateAscent.Plugin.SmootherGame.Value ? "on" : "off")}; got ready behind the loading screen in {WarmUp.Milliseconds:0} ms: {string.Join("; ", WarmUp.Said)}{(WarmUp.Busy ? "; not done yet" : "")}; the memory cleaned up {QuietCleanup.Made}x by the mod, last {QuietCleanup.LastMoment} ({QuietCleanup.LastMilliseconds:0} ms); looked for the Airport {SmallSavings.LookedForAirport}x, needn't {SmallSavings.KnewAirport}x; {Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobWorkerCount} helper threads of {Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobWorkerMaximumCount}");
        yield return BeginBook();
        HeldWeather.Hold(!AskedFor("flyweather"));
        if (AskedFor("flyheard"))
        {
            FirstHeard.Begin();
        }
        flyDowns = 0;
        bool flies = true;
        if (AskedFor("silentloops"))
        {
            StartCoroutine(EveryLoopHeard("in flight over the whole mountain", () => flies));
        }
        try
        {
            int parts = map.segments.Length, first = 0;
            if (AskedFor("flypeak"))
            {
                first = (int)Segment.TheKiln;
                MapHandler.JumpToSegment(Segment.TheKiln);
                yield return new WaitForSeconds(12f);
            }
            for (int part = first; part < parts; part++)
            {
                for (float until = Time.time + 40f; Time.time < until && Piecemeal.Busy;)
                {
                    yield return new WaitForSeconds(0.25f);
                }
                string name = $"{Map.CurrentPlace}";
                bool inside = Map.CurrentPlace == Place.Kiln || Map.CurrentPlace == Place.Citadel;
                Campfire fire = map.segments[part].segmentCampfire != null ? map.segments[part].segmentCampfire.GetComponentInChildren<Campfire>(true) : null;
                // (The game's own mark for the peak, respawnThePeak, stands 280 m short of it in PEAK 3.2.)
                Vector3 summit = fire == null && PeakHill.Summit() != null ? PeakHill.Summit().position : Vector3.zero;
                Vector3 end = fire != null ? fire.transform.position + Vector3.up * 1.5f : summit + Vector3.up;
                if (Map.CurrentPlace == Place.Caldera)
                {
                    Info("fly: the Caldera's last stretch", $"{CalderaPathEruptions.Ground.Count} spots to erupt on");
                }
                yield return PlanFlight(SightsOf(SpawnersUnder(map.segments[part].segmentParent), Local.Center, end, inside ? 14 : 12), end, inside);
                yield return Fly(name, pictures);
                if (twice && planned.Count >= 2)
                {
                    Vector3 start = planned[0];
                    LandFlight();
                    Local.photonView.RPC("WarpPlayerRPC", Photon.Pun.RpcTarget.All, start, false);
                    yield return new WaitForSeconds(1f);
                    yield return Fly(name + ", again", false);
                }
                LandFlight();
                if (fire == null)
                {
                    // The summit, which the last part goes up to.
                    float left = Vector3.Distance(Local.Center, summit);
                    Check("fly: up to the summit without a jump", left < 12f, $"the summit at {summit:F0}, the scout at {Local.Center:F0}, {left:0} m from it");
                    if (left >= 12f)
                    {
                        yield return WarpOnto(summit + Vector3.up * 1.5f);
                    }
                    // (Round it, with the view down all of the mountain.)
                    yield return PlanFlight(Enumerable.Range(0, 11).Select(i => summit + Quaternion.Euler(0f, i * 36f, 0f) * Vector3.forward * 32f + Vector3.up * (8f + 6f * (i % 2))).ToList(), summit + Vector3.up * 8f, false);
                    string zombies = PeakZombiesNow();
                    yield return Fly("Summit", pictures);
                    Info("fly: the zombies on the peak, whose bodies cost the most up there", $"before the round over the summit: {zombies}; after it: {PeakZombiesNow()}");
                    LandFlight();
                    break;
                }
                yield return WarpOnto(fire.transform.position + Vector3.back * 1.6f + Vector3.up * 1.2f);
                yield return new WaitForSeconds(2f);
                TimeCleaning($"at the end of the {name}");
                yield return null;
                FrameBook.Enter($"{name}'s campfire");
                Step($"light the campfire at the end of the {name}", () => fire.Interact_CastFinished(Local));
                yield return new WaitForSeconds(18f);
                FrameBook.Leave();
                if (map.currentSegment != part + 1)
                {
                    Fail($"fly: the part after the {name}", $"not begun 18 s after its campfire was lit (the climb is at part {map.currentSegment})");
                    break;
                }
                if (AskedFor("flymoves"))
                {
                    yield return MoveWatch.Watch($"at the {name}'s campfire", 20f, (what, said) => Info(what, said));
                }
                yield return WithFewerWorkers($"at the {name}'s campfire");
                CountMemory($"at the {name}'s campfire");
                if (AskedFor("flyshort") && part == 1)
                {
                    yield break;
                }
            }
            // (As Scout's Honor takes its scouts there.)
            FrameBook.Enter("to the Nadir, behind the white screen");
            RetrievableResourceSingleton<LoadingScreenHandler>.Instance.LoadWithoutDisablingQueue(LoadingScreen.LoadingScreenType.WhiteInstant, null, MapHandler.GoToVoidRoutine());
            for (float until = Time.realtimeSinceStartup + 20f; Time.realtimeSinceStartup < until && LoadingScreenHandler.loading;)
            {
                yield return null;
            }
            FrameBook.Leave();
            FrameBook.Enter("to the Nadir");
            yield return new WaitForSeconds(4f);
            FrameBook.Leave();
            Info("fly: got ready on the way to the Nadir", string.Join("; ", WarmUp.Said));
            Check("fly: the scout is in the Nadir", Map.InNadir, $"place {Map.CurrentPlace}");
            TimeCleaning("in the Nadir");
            GameObject nadir = VoidBiome.instance != null ? VoidBiome.instance.segment.segmentParent : null;
            // (The black wall round where the scouts arrive stands until the Scoutmaster's soul is freed.)
            foreach (Peak.VoidInvisWall wall in Object.FindObjectsByType<Peak.VoidInvisWall>(FindObjectsSortMode.None))
            {
                wall.wallActive = false;
            }
            yield return new WaitForSeconds(0.2f);
            Vector3 here = Local.Center;
            List<Vector3> islands = SightsOf(SpawnersUnder(nadir), here, here + Vector3.up * 3f, 12);
            Info("fly: the Nadir's sights", $"the scout at {here:F0}, {string.Join(", ", islands.Select(p => p.ToString("F0")))}");
            yield return PlanFlight(islands, here + Vector3.up * 3f, false, true);
            yield return Fly("Nadir", pictures);
            yield return new WaitForSeconds(0.5f);
            Check("fly: the scout never went down", flyDowns == 0 && !Local.data.dead, $"{flyDowns}x down; dead {Local.data.dead}");
        }
        finally
        {
            EndBook("");
            if (AskedFor("flytimers") || AskedFor("flymemory"))
            {
                MethodClock.End();
            }
            if (AskedFor("flyheard"))
            {
                Info("fly: sounds first unpacked as they were heard", FirstHeard.Told(60));
                FirstHeard.End();
            }
            HeldWeather.Hold(false);
            flies = false;
        }
        LandFlight();
        yield return FramesPass(2);
    }
}
