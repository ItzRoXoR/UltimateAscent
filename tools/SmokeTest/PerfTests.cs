using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Photon.Pun;
using Unity.Profiling;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;
using Object = UnityEngine.Object;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// The frame rate on the beach, in the Tropics and in the third segment (the Alpine or the Mesa), and where the mod's time
/// goes ("perf", only when asked). Each place:
/// the plain frame rate with the scout standing still (the frame rate cap and vsync off for it, in memory only), what is
/// in the scene, then every method of the mod timed (its patches, its MonoBehaviours, its coroutines, its per-frame
/// rules) and the frame rate with the mod's per-frame rules held off and with the mod's own objects hidden.
/// "perfvanilla" switches the mod off at the airport (its patches and per-frame rules), so the same climb is measured
/// as the game alone plays it.
/// </summary>
internal sealed partial class Runner
{
    private const float PerfSeconds = 15f;

    private bool PerfVanilla => only != null && only.Any(w => w.Equals("perfvanilla", StringComparison.OrdinalIgnoreCase));

    /// <summary>At the airport, before departure: the mod's patches and per-frame rules gone, for the game's own frame rate.</summary>
    private void ModOff()
    {
        Harmony.UnpatchID(Plugin.Guid);
        GameObject runtime = GameObject.Find("UltimateAscentRuntime");
        if (runtime != null)
        {
            Object.Destroy(runtime);
        }
        int left = Harmony.GetAllPatchedMethods().Count(m => Harmony.GetPatchInfo(m)?.Owners.Contains(Plugin.Guid) == true);
        Info("the mod switched off for the game's own frame rate (perfvanilla)", $"its per-frame rules {(runtime != null ? "removed" : "not found")}, methods still patched by it: {left}");
    }

    private IEnumerator PerfCheck()
    {
        int savedRate = Application.targetFrameRate;
        int savedSync = QualitySettings.vSyncCount;
        Application.targetFrameRate = -1;
        QualitySettings.vSyncCount = 0;
        Info("perf: the frame rate cap and vsync off for the measurements", $"they were {savedRate} and {savedSync}; screen {UnityEngine.Screen.width}x{UnityEngine.Screen.height}, quality '{QualitySettings.names[QualitySettings.GetQualityLevel()]}', {SystemInfo.graphicsDeviceName}, {SystemInfo.processorType}");
        try
        {
            yield return PerfPlace("the Shore");
            // Then the second part, and the third (the Alpine or the Mesa), where the goats are.
            for (int part = 1; part <= 2; part++)
            {
                yield return OnToPart(part);
                if (reachedPart)
                {
                    yield return PerfPlace($"the {Map.CurrentPlace}");
                }
            }
            Info("perf: how long the mod's laying out held the game up, part by part", LayoutTimes.Report());
        }
        finally
        {
            Application.targetFrameRate = savedRate;
            QualitySettings.vSyncCount = savedSync;
        }
    }

    private bool reachedPart;

    /// <summary>
    /// On to the climb's next part, until its creatures are out. In a climb of True Final Ascent's Builder as a scout gets
    /// there, by lighting the campfire before it: TFA keeps the blocks farther on switched off until then (the game's jump
    /// for developers ends under the map there); on a regular map by that jump.
    /// </summary>
    private IEnumerator OnToPart(int part)
    {
        reachedPart = true;
        if (UltimateAscent.Compat.Tfa.BuilderActive)
        {
            List<UltimateAscent.Compat.Tfa.Stage> stages = UltimateAscent.Compat.Tfa.Stages().ToList();
            Campfire fire = part < stages.Count && stages[part].Before != null ? stages[part].Before.GetComponentInChildren<Campfire>(true) : null;
            if (fire == null)
            {
                Info("perf: no such block in this climb", $"the {part + 1}. of {stages.Count}");
                reachedPart = false;
                yield break;
            }
            // (It is the climb's current block at once, its ground is shown some seconds later.)
            bool There() => UltimateAscent.Compat.Tfa.CurrentStage != null && UltimateAscent.Compat.Tfa.CurrentStage.Terrain == stages[part].Terrain
                && stages[part].Terrain != null && stages[part].Terrain.activeInHierarchy;
            Protect(true);
            yield return WarpOnto(fire.transform.position + Vector3.back * 1.6f + Vector3.up * 1.2f);
            yield return new WaitForSeconds(3f);
            Step($"light the campfire before block {part + 1}", () => fire.Interact_CastFinished(Local));
            for (float until = Time.time + 25f; Time.time < until && !There();)
            {
                yield return new WaitForSeconds(0.5f);
            }
            reachedPart = There();
            Check($"block {part + 1} is there once the campfire before it is lit", reachedPart, $"{stages[part].Kind}; the scout at {Local.Center:F0}");
        }
        else if (Singleton<MapHandler>.Instance.currentSegment != part)
        {
            MapHandler.JumpToSegment((Segment)part);
        }
        yield return new WaitForSeconds(12f);
        for (float until = Time.time + 60f; Time.time < until && Piecemeal.Busy;)
        {
            yield return new WaitForSeconds(0.5f);
        }
    }

