using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UltimateAscent.Core;
using UltimateAscent.Features;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// How long the mod takes to lay its things out as a part of the map begins: the crabs, snakes, goats, stones and sticks,
/// the extra nests, the Gloom's Hot Dogs, the Citadel corridor's traps, the Caldera's last stretch. Most are done in one
/// frame, so a long one stops the game for a moment; the searches for places take a little of many (see Piecemeal), each
/// step told with the part of it that was under way.
/// </summary>
[HarmonyPatch]
internal static class LayoutTimes
{
    internal static readonly List<(string what, double ms)> Seen = new List<(string, double)>();

    /// <summary>The memory each asked the game for, in bytes (not counted where the game cleaned up its memory meanwhile).</summary>
    internal static readonly Dictionary<string, long> Asked = new Dictionary<string, long>();

    private static readonly (Type type, string method)[] Layouts =
    {
        (typeof(CrabSpawner), nameof(CrabSpawner.TrySpawnItems)),
        (typeof(SnakeSpawner), nameof(SnakeSpawner.TrySpawnItems)),
        (typeof(GoatSpawner), nameof(GoatSpawner.TrySpawnItems)),
        (typeof(GroundItemSpawner), nameof(GroundItemSpawner.TrySpawnItems)),
        (typeof(Piecemeal), "Tick"),
        (typeof(MoreNests), "Biomes"),
        (typeof(GloomFood), "AddHotDogs"),
        (typeof(CitadelCorridor), "Place"),
        (typeof(CalderaPathEruptions), "Build"),
    };

    private static IEnumerable<MethodBase> TargetMethods() => Layouts.Select(l => (MethodBase)AccessTools.Method(l.type, l.method)).Where(m => m != null);

    /// <summary>The search a step belongs to, and its part under way (an iterator's class is named after its method: "&lt;Places&gt;d__1").</summary>
    private static string Search()
    {
        // (Busy too while the next part of the map is on its way, with none waiting yet.)
        if (Piecemeal.searches.Count == 0)
        {
            return null;
        }
        Piecemeal.Search first = Piecemeal.searches.Peek();
        return $"{first.what}, {(first.parts.Count > 0 ? first.parts.Peek().GetType().Name.TrimStart('<').Split('>')[0] : "done")}";
    }

    private const string Collected = " (the memory cleaned up meanwhile)";

    private static void Prefix(MethodBase __originalMethod, out (long at, string what, int collections, long used) __state)
    {
        string what = __originalMethod.DeclaringType == typeof(Piecemeal) ? Search() : $"{__originalMethod.DeclaringType?.Name}.{__originalMethod.Name}";
        __state = (0L, what, GC.CollectionCount(0), UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong());
        __state.at = Stopwatch.GetTimestamp();
    }

    private static Exception Finalizer((long at, string what, int collections, long used) __state, Exception __exception)
    {
        double ms = (Stopwatch.GetTimestamp() - __state.at) * 1000.0 / Stopwatch.Frequency;
        if (__state.what != null && GC.CollectionCount(0) == __state.collections)
        {
            Asked[__state.what] = (Asked.TryGetValue(__state.what, out long before) ? before : 0L) + Math.Max(0L, UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong() - __state.used);
        }
        if (ms >= 1.0 && __state.what != null)
        {
            Seen.Add((__state.what + (GC.CollectionCount(0) != __state.collections ? Collected : ""), ms));
        }
        return __exception;
    }

    /// <summary>How long each frame's step of a search took ("the snakes"), those left out in which the game cleaned up its memory (which it does every so often, whoever is at work).</summary>
    internal static List<double> StepsOf(string search) => Seen.Where(s => s.what.StartsWith(search + ",", StringComparison.Ordinal) && !s.what.EndsWith(Collected, StringComparison.Ordinal)).Select(s => s.ms).ToList();

    /// <summary>What asked for a megabyte of memory or more.</summary>
    internal static string Memory() => string.Join(", ", Asked.Where(a => a.Value >= 1048576).OrderByDescending(a => a.Value).Select(a => $"{a.Key} {a.Value / 1048576.0:0} MB"));

    /// <summary>The layouts so far, the one that held the game up longest first.</summary>
    internal static string Report() => Seen.Count == 0 ? "none longer than 1 ms" : string.Join(", ", Seen.GroupBy(s => s.what).OrderByDescending(g => g.Max(s => s.ms))
        .Select(g => $"{g.Key} {string.Join("/", g.OrderByDescending(s => s.ms).Take(4).Select(s => s.ms.ToString("0")))} ms" + (g.Count() > 4 ? $" ({g.Count()} times, {g.Sum(s => s.ms):0} ms in all)" : "")));
}
