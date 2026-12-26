using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UltimateAscent.Features;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace UltimateAscent.SmokeTest;

/// <summary>What the parts of the main thread's work on the picture take (one within another counts in both).</summary>
[HarmonyPatch]
internal static class PictureClock
{
    internal static bool On;
    private static readonly Dictionary<MethodBase, (long ticks, int calls)> took = new Dictionary<MethodBase, (long, int)>();
    private static readonly List<MethodBase> order = new List<MethodBase>();

    private static IEnumerable<MethodBase> TargetMethods()
    {
        System.Type drawer = AccessTools.TypeByName("UnityEngine.Rendering.GPUResidentDrawer"), batcher = AccessTools.TypeByName("UnityEngine.Rendering.InstanceCullingBatcher");
        foreach ((System.Type type, string[] names) in new[]
        {
            (typeof(UniversalRenderPipeline), new[] { "Render", "SetupPerFrameShaderConstants", "RenderCameraStack", "UpdateVolumeFramework", "RenderSingleCamera", "SetupPerCameraShaderConstants", "UpdateTemporalAATargets", "CreateLightData", "CreateShadowData", "CreateShadowAtlasAndCullShadowCasters", "RecordAndExecuteRenderGraph" }),
            (typeof(ScriptableRenderContext), new[] { "ExecuteCommandBuffer", "Submit" }),
            (typeof(ScriptableRenderer), new[] { "AddRenderPasses", "RecordRenderGraph" }),
            (typeof(RenderGraph), new[] { "BeginRecording", "EndRecordingAndExecute", "CompileNativeRenderGraph", "ExecuteNativeRenderGraph", "EndFrame" }),
            (drawer, new[] { "OnBeginContextRendering", "PostCullBeginCameraRendering", "OnEndContextRendering" }),
            (batcher, new[] { "OnPerformCulling" }),
        })
        {
            foreach (string name in names)
            {
                foreach (MethodInfo method in type.GetMethods(AccessTools.allDeclared).Where(m => m.Name == name && !m.IsAbstract && !m.ContainsGenericParameters && (m.GetMethodImplementationFlags() & MethodImplAttributes.InternalCall) == 0))
                {
                    order.Add(method);
                    yield return method;
                }
            }
        }
    }

    private static void Prefix(out long __state) => __state = Stopwatch.GetTimestamp();

    private static void Postfix(long __state, MethodBase __originalMethod)
    {
        if (On)
        {
            took.TryGetValue(__originalMethod, out var before);
            took[__originalMethod] = (before.ticks + Stopwatch.GetTimestamp() - __state, before.calls + 1);
        }
    }

    internal static void Begin()
    {
        took.Clear();
        CullClock.Ticks = 0;
        CullClock.Calls = 0;
        On = true;
    }

    internal static string End(int frames)
    {
        On = false;
        return $"ScriptableRenderContext.Cull {CullClock.Ticks * 1000.0 / Stopwatch.Frequency / frames:0.000} ({(double)CullClock.Calls / frames:0.#}x); "
            + string.Join("; ", order.Distinct().Where(took.ContainsKey).Select(m => $"{m.DeclaringType.Name}.{m.Name} {took[m].ticks * 1000.0 / Stopwatch.Frequency / frames:0.000} ({(double)took[m].calls / frames:0.#}x)"));
    }
}

/// <summary>
/// The engine's look for what is in view, timed where it is called. (Patched itself, it crashes the game in the next frame: Mono hands back
/// what a struct's own method returns another way than Harmony's copy of the method does, if that is a struct of more than 8 bytes.)
/// </summary>
[HarmonyPatch(typeof(UniversalRenderPipeline), "RenderSingleCamera", typeof(ScriptableRenderContext), typeof(UniversalCameraData))]
internal static class CullClock
{
    internal static long Ticks;
    internal static int Calls;

    private static CullingResults Timed(ref ScriptableRenderContext context, ref ScriptableCullingParameters asked)
    {
        long since = Stopwatch.GetTimestamp();
        CullingResults found = context.Cull(ref asked);
        Ticks += Stopwatch.GetTimestamp() - since;
        Calls++;
        return found;
    }

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> code)
    {
        return code.MethodReplacer(AccessTools.Method(typeof(ScriptableRenderContext), nameof(ScriptableRenderContext.Cull), new[] { typeof(ScriptableCullingParameters).MakeByRefType() }), AccessTools.Method(typeof(CullClock), nameof(Timed)));
    }
}