    /// <summary>
    /// "-Only perfmobs" (with -Chain): what the creatures a larger block has more of cost, in each of the climb's first three
    /// parts: a frame's length with all of them there, with half (as many as in a block of the normal size) and with none.
    /// </summary>
    private IEnumerator PerfMobs()
    {
        int savedRate = Application.targetFrameRate;
        int savedSync = QualitySettings.vSyncCount;
        Application.targetFrameRate = -1;
        QualitySettings.vSyncCount = 0;
        try
        {
            for (int part = 0; part <= 2; part++)
            {
                if (part > 0)
                {
                    yield return OnToPart(part);
                }
                switch (reachedPart || part == 0 ? Map.CurrentPlace : Place.Unknown)
                {
                    case Place.Shore:
                        yield return PerfMobsHere("crabs", () => BeachCrabs().Select(crab => crab.gameObject));
                        break;
                    case Place.Tropics:
                        yield return PerfMobsHere("snakes", () => Snakes.All.Where(s => s != null).Select(s => s.gameObject));
                        break;
                    case Place.Alpine:
                        yield return PerfMobsHere("goats", () => Goats.All.Where(g => g != null).Select(g => g.gameObject));
                        break;
                }
            }
        }
        finally
        {
            Application.targetFrameRate = savedRate;
            QualitySettings.vSyncCount = savedSync;
        }
    }

    /// <summary>In turns, six times over (so that whatever else the computer does meets all three alike): all, half and none of them, 3 s each.</summary>
    private IEnumerator PerfMobsHere(string kind, Func<IEnumerable<GameObject>> here)
    {
        Local.data.lookValues = new Vector2(0f, 0f);
        yield return new WaitForSecondsRealtime(5f);
        System.Random random = new System.Random(4711);
        List<GameObject> mobs = here().OrderBy(_ => random.Next()).ToList();
        int[] there = { mobs.Count, mobs.Count / 2, 0 };
        List<float>[] mean = { new List<float>(), new List<float>(), new List<float>() };
        for (int round = 0; round < 6; round++)
        {
            for (int turn = 0; turn < 3; turn++)
            {
                int state = (round + turn) % 3;
                for (int i = 0; i < mobs.Count; i++)
                {
                    if (mobs[i] != null && mobs[i].activeSelf != i < there[state])
                    {
                        mobs[i].SetActive(i < there[state]);
                    }
                }
                yield return new WaitForSecondsRealtime(1.5f);
                List<float> frames = new List<float>();
                for (float until = Time.realtimeSinceStartup + 3f; Time.realtimeSinceStartup < until;)
                {
                    yield return null;
                    frames.Add(Time.unscaledDeltaTime * 1000f);
                }
                // (Without the slowest twentieth: a cleaned-up memory or another program's moment is not theirs.)
                mean[state].Add(frames.OrderBy(f => f).Take(Mathf.Max(1, frames.Count * 19 / 20)).Average());
            }
        }
        foreach (GameObject mob in mobs)
        {
            if (mob != null)
            {
                mob.SetActive(true);
            }
        }
        string Cost(int more, int less)
        {
            List<float> costs = Enumerable.Range(0, 6).Select(i => mean[more][i] - mean[less][i]).ToList();
            float average = costs.Average();
            return $"{average:0.00} ms (give or take {Mathf.Sqrt(costs.Sum(c => (c - average) * (c - average)) / 30f):0.00}; {string.Join("/", costs.Select(c => c.ToString("0.0")))})";
        }
        Info($"perf: what the {kind} of a larger block cost ({Map.CurrentPlace})", $"{there[0]}: {mean[0].Average():0.00} ms a frame ({1000f / mean[0].Average():0.0} FPS); {there[1]}: {mean[1].Average():0.00} ms ({1000f / mean[1].Average():0.0} FPS); "
            + $"none: {mean[2].Average():0.00} ms ({1000f / mean[2].Average():0.0} FPS); the second half costs {Cost(0, 1)}, all of them {Cost(0, 2)}");
        Check($"{Map.CurrentPlace}: the {kind} a larger block has more of cost at most a twentieth of the frame rate", mean[0].Average() <= mean[1].Average() * 1.053f, $"{mean[1].Average():0.00} ms a frame with {there[1]}, {mean[0].Average():0.00} with {there[0]}");
    }

