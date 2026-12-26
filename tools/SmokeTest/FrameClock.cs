using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UnityEngine;
using UnityEngine.LowLevel;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// Every stage of the engine's frame, timed (the scripts' Update, the physics, the drawing...): after each stage of its loop
/// a step of ours looks at the clock. Costs some 20 microseconds a frame.
/// </summary>
internal static class LoopClock
{
    internal static readonly List<string> Names = new List<string>();
    internal static long[] Spent = new long[0];
    private static PlayerLoopSystem before;
    private static long last;
    private static bool on;

    private sealed class Stamp
    {
        private readonly int index;
        internal Stamp(int index) => this.index = index;

        internal void Look()
        {
            long now = Stopwatch.GetTimestamp();
            Spent[index] += now - last;
            last = now;
        }
    }

    /// <summary>What the engine does between one frame's last stage and the next one's first.</summary>
    internal static void Between() => new Stamp(0).Look();

    internal static void Begin()
    {
        if (on)
        {
            return;
        }
        on = true;
        Names.Clear();
        Names.Add("between frames");
        before = PlayerLoop.GetCurrentPlayerLoop();
        PlayerLoopSystem with = Timed(before, "");
        List<PlayerLoopSystem> stages = new List<PlayerLoopSystem> { new PlayerLoopSystem { type = typeof(FrameBook), updateDelegate = FrameBook.NextFrame } };
        stages.AddRange(with.subSystemList);
        with.subSystemList = stages.ToArray();
        Spent = new long[Names.Count];
        last = Stopwatch.GetTimestamp();
        PlayerLoop.SetPlayerLoop(with);
    }

    internal static void End()
    {
        if (on)
        {
            on = false;
            PlayerLoop.SetPlayerLoop(before);
        }
    }

    private static PlayerLoopSystem Timed(PlayerLoopSystem stage, string path)
    {
        if (stage.subSystemList == null || stage.subSystemList.Length == 0)
        {
            return stage;
        }
        List<PlayerLoopSystem> steps = new List<PlayerLoopSystem>();
        foreach (PlayerLoopSystem step in stage.subSystemList)
        {
            string name = path + (step.type?.Name ?? "?");
            if (step.subSystemList != null && step.subSystemList.Length > 0)
            {
                steps.Add(Timed(step, name + "."));
                continue;
            }
            steps.Add(step);
            int index = Names.Count;
            Names.Add(name);
            steps.Add(new PlayerLoopSystem { type = typeof(Stamp), updateDelegate = new Stamp(index).Look });
        }
        stage.subSystemList = steps.ToArray();
        return stage;
    }
}

/// <summary>
/// Times methods with a look at the clock written into each (as they begin and before each return), cheaper than a prefix and
/// a postfix: each one's own time, without what other timed methods it calls take, so all of them add up.
/// </summary>
internal static class MethodClock
{
    private const string Id = "UltimateAscent.SmokeTest.Clock";
    private static readonly Dictionary<MethodBase, int> numbers = new Dictionary<MethodBase, int>();
    internal static readonly List<string> Names = new List<string>();
    /// <summary>Whether it is part of a thing's birth (Awake, OnEnable, Start).</summary>
    private static readonly List<bool> births = new List<bool>();
    internal static long[] Own = new long[0], Whole = new long[0];
    internal static long[] Calls = new long[0];
    internal static long[] FrameOwn = new long[0], FrameWhole = new long[0];
    internal static int[] FrameCalls = new int[0];
    private static int[] touched = new int[0];
    private static int touchedCount;
    private static long inside;
    private static Harmony harmony;

    internal static bool On => harmony != null;

    /// <summary>What is counted is the new memory each asks for, not its time.</summary>
    internal static bool Bytes { get; private set; }

    /// <summary>What a count is multiplied with: milliseconds, or KB.</summary>
    internal static double Unit => Bytes ? 1.0 / 1024.0 : 1000.0 / Stopwatch.Frequency;