/// <summary>
/// Who changes the settings of things in every frame, and whose places are written in every frame though they stay where they are: the
/// engine's drawer puts its list together anew for the first, and works each of the second in anew.
/// </summary>
[HarmonyPatch]
internal static class WhoChanges
{
    internal static HashSet<int> Watched;
    internal static readonly Dictionary<string, int> Found = new Dictionary<string, int>();

    private static IEnumerable<MethodBase> TargetMethods()
    {
        string[] settings =
        {
            "set_enabled", "set_shadowCastingMode", "set_receiveShadows", "set_forceRenderingOff", "set_renderingLayerMask", "set_rendererPriority", "set_motionVectorGenerationMode", "set_lightProbeUsage", "set_reflectionProbeUsage",
            "set_lightmapIndex", "set_sortingOrder", "set_sortingLayerID", "set_bounds", "set_localBounds", "ResetLocalBounds", "GetMaterial", "SetMaterial", "GetMaterialArray", "SetMaterialArray", "SetSharedMaterials", "SetMaterials",
            "Internal_SetPropertyBlock", "Internal_SetPropertyBlockMaterialIndex", "SetPropertyBlock",
        };
        return typeof(Renderer).GetMethods(AccessTools.allDeclared).Where(m => settings.Contains(m.Name) && !m.IsStatic && m.GetMethodBody() != null);
    }

    private static void Prefix(Renderer __instance, MethodBase __originalMethod)
    {
        if (Watched == null || __instance == null || !Watched.Contains(__instance.GetInstanceID()))
        {
            return;
        }
        string who = string.Join(" < ", new StackTrace(1, false).GetFrames().Select(f => f.GetMethod()).Where(m => m != null && !m.Name.Contains(__originalMethod.Name) && m.DeclaringType != typeof(WhoChanges) && m.DeclaringType != typeof(Renderer))
            .Take(2).Select(m => $"{(m.DeclaringType != null ? m.DeclaringType.Name : "")}.{m.Name}"));
        string key = $"'{__instance.name}': {__originalMethod.Name} by {who}";
        Found.TryGetValue(key, out int before);
        Found[key] = before + 1;
    }
}

/// <summary>Which things the engine's drawer was told of as moved.</summary>
[HarmonyPatch]
internal static class WhoMoves
{
    internal static readonly Dictionary<int, int> Told = new Dictionary<int, int>();
    private static int inside;

    private static IEnumerable<MethodBase> TargetMethods()
    {
        // (The small one first: it would be built into the other as that is made ready.)
        System.Type drawer = AccessTools.TypeByName("UnityEngine.Rendering.GPUResidentDrawer");
        yield return drawer.GetMethods(AccessTools.allDeclared).First(m => m.Name == "ScheduleQueryRendererGroupInstancesJob" && m.GetParameters().Length == 2 && m.GetParameters()[1].ParameterType.Name.StartsWith("NativeArray"));
        yield return AccessTools.Method(drawer, "ProcessRenderers");
    }

    private static void Prefix(MethodBase __originalMethod, object[] __args)
    {
        if (!DrawerNews.On)
        {
            return;
        }
        if (__originalMethod.Name == "ProcessRenderers")
        {
            inside = 1;
        }
        else if (inside > 0 && inside++ == 2)
        {
            // (The second question within: those whose places were written.)
            Unity.Collections.NativeArray<EntityId> moved = (Unity.Collections.NativeArray<EntityId>)__args[0];
            for (int i = 0; i < moved.Length; i++)
            {
                int id = moved[i];
                Told.TryGetValue(id, out int before);
                Told[id] = before + 1;
            }
            inside = 0;
        }
    }
}

/// <summary>When the scout touched a plant that stings, how long it had waited since the last time, and whether it stung.</summary>
[HarmonyPatch(typeof(StatusTrigger), nameof(StatusTrigger.OnTriggerEnter))]
internal static class Stings
{
    internal static readonly List<(StatusTrigger plant, float at, float waited, bool stung)> Touches = new List<(StatusTrigger, float, float, bool)>();

    [HarmonyPriority(Priority.Last)]
    private static void Prefix(StatusTrigger __instance, out float __state) => __state = __instance.counter;