    private IEnumerator PerfPlace(string place)
    {
        Character local = Local;
        local.data.lookValues = new Vector2(0f, 0f);
        yield return new WaitForSecondsRealtime(5f);
        Info($"perf in {place}: the scene", Census());
        List<BerryVine> vines = Object.FindObjectsByType<BerryVine>(FindObjectsInactive.Include, FindObjectsSortMode.None).Where(v => UltimateAscent.Features.GloomFood.IsBananaVine(v)).ToList();
        Info($"perf in {place}: the map's banana vines", string.Join("; ", vines.GroupBy(v => Map.TryGetBiome(v, out Biome.BiomeType b) ? b.ToString() : "none")
            .Select(g => $"{g.Key}: {g.Count()} vines, chances {string.Join("/", g.Select(v => v.baseSpawnChance.ToString("0.##")).Distinct())}, bananas hanging {g.Sum(v => v.GetComponentsInChildren<Item>(true).Length)}")));
        yield return Measure($"{place}, {(PerfVanilla ? "the game alone" : "with the mod")}");
        if (PerfVanilla)
        {
            yield break;
        }

        PerfMeter.Install(typeof(Plugin).Assembly, out int timed, out int failedToTime);
        Info($"perf in {place}: methods of the mod timed", $"{timed} ({failedToTime} could not be)");
        yield return new WaitForSecondsRealtime(1f);
        PerfMeter.Clear();
        int frames0 = Time.frameCount;
        int unposed0 = Snake.PosesSkipped;
        yield return new WaitForSecondsRealtime(PerfSeconds);
        int frames = Mathf.Max(1, Time.frameCount - frames0);
        Info($"perf in {place}: the mod's time, ms a frame (inclusive; {frames} frames)", PerfMeter.Report(frames, 70));
        Info($"perf in {place}: goats", $"{Goats.All.Count(g => g != null)} out");
        List<int> tracks = Snakes.All.Where(s => s != null).Select(s => s.TrackPoints).OrderByDescending(n => n).ToList();
        Info($"perf in {place}: snakes", $"{Snakes.All.Count} out, {(Snake.PosesSkipped - unposed0) / (float)frames:0.#} of them unseen (not posed) in a frame on average; "
            + $"their tracks' points: {(tracks.Count > 0 ? $"most {tracks[0]}, mean {tracks.Average():0}, {string.Join("/", tracks.Take(8))}" : "none")}");
        PerfMeter.Uninstall();
        yield return new WaitForSecondsRealtime(1f);

        // Its per-frame rules held off for a while.
        GameObject runtime = GameObject.Find("UltimateAscentRuntime");
        Behaviour ticks = runtime != null ? runtime.GetComponent<Runtime>() : null;
        if (ticks != null)
        {
            ticks.enabled = false;
            yield return new WaitForSecondsRealtime(1f);
            yield return Measure($"{place}, the mod's per-frame rules held off", 10f);
            ticks.enabled = true;
        }

        // Its own objects hidden (anything carrying one of its components, but its HUD lines and the scout).
        List<GameObject> hidden = OwnObjects().Where(g => g.activeSelf).ToList();
        foreach (GameObject g in hidden)
        {
            g.SetActive(false);
        }
        yield return new WaitForSecondsRealtime(1f);
        yield return Measure($"{place}, the mod's {hidden.Count} own objects hidden ({string.Join(", ", hidden.GroupBy(g => Clean(g.name)).OrderByDescending(x => x.Count()).Take(8).Select(x => $"{x.Key} x{x.Count()}"))})", 10f);
        foreach (GameObject g in hidden)
        {
            if (g != null)
            {
                g.SetActive(true);
            }
        }
        yield return new WaitForSecondsRealtime(2f);
    }

    /// <summary>Scene objects carrying one of the mod's components, outermost first (not the HUD, the scouts or the mod's own runtime).</summary>
    private static List<GameObject> OwnObjects()
    {
        Assembly mod = typeof(Plugin).Assembly;
        HashSet<GameObject> found = new HashSet<GameObject>();
        foreach (MonoBehaviour behaviour in Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
        {
            if (behaviour == null || behaviour.GetType().Assembly != mod || behaviour is Runtime || behaviour.GetComponentInParent<Canvas>() != null || behaviour.GetComponentInParent<Character>() != null)
            {
                continue;
            }
            found.Add(behaviour.gameObject);
        }
        // Outermost only, and never a big part of the map (a segment, the level) that happens to carry one.
        return found.Where(g => !found.Any(o => o != g && g.transform.IsChildOf(o.transform)) && g.GetComponentsInChildren<Transform>(true).Length <= 300 && g.GetComponentInChildren<Camera>(true) == null).ToList();
    }

    private static string Clean(string name) => name.Replace("(Clone)", "").Trim();

    private static readonly (ProfilerCategory category, string name)[] Counters =
    {
        (ProfilerCategory.Internal, "Main Thread"),
        (ProfilerCategory.Render, "Batches Count"),
        (ProfilerCategory.Render, "SetPass Calls Count"),
        (ProfilerCategory.Render, "Draw Calls Count"),
        (ProfilerCategory.Render, "Triangles Count"),
        (ProfilerCategory.Render, "Shadow Casters Count"),
        (ProfilerCategory.Render, "Visible Skinned Meshes Count"),
        (ProfilerCategory.Memory, "GC Allocated In Frame"),
        (ProfilerCategory.Physics, "Active Dynamic Bodies"),
        (ProfilerCategory.Physics, "Active Kinematic Bodies"),
    };

    /// <summary>The frame rate over a while, with the scout standing still: mean, median and slow frames, garbage collections, the engine's counters.</summary>
    private IEnumerator Measure(string what, float seconds = PerfSeconds)
    {
        List<ProfilerRecorder> recorders = Counters.Select(c => ProfilerRecorder.StartNew(c.category, c.name)).ToList();
        List<double>[] values = Counters.Select(_ => new List<double>()).ToArray();
        List<float> frames = new List<float>();
        int gc = GC.CollectionCount(0);
        float end = Time.realtimeSinceStartup + seconds;
        FrameTiming[] timing = new FrameTiming[1];
        List<double> cpu = new List<double>();
        List<double> gpu = new List<double>();
        List<double> mainCpu = new List<double>();
        yield return null;
        while (Time.realtimeSinceStartup < end)
        {
            yield return null;
            frames.Add(Time.unscaledDeltaTime);
            for (int i = 0; i < recorders.Count; i++)
            {
                if (recorders[i].Valid)
                {
                    values[i].Add(recorders[i].LastValue);
                }
            }
            FrameTimingManager.CaptureFrameTimings();
            if (FrameTimingManager.GetLatestTimings(1, timing) > 0)
            {
                cpu.Add(timing[0].cpuFrameTime);
                gpu.Add(timing[0].gpuFrameTime);
                mainCpu.Add(timing[0].cpuMainThreadFrameTime);
            }
        }
        int collections = GC.CollectionCount(0) - gc;
        foreach (ProfilerRecorder recorder in recorders)
        {
            recorder.Dispose();
        }
        List<float> sorted = frames.OrderBy(f => f).ToList();
        float total = frames.Sum();
        float Pct(float p) => sorted.Count == 0 ? 0f : sorted[Mathf.Clamp(Mathf.CeilToInt(p * sorted.Count) - 1, 0, sorted.Count - 1)] * 1000f;
        StringBuilder detail = new StringBuilder();
        detail.Append($"{frames.Count / Mathf.Max(total, 0.001f):F1} FPS ({frames.Count} frames in {total:F1} s): mean {total / Mathf.Max(1, frames.Count) * 1000f:F2} ms, median {Pct(0.5f):F2} ms, 95% {Pct(0.95f):F2} ms, 99% {Pct(0.99f):F2} ms, slowest {Pct(1f):F1} ms; {collections} garbage collection(s)");
        for (int i = 0; i < Counters.Length; i++)
        {
            if (values[i].Count > 0)
            {
                double mean = values[i].Average();
                string shown = Counters[i].name == "Main Thread" ? $"{mean / 1e6:F2} ms" : Counters[i].name.StartsWith("GC") ? $"{mean / 1024:F1} KB" : $"{mean:F0}";
                detail.Append($"; {Counters[i].name} {shown}");
            }
        }
        if (cpu.Count > 0 && cpu.Any(c => c > 0))
        {
            detail.Append($"; frame timing: CPU {cpu.Average():F2} ms (main thread {mainCpu.Average():F2} ms), GPU {gpu.Average():F2} ms");
        }
        Info("perf: " + what, detail.ToString());
    }

    /// <summary>What is in the scene: objects, items by name, renderers, particles, bodies, animators, lights, sounds, the mod's components.</summary>
    private static string Census()
    {
        Assembly mod = typeof(Plugin).Assembly;
        GameObject[] objects = Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None);
        Item[] items = Object.FindObjectsByType<Item>(FindObjectsSortMode.None);
        Renderer[] renderers = Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None);
        ParticleSystem[] particles = Object.FindObjectsByType<ParticleSystem>(FindObjectsSortMode.None);
        Rigidbody[] bodies = Object.FindObjectsByType<Rigidbody>(FindObjectsSortMode.None);
        Animator[] animators = Object.FindObjectsByType<Animator>(FindObjectsSortMode.None);
        Light[] lights = Object.FindObjectsByType<Light>(FindObjectsSortMode.None);
        AudioSource[] sounds = Object.FindObjectsByType<AudioSource>(FindObjectsSortMode.None);
        PhotonView[] views = Object.FindObjectsByType<PhotonView>(FindObjectsSortMode.None);
        Collider[] colliders = Object.FindObjectsByType<Collider>(FindObjectsSortMode.None);
        MonoBehaviour[] behaviours = Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None);
        string Top<T>(IEnumerable<T> list, Func<T, string> key, int n) => string.Join(", ", list.GroupBy(key).OrderByDescending(g => g.Count()).Take(n).Select(g => $"{g.Key} x{g.Count()}"));
        return $"{objects.Length} active objects; {items.Length} items ({Top(items, i => Clean(i.gameObject.name), 15)}); "
            + $"{renderers.Count(r => r.enabled)} renderers on ({renderers.Count(r => r.enabled && r.isVisible)} in view, {renderers.Count(r => r is SkinnedMeshRenderer && r.enabled)} skinned); "
            + $"{particles.Count(p => p.isPlaying)} particle systems playing ({particles.Sum(p => p.particleCount)} particles; most: {Top(particles.Where(p => p.isPlaying), p => Clean(p.transform.root.name) + "/" + p.name, 6)}); "
            + $"{bodies.Count(b => !b.isKinematic && !b.IsSleeping())} bodies awake of {bodies.Length}; {animators.Count(a => a.isActiveAndEnabled)} animators; "
            + $"{lights.Count(l => l.isActiveAndEnabled)} lights ({lights.Count(l => l.isActiveAndEnabled && l.shadows != LightShadows.None)} with shadows); {sounds.Count(s => s.isPlaying)} sounds playing; "
            + $"{views.Length} photon views; {colliders.Length} colliders; {behaviours.Length} behaviours ({Top(behaviours, b => b.GetType().Name, 12)}); "
            + $"the mod's: {Top(behaviours.Where(b => b.GetType().Assembly == mod), b => b.GetType().Name, 15)}";
    }
}

/// <summary>Times methods: a prefix and postfix of its own on each, adding up the time and the calls.</summary>
internal static class PerfMeter
{
    private const string Id = "UltimateAscent.SmokeTest.Perf";