    /// <summary>Classes of which every method is timed, for a closer look (by name).</summary>
    internal static readonly List<string> Closer = new List<string>();

    private static readonly HashSet<string> Messages = new HashSet<string>
    {
        "Awake", "OnEnable", "Start", "Update", "LateUpdate", "FixedUpdate", "OnDisable", "OnDestroy", "OnGUI",
        "OnTriggerEnter", "OnTriggerStay", "OnTriggerExit", "OnCollisionEnter", "OnCollisionStay", "OnCollisionExit",
        "OnBecameVisible", "OnBecameInvisible", "OnWillRenderObject", "OnRenderObject", "OnAnimatorMove", "OnAnimatorIK", "OnParticleCollision",
        "OnTransformParentChanged", "OnTransformChildrenChanged", "OnRectTransformDimensionsChange", "OnCanvasGroupChanged",
    };

    /// <summary>Entered from outside the scripts too: the libraries' own ways in.</summary>
    private static readonly (string type, string method)[] WaysIn =
    {
        ("UnityEngine.UI.CanvasUpdateRegistry", "PerformUpdate"), ("TMPro.TMP_UpdateManager", "DoRebuilds"), ("TMPro.TMP_UpdateManager", "OnBeforeRender"),
        ("UnityEngine.InputSystem.InputManager", "OnUpdate"), ("UnityEngine.InputSystem.InputManager", "OnBeforeUpdate"), ("UnityEngine.EventSystems.EventSystem", "Update"),
        ("UnityEngine.Rendering.Universal.UniversalRenderPipeline", "Render"), ("UnityEngine.Rendering.Universal.UniversalRenderPipeline", "RenderSingleCamera"),
        ("UnityEngine.Rendering.Universal.UniversalRenderPipeline", "RenderCameraStack"),
        ("Photon.Pun.PhotonHandler", "Dispatch"), ("Photon.Realtime.LoadBalancingClient", "Service"),
    };

    private static bool Taken(string assembly) => assembly == "Assembly-CSharp" || assembly == "Assembly-CSharp-firstpass" || assembly == "UltimateAscent" || assembly == "pworld" || assembly == "DOTween"
        || assembly.StartsWith("Zorro.") || assembly.StartsWith("Photon") || assembly.StartsWith("LightVolume") || assembly.StartsWith("HBAO") || assembly.StartsWith("Tayx")
        || assembly.StartsWith("Unity.Cinemachine") || assembly.StartsWith("Unity.Animation.Rigging") || assembly.StartsWith("Unity.TextMeshPro") || assembly == "UnityEngine.UI" || assembly.StartsWith("Unity.InputSystem")
        || assembly.StartsWith("Unity.RenderPipelines") || assembly.StartsWith("sc.posteffects") || assembly.StartsWith("Unity.VisualEffectGraph") || assembly.StartsWith("PortningsbolagetMemory")
        || assembly.StartsWith("Managers") || assembly.StartsWith("Steam") || assembly.StartsWith("Platform") || assembly.StartsWith("User") || assembly.StartsWith("Utilities") || Others.Contains(assembly);

    /// <summary>Other mods' assemblies, when they are installed for the test.</summary>
    internal static readonly HashSet<string> Others = new HashSet<string>();

    private static string Short(Type type)
    {
        string name = type?.FullName ?? "?";
        return name.Replace("UltimateAscent.Features.", "UA: ").Replace("UltimateAscent.Core.", "UA: ").Replace("UltimateAscent.Compat.", "UA: ").Replace("UltimateAscent.", "UA: ").Replace('+', '.');
    }

