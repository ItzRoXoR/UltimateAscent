using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using TMPro;
using UltimateAscent.Core;
using UltimateAscent.Features;
using Unity.Collections;
using UnityEngine;
using Object = UnityEngine.Object;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// What the engine's drawer has to take in anew in a frame: the looks, the models and the things that were changed, and how many moved.
/// For a single changed model it goes through everything there is on the mountain.
/// </summary>
[HarmonyPatch]
internal static class DrawerNews
{
    internal static bool On;
    internal static int Frames, WithModels, WithLooks, WithThings;
    internal static long Moved, Groups;
    internal static readonly Dictionary<int, int> Models = new Dictionary<int, int>(), Looks = new Dictionary<int, int>(), Things = new Dictionary<int, int>();

    private static MethodBase TargetMethod() => AccessTools.Method(AccessTools.TypeByName("UnityEngine.Rendering.GPUResidentDrawer"), "ProcessRendererMaterialAndMeshChanges");

    private static void Prefix(NativeArray<EntityId> excludedRenderers, NativeArray<EntityId> changedMaterials, NativeArray<EntityId> changedMeshes)
    {
        if (!On)
        {
            return;
        }
        Frames++;
        WithModels += changedMeshes.Length > 0 ? 1 : 0;
        WithLooks += changedMaterials.Length > 0 ? 1 : 0;
        WithThings += excludedRenderers.Length > 0 ? 1 : 0;
        Count(changedMeshes, Models);
        Count(changedMaterials, Looks);
        Count(excludedRenderers, Things);
    }

    private static void Count(NativeArray<EntityId> of, Dictionary<int, int> into)
    {
        for (int i = 0; i < of.Length; i++)
        {
            int id = of[i];
            into.TryGetValue(id, out int before);
            into[id] = before + 1;
        }
    }

    internal static void Begin()
    {
        Frames = WithModels = WithLooks = WithThings = 0;
        Moved = Groups = 0;
        Models.Clear();
        Looks.Clear();
        Things.Clear();
        On = true;
    }
}

/// <summary>How many of the things drawn moved.</summary>
[HarmonyPatch]
internal static class DrawerMoves
{
    private static MethodBase TargetMethod() => AccessTools.Method(AccessTools.TypeByName("UnityEngine.Rendering.GPUResidentDrawer"), "TransformInstances");

    private static void Prefix(NativeArray<Matrix4x4> localToWorldMatrices)
    {
        if (DrawerNews.On)
        {
            DrawerNews.Moved += localToWorldMatrices.Length;
        }
    }
}

/// <summary>What each part of the drawer's work before the picture takes.</summary>
[HarmonyPatch]
internal static class DrawerClock
{
    internal static readonly Dictionary<string, long> Ticks = new Dictionary<string, long>();

    private static IEnumerable<MethodBase> TargetMethods()
    {
        System.Type drawer = AccessTools.TypeByName("UnityEngine.Rendering.GPUResidentDrawer"), batches = AccessTools.TypeByName("UnityEngine.Rendering.RenderersBatchersContext"), batcher = AccessTools.TypeByName("UnityEngine.Rendering.GPUResidentBatcher");
        foreach (string name in new[] { "PostPostLateUpdate", "ProcessLODGroups", "ProcessCameras", "ProcessRenderers", "ProcessRendererMaterialAndMeshChanges", "TransformInstances", "OnBeginContextRendering", "OnEndContextRendering" })
        {
            yield return AccessTools.Method(drawer, name);
        }
        foreach (string name in new[] { "UpdateAmbientProbeAndGpuBuffer", "UpdateInstanceMotions" })
        {
            yield return AccessTools.Method(batches, name);
        }
        yield return AccessTools.Method(batcher, "UpdateFrame");
    }

    private static void Prefix(out long __state) => __state = Stopwatch.GetTimestamp();

    private static void Postfix(long __state, MethodBase __originalMethod)
    {
        if (DrawerNews.On)
        {
            Ticks.TryGetValue(__originalMethod.Name, out long before);
            Ticks[__originalMethod.Name] = before + Stopwatch.GetTimestamp() - __state;
        }
    }
}