    private sealed class Entry
    {
        internal string name;
        internal long ticks;
        internal long calls;
        // Within one frame: this one so far, and the longest.
        internal int frame = -1;
        internal long inFrame;
        internal int callsInFrame;
        internal long worst;
        internal int worstCalls;
        internal int worstFrame;
        internal int collections;
        internal bool collected;
        // The frames it took over 5 ms in.
        internal bool slow;
        internal int slowFrames;
        internal double slowMs;
        // The new memory it asked for, in bytes (only while <see cref="CountMemory"/>).
        internal long asked;
    }

    /// <summary>The timers count the new memory each method asks for, too (dearer: not while times are taken).</summary>
    internal static bool CountMemory;

    /// <summary>
    /// The memory the game has asked for so far: every byte, if its runtime counts them; otherwise what is in use, which
    /// grows a few KB at a time (right on average, over many calls).
    /// </summary>
    private static readonly Func<long> AskedFor = FindAskedFor();

    private static bool everyByte;

    internal static long Asked() => AskedFor();

    private static Func<long> FindAskedFor()
    {
        try
        {
            MethodInfo exact = typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread", BindingFlags.Static | BindingFlags.Public, null, Type.EmptyTypes, null);
            if (exact != null)
            {
                Func<long> count = (Func<long>)Delegate.CreateDelegate(typeof(Func<long>), exact);
                long before = count();
                byte[] some = new byte[100000];
                if (count() - before >= some.Length)
                {
                    everyByte = true;
                    return count;
                }
            }
        }
        catch (Exception)
        {
            // Not in this runtime.
        }
        return UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong;
    }