    private static void Postfix(StatusTrigger __instance, Collider other, float __state)
    {
        if (CharacterRagdoll.TryGetCharacterFromCollider(other, out Character who) && who.IsLocal)
        {
            Touches.Add((__instance, Time.time, __state, __instance.counter == 0f && __state > 0f));
        }
    }
}

/// <summary>What stands in the way of drawing more in one go, and what is drawn though the mountain hides it.</summary>
internal sealed partial class Runner
{
    /// <summary>A plant that no longer counts the time by itself stings whoever flies into it all the same, and not again before its time.</summary>
    private IEnumerator PlantsSting(string where)
    {
        StatusTrigger[] plants = FindObjectsByType<StatusTrigger>(FindObjectsSortMode.InstanceID);
        Info($"plants: {where}", $"{plants.Length} that sting, {plants.Count(p => p.enabled)} of them count by themselves, {SmallSavings.PlantsAtRest} at rest: "
            + string.Join("; ", plants.GroupBy(p => $"'{p.name}' ({(p.addStatus ? $"{p.statusType} {p.statusAmount} " : "")}{(p.poisonOverTime ? "poison over time " : "")}every {p.cooldown} s)").OrderByDescending(g => g.Count()).Take(8).Select(g => $"{g.Count()}x {g.Key}")));
        if (plants.Length == 0)
        {
            yield break;
        }
        Check($"{where}: the plants that sting don't count the time by themselves", plants.All(p => !p.enabled), $"{plants.Count(p => p.enabled)} of {plants.Length} do");
        System.Random dice = new System.Random(5);
        Vector3 here = Local.Center;
        int tried = 0;
        foreach (StatusTrigger one in plants.Where(p => p.TryGetComponent(out Collider c) && c.enabled && c.isTrigger).OrderBy(p => Vector3.Distance(p.transform.position, here)).Take(40))
        {
            Vector3 middle = one.GetComponent<Collider>().bounds.center;
            if (!PlaceToLookFrom(middle, dice, out Vector3 from))
            {
                continue;
            }
            yield return HangAt(from + Vector3.up * 0.5f, middle - from);
            Stings.Touches.Clear();
            wings.Take(new List<Vector3> { from + Vector3.up * 0.5f, middle }, 4f);
            yield return new WaitForSeconds(4f);
            var touches = Stings.Touches.Where(t => t.plant == one).ToList();
            if (touches.Count == 0 && ++tried < 4)
            {
                continue;
            }
            var stings = touches.Where(t => t.stung).ToList();
            string told = $"'{one.name}' at {middle}, every {one.cooldown} s: {string.Join("; ", touches.Take(20).Select(t => $"touched after {t.waited:0.00} s{(t.stung ? ", stung" : "")}"))}";
            Check($"{where}: a plant that rests stings", stings.Count > 0, told);
            Check($"{where}: ...and not again before its time", touches.All(t => t.stung == t.waited >= one.cooldown) && stings.Zip(stings.Skip(1), (a, b) => b.at - a.at).All(apart => apart > one.cooldown - 0.05f), $"{stings.Count} times in 4 s");
            yield break;
        }
        Info($"plants: {where}", "none could be flown into");
    }

    /// <summary>What is drawn from here: in view, and of a thing with coarser models the one for this distance.</summary>
    private static List<Renderer> DrawnFromHere(out Vector3 eye, out float dots)
    {
        Camera view = MainCamera.instance.cam;
        eye = view.transform.position;
        float half = Mathf.Tan(view.fieldOfView * 0.5f * Mathf.Deg2Rad);
        dots = 540f / half;
        Plane[] sides = GeometryUtility.CalculateFrustumPlanes(view);
        Dictionary<Renderer, bool> leveled = new Dictionary<Renderer, bool>();
        foreach (LODGroup group in FindObjectsByType<LODGroup>(FindObjectsSortMode.None))
        {
            if (!group.enabled)
            {
                continue;
            }
            Vector3 scale = group.transform.lossyScale;
            float size = group.size * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
            float high = size / Mathf.Max(Vector3.Distance(group.transform.TransformPoint(group.localReferencePoint), eye), 0.01f) / (2f * half) * QualitySettings.lodBias;
            LOD[] levels = group.GetLODs();
            int shown = System.Array.FindIndex(levels, l => high >= l.screenRelativeTransitionHeight);
            for (int i = 0; i < levels.Length; i++)
            {
                foreach (Renderer r in levels[i].renderers)
                {
                    if (r != null)
                    {
                        leveled[r] = i == shown || leveled.TryGetValue(r, out bool before) && before;
                    }
                }
            }
        }
        List<Renderer> drawn = new List<Renderer>();
        foreach (Renderer r in FindObjectsByType<Renderer>(FindObjectsSortMode.None))
        {
            if (r.enabled && !r.forceRenderingOff && (view.cullingMask & 1 << r.gameObject.layer) != 0 && (!leveled.TryGetValue(r, out bool chosen) || chosen) && GeometryUtility.TestPlanesAABB(sides, r.bounds)
                && r.bounds.size.magnitude / Mathf.Max(Mathf.Sqrt(r.bounds.SqrDistance(eye)), 0.1f) * dots >= 1080f * 0.005f)
            {
                drawn.Add(r);
            }
        }
        return drawn;
    }

