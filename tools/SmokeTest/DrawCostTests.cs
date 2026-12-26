using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using Unity.Profiling;
using Unity.Profiling.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Zorro.Core;
using Object = UnityEngine.Object;

namespace UltimateAscent.SmokeTest;

/// <summary>What drawing the mountain takes at its dearest spots, which part of it, and what of it is too small to be seen.</summary>
internal sealed partial class Runner
{
    private static UniversalRenderPipelineAsset Pipeline => GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;

    /// <summary>Every plain setting of a thing by its name.</summary>
    private static string PlainSettings(object of) => string.Join("; ", of.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public)
        .Where(p => p.CanRead && p.GetIndexParameters().Length == 0 && (p.PropertyType.IsPrimitive || p.PropertyType.IsEnum || p.PropertyType == typeof(LayerMask)))
        .Select(p =>
        {
            try
            {
                object value = p.GetValue(of);
                return $"{p.Name} {(value is LayerMask mask ? mask.value : value)}";
            }
            catch (Exception)
            {
                return $"{p.Name} ?";
            }
        }));

    private static List<ScriptableRendererFeature> DrawFeatures()
    {
        List<ScriptableRendererFeature> found = new List<ScriptableRendererFeature>();
        foreach (ScriptableRendererData data in Pipeline.rendererDataList)
        {
            if (data != null)
            {
                found.AddRange(data.rendererFeatures.Where(f => f != null));
            }
        }
        return found;
    }

    /// <summary>What draws the many things at once (the engine's GPU Resident Drawer), as it is at work: its settings are read from here, not from the pipeline's.</summary>
    private static object Drawer => AccessTools.TypeByName("UnityEngine.Rendering.GPUResidentDrawer")?.GetField("s_Instance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)?.GetValue(null);

    /// <summary>The share of the picture's height (in hundredths) under which it leaves things out.</summary>
    private static float LeavesOutUnder
    {
        get => Drawer is { } drawer && AccessTools.Field(drawer.GetType(), "m_BatchersContext").GetValue(drawer) is { } batches ? (float)AccessTools.Field(batches.GetType(), "m_SmallMeshScreenPercentage").GetValue(batches) : -1f;
        set
        {
            if (Drawer is { } drawer && AccessTools.Field(drawer.GetType(), "m_BatchersContext").GetValue(drawer) is { } batches)
            {
                AccessTools.Field(batches.GetType(), "m_SmallMeshScreenPercentage").SetValue(batches, value);
            }
        }
    }

    /// <summary>It leaves out what is hidden behind other things.</summary>
    private static bool LeavesOutHidden
    {
        get => Drawer is { } drawer && AccessTools.Field(drawer.GetType(), "m_Settings").GetValue(drawer) is { } settings && (bool)AccessTools.Field(settings.GetType(), "enableOcclusionCulling").GetValue(settings);
        set
        {
            if (Drawer is { } drawer)
            {
                FieldInfo held = AccessTools.Field(drawer.GetType(), "m_Settings");
                object settings = held.GetValue(drawer);
                AccessTools.Field(settings.GetType(), "enableOcclusionCulling").SetValue(settings, value);
                held.SetValue(drawer, settings);
            }
        }
    }

    /// <summary>How the picture is made: the pipeline's settings, its extra steps, and every camera.</summary>
    private void HowItIsDrawn()
    {
        Info("draw: the pipeline", PlainSettings(Pipeline));
        int number = 0;
        foreach (ScriptableRendererData data in Pipeline.rendererDataList)
        {
            if (data != null)
            {
                Info($"draw: renderer {number++}", $"{data.name}: {PlainSettings(data)}");
            }
        }
        foreach (ScriptableRendererFeature feature in DrawFeatures())
        {
            string more = string.Join("; ", feature.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Where(f => f.FieldType.IsPrimitive || f.FieldType.IsEnum || typeof(Object).IsAssignableFrom(f.FieldType)).Select(f => $"{f.Name} {f.GetValue(feature)}"));
            Info($"draw: step '{feature.name}'", $"{feature.GetType().Name}, {(feature.isActive ? "on" : "off")}; {more}");
        }
        foreach (Camera camera in Camera.allCameras)
        {
            UniversalAdditionalCameraData extra = camera.GetUniversalAdditionalCameraData();
            Info($"draw: camera '{camera.name}'", $"depth {camera.depth}, sees layers {Convert.ToString(camera.cullingMask, 2)}, from {camera.nearClipPlane} to {camera.farClipPlane} m, {camera.fieldOfView:0} degrees, into {(camera.targetTexture != null ? camera.targetTexture.name + $" {camera.targetTexture.width}x{camera.targetTexture.height}" : "the screen")}, clears {camera.clearFlags}, "
                + $"{extra.renderType}, stack {(extra.renderType == CameraRenderType.Base ? extra.cameraStack.Count : 0)}, after-effects {extra.renderPostProcessing}, smoothing {extra.antialiasing}, shadows {extra.renderShadows}, asks for depth {extra.requiresDepthTexture}, for the picture so far {extra.requiresColorTexture}; occlusion baked {camera.useOcclusionCulling}");
        }
        Info("draw: quality", $"level of detail bias {QualitySettings.lodBias}, highest level {QualitySettings.maximumLODLevel}, mipmap limit {QualitySettings.globalTextureMipmapLimit}, anisotropic {QualitySettings.anisotropicFiltering}, bones {QualitySettings.skinWeights}, mesh detail threshold {QualitySettings.meshLodThreshold}, the drawer at work {Drawer != null}, leaves out what is under {LeavesOutUnder} % of the picture's height, what is hidden {LeavesOutHidden}, frames queued {QualitySettings.maxQueuedFrames}, {SystemInfo.graphicsDeviceType}, drawing thread {SystemInfo.renderingThreadingMode}, frame timing {FrameTimingManager.IsFeatureEnabled()}");
        List<ProfilerRecorderHandle> handles = new List<ProfilerRecorderHandle>();
        ProfilerRecorderHandle.GetAvailable(handles);
        Info("draw: the engine's counters", string.Join("; ", handles.Select(ProfilerRecorderHandle.GetDescription).Where(d => d.UnitType != ProfilerMarkerDataUnit.TimeNanoseconds || d.Name.Contains("Thread") || d.Name.Contains("GPU") || d.Name.Contains("Frame"))
            .Select(d => $"{d.Category.Name}/{d.Name}").Distinct().Take(400)));
    }

    private static readonly Dictionary<Mesh, long> meshTriangles = new Dictionary<Mesh, long>();

    private static long TrianglesOf(Renderer renderer, Mesh mesh)
    {
        if (renderer.isPartOfStaticBatch)
        {
            long part = 0;
            MeshRenderer batched = renderer as MeshRenderer;
            for (int i = 0; batched != null && i < renderer.sharedMaterials.Length && batched.subMeshStartIndex + i < mesh.subMeshCount; i++)
            {
                part += mesh.GetIndexCount(batched.subMeshStartIndex + i) / 3;
            }
            return part;
        }
        if (!meshTriangles.TryGetValue(mesh, out long all))
        {
            for (int i = 0; i < mesh.subMeshCount; i++)
            {
                all += mesh.GetIndexCount(i) / 3;
            }
            meshTriangles[mesh] = all;
        }
        return all;
    }

    /// <summary>
    /// What is drawn from here: how many triangles, of what, and how high it stands in the picture (in dots, of 1080). Of a thing with
    /// coarser models for farther off, only the one for this distance counts.
    /// </summary>
    private void WhatIsDrawn(string where)
    {
        Camera view = MainCamera.instance.cam;
        Vector3 eye = view.transform.position;
        float half = Mathf.Tan(view.fieldOfView * 0.5f * Mathf.Deg2Rad), dots = 540f / half;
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
            int shown = Array.FindIndex(levels, l => high >= l.screenRelativeTransitionHeight);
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
        float[] classes = { 1f, 2f, 3f, 4f, 6f, 8f, 16f, 32f, 64f, float.MaxValue };
        long[,] triangles = new long[2, classes.Length];
        int[,] things = new int[2, classes.Length];
        Dictionary<string, (long triangles, int count, long each, float near, float dots, bool levels, bool shadow, int layer, string shader)> kinds = new Dictionary<string, (long, int, long, float, float, bool, bool, int, string)>();
        Dictionary<int, (long triangles, int count)> layers = new Dictionary<int, (long, int)>();
        long total = 0, shadowed = 0;
        int seen = 0, detailed = 0;
        float reach = Pipeline.shadowDistance;
        foreach (Renderer r in FindObjectsByType<Renderer>(FindObjectsSortMode.None))
        {
            Mesh mesh = r is SkinnedMeshRenderer skin ? skin.sharedMesh : r is MeshRenderer && r.TryGetComponent(out MeshFilter filter) ? filter.sharedMesh : null;
            if (mesh == null || !r.enabled || r.forceRenderingOff || (view.cullingMask & 1 << r.gameObject.layer) == 0 || leveled.TryGetValue(r, out bool chosen) && !chosen)
            {
                continue;
            }
            Bounds bounds = r.bounds;
            float far = Mathf.Sqrt(bounds.SqrDistance(eye));
            long many = TrianglesOf(r, mesh);
            if (far < reach && r.shadowCastingMode != ShadowCastingMode.Off)
            {
                shadowed += many;
            }
            if (!GeometryUtility.TestPlanesAABB(sides, bounds))
            {
                continue;
            }
            seen++;
            detailed += mesh.lodCount > 1 ? 1 : 0;
            total += many;
            float high = bounds.size.magnitude / Mathf.Max(far, 0.1f) * dots;
            int level = leveled.ContainsKey(r) ? 1 : 0, size = Array.FindIndex(classes, c => high < c);
            triangles[level, size] += many;
            things[level, size]++;
            Material look = r.sharedMaterial;
            kinds.TryGetValue(mesh.name, out var known);
            kinds[mesh.name] = (known.triangles + many, known.count + 1, many, known.count == 0 ? far : Mathf.Min(known.near, far), known.dots + high, level == 1, r.shadowCastingMode != ShadowCastingMode.Off, r.gameObject.layer, look != null && look.shader != null ? look.shader.name : "none");
            layers.TryGetValue(r.gameObject.layer, out var on);
            layers[r.gameObject.layer] = (on.triangles + many, on.count + 1);
        }
        Info($"draw: {where}: in view", $"{seen} things of {total / 1000} thousand triangles; that cast shadows within {reach:0} m, all round: {shadowed / 1000} thousand triangles; with levels of detail in the mesh itself {detailed}");
        for (int level = 0; level < 2; level++)
        {
            int self = level;
            Info($"draw: {where}: {(level == 0 ? "always the same model" : "with coarser models")}, by height in the picture", string.Join("; ", Enumerable.Range(0, classes.Length)
                .Select(i => $"{(i + 1 < classes.Length ? $"under {classes[i]:0} dots" : "higher")}: {things[self, i]} things, {triangles[self, i] / 1000.0:0.0} thousand triangles")));
        }
        Info($"draw: {where}: by layer", string.Join("; ", layers.OrderByDescending(l => l.Value.triangles).Select(l => $"{l.Key} '{LayerMask.LayerToName(l.Key)}': {l.Value.count} things, {l.Value.triangles / 1000} thousand triangles")));
        Info($"draw: {where}: the most triangles", string.Join("; ", kinds.OrderByDescending(k => k.Value.triangles).Take(45)
            .Select(k => $"{k.Key}: {k.Value.triangles / 1000} thousand = {k.Value.count} x {k.Value.each}{(k.Value.levels ? ", coarser ones" : "")}{(k.Value.shadow ? "" : ", no shadow")}, from {k.Value.near:0} m, {k.Value.dots / k.Value.count:0} dots high, layer {k.Value.layer}, {k.Value.shader}")));
    }

    /// <summary>The clouds of particles here: how big one of them is at most to see (in dots of a picture 1080 high), and how far off.</summary>
    private void WhatClouds(string where)
    {
        Camera view = MainCamera.instance.cam;
        Vector3 eye = view.transform.position;
        float dots = 540f / Mathf.Tan(view.fieldOfView * 0.5f * Mathf.Deg2Rad);
        Plane[] sides = GeometryUtility.CalculateFrustumPlanes(view);
        ParticleSystem.Particle[] some = new ParticleSystem.Particle[400];
        List<(string kind, float far, float big, float grain, bool seen, int count, string look)> all = new List<(string, float, float, float, bool, int, string)>();
        foreach (ParticleSystemRenderer cloud in FindObjectsByType<ParticleSystemRenderer>(FindObjectsSortMode.None))
        {
            ParticleSystem of = cloud.GetComponent<ParticleSystem>();
            if (!cloud.enabled || of == null || !of.isPlaying && of.particleCount == 0)
            {
                continue;
            }
            int count = of.GetParticles(some);
            float grain = count == 0 ? 0f : Enumerable.Range(0, count).Max(i => some[i].GetCurrentSize(of)) * Mathf.Max(of.transform.lossyScale.x, of.transform.lossyScale.y);
            float far = Mathf.Sqrt(cloud.bounds.SqrDistance(eye));
            all.Add(($"'{of.name}' of {MoveWatch.Owner(of.transform)}", far, cloud.bounds.size.magnitude / Mathf.Max(far, 0.1f) * dots, grain / Mathf.Max(far, 0.1f) * dots, GeometryUtility.TestPlanesAABB(sides, cloud.bounds) && cloud.isVisible, of.particleCount,
                $"{(cloud.sharedMaterial != null ? cloud.sharedMaterial.name + " / " + cloud.sharedMaterial.shader.name : "no look")}, {cloud.renderMode}, smallest {cloud.minParticleSize} of the picture, shadows {cloud.shadowCastingMode}, sorted {cloud.sortMode}, layer {cloud.gameObject.layer}, culled {of.main.cullingMode}"));
        }
        Info($"draw: {where}: clouds of particles", $"{all.Count}, {all.Count(a => a.seen)} seen: " + string.Join("; ", all.GroupBy(a => a.kind).OrderByDescending(g => g.Count()).Take(30)
            .Select(g => $"{g.Count()}x {g.Key} ({g.Count(a => a.seen)} seen, {g.Sum(a => a.count)} particles), from {g.Min(a => a.far):0} to {g.Max(a => a.far):0} m, the nearest {g.OrderBy(a => a.far).First().big:0} dots, one particle {g.OrderBy(a => a.far).First().grain:0.0}; {g.First().look}")));
    }

    /// <summary>What each kind of animation that runs here is doing, and what it takes to stop and start it.</summary>
    private void WhatIsAnimated(string where)
    {
        foreach (IGrouping<string, Animator> kind in FindObjectsByType<Animator>(FindObjectsSortMode.None).Where(a => a.isActiveAndEnabled && a.runtimeAnimatorController != null && a.GetComponentInParent<Character>() == null)
            .GroupBy(a => MoveWatch.Owner(a.transform)).OrderByDescending(g => g.Count()))
        {
            string Doing(Animator of) => string.Join(", ", Enumerable.Range(0, of.layerCount).Select(l =>
            {
                AnimatorStateInfo state = of.GetCurrentAnimatorStateInfo(l);
                AnimatorClipInfo[] clips = of.GetCurrentAnimatorClipInfo(l);
                return $"{(clips.Length > 0 ? $"{clips[0].clip.name} {clips[0].clip.length:0.0} s" : "nothing")}{(state.loop ? ", round and round" : $", at {state.normalizedTime:0.0}")}{(of.IsInTransition(l) ? ", changing" : "")}";
            }));
            Animator[] all = kind.ToArray();
            string[] doing = all.Select(Doing).ToArray();
            Stopwatch clock = Stopwatch.StartNew();
            foreach (Animator one in all)
            {
                one.enabled = false;
            }
            double off = clock.Elapsed.TotalMilliseconds;
            clock.Restart();
            foreach (Animator one in all)
            {
                one.enabled = true;
            }
            double on = clock.Elapsed.TotalMilliseconds;
            int kept = Enumerable.Range(0, all.Length).Count(i => Doing(all[i]) == doing[i]);
            Info($"draw: {where}: animations of {kind.Key}", $"{all.Length}: {string.Join(" | ", doing.GroupBy(d => d).OrderByDescending(g => g.Count()).Take(3).Select(g => $"{g.Count()}x {g.Key}"))}; to stop one {off / all.Length * 1000.0:0} us, to start one {on / all.Length * 1000.0:0} us, {kept} went on where they were; "
                + $"solid parts below it {all[0].GetComponentsInChildren<Collider>().Length}, things drawn {all[0].GetComponentsInChildren<Renderer>().Length}, sounds {string.Join(", ", all[0].GetComponentsInChildren<AudioSource>().Select(s => $"{(s.clip != null ? s.clip.name : "-")} to {s.maxDistance:0} m"))}");
        }
    }

    /// <summary>A chest whose animation is over and left alone moves again as it is unclasped, clasped again and opened, and is left alone afterwards.</summary>
    private IEnumerator RestedChest()
    {
        Luggage chest = Luggage.ALL_LUGGAGE.Where(l => l != null && !(l is RespawnChest) && l.isActiveAndEnabled && l.anim != null && !l.anim.enabled && l.state == Luggage.LuggageState.Closed).OrderBy(l => Vector3.Distance(l.transform.position, Local.Center)).FirstOrDefault();
        if (chest == null)
        {
            Fail("a chest whose animation is left alone", "none found");
            yield break;
        }
        Transform[] pieces = chest.GetComponentsInChildren<Transform>().Where(t => t != chest.transform).ToArray();
        Quaternion[] Lie() => pieces.Select(p => p != null ? p.localRotation : Quaternion.identity).ToArray();
        float Off(Quaternion[] one, Quaternion[] other) => Enumerable.Range(0, one.Length).Max(i => Quaternion.Angle(one[i], other[i]));
        Quaternion[] shut = Lie();
        chest.Interact(Local);
        yield return new WaitForSeconds(1.2f);
        float unclasped = Off(shut, Lie());
        chest.CancelCast(Local);
        yield return new WaitForSeconds(4f);
        float clasped = Off(shut, Lie());
        bool rests = !chest.anim.enabled;
        chest.photonView.RPC("OpenLuggageRPC", RpcTarget.All, true);
        yield return new WaitForSeconds(chest.timeToOpen + 6f);
        float open = Off(shut, Lie());
        Check("a chest left alone unclasps, clasps again, opens, and is left alone each time", unclasped > 5f && clasped < 1f && open > 20f && rests && !chest.anim.enabled,
            $"{chest.name}, {Vector3.Distance(chest.transform.position, Local.Center):0} m off: unclasped a piece turned by {unclasped:0} degrees, clasped again it is {clasped:0.0} degrees from where it was, left alone {rests}; open {open:0} degrees, left alone {!chest.anim.enabled}; it now plays {(chest.anim.GetCurrentAnimatorClipInfo(0).Length > 0 ? chest.anim.GetCurrentAnimatorClipInfo(0)[0].clip.name : "nothing")}");
    }

    /// <summary>The ways to draw less, each to see what it is that takes the time.</summary>
    private List<(string name, Action begin, Action end)> DrawWays()
    {
        UniversalRenderPipelineAsset asset = Pipeline;
        Camera view = MainCamera.instance.cam;
        UniversalAdditionalCameraData extra = view.GetUniversalAdditionalCameraData();
        float scale = asset.renderScale, shadows = asset.shadowDistance, far = view.farClipPlane, bias = QualitySettings.lodBias;
        UpscalingFilterSelection filter = asset.upscalingFilter;
        int seen = view.cullingMask;
        bool hidden = LeavesOutHidden, after = extra.renderPostProcessing;
        float tiny = LeavesOutUnder;
        List<(string, Action, Action)> ways = new List<(string, Action, Action)>
        {
            ("as it is", null, null),
            ("a quarter of the dots", () => asset.renderScale = scale * 0.5f, () => { asset.renderScale = scale; asset.upscalingFilter = filter; }),
            ("no shadows", () => asset.shadowDistance = 0f, () => asset.shadowDistance = shadows),
            ("shadows half as far", () => asset.shadowDistance = shadows * 0.5f, () => asset.shadowDistance = shadows),
            ("no after-effects", () => extra.renderPostProcessing = false, () => extra.renderPostProcessing = after),
            ("nothing left out for being hidden", () => LeavesOutHidden = false, () => LeavesOutHidden = hidden),
            ("things under 0.1 % of the height left out", () => LeavesOutUnder = 0.1f, () => LeavesOutUnder = tiny),
            ("things under 0.2 % of the height left out", () => LeavesOutUnder = 0.2f, () => LeavesOutUnder = tiny),
            ("things under 0.4 % of the height left out", () => LeavesOutUnder = 0.4f, () => LeavesOutUnder = tiny),
            ("coarser models (0.5)", () => QualitySettings.lodBias = bias * 0.5f, () => QualitySettings.lodBias = bias),
            ("nothing beyond 150 m", () => view.farClipPlane = 150f, () => view.farClipPlane = far),
            ("nothing at all", () => view.cullingMask = 0, () => view.cullingMask = seen),
        };
        foreach (ScriptableRendererFeature feature in DrawFeatures().Where(f => f.isActive))
        {
            ways.Add(($"without the step '{feature.name}'", () => feature.SetActive(false), () => feature.SetActive(true)));
        }
        foreach (var layer in FindObjectsByType<Renderer>(FindObjectsSortMode.None).Where(r => r.enabled && r.isVisible).GroupBy(r => r.gameObject.layer).Where(g => g.Count() >= 40).OrderByDescending(g => g.Count()).Take(6))
        {
            int bit = 1 << layer.Key;
            ways.Add(($"without layer {layer.Key} '{LayerMask.LayerToName(layer.Key)}' ({layer.Count()} things)", () => view.cullingMask = seen & ~bit, () => view.cullingMask = seen));
        }
        List<Renderer> clouds = FindObjectsByType<ParticleSystemRenderer>(FindObjectsSortMode.None).Where(r => r.enabled).Cast<Renderer>().ToList();
        ways.Add(($"particles not drawn ({clouds.Count})", () => clouds.ForEach(r => r.enabled = false), () => clouds.ForEach(r => r.enabled = true)));
        return ways;
    }

    /// <summary>
    /// "-Only drawcost" (maps 142 and 143): at the dearest spots of three parts of the mountain: how the picture is made, what is in it,
    /// and what each part of the drawing takes, by turns. Where a quarter of the dots is as slow, it is not the dots.
    /// </summary>
    private IEnumerator DrawCost()
    {
        MapHandler map = Singleton<MapHandler>.Instance;
        yield return BeginBook();
        HeldWeather.Hold(true);
        costEye = gameObject.AddComponent<FixedEye>();
        costEye.enabled = false;
        HowItIsDrawn();
        turnCounters = true;
        try
        {
            foreach (int part in PartsAsked())
            {
                if (map.currentSegment != part)
                {
                    MapHandler.JumpToSegment((Segment)part);
                }
                yield return new WaitForSeconds(9f);
                for (float until = Time.time + 40f; Time.time < until && Piecemeal.Busy;)
                {
                    yield return new WaitForSeconds(0.25f);
                }
                Place place = Map.CurrentPlace;
                if (!DearSpots.TryGetValue(place, out (Vector3 at, Vector3 along)[] spots))
                {
                    Info($"draw: no spots known in {place}");
                    continue;
                }
                string where = $"{place} 1";
                yield return HangAt(spots[0].at, spots[0].along);
                WhatIsDrawn(where);
                yield return null;
                WhatClouds(where);
                yield return null;
                FarAnimations.Off = true;
                yield return null;
                yield return null;
                WhatIsAnimated(where);
                yield return new WaitForSeconds(1f);
                FarAnimations.Off = false;
                yield return new WaitForSeconds(2f);
                Info($"draw: {where}: far-off animations", $"{FarAnimations.Known} known, {FarAnimations.Over} over, {FarAnimations.InTurns} in turns; the engine still runs " + string.Join(", ", FindObjectsByType<Animator>(FindObjectsSortMode.None).Where(a => a.isActiveAndEnabled && a.runtimeAnimatorController != null).GroupBy(a => MoveWatch.Owner(a.transform)).OrderByDescending(g => g.Count()).Take(12).Select(g => $"{g.Count()}x {g.Key}")));
                if (part == 1)
                {
                    yield return RestedChest();
                }
                yield return InTurns($"{where}, drawing", DrawWays(), 8, 0.4f, 0.6f);
            }
        }
        finally
        {
            turnCounters = false;
            costEye.enabled = false;
            Destroy(costEye);
            HeldWeather.Hold(false);
            LandFlight();
            EndBook("draw.");
        }
    }
}