    /// <summary>Which methods ask for the most new memory (calls inside each other count for both).</summary>
    internal static string Askers(float seconds, int top)
    {
        List<Entry> asking = entries.Values.Where(e => e.asked > 0).OrderByDescending(e => e.asked).ToList();
        return $"({(everyByte ? "every byte counted" : "counted in steps of a few KB")}) " + (asking.Count == 0 ? "none" : string.Join("; ", asking.Take(top).Select(e => $"{e.name} {e.asked / 1024.0 / seconds:0.0} KB ({e.calls / seconds:0} calls)")));
    }

    private static readonly Dictionary<MethodBase, Entry> entries = new Dictionary<MethodBase, Entry>();

    /// <summary>Classes of which every method is timed (set before <see cref="Install"/>).</summary>
    internal static readonly List<Type> Whole = new List<Type>();

    /// <summary>How much memory the game has asked for: what it uses, frame by frame, wherever that grew.</summary>
    internal sealed class Memory
    {
        private long used = AskedFor();
        private readonly float since = Time.realtimeSinceStartup;
        private long asked;

        internal void Frame()
        {
            long now = AskedFor();
            asked += Math.Max(0, now - used);
            used = now;
        }

        internal string Said => $"{asked / 1048576.0:0} MB asked for in {Time.realtimeSinceStartup - since:0} s ({asked / 1048576.0 / (Time.realtimeSinceStartup - since):0.0} MB a second)";
    }
    private static Harmony harmony;