    /// <summary>
    /// The engine draws things together that have the same model and the same look: how many different ones there are in view, how many looks
    /// are copies made while the game ran, and how many different ones would be left if copies of the same were one.
    /// </summary>
    private void WhatIsShared(string where)
    {
        List<Renderer> drawn = DrawnFromHere(out Vector3 _, out float _);
        HashSet<string> asIs = new HashSet<string>(), alike = new HashSet<string>();
        Dictionary<Material, int> hashes = new Dictionary<Material, int>();
        Dictionary<string, (HashSet<Material> copies, int things, string who)> copied = new Dictionary<string, (HashSet<Material>, int, string)>();
        Dictionary<string, int> blocks = new Dictionary<string, int>(), models = new Dictionary<string, int>();
        int parts = 0, meshes = 0;
        void Count(Dictionary<string, int> into, string key)
        {
            into.TryGetValue(key, out int before);
            into[key] = before + 1;
        }

        foreach (MeshRenderer r in drawn.OfType<MeshRenderer>())
        {
            Mesh mesh = r.TryGetComponent(out MeshFilter filter) ? filter.sharedMesh : null;
            if (mesh == null)
            {
                continue;
            }
            meshes++;
            if (r.HasPropertyBlock())
            {
                Count(blocks, $"{MoveWatch.Owner(r.transform)}");
            }
            Matrix4x4 lay = r.transform.localToWorldMatrix;
            string kind = $"{r.gameObject.layer}|{r.shadowCastingMode}|{lay.determinant < 0f}|{r.renderingLayerMask}|{r.motionVectorGenerationMode}|{r.receiveShadows}|{r.lightProbeUsage}|{r.HasPropertyBlock()}";
            Material[] looks = r.sharedMaterials;
            for (int i = 0; i < looks.Length; i++)
            {
                Material look = looks[i];
                if (look == null)
                {
                    continue;
                }
                parts++;
                if (!hashes.TryGetValue(look, out int hash))
                {
                    hashes[look] = hash = look.ComputeCRC();
                }
                int part = Mathf.Min(i, mesh.subMeshCount - 1);
                asIs.Add($"{mesh.GetInstanceID()}|{part}|{look.GetInstanceID()}|{kind}");
                alike.Add($"{mesh.GetInstanceID()}|{part}|{look.shader.name}|{hash}|{look.renderQueue}|{kind}");
                string content = $"'{look.name.Replace(" (Instance)", "")}' ({look.shader.name})|{hash}";
                if (!copied.TryGetValue(content, out var known))
                {
                    copied[content] = known = (new HashSet<Material>(), 0, MoveWatch.Owner(r.transform));
                }
                known.copies.Add(look);
                copied[content] = (known.copies, known.things + 1, known.who);
            }
            Count(models, mesh.name);
        }
        string Most(Dictionary<string, int> of, int most) => of.Count == 0 ? "none" : string.Join("; ", of.OrderByDescending(o => o.Value).Take(most).Select(o => $"{o.Value}x {o.Key}"));
        Info($"shared: {where}", $"{meshes} things in view with {parts} parts to draw: {asIs.Count} different ones as they are, {alike.Count} if copies of the same look were one; {hashes.Count} looks, {hashes.Keys.Count(m => m.name.Contains("(Instance)"))} of them made as the game ran, {copied.Count} different; "
            + $"{drawn.Count - meshes} other things ({string.Join(", ", drawn.Where(r => r is not MeshRenderer).GroupBy(r => r.GetType().Name).Select(g => $"{g.Count()} {g.Key}"))}); looks with instancing {hashes.Keys.Count(m => m.enableInstancing)}");
        Info($"shared: {where}: the most copied looks", string.Join("; ", copied.Where(c => c.Value.copies.Count > 1).OrderByDescending(c => c.Value.copies.Count).Take(25).Select(c => $"{c.Value.copies.Count} copies of {c.Key.Split('|')[0]} on {c.Value.things} parts, as {c.Value.who}")));
        Info($"shared: {where}: with settings of their own", Most(blocks, 20));

        // (Rocks told which side of theirs is up, for the colour on top. For one that only is turned about, that says what its look says anyway.)
        HashSet<Renderer> inView = new HashSet<Renderer>(drawn);
        int told = 0, asUsual = 0;
        HashSet<string> ways = new HashSet<string>();
        Dictionary<string, int> usuals = new Dictionary<string, int>(), rocks = new Dictionary<string, int>();
        foreach (LocalTopColor one in FindObjectsByType<LocalTopColor>(FindObjectsSortMode.None))
        {
            MeshRenderer rock = one.renderer;
            if (rock == null || !inView.Contains(rock) || rock.sharedMaterial == null)
            {
                continue;
            }
            told++;
            Vector3 up = one.transform.InverseTransformDirection(Vector3.up);
            Vector4 usual = rock.sharedMaterial.HasProperty("_LocalTopDirection") ? rock.sharedMaterial.GetVector("_LocalTopDirection") : Vector4.zero;
            asUsual += ((Vector3)usual - up).sqrMagnitude < 1e-8f ? 1 : 0;
            Count(usuals, $"{usual} in '{rock.sharedMaterial.name}'");
            Mesh mesh = rock.TryGetComponent(out MeshFilter filter) ? filter.sharedMesh : null;
            Count(rocks, mesh != null ? mesh.name : "none");
            ways.Add($"{(mesh != null ? mesh.GetInstanceID() : 0)}|{rock.sharedMaterial.GetInstanceID()}|{up.x:0.000}|{up.y:0.000}|{up.z:0.000}");
        }
        Info($"shared: {where}: rocks told which side is up", $"{told} in view, for {asUsual} of them it is what their look says anyway; {ways.Count} different ones by model, look and side; {Most(usuals, 6)}; {Most(rocks, 12)}");
        Info($"shared: {where}: things of the same model", Most(models, 25));
    }

