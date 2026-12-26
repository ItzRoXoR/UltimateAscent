using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.Jobs;
using UnityEngine.LowLevel;
using Object = UnityEngine.Object;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// The engine's own marks of what has changed: each tree of objects (all below one object of the scene) says which of the engine's parts still have to
/// look through it, and each object in it which of them it has changed for. Looked at right before those parts do so.
/// </summary>
internal sealed partial class Runner
{
    /// <summary>What a transform is to a job: its tree in the engine's memory, and its place in there.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct InTree
    {
        public long Tree;
        public int Place;
    }

    private struct WhichTree : IJobParallelForTransform
    {
        public NativeArray<InTree> Found;

        public void Execute(int index, TransformAccess transform) => Found[index] = UnsafeUtility.As<TransformAccess, InTree>(ref transform);
    }

    private static InTree[] InTrees(Transform[] all)
    {
        TransformAccessArray access = new TransformAccessArray(all);
        NativeArray<InTree> found = new NativeArray<InTree>(all.Length, Allocator.TempJob);
        try
        {
            IJobParallelForTransformExtensions.EarlyJobInit<WhichTree>();
            new WhichTree { Found = found }.ScheduleReadOnly(access, 64).Complete();
            return found.ToArray();
        }
        finally
        {
            found.Dispose();
            access.Dispose();
        }
    }

    // (Read from the engine's code that goes through a tree: how many there are to go through, for whom something has changed, and for whom each has.)
    private static unsafe int ManyIn(long tree) => *(int*)(tree + 16);
    private static unsafe ulong PendingIn(long tree) => *(ulong*)(tree + 64);
    private static unsafe ulong ChangedAt(long tree, int place) => (*(ulong**)(tree + 72))[place];

    /// <summary>(Nobody ever looks through the trees for this one: all of them have changed for it ever since they were made.)</summary>
    private const ulong Always = 1UL << 3;

    private sealed class Pending
    {
        internal int Frames, Many, Changed;
        internal ulong For;
        internal readonly Dictionary<int, int> Places = new Dictionary<int, int>();
    }

    private static PlayerLoopSystem With(PlayerLoopSystem stage, Func<string, Action> before)
    {
        if (stage.subSystemList == null)
        {
            return stage;
        }
        List<PlayerLoopSystem> steps = new List<PlayerLoopSystem>();
        foreach (PlayerLoopSystem step in stage.subSystemList)
        {
            Action first = step.type != null ? before(step.type.Name) : null;
            if (first != null)
            {
                steps.Add(new PlayerLoopSystem { type = typeof(WhichTree), updateDelegate = new PlayerLoopSystem.UpdateFunction(first) });
            }
            steps.Add(With(step, before));
        }
        stage.subSystemList = steps.ToArray();
        return stage;
    }