    private static readonly string[] Messages = { "Update", "LateUpdate", "FixedUpdate", "OnGUI", "OnTriggerStay", "OnCollisionStay", "OnRenderObject", "OnWillRenderObject", "OnAnimatorMove", "OnAnimatorIK" };

    /// <summary>Times all the mod's patches, components and per-frame rules; on asking also the coroutines of some of the game's classes.</summary>
    internal static void Install(Assembly mod, out int timed, out int failed, params Type[] coroutinesOf)
    {
        harmony ??= new Harmony(Id);
        entries.Clear();
        Dictionary<MethodBase, string> targets = new Dictionary<MethodBase, string>();
        // The mod's patches: their prefixes, postfixes and finalizers; methods it transpiles are timed whole.
        foreach (MethodBase original in Harmony.GetAllPatchedMethods().ToList())
        {
            Patches info = Harmony.GetPatchInfo(original);
            if (info == null)
            {
                continue;
            }
            string of = $"{original.DeclaringType?.Name}.{original.Name}";
            foreach ((IEnumerable<Patch> list, string kind) in new[] { (info.Prefixes, "prefix"), (info.Postfixes, "postfix"), (info.Finalizers, "finalizer") })
            {
                foreach (Patch patch in list.Where(p => p.owner == Plugin.Guid))
                {
                    targets[patch.PatchMethod] = $"{Short(patch.PatchMethod.DeclaringType)}.{patch.PatchMethod.Name} ({kind} of {of})";
                }
            }
            if (info.Transpilers.Any(p => p.owner == Plugin.Guid))
            {
                targets[original] = $"{of} whole (the mod transpiles it)";
            }
        }
        foreach (Type type in AccessTools.GetTypesFromAssembly(mod))
        {
            if (typeof(MonoBehaviour).IsAssignableFrom(type))
            {
                foreach (string message in Messages)
                {
                    MethodInfo method = type.GetMethod(message, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                    if (method != null && !method.IsAbstract && !method.ContainsGenericParameters)
                    {
                        targets[method] = $"{Short(type)}.{message}";
                    }
                }
            }
            if (type.Name.Contains("<") && typeof(IEnumerator).IsAssignableFrom(type))
            {
                MethodInfo next = type.GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (next != null && !type.ContainsGenericParameters)
                {
                    targets[next] = $"{Short(type)} (coroutine)";
                }
            }
        }
        // Every method of the classes asked for.
        foreach (Type whole in Whole.Concat(Whole.SelectMany(t => t.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))))
        {
            foreach (MethodInfo method in whole.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (!method.IsAbstract && !whole.ContainsGenericParameters && !method.ContainsGenericParameters && !targets.ContainsKey(method))
                {
                    targets[method] = $"{Short(whole)}.{method.Name}";
                }
            }
        }
        // Every method of the new creatures, for where their time goes.
        foreach (Type creature in new[] { typeof(Snake), typeof(BeachCrab), typeof(CrabLook), typeof(Goat) })
        {
            foreach (MethodInfo method in creature.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (!method.IsAbstract && !method.ContainsGenericParameters && !method.Name.StartsWith("get_") && !targets.ContainsKey(method))
                {
                    targets[method] = $"{Short(creature)}.{method.Name}";
                }
            }
        }
        foreach (Type running in coroutinesOf.SelectMany(t => t.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)).Where(t => typeof(IEnumerator).IsAssignableFrom(t) && !t.ContainsGenericParameters))
        {
            MethodInfo next = running.GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            if (next != null)
            {
                targets[next] = $"the game's {running.DeclaringType?.Name}.{running.Name} (all of it)";
            }
        }
        // The per-frame rules.
        FieldInfo ticksField = typeof(Runtime).GetField("Ticks", BindingFlags.Static | BindingFlags.NonPublic);
        if (ticksField?.GetValue(null) is Action[] ticks)
        {
            foreach (Action tick in ticks)
            {
                targets[tick.Method] = $"{Short(tick.Method.DeclaringType)}.{tick.Method.Name} (per-frame rule)";
            }
        }
        targets[AccessTools.Method(typeof(Runtime), "Update")] = "Runtime.Update (all the per-frame rules)";
        HarmonyMethod before = new HarmonyMethod(typeof(PerfMeter), nameof(Before)) { priority = Priority.First };
        HarmonyMethod after = new HarmonyMethod(typeof(PerfMeter), nameof(After)) { priority = Priority.Last };
        timed = 0;
        failed = 0;
        foreach (KeyValuePair<MethodBase, string> target in targets)
        {
            if (target.Key.ContainsGenericParameters || target.Key.GetMethodBody() == null)
            {
                failed++;
                continue;
            }
            entries[target.Key] = new Entry { name = target.Value };
            try
            {
                harmony.Patch(target.Key, prefix: before, postfix: after);
                timed++;
            }
            catch (Exception)
            {
                entries.Remove(target.Key);
                failed++;
            }
        }
    }