    /// <summary>
    /// What it would bring to have the engine draw more things together: rocks (and all others) with settings of their own as if they had none,
    /// which it draws one by one otherwise; and copies of the same look as one.
    /// </summary>
    private static List<(string name, System.Action begin, System.Action end)> TogetherWays()
    {
        MeshRenderer[] things = FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None).Where(r => r.enabled && !r.forceRenderingOff).ToArray();
        List<(MeshRenderer thing, MaterialPropertyBlock own, bool rock)> alone = new List<(MeshRenderer, MaterialPropertyBlock, bool)>();
        Dictionary<string, Material> first = new Dictionary<string, Material>();
        List<(MeshRenderer thing, Material[] was, Material[] one)> copies = new List<(MeshRenderer, Material[], Material[])>();
        Dictionary<Material, string> contents = new Dictionary<Material, string>();
        foreach (MeshRenderer thing in things)
        {
            if (thing.HasPropertyBlock())
            {
                MaterialPropertyBlock own = new MaterialPropertyBlock();
                thing.GetPropertyBlock(own);
                alone.Add((thing, own, thing.GetComponentInParent<LocalTopColor>() != null));
            }
            Material[] was = thing.sharedMaterials, one = null;
            for (int i = 0; i < was.Length; i++)
            {
                if (was[i] == null)
                {
                    continue;
                }
                if (!contents.TryGetValue(was[i], out string content))
                {
                    contents[was[i]] = content = $"{was[i].shader.GetInstanceID()}|{was[i].ComputeCRC()}|{was[i].renderQueue}|{string.Join(",", was[i].shaderKeywords)}";
                }
                if (!first.TryGetValue(content, out Material known))
                {
                    first[content] = known = was[i];
                }
                if (known != was[i])
                {
                    one ??= (Material[])was.Clone();
                    one[i] = known;
                }
            }
            if (one != null)
            {
                copies.Add((thing, was, one));
            }
        }
        void Own(bool on, bool all)
        {
            foreach (var one in alone.Where(a => (all || a.rock) && a.thing != null))
            {
                one.thing.SetPropertyBlock(on ? one.own : null);
            }
        }