    private static Dictionary<MethodBase, string> Targets()
    {
        const BindingFlags Own = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        Dictionary<MethodBase, string> targets = new Dictionary<MethodBase, string>();
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.IsDynamic || !Taken(assembly.GetName().Name))
            {
                continue;
            }
            foreach (Type type in AccessTools.GetTypesFromAssembly(assembly))
            {
                if (type == null || type.ContainsGenericParameters)
                {
                    continue;
                }
                bool closer = Closer.Any(c => type.FullName == c || type.FullName != null && type.FullName.StartsWith(c + "+"));
                bool behaviour = typeof(MonoBehaviour).IsAssignableFrom(type);
                bool iterator = type.Name.Contains("<") && typeof(IEnumerator).IsAssignableFrom(type);
                if (!closer && !behaviour && !iterator)
                {
                    continue;
                }
                foreach (MethodInfo method in type.GetMethods(Own))
                {
                    if (closer || iterator && method.Name == "MoveNext"
                        || behaviour && (Messages.Contains(method.Name) && method.GetParameters().Length <= 1 || method.IsDefined(typeof(PunRPC), false) || method.Name == "OnPhotonSerializeView"))
                    {
                        targets[method] = iterator ? $"{Short(type.DeclaringType)}.{type.Name.TrimStart('<').Split('>')[0]} (coroutine)" : $"{Short(type)}.{method.Name}";
                    }
                }
            }
        }
        foreach ((string type, string name) in WaysIn)
        {
            Type of = AccessTools.TypeByName(type);
            foreach (MethodInfo method in of?.GetMethods(Own).Where(m => m.Name == name) ?? Enumerable.Empty<MethodInfo>())
            {
                targets[method] = $"{of.Name}.{name}";
            }
        }
        // The mod's patches and per-frame rules.
        foreach (MethodBase original in Harmony.GetAllPatchedMethods().ToList())
        {
            Patches info = Harmony.GetPatchInfo(original);
            foreach ((IEnumerable<Patch> list, string kind) in new[] { (info.Prefixes, "prefix"), (info.Postfixes, "postfix"), (info.Finalizers, "finalizer") })
            {
                foreach (Patch patch in list.Where(p => p.owner == Plugin.Guid || Others.Contains(p.PatchMethod.DeclaringType?.Assembly.GetName().Name ?? "")))
                {
                    targets[patch.PatchMethod] = $"{Short(patch.PatchMethod.DeclaringType)}.{patch.PatchMethod.Name} ({kind} of {original.DeclaringType?.Name}.{original.Name})";
                }
            }
        }
        if (typeof(Runtime).GetField("Ticks", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null) is Action[] ticks)
        {
            foreach (Action tick in ticks)
            {
                targets[tick.Method] = $"{Short(tick.Method.DeclaringType)}.{tick.Method.Name} (per-frame rule)";
            }
        }
        return targets;
    }

    /// <summary>The timers put in, a few at a time (some thousands of methods take a while).</summary>
    internal static IEnumerator Begin(Action<string> said, bool bytes = false)
    {
        Bytes = bytes;
        Stopwatch took = Stopwatch.StartNew();
        Dictionary<MethodBase, string> targets = Targets();
        harmony = new Harmony(Id);
        numbers.Clear();
        Names.Clear();
        births.Clear();
        int room = targets.Count;
        Own = new long[room];
        Whole = new long[room];
        Calls = new long[room];
        FrameOwn = new long[room];
        FrameWhole = new long[room];
        FrameCalls = new int[room];
        touched = new int[room];
        touchedCount = 0;
        HarmonyMethod timed = new HarmonyMethod(typeof(MethodClock), nameof(Timed)) { priority = Priority.Last };
        inside = 0L;
        int failed = 0, small = 0;
        List<string> why = new List<string>();
        Stopwatch slice = Stopwatch.StartNew();
        foreach ((MethodBase method, string name) in targets.Select(t => (t.Key, t.Value)))
        {
            byte[] body = null;
            try
            {
                body = method.IsAbstract ? null : method.GetMethodBody()?.GetILAsByteArray();
            }
            catch (Exception)
            {
                // Not readable: not timed.
            }
            if (body == null || body.Length <= 2 || method.ContainsGenericParameters)
            {
                small++;
                continue;
            }
            numbers[method] = Names.Count;
            Names.Add(name);
            births.Add(method.Name == "Awake" || method.Name == "OnEnable" || method.Name == "Start");
            try
            {
                harmony.Patch(method, transpiler: timed);
            }
            catch (Exception ex)
            {
                failed++;
                if (why.Count < 6)
                {
                    why.Add($"{name}: {ex.GetBaseException().Message.Split('\n')[0]}");
                }
            }
            if (slice.ElapsedMilliseconds > 100)
            {
                yield return null;
                slice.Restart();
            }
        }
        said($"{Names.Count - failed} methods, {(Bytes ? "their new memory counted" : "their time taken")}, put in within {took.Elapsed.TotalSeconds:0} s; {small} empty ones left out, {failed} refused{(why.Count > 0 ? $" ({string.Join(" | ", why)})" : "")}");
    }

    internal static void End()
    {
        harmony?.UnpatchSelf();
        harmony = null;
    }

    private static readonly MethodInfo EnterCall = AccessTools.Method(typeof(MethodClock), nameof(Enter));
    private static readonly MethodInfo LeaveCall = AccessTools.Method(typeof(MethodClock), nameof(Leave));
    private static readonly MethodInfo Clock = AccessTools.Method(typeof(Stopwatch), nameof(Stopwatch.GetTimestamp));
    private static readonly MethodInfo Counter = AccessTools.Method(typeof(PerfMeter), nameof(PerfMeter.Asked));

    private static IEnumerable<CodeInstruction> Timed(IEnumerable<CodeInstruction> code, MethodBase original, ILGenerator generator)
    {
        LocalBuilder outer = generator.DeclareLocal(typeof(long)), began = generator.DeclareLocal(typeof(long));
        int number = numbers[original];
        yield return new CodeInstruction(OpCodes.Call, EnterCall);
        yield return new CodeInstruction(OpCodes.Stloc, outer);
        yield return new CodeInstruction(OpCodes.Call, Bytes ? Counter : Clock);
        yield return new CodeInstruction(OpCodes.Stloc, began);
        foreach (CodeInstruction each in code)
        {
            if (each.opcode == OpCodes.Ret)
            {
                CodeInstruction first = new CodeInstruction(OpCodes.Ldloc, began);
                each.MoveLabelsTo(first);
                each.MoveBlocksTo(first);
                yield return first;
                yield return new CodeInstruction(OpCodes.Ldloc, outer);
                yield return new CodeInstruction(OpCodes.Ldc_I4, number);
                yield return new CodeInstruction(OpCodes.Call, LeaveCall);
            }
            yield return each;
        }
    }

    public static long Enter()
    {
        long outer = inside;
        inside = 0L;
        return outer;
    }

    public static void Leave(long began, long outer, int number)
    {
        long took = Bytes ? Math.Max(0L, PerfMeter.Asked() - began) : Stopwatch.GetTimestamp() - began;
        if (FrameCalls[number]++ == 0)
        {
            touched[touchedCount++] = number;
        }
        FrameOwn[number] += took - inside;
        FrameWhole[number] += took;
        inside = outer + took;
    }

    /// <summary>The frame's numbers added up and cleared; what took most of it, if asked for.</summary>
    internal static (List<(string name, double own, double whole, int calls)> most, double all, int born) EndFrame(bool tell, double toMs, int top = 14)
    {
        List<(string, double, double, int)> most = null;
        double all = 0.0;
        int born = 0;
        if (tell)
        {
            most = new List<(string, double, double, int)>();
            for (int i = 0; i < touchedCount; i++)
            {
                int number = touched[i];
                double own = FrameOwn[number] * toMs;
                all += own;
                born += births[number] ? FrameCalls[number] : 0;
                if (own >= (Bytes ? 16.0 : 0.4))
                {
                    most.Add((Names[number], own, FrameWhole[number] * toMs, FrameCalls[number]));
                }
            }
            most = most.OrderByDescending(m => m.Item2).Take(top).ToList();
        }
        for (int i = 0; i < touchedCount; i++)
        {
            int number = touched[i];
            Own[number] += FrameOwn[number];
            Whole[number] += FrameWhole[number];
            Calls[number] += FrameCalls[number];
            FrameOwn[number] = 0L;
            FrameWhole[number] = 0L;
            FrameCalls[number] = 0;
        }
        touchedCount = 0;
        inside = 0L;
        return (most, all, born);
    }

    internal static void Clear()
    {
        Array.Clear(Own, 0, Own.Length);
        Array.Clear(Whole, 0, Whole.Length);
        Array.Clear(Calls, 0, Calls.Length);
    }
}