    internal static void Uninstall()
    {
        harmony?.UnpatchSelf();
        entries.Clear();
    }

    internal static void Clear()
    {
        foreach (Entry entry in entries.Values)
        {
            entry.ticks = 0;
            entry.calls = 0;
            entry.worst = 0;
            entry.inFrame = 0;
            entry.frame = -1;
            entry.slowFrames = 0;
            entry.slowMs = 0;
            entry.slow = false;
            entry.asked = 0;
        }
    }

    private static string Short(Type type)
    {
        if (type == null)
        {
            return "?";
        }
        string name = type.FullName ?? type.Name;
        return name.Replace("UltimateAscent.Features.", "").Replace("UltimateAscent.Core.", "").Replace("UltimateAscent.Compat.", "").Replace("UltimateAscent.", "").Replace('+', '.');
    }

    private static int countedIn = -1;
    private static int framesCollections;

    internal struct Stamp
    {
        internal long ticks;
        internal long asked;
    }

    private static void Before(out Stamp __state)
    {
        if (countedIn != Time.frameCount)
        {
            countedIn = Time.frameCount;
            framesCollections = GC.CollectionCount(0);
        }
        __state = new Stamp { asked = CountMemory ? AskedFor() : 0L, ticks = Stopwatch.GetTimestamp() };
    }