        void Copies(bool on)
        {
            foreach (var one in copies.Where(c => c.thing != null))
            {
                one.thing.sharedMaterials = on ? one.was : one.one;
            }
        }

        return new List<(string, System.Action, System.Action)>
        {
            ("as it is", null, null),
            ($"{alone.Count(a => a.rock)} rocks without settings of their own ({alone.Count(a => a.rock && a.thing.isVisible)} in view)", () => Own(false, false), () => Own(true, false)),
            ($"all {alone.Count} things with settings of their own without them ({alone.Count(a => a.thing.isVisible)} in view)", () => Own(false, true), () => Own(true, true)),
            ($"{contents.Count} looks as {first.Count}, copies of the same as one, on {copies.Count} things ({copies.Count(c => c.thing.isVisible)} in view)", () => Copies(false), () => Copies(true)),
        };
    }

    /// <summary>
    /// After <see cref="WhatIsNew"/>: who changes the settings of those things that have them changed in most frames, and whose places are
    /// written in every frame, with those that really move told apart.
    /// </summary>
    private IEnumerator WhoDoesThat(string where)
    {
        List<Renderer> changed = DrawerNews.Things.Where(t => t.Value * 2 > DrawerNews.Frames).Select(t => Resources.InstanceIDToObject(t.Key) as Renderer).Where(r => r != null).ToList();
        WhoChanges.Found.Clear();
        WhoChanges.Watched = new HashSet<int>(changed.Select(r => r.GetInstanceID()));
        for (int i = 0; i < 20; i++)
        {
            yield return null;
        }
        WhoChanges.Watched = null;
        foreach (Renderer r in changed)
        {
            Animator anim = r.GetComponentInParent<Animator>(true);
            Info($"who: {where}: changed in every frame", $"'{r.name}' of {MoveWatch.Owner(r.transform)} at {string.Join("/", WayDown(r.transform).Select(t => t.name))}: {string.Join(", ", r.GetComponents<Component>().Select(c => c == null ? "gone" : c.GetType().Name))}; look '{(r.sharedMaterial != null ? r.sharedMaterial.name : "none")}' ({(r.sharedMaterial != null ? r.sharedMaterial.shader.name : "-")}); on {r.enabled}, in view {r.isVisible}; "
                + $"size {r.transform.lossyScale.x:0.00000}, {r.transform.lossyScale.y:0.00000}; moved by the animation of {(anim != null ? $"'{anim.name}' ({(anim.enabled ? "on" : "off")}, {(anim.runtimeAnimatorController != null ? anim.runtimeAnimatorController.name : "none")}{Playing(anim)})" : "none")}");
        }
        Info($"who: {where}: settings changed by scripts, in 20 frames", WhoChanges.Found.Count == 0 ? "by none" : string.Join("; ", WhoChanges.Found.OrderByDescending(f => f.Value).Take(20).Select(f => $"{f.Value}x {f.Key}")));

        // Those told as moved, and whether they did.
        List<Renderer> told = WhoMoves.Told.Where(t => t.Value * 2 > DrawerNews.Frames).Select(t => Resources.InstanceIDToObject(t.Key) as Renderer).Where(r => r != null).ToList();
        Matrix4x4[] lay = told.Select(r => r.localToWorldMatrix).ToArray();
        int[] moves = new int[told.Count];
        for (int look = 0; look < 20; look++)
        {
            yield return null;
            for (int i = 0; i < told.Count; i++)
            {
                if (told[i] != null && told[i].localToWorldMatrix != lay[i])
                {
                    lay[i] = told[i].localToWorldMatrix;
                    moves[i]++;
                }
            }
        }
        string Of(bool moved) => string.Join("; ", Enumerable.Range(0, told.Count).Where(i => told[i] != null && moves[i] > 2 == moved).GroupBy(i => MoveWatch.Owner(told[i].transform)).OrderByDescending(g => g.Count()).Take(16).Select(g => $"{g.Count()}x {g.Key} (such as '{told[g.First()].name}')"));
        Info($"who: {where}: told as moved in most frames", $"{told.Count}; {moves.Count(m => m > 2)} did: {Of(true)}; the others stood where they were: {Of(false)}");
        WhoMoves.Told.Clear();
    }

    private static string Playing(Animator anim)
    {
        if (!anim.isActiveAndEnabled || anim.runtimeAnimatorController == null)
        {
            return "";
        }
        AnimatorStateInfo state = anim.GetCurrentAnimatorStateInfo(0);
        return $", {string.Join("/", anim.GetCurrentAnimatorClipInfo(0).Select(c => c.clip != null ? c.clip.name : "none"))} {(state.loop ? "over and over" : "once")}, at {state.normalizedTime:0.0} of its length";
    }

    private static List<Transform> WayDown(Transform thing)
    {
        List<Transform> way = new List<Transform>();
        for (Transform at = thing; at != null; at = at.parent)
        {
            way.Insert(0, at);
        }
        return way;
    }

    /// <summary>What the main thread does for a picture, part by part, over 200 frames; and how many scripts the engine calls in every frame.</summary>
    private IEnumerator WhatThePictureTakes(string where)
    {
        PictureClock.Begin();
        int first = Time.frameCount;
        for (int i = 0; i < 200; i++)
        {
            yield return null;
        }
        Info($"picture: {where}: ms a frame on the main thread", PictureClock.End(Time.frameCount - first));
        Dictionary<System.Type, int> scripts = new Dictionary<System.Type, int>();
        foreach (MonoBehaviour script in FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
        {
            if (script.isActiveAndEnabled)
            {
                scripts.TryGetValue(script.GetType(), out int before);
                scripts[script.GetType()] = before + 1;
            }
        }
        foreach (string call in new[] { "Update", "LateUpdate", "FixedUpdate" })
        {
            List<KeyValuePair<System.Type, int>> called = scripts.Where(s => AccessTools.Method(s.Key, call, System.Type.EmptyTypes) != null).OrderByDescending(s => s.Value).ToList();
            Info($"picture: {where}: scripts with {call}", $"{called.Sum(c => c.Value)} of {called.Count} kinds: {string.Join("; ", called.Take(40).Select(c => $"{c.Value}x {c.Key.Name}"))}");
        }
    }

    /// <summary>
    /// The scripts there are most of among those the engine calls in every frame or step, each kind switched off for a moment: mostly the
    /// call alone takes longer than what is done in it. (Only kinds that do nothing as they are switched on and off.)
    /// </summary>
    private List<(string name, System.Action begin, System.Action end)> ScriptWays()
    {
        List<(string, System.Action, System.Action)> ways = new List<(string, System.Action, System.Action)> { ("as it is", null, null) };
        List<MonoBehaviour> several = new List<MonoBehaviour>();
        void Without(string name, MonoBehaviour[] these)
        {
            void Run(bool on)
            {
                foreach (MonoBehaviour script in these)
                {
                    if (script != null)
                    {
                        script.enabled = on;
                    }
                }
            }

            ways.Add((name, () => Run(false), () => Run(true)));
        }

        foreach (IGrouping<System.Type, MonoBehaviour> kind in FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None).Where(s => s.isActiveAndEnabled).GroupBy(s => s.GetType()).Where(k => k.Count() >= 30).OrderByDescending(k => k.Count()))
        {
            string[] calls = new[] { "Update", "LateUpdate", "FixedUpdate" }.Where(c => AccessTools.Method(kind.Key, c, System.Type.EmptyTypes) != null).ToArray();
            bool atSwitch = new[] { "OnEnable", "OnDisable" }.Any(c => AccessTools.Method(kind.Key, c, System.Type.EmptyTypes) != null);
            if (calls.Length == 0 || (atSwitch && kind.Key != typeof(ShittyPiton)) || ways.Count > 7)
            {
                continue;
            }
            several.AddRange(kind);
            Without($"without {kind.Count()}x {kind.Key.Name} ({string.Join(", ", calls)})", kind.ToArray());
        }
        if (ways.Count > 2)
        {
            Without("without all of these", several.ToArray());
        }
        return ways;
    }

    /// <summary>What it would bring to leave out of the picture (but not out of the shadows) whatever the rock hides from here.</summary>
    private static List<(string name, System.Action begin, System.Action end)> WithoutTheHidden(List<Renderer> hidden)
    {
        List<Renderer> casts = hidden.Where(r => r.shadowCastingMode == ShadowCastingMode.On || r.shadowCastingMode == ShadowCastingMode.TwoSided).ToList();
        Dictionary<Renderer, ShadowCastingMode> as_it_was = casts.ToDictionary(r => r, r => r.shadowCastingMode);
        HashSet<Renderer> casting = new HashSet<Renderer>(casts);
        List<Renderer> others = hidden.Where(r => !casting.Contains(r) && r.shadowCastingMode != ShadowCastingMode.ShadowsOnly).ToList();
        void Drawn(bool on)
        {
            foreach (Renderer r in casts.Where(r => r != null))
            {
                r.shadowCastingMode = on ? as_it_was[r] : ShadowCastingMode.ShadowsOnly;
            }
            foreach (Renderer r in others.Where(r => r != null))
            {
                r.forceRenderingOff = !on;
            }
        }

        return new List<(string, System.Action, System.Action)>
        {
            ("as it is", null, null),
            ($"without {hidden.Count} things behind rock ({casts.Count} still throw shadows)", () => Drawn(false), () => Drawn(true)),
        };
    }

    /// <summary>What the mountain hides of what is in view: nothing of it to be seen past the rock, looked at from the eye to five places of each.</summary>
    private List<Renderer> WhatIsHidden(string where)
    {
        List<Renderer> behind = new List<Renderer>();
        List<Renderer> drawn = DrawnFromHere(out Vector3 eye, out float dots);
        int rock = HelperFunctions.GetMask(HelperFunctions.LayerType.Terrain);
        bool Hidden(Bounds bounds)
        {
            Vector3 to = bounds.center - eye, across = Vector3.Cross(Vector3.up, to).normalized;
            float half = Mathf.Max(bounds.extents.x, bounds.extents.z);
            foreach (Vector3 at in new[] { bounds.center, bounds.center + Vector3.up * bounds.extents.y, bounds.center - Vector3.up * bounds.extents.y, bounds.center + across * half, bounds.center - across * half })
            {
                float far = Vector3.Distance(eye, at) - bounds.extents.magnitude;
                if (far <= 0f || !Physics.Raycast(eye, at - eye, far, rock, QueryTriggerInteraction.Ignore))
                {
                    return false;
                }
            }
            return true;
        }

        System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
        int things = 0, parts = 0, partsHidden = 0, all = 0;
        long triangles = 0, trianglesHidden = 0;
        Dictionary<string, (int all, int hidden)> clouds = new Dictionary<string, (int, int)>();
        foreach (Renderer r in drawn)
        {
            bool hidden = Hidden(r.bounds);
            if (hidden)
            {
                behind.Add(r);
            }
            if (r is ParticleSystemRenderer)
            {
                string who = $"'{r.name}' of {MoveWatch.Owner(r.transform)}";
                clouds.TryGetValue(who, out var known);
                clouds[who] = (known.all + 1, known.hidden + (hidden ? 1 : 0));
                continue;
            }
            Mesh mesh = r is SkinnedMeshRenderer skin ? skin.sharedMesh : r is MeshRenderer && r.TryGetComponent(out MeshFilter filter) ? filter.sharedMesh : null;
            if (mesh == null)
            {
                continue;
            }
            long many = TrianglesOf(r, mesh);
            int looks = r.sharedMaterials.Length;
            all++;
            parts += looks;
            triangles += many;
            if (hidden)
            {
                things++;
                partsHidden += looks;
                trianglesHidden += many;
            }
        }
        Info($"hidden: {where}", $"behind rock: {things} of {all} things in view, {partsHidden} of {parts} parts, {trianglesHidden / 1000} of {triangles / 1000} thousand triangles (looked at in {watch.Elapsed.TotalMilliseconds:0} ms); clouds of particles: "
            + string.Join("; ", clouds.OrderByDescending(c => c.Value.all).Take(12).Select(c => $"{c.Value.hidden} of {c.Value.all} {c.Key}")));
        return behind;
    }
}