/// <summary>
/// Every frame of a test written down: its length, where the scout was, how long each stage of the engine's frame took, and
/// for the long ones what took most of it.
/// </summary>
internal static class FrameBook
{
    internal struct Frame
    {
        internal float at, ms, used;
        internal int leg, steps, helpers;
        internal bool cleaned;
        internal Vector3 where;
    }

    internal sealed class Long
    {
        internal int frame;
        internal string stages, methods;
        internal double timed, usual;
        internal int born;
        internal string stage, method;
        internal double stageMs, methodMs;
    }

    internal static readonly List<Frame> Frames = new List<Frame>(200000);
    internal static readonly List<Long> LongOnes = new List<Long>();
    /// <summary>Per frame, every stage's milliseconds, one frame after the other.</summary>
    private static readonly List<float[]> stages = new List<float[]>(200000);
    internal static readonly List<string> Legs = new List<string>();
    /// <summary>Per leg, the timed methods' totals.</summary>
    private static readonly Dictionary<int, (long[] own, long[] whole, long[] calls)> methods = new Dictionary<int, (long[], long[], long[])>();

    internal static bool Writing;
    private static int leg = -1;
    private static long frameBegan;
    private static float begunAt;
    private static int collections;
    private static readonly float[] recent = new float[61];
    private static int recentCount;
    private static readonly double ToMs = 1000.0 / Stopwatch.Frequency;