    private static void After(Stamp __state, MethodBase __originalMethod)
    {
        long took = Stopwatch.GetTimestamp() - __state.ticks;
        long asked = CountMemory && __state.asked > 0L ? Math.Max(0L, AskedFor() - __state.asked) : 0L;
        if (__originalMethod != null && entries.TryGetValue(__originalMethod, out Entry entry))
        {
            entry.asked += asked;
            entry.ticks += took;
            entry.calls++;
            if (entry.frame != Time.frameCount)
            {
                entry.frame = Time.frameCount;
                entry.inFrame = 0;
                entry.callsInFrame = 0;
                entry.collections = framesCollections;
                entry.slow = false;
            }
            entry.inFrame += took;
            double soFar = entry.inFrame * 1000.0 / Stopwatch.Frequency;
            if (soFar >= 5.0)
            {
                entry.slowMs += entry.slow ? took * 1000.0 / Stopwatch.Frequency : soFar;
                entry.slowFrames += entry.slow ? 0 : 1;
                entry.slow = true;
            }
            entry.callsInFrame++;
            if (entry.inFrame > entry.worst)
            {
                entry.worst = entry.inFrame;
                entry.worstCalls = entry.callsInFrame;
                entry.worstFrame = entry.frame;
                entry.collected = GC.CollectionCount(0) != entry.collections;
            }
        }
    }

    /// <summary>What took longest within one single frame (calls inside each other count for both).</summary>
    internal static readonly Dictionary<string, double> LastWorst = new Dictionary<string, double>();

    internal static string Worst(int top, Func<int, string> when)
    {
        double toMs = 1000.0 / Stopwatch.Frequency;
        LastWorst.Clear();
        foreach (Entry entry in entries.Values)
        {
            LastWorst[entry.name] = entry.worst * toMs;
        }
        return string.Join("; ", entries.Values.Where(e => e.worst * toMs >= 2.0).OrderByDescending(e => e.worst).Take(top)
            .Select(e => $"{e.name} {e.worst * toMs:0} ms ({e.worstCalls} calls, {when(e.worstFrame)}{(e.collected ? ", memory cleaned up" : "")})"));
    }

    /// <summary>What took over 5 ms in one frame three times or more.</summary>
    internal static string Often()
    {
        List<Entry> often = entries.Values.Where(e => e.slowFrames >= 3).OrderByDescending(e => e.slowMs).ToList();
        return often.Count == 0 ? "nothing" : string.Join("; ", often.Take(25).Select(e => $"{e.name} in {e.slowFrames} frames, {e.slowMs / e.slowFrames:0} ms each"));
    }

    internal static string Report(int frames, int top)
    {
        double toMs = 1000.0 / Stopwatch.Frequency;
        List<Entry> busy = entries.Values.Where(e => e.calls > 0).OrderByDescending(e => e.ticks).ToList();
        return $"{busy.Count} methods ran; " + string.Join("; ", busy.Take(top).Select(e => $"{e.name} {e.ticks * toMs / frames:F3} ms ({e.calls / (double)frames:0.#} calls)"));
    }
}
