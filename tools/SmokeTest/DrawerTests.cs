using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UltimateAscent.Core;
using UltimateAscent.Features;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using Zorro.Core;
using Object = UnityEngine.Object;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// The engine's drawer (its GPU Resident Drawer) draws all things of the same model and look at once, if it takes them; every other thing is
/// drawn by itself. Which it took, and what keeps the others out of it.
/// </summary>
internal sealed partial class Runner
{
    private static InstanceHandle PlaceInDrawer(Renderer r) => GPUResidentDrawer.s_Instance.m_BatchersContext.GetRendererInstanceHandle(r.GetInstanceID());

    private static bool DrawnTogether(Renderer r) => PlaceInDrawer(r).valid;

    private static readonly PropertyInfo mayBeTaken = AccessTools.Property(typeof(Renderer), "allowGPUDrivenRendering");

    private static Mesh ShapeOf(Renderer r) => r.TryGetComponent(out MeshFilter filter) ? filter.sharedMesh : null;

    /// <summary>Which of these looks the drawer takes, by the engine's own word.</summary>
    private static bool[] LooksTaken(IReadOnlyList<Material> looks)
    {
        Type packed = AccessTools.TypeByName("UnityEngine.Rendering.GPUDrivenPackedMaterialData");
        NativeArray<EntityId> asked = new NativeArray<EntityId>(looks.Count, Allocator.Temp), refused = new NativeArray<EntityId>(looks.Count, Allocator.Temp), taken = new NativeArray<EntityId>(looks.Count, Allocator.Temp);
        for (int i = 0; i < looks.Count; i++)
        {
            asked[i] = looks[i].GetInstanceID();
        }
        object kinds = Activator.CreateInstance(typeof(NativeArray<>).MakeGenericType(packed), looks.Count, Allocator.Temp, NativeArrayOptions.ClearMemory);
        int many = (int)AccessTools.Method(AccessTools.TypeByName("UnityEngine.Rendering.GPUDrivenProcessor"), "ClassifyMaterials").Invoke(null, new object[] { asked, refused, taken, kinds });
        HashSet<int> without = new HashSet<int>();
        for (int i = 0; i < many; i++)
        {
            int id = refused[i];
            without.Add(id);
        }
        return looks.Select(l => !without.Contains(l.GetInstanceID())).ToArray();
    }

    private static string Described(Material look) => $"'{look.name}' ({look.shader.name}, queue {look.renderQueue}, instancing {(look.enableInstancing ? "on" : "off")}, with {(look.enabledKeywords.Length == 0 ? "nothing" : string.Join(" ", look.enabledKeywords.Select(k => k.name)))})";