    /// <summary>The physics' own clock when the last frame was over.</summary>
    private static double steppedTo;

    /// <summary>This moment, as the frames' own times count it.</summary>
    internal static float Now => Time.realtimeSinceStartup - begunAt;

    /// <summary>What a stage took in a frame, in milliseconds.</summary>
    internal static double StageOf(int frame, string name)
    {
        int at = LoopClock.Names.IndexOf(name);
        return at < 0 || frame < 0 || frame >= stages.Count ? 0.0 : stages[frame][at];
    }

    /// <summary>The same by the stage's place in <see cref="LoopClock.Names"/>.</summary>
    internal static double StageAt(int frame, int at) => frame < 0 || frame >= stages.Count ? 0.0 : stages[frame][at];

    internal static void Begin()
    {
        Frames.Clear();
        LongOnes.Clear();
        stages.Clear();
        Legs.Clear();
        methods.Clear();
        begunAt = Time.realtimeSinceStartup;
        LoopClock.Begin();
    }

    internal static void End()
    {
        Leave();
        LoopClock.End();
    }

    /// <summary>What comes now is another part of the test.</summary>
    internal static void Enter(string name)
    {
        Leave();
        leg = Legs.Count;
        Legs.Add(name);
        recentCount = 0;
        MethodClock.Clear();
        Writing = true;
        frameBegan = 0L;
    }

    internal static void Leave()
    {
        if (Writing && MethodClock.On)
        {
            methods[leg] = ((long[])MethodClock.Own.Clone(), (long[])MethodClock.Whole.Clone(), (long[])MethodClock.Calls.Clone());
        }
        Writing = false;
    }