    /// <summary>Which trees the engine's parts have to go through in a frame, how big they are, and what has changed in the big ones.</summary>
    private IEnumerator WhatIsPending(string where)
    {
        const int frames = 20;
        string[] stages = { "PhysicsFixedUpdate", "PhysicsUpdate", "UpdateAllRenderers", "GPUResidentDrawer", "UpdateAudio" };
        Dictionary<string, Dictionary<Transform, Pending>> all = stages.ToDictionary(s => s, _ => new Dictionary<Transform, Pending>());
        Dictionary<string, int> looked = stages.ToDictionary(s => s, _ => 0);
        Dictionary<string, Dictionary<int, long>> byPart = stages.ToDictionary(s => s, _ => new Dictionary<int, long>());
        string wrong = null;
        bool on = true;

        // (The big one first: does what is read there make sense?)
        Transform[] trees = AllTrees().ToArray();
        Transform biggest = trees.OrderByDescending(r => r.hierarchyCount).First();
        InTree big = InTrees(new[] { biggest })[0];
        Info($"pending: {where}", $"'{biggest.name}' has {biggest.hierarchyCount} objects (room for {biggest.hierarchyCapacity}); the engine goes through {ManyIn(big.Tree)}; it is at {big.Place} itself");
        if (ManyIn(big.Tree) != biggest.hierarchyCount && ManyIn(big.Tree) != biggest.hierarchyCapacity)
        {
            yield break;
        }

        void Look(string stage)
        {
            if (!on || wrong != null)
            {
                return;
            }
            try
            {
                Transform[] roots = AllRoots();
                InTree[] at = InTrees(roots);
                looked[stage]++;
                for (int i = 0; i < roots.Length; i++)
                {
                    ulong pending = PendingIn(at[i].Tree) & ~Always;
                    if (pending == 0)
                    {
                        continue;
                    }
                    int many = ManyIn(at[i].Tree);
                    if (!all[stage].TryGetValue(roots[i], out Pending one))
                    {
                        all[stage][roots[i]] = one = new Pending();
                    }
                    one.Frames++;
                    one.Many = many;
                    one.For |= pending;
                    for (int bit = 0; bit < 64; bit++)
                    {
                        if ((pending >> bit & 1) != 0)
                        {
                            byPart[stage][bit] = (byPart[stage].TryGetValue(bit, out long now) ? now : 0) + many;
                        }
                    }
                    for (int p = 0; p < many; p++)
                    {
                        if ((ChangedAt(at[i].Tree, p) & ~Always) != 0)
                        {
                            one.Changed++;
                            one.Places[p] = (one.Places.TryGetValue(p, out int now) ? now : 0) + 1;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                wrong = ex.ToString();
            }
        }

        PlayerLoopSystem before = PlayerLoop.GetCurrentPlayerLoop();
        PlayerLoop.SetPlayerLoop(With(before, name => stages.Contains(name) ? () => Look(name) : (Action)null));
        yield return FramesPass(frames);
        on = false;
        PlayerLoop.SetPlayerLoop(before);
        yield return null;
        if (wrong != null)
        {
            Info($"pending: {where}", "could not be looked at: " + wrong);
            yield break;
        }
        foreach (string stage in stages)
        {
            int times = Math.Max(1, looked[stage]);
            List<KeyValuePair<Transform, Pending>> rows = all[stage].Where(p => p.Key != null).OrderByDescending(p => (long)p.Value.Many * p.Value.Frames).ToList();
            Info($"pending: {where}, before {stage}", $"looked at {looked[stage]} times; {rows.Sum(r => r.Value.Frames) / (float)times:0.0} trees with {rows.Sum(r => (long)r.Value.Many * r.Value.Frames) / times} objects each time; for each of the engine's parts: "
                + string.Join(", ", byPart[stage].OrderByDescending(b => b.Value).Take(8).Select(b => $"[{b.Key}] {b.Value / times}"))
                + "; the biggest: " + string.Join("; ", rows.Take(3).Select(r => $"'{r.Key.name}' {r.Value.Many} in {r.Value.Frames}, {r.Value.Changed / (float)r.Value.Frames:0.0} changed, for {string.Join("+", Enumerable.Range(0, 64).Where(b => (r.Value.For >> b & 1) != 0))}")));
        }

        // What has changed in the big ones.
        foreach (Transform root in all.Values.SelectMany(a => a.Keys).Where(r => r != null && r.hierarchyCount >= 5000).Distinct().OrderByDescending(r => r.hierarchyCount).Take(2).ToList())
        {
            Transform[] inside = root.GetComponentsInChildren<Transform>(true);
            InTree[] at = InTrees(inside);
            Dictionary<int, Transform> places = new Dictionary<int, Transform>();
            for (int i = 0; i < inside.Length; i++)
            {
                places[at[i].Place] = inside[i];
            }
            foreach (string stage in stages.Where(s => all[s].ContainsKey(root)))
            {
                Pending one = all[stage][root];
                Info($"pending: {where}, '{root.name}' before {stage}", $"{one.Places.Count} different ones: "
                    + string.Join("; ", one.Places.Where(p => places.ContainsKey(p.Key)).GroupBy(p => MoveWatch.Owner(places[p.Key])).OrderByDescending(g => g.Sum(p => p.Value)).Take(4)
                        .Select(g => $"{g.Count()}x {g.Key}, {g.Sum(p => p.Value) / (float)one.Frames:0.0} a frame ({WayTo(places[g.First().Key])})")));
            }
        }
    }

    private static readonly List<GameObject> rootsHere = new List<GameObject>();
    private static GameObject staysHere;

    /// <summary>All trees of all scenes, quickly.</summary>
    private static Transform[] AllRoots()
    {
        List<Transform> roots = new List<Transform>();
        for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
        {
            UnityEngine.SceneManagement.SceneManager.GetSceneAt(i).GetRootGameObjects(rootsHere);
            roots.AddRange(rootsHere.Select(o => o.transform));
        }
        if (staysHere == null)
        {
            staysHere = new GameObject("UltimateAscent SmokeTest Stays");
            Object.DontDestroyOnLoad(staysHere);
        }
        staysHere.scene.GetRootGameObjects(rootsHere);
        roots.AddRange(rootsHere.Select(o => o.transform));
        return roots.ToArray();
    }

    private static int SizeOf(ParticleSystemVertexStream stream)
    {
        string name = stream.ToString();
        switch (name)
        {
            case "Position":
            case "Normal":
            case "Center":
            case "Rotation3D":
            case "RotationSpeed3D":
            case "Velocity":
            case "MeshAxisOfRotation":
                return 12;
            case "Tangent":
                return 16;
            case "Color":
                return 4;
            case "UV":
            case "UV2":
            case "UV3":
            case "UV4":
                return 8;
        }
        return name.EndsWith("XYZW") ? 16 : name.EndsWith("XYZ") ? 12 : name.EndsWith("XY") ? 8 : 4;
    }

    /// <summary>
    /// The points of all clouds of particles in view go into one piece of the graphics card's memory a frame, and more than 1 MB of them has to be asked of
    /// Windows anew each time.
    /// </summary>
    private void CloudBytes(string where)
    {
        List<ParticleSystemVertexStream> streams = new List<ParticleSystemVertexStream>();
        List<(string kind, int many, long bytes)> rows = new List<(string, int, long)>();
        System.Reflection.FieldInfo counts = HarmonyLib.AccessTools.Field(typeof(ParticleSystem.Trails), "positionCounts");
        foreach (ParticleSystemRenderer drawn in FindObjectsByType<ParticleSystemRenderer>(FindObjectsSortMode.None).Where(r => r.enabled && r.isVisible && !r.forceRenderingOff && r.renderMode != ParticleSystemRenderMode.None))
        {
            int many = drawn.GetComponent<ParticleSystem>().particleCount;
            streams.Clear();
            drawn.GetActiveVertexStreams(streams);
            int each = streams.Sum(SizeOf);
            bool mesh = drawn.renderMode == ParticleSystemRenderMode.Mesh;
            string what = $"'{WayTo(drawn.transform, 4)}' ({(mesh ? "models" : each + " bytes a point")}: {string.Join("+", streams)}; {(drawn.sharedMaterial != null ? drawn.sharedMaterial.name + ", " + drawn.sharedMaterial.shader.name : "no look")})";
            rows.Add((what, many, mesh ? 0 : 4L * ((many + 3) & ~3) * each));
            ParticleSystem cloud = drawn.GetComponent<ParticleSystem>();
            if (cloud.trails.enabled && many > 0)
            {
                // (Two for each point of a trail.)
                int points = ((List<int>)counts.GetValue(cloud.GetTrails())).Sum();
                streams.Clear();
                drawn.GetActiveTrailVertexStreams(streams);
                rows.Add(($"'{WayTo(drawn.transform, 4)}', its trails ({(drawn.trailMaterial != null ? drawn.trailMaterial.name + ", " + drawn.trailMaterial.shader.name : "no look")}; {cloud.main.maxParticles} at most, one of {cloud.trails.ratio:0.##}, a point every {cloud.trails.minVertexDistance}, {streams.Sum(SizeOf)} bytes each)", points, 2L * points * streams.Sum(SizeOf)));
            }
        }
        Info($"clouds: {where}", $"{rows.Count} in view, {rows.Sum(r => r.many)} particles, {rows.Sum(r => r.bytes) / 1024} KB of points: "
            + string.Join("; ", rows.GroupBy(r => r.kind).OrderByDescending(g => g.Sum(r => r.bytes)).Take(9).Select(g => $"{g.Count()}x {g.Key} {g.Sum(r => r.many)} particles, {g.Sum(r => r.bytes) / 1024} KB")));
    }
}