internal sealed partial class Runner
{
    /// <summary>Told once at a spot: what the drawer took in anew in 200 frames, and which solid things without a body of their own moved.</summary>
    private IEnumerator WhatIsNew(string where)
    {
        DrawerClock.Ticks.Clear();
        DrawerNews.Begin();
        for (int i = 0; i < 200; i++)
        {
            yield return null;
        }
        DrawerNews.On = false;
        int frames = Mathf.Max(1, DrawerNews.Frames);
        Dictionary<int, string> users = new Dictionary<int, string>();
        foreach (MeshFilter filter in FindObjectsByType<MeshFilter>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (filter.sharedMesh != null && DrawerNews.Models.ContainsKey(filter.sharedMesh.GetInstanceID()))
            {
                users[filter.sharedMesh.GetInstanceID()] = MoveWatch.Owner(filter.transform);
            }
        }
        foreach (TMP_Text text in FindObjectsByType<TMP_Text>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (text.mesh != null && DrawerNews.Models.ContainsKey(text.mesh.GetInstanceID()))
            {
                users[text.mesh.GetInstanceID()] = $"the text '{text.name}' ({text.text}) of {MoveWatch.Owner(text.transform)}";
            }
        }
        foreach (Renderer renderer in FindObjectsByType<Renderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            foreach (Material look in renderer.sharedMaterials)
            {
                if (look != null && DrawerNews.Looks.ContainsKey(look.GetInstanceID()) && !users.ContainsKey(look.GetInstanceID()))
                {
                    users[look.GetInstanceID()] = MoveWatch.Owner(renderer.transform);
                }
            }
        }
        string Told(Dictionary<int, int> of) => string.Join("; ", of.OrderByDescending(m => m.Value).Take(25).Select(m =>
        {
            Object thing = Resources.InstanceIDToObject(m.Key);
            string name = thing == null ? "gone" : thing is Component part ? $"'{part.name}' of {MoveWatch.Owner(part.transform)}" : $"{thing.GetType().Name} '{thing.name}'";
            return $"{name}{(users.TryGetValue(m.Key, out string user) ? $" (on {user})" : "")} in {m.Value * 100 / frames} %";
        }));
        double perFrame = 1000.0 / Stopwatch.Frequency / frames;
        Info($"news: {where}: the drawer, a frame", $"{frames} frames: {(double)DrawerNews.Moved / frames:0} things moved; models changed in {DrawerNews.WithModels * 100 / frames} % of them ({DrawerNews.Models.Count} models), looks in {DrawerNews.WithLooks * 100 / frames} % ({DrawerNews.Looks.Count}, {DrawerNews.Looks.Values.Sum() / (double)frames:0.0} a frame), things in {DrawerNews.WithThings * 100 / frames} % ({DrawerNews.Things.Count}, {DrawerNews.Things.Values.Sum() / (double)frames:0.0} a frame); "
            + "ms: " + string.Join(", ", DrawerClock.Ticks.OrderByDescending(t => t.Value).Select(t => $"{t.Key} {t.Value * perFrame:0.000}")));
        Info($"news: {where}: models changed", Told(DrawerNews.Models));
        Info($"news: {where}: looks changed", Told(DrawerNews.Looks));
        Info($"news: {where}: things changed", Told(DrawerNews.Things));

        yield return SolidsThatMove(where);
        Rigidbody[] bodies = FindObjectsByType<Rigidbody>(FindObjectsSortMode.None);
        Info($"news: {where}: bodies", $"{bodies.Length}, awake {bodies.Count(b => !b.IsSleeping() && !b.isKinematic)}, moved by hand and awake {bodies.Count(b => b.isKinematic && !b.IsSleeping())}: "
            + string.Join("; ", bodies.Where(b => !b.IsSleeping()).GroupBy(b => $"{(b.isKinematic ? "by hand " : "")}{MoveWatch.Owner(b.transform)}").OrderByDescending(g => g.Count()).Take(20).Select(g => $"{g.Count()}x {g.Key}")));
    }

    private readonly HashSet<Collider> movingSolids = new HashSet<Collider>();

    /// <summary>Solid things without a body of their own: one that moves has the physics' tree of all that stands still built anew.</summary>
    private IEnumerator SolidsThatMove(string where)
    {
        movingSolids.Clear();
        Collider[] solid = FindObjectsByType<Collider>(FindObjectsSortMode.None).Where(c => c.enabled && c.attachedRigidbody == null).ToArray();
        Matrix4x4[] lay = solid.Select(c => c.transform.localToWorldMatrix).ToArray();
        Dictionary<string, int> moved = new Dictionary<string, int>();
        int looks = 0;
        for (; looks < 12; looks++)
        {
            yield return new WaitForFixedUpdate();
            yield return null;
            for (int i = 0; i < solid.Length; i++)
            {
                if (solid[i] == null)
                {
                    continue;
                }
                Matrix4x4 now = solid[i].transform.localToWorldMatrix;
                if (now != lay[i])
                {
                    lay[i] = now;
                    movingSolids.Add(solid[i]);
                    string who = $"{(solid[i].isTrigger ? "trigger" : "solid")} '{solid[i].name}' of {MoveWatch.Owner(solid[i].transform)}";
                    moved.TryGetValue(who, out int before);
                    moved[who] = before + 1;
                }
            }
        }
        Info($"news: {where}: solid things without a body that moved", $"of {solid.Length} there: " + string.Join("; ", moved.OrderByDescending(m => m.Value).Take(25).Select(m => $"{m.Key} {(double)m.Value / looks:0.0} a look")));
    }
}