    /// <summary>The first thing of every frame: the one before is over.</summary>
    internal static void NextFrame()
    {
        long now = Stopwatch.GetTimestamp();
        LoopClock.Between();
        int cleaned = GC.CollectionCount(0);
        double stepped = Time.fixedTimeAsDouble;
        int steps = Mathf.RoundToInt((float)((stepped - steppedTo) / Time.fixedDeltaTime));
        steppedTo = stepped;
        bool whole = Writing && frameBegan != 0L;
        float ms = (float)((now - frameBegan) * ToMs);
        float usual = Usual();
        bool isLong = whole && (ms >= 40f || ms >= 20f && ms >= usual * 1.7f);
        (List<(string name, double own, double whole, int calls)> most, double all, int born) = MethodClock.On ? MethodClock.EndFrame(isLong, MethodClock.Unit) : (null, 0.0, 0);
        if (whole)
        {
            float[] spent = new float[LoopClock.Spent.Length];
            for (int i = 0; i < spent.Length; i++)
            {
                spent[i] = (float)(LoopClock.Spent[i] * ToMs);
            }
            stages.Add(spent);
            Character scout = Character.localCharacter;
            Frames.Add(new Frame
            {
                at = Time.realtimeSinceStartup - begunAt, ms = ms, leg = leg, cleaned = cleaned != collections, steps = steps, helpers = Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobWorkerCount,
                where = scout != null ? scout.Center : Vector3.zero, used = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong() / 1048576f,
            });
            if (isLong)
            {
                List<int> order = Enumerable.Range(0, spent.Length).Where(i => spent[i] >= 1f).OrderByDescending(i => spent[i]).Take(6).ToList();
                LongOnes.Add(new Long
                {
                    frame = Frames.Count - 1, usual = usual, timed = all, born = born,
                    stages = string.Join(", ", order.Select(i => $"{LoopClock.Names[i]} {spent[i]:0.0}")),
                    stage = order.Count > 0 ? LoopClock.Names[order[0]] : "", stageMs = order.Count > 0 ? spent[order[0]] : 0.0,
                    methods = most == null ? "" : string.Join(", ", most.Select(m => $"{m.name} {m.own:0.0}{(m.calls > 1 ? $" (x{m.calls})" : "")}")),
                    method = most != null && most.Count > 0 ? most[0].name : "", methodMs = most != null && most.Count > 0 ? most[0].own : 0.0,
                });
            }
            else
            {
                recent[recentCount++ % recent.Length] = ms;
            }
        }
        collections = cleaned;
        Array.Clear(LoopClock.Spent, 0, LoopClock.Spent.Length);
        frameBegan = now;
    }

    private static readonly float[] sorting = new float[61];

    /// <summary>The middle one of the last frames that were not long.</summary>
    private static float Usual()
    {
        int count = Mathf.Min(recentCount, recent.Length);
        if (count < 10)
        {
            return 1000f;
        }
        Array.Copy(recent, sorting, count);
        Array.Sort(sorting, 0, count);
        return sorting[count / 2];
    }

    private static float Share(List<float> sorted, float of) => sorted.Count == 0 ? 0f : sorted[Mathf.Clamp(Mathf.CeilToInt(of * sorted.Count) - 1, 0, sorted.Count - 1)];

    private static List<int> FramesOf(int which) => Enumerable.Range(0, Frames.Count).Where(i => Frames[i].leg == which || which < 0).ToList();