    private void WhoIsDrawnTogether(string where)
    {
        if (GPUResidentDrawer.s_Instance == null)
        {
            Info($"drawer: {where}", "not at work");
            return;
        }
        List<MeshRenderer> drawn = DrawnFromHere(out Vector3 _, out float _).OfType<MeshRenderer>().Where(r => ShapeOf(r) != null).ToList();
        Dictionary<MeshRenderer, InstanceHandle> places = drawn.ToDictionary(r => r, r => PlaceInDrawer(r));
        string Shaders(MeshRenderer r) => string.Join(" + ", r.sharedMaterials.Where(l => l != null).Select(l => l.shader.name).Distinct());
        string By<T>(IEnumerable<MeshRenderer> of, Func<MeshRenderer, T> what) => string.Join(", ", of.GroupBy(what).OrderByDescending(g => g.Count()).Take(6).Select(g => $"{g.Count()}x {g.Key}"));
        foreach (bool together in new[] { true, false })
        {
            List<MeshRenderer> these = drawn.Where(r => places[r].valid == together).ToList();
            Info($"drawer: {where}: drawn {(together ? "together" : "one by one")}", $"{these.Count} things with {these.Sum(r => r.sharedMaterials.Length)} parts: "
                + string.Join("; ", these.GroupBy(Shaders).OrderByDescending(g => g.Count()).Take(16).Select(g => $"{g.Count()}x {g.Key} ({g.Select(ShapeOf).Distinct().Count()} models)")));
            Info($"drawer: {where}: ...of them", $"with settings of their own {these.Count(r => r.HasPropertyBlock())}, in a static batch {these.Count(r => r.isPartOfStaticBatch)}, not to be taken {(mayBeTaken == null ? "?" : these.Count(r => !(bool)mayBeTaken.GetValue(r)).ToString())}; "
                + $"layers {By(these, r => LayerMask.LayerToName(r.gameObject.layer))}; light probes {By(these, r => r.lightProbeUsage)}; reflections {By(these, r => r.reflectionProbeUsage)}; lightmaps {By(these, r => r.lightmapIndex)}; shadows {By(these, r => r.shadowCastingMode)}; "
                + $"in a group of coarser models {these.Count(r => r.GetComponentInParent<LODGroup>() != null)}; motion {By(these, r => r.motionVectorGenerationMode)}; sorted {By(these, r => $"{r.sortingLayerID}/{r.sortingOrder}")}; mirrored {these.Count(r => r.localToWorldMatrix.determinant < 0f)}");
        }

        // What it has in its list, and what of that is in view: one draw for each, in each step of the picture.
        CPUDrawInstanceData list = GPUResidentDrawer.s_Instance.m_Batcher.m_InstanceCullingBatcher.m_DrawInstanceData;
        Dictionary<int, MeshRenderer> inView = new Dictionary<int, MeshRenderer>();
        foreach (KeyValuePair<MeshRenderer, InstanceHandle> one in places.Where(p => p.Value.valid))
        {
            inView[one.Value.index] = one.Key;
        }
        Dictionary<DrawKey, (int many, MeshRenderer who)> kinds = new Dictionary<DrawKey, (int, MeshRenderer)>();
        NativeList<DrawInstance> all = list.drawInstances;
        for (int i = 0; i < all.Length; i++)
        {
            if (inView.TryGetValue(all[i].instanceIndex, out MeshRenderer who))
            {
                kinds.TryGetValue(all[i].key, out var known);
                kinds[all[i].key] = (known.many + 1, who);
            }
        }
        Info($"drawer: {where}: its list", $"{all.Length} parts of {list.drawBatches.Length} kinds in {list.drawRanges.Length} ranges; in view {kinds.Values.Sum(k => k.many)} parts of {kinds.Count} kinds, {kinds.Count(k => k.Value.many == 1)} of them there once: "
            + string.Join("; ", kinds.OrderByDescending(k => k.Value.many).Take(12).Select(k => $"{k.Value.many}x {ShapeOf(k.Value.who).name}")));

        List<Material> looks = drawn.SelectMany(r => r.sharedMaterials).Where(l => l != null).Distinct().ToList();
        bool[] taken = LooksTaken(looks);
        Info($"drawer: {where}: looks it takes", $"{taken.Count(t => t)} of {looks.Count}: {string.Join("; ", looks.Where((_, i) => taken[i]).GroupBy(l => l.shader.name).OrderByDescending(g => g.Count()).Take(20).Select(g => $"{g.Count()}x {g.Key}"))}");
        Info($"drawer: {where}: looks it refuses", $"{taken.Count(t => !t)}: {string.Join("; ", looks.Where((_, i) => !taken[i]).OrderBy(l => l.shader.name).Take(40).Select(Described))}");
    }

