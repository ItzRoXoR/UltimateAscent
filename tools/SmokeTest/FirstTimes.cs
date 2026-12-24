using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// "flyfirst": what a thing costs the first time and later: every object the network library makes (by its name), every sound
/// that is played (was its data there already?), every eruption; and what it takes to have the mod's own methods translated
/// ("flyjit": all of them at once, at the airport, to see which of the first times were only that).
/// </summary>
internal static class FirstTimes
{
    internal static bool On;

    private sealed class Kind
    {
        internal int count;
        internal double first, rest, worst;
        internal string note = "";
    }

    private static readonly Dictionary<string, Kind> kinds = new Dictionary<string, Kind>();
    private static readonly double ToMs = 1000.0 / Stopwatch.Frequency;

    private static void Add(string name, long began, string note = "")
    {
        double ms = (Stopwatch.GetTimestamp() - began) * ToMs;
        if (!kinds.TryGetValue(name, out Kind kind))
        {
            kinds[name] = kind = new Kind { first = ms, note = note };
        }
        else
        {
            kind.rest += ms;
        }
        kind.count++;
        kind.worst = Math.Max(kind.worst, ms);
    }

    internal static IEnumerable<string> Dearest(int most) => kinds.OrderByDescending(p => p.Value.worst).Take(most)
        .Select(p => $"{p.Key}: first {p.Value.first:0.0} ms, then {(p.Value.count > 1 ? $"{p.Value.rest / (p.Value.count - 1):0.00} ms on average over {p.Value.count - 1} (at most {p.Value.worst:0.0})" : "never again")}{(p.Value.note != "" ? $"; {p.Value.note}" : "")}");

    internal static void Clear() => kinds.Clear();

    internal static void Patch(Harmony harmony)
    {
        On = true;
        foreach (Type type in new[] { typeof(Made), typeof(Heard), typeof(Erupts), typeof(Loaded) })
        {
            harmony.CreateClassProcessor(type).Patch();
        }
    }

    /// <summary>Translates every method of an assembly now; how many, and how long it took.</summary>
    internal static string Translate(Assembly assembly)
    {
        Stopwatch watch = Stopwatch.StartNew();
        int count = 0, refused = 0;
        double worst = 0.0;
        string slowest = "";
        foreach (Type type in AccessTools.GetTypesFromAssembly(assembly))
        {
            if (type.ContainsGenericParameters)
            {
                continue;
            }
            const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            foreach (MethodBase method in type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all & ~BindingFlags.Static)))
            {
                if (method.IsAbstract || method.ContainsGenericParameters || method.GetMethodBody() == null)
                {
                    continue;
                }
                double before = watch.Elapsed.TotalMilliseconds;
                try
                {
                    method.MethodHandle.GetFunctionPointer();
                    count++;
                }
                catch (Exception)
                {
                    refused++;
                }
                double took = watch.Elapsed.TotalMilliseconds - before;
                if (took > worst)
                {
                    worst = took;
                    slowest = $"{type.Name}.{method.Name}";
                }
            }
        }
        return $"{assembly.GetName().Name}: {count} methods in {watch.Elapsed.TotalMilliseconds:0} ms ({refused} refused), the slowest {slowest} {worst:0.0} ms";
    }

    [HarmonyPatch(typeof(Photon.Pun.DefaultPool), "Instantiate")]
    private static class Made
    {
        [HarmonyPriority(Priority.First)]
        private static void Prefix(out long __state) => __state = Stopwatch.GetTimestamp();

        [HarmonyPriority(Priority.Last)]
        private static void Postfix(string prefabId, long __state) => Add("made " + prefabId, __state);
    }

    [HarmonyPatch(typeof(SFX_Player.SFX_Source), nameof(SFX_Player.SFX_Source.StartPlaying))]
    private static class Heard
    {
        private static void Prefix(SFX_Player.SFX_Source __instance, out (long began, string note) __state)
        {
            AudioClip clip = __instance.source.clip;
            string note = clip != null ? $"{clip.loadState}, {clip.loadType}, loaded with its asset {clip.preloadAudioData}, {clip.length:0.0} s, {clip.channels} channel(s), {clip.frequency} Hz" : "";
            __state = (Stopwatch.GetTimestamp(), note);
        }

        private static void Postfix(SFX_Player.SFX_Source __instance, (long began, string note) __state) =>
            Add("sound " + (__instance.source.clip != null ? __instance.source.clip.name : "none"), __state.began, __state.note);
    }

    [HarmonyPatch(typeof(EruptionSpawner), nameof(EruptionSpawner.RPCA_SpawnEruption))]
    private static class Erupts
    {
        [HarmonyPriority(Priority.First)]
        private static void Prefix(out long __state) => __state = Stopwatch.GetTimestamp();

        [HarmonyPriority(Priority.Last)]
        private static void Postfix(long __state) => Add("an eruption", __state);
    }

    [HarmonyPatch(typeof(Resources), nameof(Resources.Load), typeof(string), typeof(Type))]
    private static class Loaded
    {
        private static void Prefix(out long __state) => __state = Stopwatch.GetTimestamp();

        private static void Postfix(string path, long __state) => Add("loaded " + path, __state);
    }
}