    /// <summary>How smooth it ran: the mean, the slowest hundredth, the long frames.</summary>
    internal static string Smooth(int which)
    {
        List<int> here = FramesOf(which);
        if (here.Count == 0)
        {
            return "no frames";
        }
        List<float> ms = here.Select(i => Frames[i].ms).OrderBy(m => m).ToList();
        float total = ms.Sum();
        List<float> slowest = ms.Skip(ms.Count - Mathf.Max(1, ms.Count / 100)).ToList();
        float grown = 0f;
        for (int k = 1; k < here.Count; k++)
        {
            grown += Mathf.Max(0f, Frames[here[k]].used - Frames[here[k - 1]].used);
        }
        List<int> cleaned = here.Where(i => Frames[i].cleaned).ToList();
        return $"{here.Count * 1000f / total:0.0} FPS over {total / 1000f:0} s; median {Share(ms, 0.5f):0.0} ms, 95% {Share(ms, 0.95f):0.0}, 99% {Share(ms, 0.99f):0.0}, slowest hundredth {slowest.Average():0.0} ms ({1000f / slowest.Average():0} FPS), "
            + $"longest {ms[ms.Count - 1]:0} ms; over 33 ms: {ms.Count(m => m > 33.4f)}, 50: {ms.Count(m => m > 50f)}, 100: {ms.Count(m => m > 100f)}; "
            + $"memory: {grown / (total / 1000f):0.00} MB a second asked for, {Frames[here[here.Count - 1]].used:0} MB in use, cleaned up {cleaned.Count}x{(cleaned.Count > 0 ? $" ({string.Join("/", cleaned.Select(i => Frames[i].ms.ToString("0")))} ms)" : "")}";
    }

    /// <summary>The stages of a frame, by their mean.</summary>
    internal static string Stages(int which, int top)
    {
        List<int> here = FramesOf(which);
        if (here.Count == 0)
        {
            return "no frames";
        }
        double[] sum = new double[LoopClock.Names.Count];
        foreach (int i in here)
        {
            float[] spent = stages[i];
            for (int k = 0; k < spent.Length; k++)
            {
                sum[k] += spent[k];
            }
        }
        return string.Join("; ", Enumerable.Range(0, sum.Length).OrderByDescending(k => sum[k]).Take(top).Select(k => $"{LoopClock.Names[k]} {sum[k] / here.Count:0.00}"));
    }

    /// <summary>The dearest methods of a part, or of all of them: their own milliseconds a frame.</summary>
    internal static string Methods(int which, int top)
    {
        List<int> legs = methods.Keys.Where(k => k == which || which < 0).ToList();
        int frames = Mathf.Max(1, which < 0 ? Frames.Count(f => methods.ContainsKey(f.leg)) : Frames.Count(f => f.leg == which));
        if (legs.Count == 0)
        {
            return "not timed";
        }
        int count = MethodClock.Names.Count;
        double[] own = new double[count], whole = new double[count], calls = new double[count];
        foreach (int each in legs)
        {
            for (int k = 0; k < count; k++)
            {
                own[k] += methods[each].own[k] * MethodClock.Unit / frames;
                whole[k] += methods[each].whole[k] * MethodClock.Unit / frames;
                calls[k] += methods[each].calls[k] / (double)frames;
            }
        }
        double mods = Enumerable.Range(0, count).Where(k => MethodClock.Names[k].StartsWith("UA: ")).Sum(k => own[k]);
        return $"all of them {own.Sum():0.00} a frame, of that this mod's {mods:0.00}; " + string.Join("; ", Enumerable.Range(0, count).OrderByDescending(k => own[k]).Take(top)
            .Select(k => $"{MethodClock.Names[k]} {own[k]:0.000}{(whole[k] > own[k] * 1.1 + 0.01 ? $" (whole {whole[k]:0.000})" : "")} x{calls[k]:0.#}"));
    }

    /// <summary>The same for the mod's own methods only.</summary>
    internal static string OwnMethods(int which, int top)
    {
        List<int> legs = methods.Keys.Where(k => k == which || which < 0).ToList();
        int frames = Mathf.Max(1, which < 0 ? Frames.Count(f => methods.ContainsKey(f.leg)) : Frames.Count(f => f.leg == which));
        int count = MethodClock.Names.Count;
        double[] own = new double[count];
        foreach (int each in legs)
        {
            for (int k = 0; k < count; k++)
            {
                own[k] += methods[each].own[k] * MethodClock.Unit / frames;
            }
        }
        return string.Join("; ", Enumerable.Range(0, count).Where(k => MethodClock.Names[k].StartsWith("UA: ")).OrderByDescending(k => own[k]).Take(top).Select(k => $"{MethodClock.Names[k]} {own[k]:0.000}"));
    }