    /// <summary>A thing that is drawn by itself, and what has to be different about it for the drawer to take it.</summary>
    private IEnumerator WhyAlone(string where)
    {
        if (GPUResidentDrawer.s_Instance == null)
        {
            yield break;
        }
        List<MeshRenderer> drawn = DrawnFromHere(out Vector3 eye, out float _).OfType<MeshRenderer>().Where(r => ShapeOf(r) != null && !r.HasPropertyBlock() && r.sharedMaterials.All(l => l != null)).ToList();
        ILookup<bool, MeshRenderer> sides = drawn.ToLookup(r => DrawnTogether(r));
        MeshRenderer other = sides[true].GroupBy(ShapeOf).OrderByDescending(g => g.Count()).FirstOrDefault()?.First();
        HashSet<Shader> told = new HashSet<Shader>();
        foreach (IGrouping<Mesh, MeshRenderer> kind in sides[false].GroupBy(ShapeOf).OrderByDescending(g => g.Count()))
        {
            MeshRenderer one = kind.First();
            if (told.Count >= 4)
            {
                break;
            }
            if (!told.Add(one.sharedMaterial.shader))
            {
                continue;
            }
            Material[] looks = one.sharedMaterials;
            string what = $"why alone: {where}: '{kind.Key.name}' of {MoveWatch.Owner(one.transform)}";
            Info(what, $"{kind.Count()} in view, {kind.Key.vertexCount} corners, {kind.Key.subMeshCount} parts; looks {string.Join("; ", looks.Select(l => Described(l) + (LooksTaken(new[] { l })[0] ? " taken" : " REFUSED")))}; {PlainSettings(one)}");
            Vector3 at = eye + MainCamera.instance.transform.forward * 12f;
            GameObject Made(Mesh shape, Material[] of, Action<MeshRenderer> change = null)
            {
                GameObject made = new GameObject("trial");
                made.transform.position = at;
                made.transform.localScale = Vector3.one * (2f / Mathf.Max(shape.bounds.size.magnitude, 0.01f));
                made.AddComponent<MeshFilter>().sharedMesh = shape;
                MeshRenderer look = made.AddComponent<MeshRenderer>();
                look.sharedMaterials = of;
                change?.Invoke(look);
                return made;
            }

            GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Mesh box = cube.GetComponent<MeshFilter>().sharedMesh;
            Destroy(cube);
            List<(string name, Func<GameObject> make)> trials = new List<(string, Func<GameObject>)>
            {
                ("its model and looks on a new thing", () => Made(kind.Key, looks)),
                ("a box with its look", () => Made(box, new[] { looks[0] })),
                ("...without light probes", () => Made(box, new[] { looks[0] }, r => r.lightProbeUsage = LightProbeUsage.Off)),
                ("...without shadows", () => Made(box, new[] { looks[0] }, r => r.shadowCastingMode = ShadowCastingMode.Off)),
                ("another copy of the thing", () => Instantiate(one.gameObject, at, one.transform.rotation)),
            };
            if (other != null)
            {
                trials.Add(("its model with a look the drawer took", () => Made(kind.Key, Enumerable.Repeat(other.sharedMaterial, kind.Key.subMeshCount).ToArray())));
            }
            List<string> results = new List<string>();
            foreach ((string name, Func<GameObject> make) in trials)
            {
                GameObject made = make();
                yield return FramesPass(4);
                MeshRenderer look = made.GetComponent<MeshRenderer>();
                results.Add($"{name}: {(look != null && DrawnTogether(look) ? "taken" : "alone")}");
                Destroy(made);
            }
            Info(what + ": tried", string.Join("; ", results));

            // The look with one thing about it changed, whatever makes the drawer take it.
            foreach (Material look in looks.Where(l => !LooksTaken(new[] { l })[0]))
            {
                List<string> helps = new List<string>();
                int tried = 0;
                void Try(string name, Action<Material> change)
                {
                    Material copy = new Material(look);
                    change(copy);
                    tried++;
                    if (LooksTaken(new[] { copy })[0])
                    {
                        helps.Add(name);
                    }
                    Destroy(copy);
                }

                Try("as it is", _ => { });
                Try("instancing the other way", l => l.enableInstancing = !l.enableInstancing);
                Try("queue 2000", l => l.renderQueue = 2000);
                Try("no keywords", l => l.shaderKeywords = new string[0]);
                foreach (LocalKeyword word in look.shader.keywordSpace.keywords)
                {
                    bool on = look.IsKeywordEnabled(word);
                    Try($"{word.name} {(on ? "off" : "on")}", l => l.SetKeyword(word, !on));
                }
                ShaderTagId mode = new ShaderTagId("LightMode");
                List<string> passes = new List<string>();
                for (int s = 0; s < look.shader.subshaderCount; s++)
                {
                    for (int p = 0; p < look.shader.GetPassCountInSubshader(s); p++)
                    {
                        string tag = look.shader.FindPassTagValue(s, p, mode).name;
                        passes.Add($"{s}/{p} {tag}{(look.GetShaderPassEnabled(tag) ? "" : " off")}");
                        Try($"without the step {tag}", l => l.SetShaderPassEnabled(tag, false));
                    }
                }
                Info(what + $": '{look.name}' changed", $"{tried} ways tried, taken with: {(helps.Count == 0 ? "none" : string.Join(", ", helps))}; its shader's steps: {string.Join(", ", passes)}; its words: {string.Join(" ", look.shader.keywordSpace.keywordNames)}");
            }
        }
    }

}