    /// <summary>Everything in tables, for a look at it outside the game: the frames, the long ones, the methods by part.</summary>
    internal static void Save(string folder, string prefix)
    {
        CultureInfo plain = CultureInfo.InvariantCulture;
        double[] sum = new double[LoopClock.Names.Count];
        foreach (float[] spent in stages)
        {
            for (int k = 0; k < spent.Length; k++)
            {
                sum[k] += spent[k];
            }
        }
        List<int> shown = Enumerable.Range(0, sum.Length).OrderByDescending(k => sum[k]).Take(40).ToList();
        using (StreamWriter to = new StreamWriter(Path.Combine(folder, $"UltimateAscent.SmokeTest.{prefix}frames.csv")))
        {
            to.WriteLine("at,ms,leg,x,y,z,cleaned,steps,used,helpers," + string.Join(",", shown.Select(k => LoopClock.Names[k])));
            StringBuilder line = new StringBuilder();
            for (int i = 0; i < Frames.Count; i++)
            {
                Frame f = Frames[i];
                line.Clear();
                line.Append(f.at.ToString("0.000", plain)).Append(',').Append(f.ms.ToString("0.00", plain)).Append(',').Append(Legs[f.leg].Replace(',', ' ')).Append(',')
                    .Append(f.where.x.ToString("0.0", plain)).Append(',').Append(f.where.y.ToString("0.0", plain)).Append(',').Append(f.where.z.ToString("0.0", plain)).Append(',')
                    .Append(f.cleaned ? 1 : 0).Append(',').Append(f.steps).Append(',').Append(f.used.ToString("0.00", plain)).Append(',').Append(f.helpers);
                foreach (int k in shown)
                {
                    line.Append(',').Append(stages[i][k].ToString("0.00", plain));
                }
                to.WriteLine(line.ToString());
            }
        }
        using (StreamWriter to = new StreamWriter(Path.Combine(folder, $"UltimateAscent.SmokeTest.{prefix}long.tsv")))
        {
            to.WriteLine("at\tms\tusual\tleg\twhere\tcleaned\tsteps\tborn\ttimed\tstages\tmethods");
            foreach (Long each in LongOnes)
            {
                Frame f = Frames[each.frame];
                to.WriteLine(string.Join("\t", f.at.ToString("0.00", plain), f.ms.ToString("0.0", plain), each.usual.ToString("0.0", plain), Legs[f.leg], f.where.ToString("F0"), f.cleaned ? "yes" : "", f.steps, each.born,
                    each.timed.ToString("0.0", plain), each.stages, each.methods));
            }
        }
        if (methods.Count > 0)
        {
            using StreamWriter to = new StreamWriter(Path.Combine(folder, $"UltimateAscent.SmokeTest.{prefix}methods.tsv"));
            string unit = MethodClock.Bytes ? "KB" : "ms";
            to.WriteLine($"leg\tmethod\town {unit} a frame\twhole {unit} a frame\tcalls a frame");
            foreach (int which in methods.Keys.OrderBy(k => k))
            {
                int frames = Mathf.Max(1, Frames.Count(f => f.leg == which));
                (long[] own, long[] whole, long[] calls) = methods[which];
                foreach (int k in Enumerable.Range(0, MethodClock.Names.Count).Where(k => calls[k] > 0).OrderByDescending(k => own[k]))
                {
                    to.WriteLine(string.Join("\t", Legs[which], MethodClock.Names[k], (own[k] * MethodClock.Unit / frames).ToString("0.00000", plain), (whole[k] * MethodClock.Unit / frames).ToString("0.00000", plain), (calls[k] / (double)frames).ToString("0.000", plain)));
                }
            }
        }
    }
}
