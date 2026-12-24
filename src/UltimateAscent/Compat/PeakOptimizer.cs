using System;
using System.Linq;
using System.Reflection;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace UltimateAscent.Compat;

/// <summary>
/// PeakOptimizer (reis637, 2.1.3) has given up at its start since PEAK 3.1: two of its parts hook MainCamera.LateUpdate,
/// which the game no longer has, and that error keeps all the others from starting too. <see cref="FinishStart"/> puts its
/// parts in one by one, those two on MainCamera.Update, and starts its helpers as it would have. Where a part of it goes
/// wrong in this PEAK, it is put right:
/// <list type="bullet">
/// <item>Its cheaper ambient occlusion went into a private copy of the picture's settings. The game switches Ambient
/// Occlusion in the settings themselves, so its switch did nothing any more (<see cref="GameSwitchStillWorks"/>).</item>
/// <item>Its voice part does not know the game's Voice Effects switch, which came with 3.2 (<see cref="VoiceEffectsOff"/>).</item>
/// <item>Arrow traps slept while nobody was within 50 m of them, but they shoot up to 80 m, and each player's own game decides
/// whether an arrow hits them: whoever had PeakOptimizer was safe from further away (<see cref="TrapsWakeInReach"/>).</item>
/// <item>It hides particles by how far you are from where they stood when the map was loaded: a storm's snow, which goes
/// along with you, or wide ones you stand in the middle of were gone too (<see cref="SeenParticlesStay"/>).</item>
/// </list>
/// </summary>
internal static class PeakOptimizer
{
    internal const string Guid = "com.reis.peakoptimizer";

    /// <summary>An arrow trap's reach is 80 m, measured from its muzzle to a scout's nearest part.</summary>
    private const float TrapReach = 85f;

    /// <summary>Particles that reach further than this from their place would be missed at the 55 m it hides them from.</summary>
    private const float SmallEffect = 15f;

    private static bool? present;

    internal static bool Present => present ??= Chainloader.PluginInfos.TryGetValue(Guid, out BepInEx.PluginInfo info) && info.Instance != null;

    /// <summary>How many of its parts were started here (0: not needed, or not there).</summary>
    internal static int Started { get; private set; }

    private static Assembly Theirs => Chainloader.PluginInfos[Guid].Instance.GetType().Assembly;

    private static MethodInfo Method(string type, string method) => Present ? Theirs.GetType("PeakOptimizer." + type)?.GetMethod(method, AccessTools.all) : null;

    private static bool Setting(string name) =>
        Theirs.GetType("PeakOptimizer.Configuration.OptimizationConfig")?.GetProperty(name, AccessTools.all)?.GetValue(null) is ConfigEntry<bool> { Value: true };

    /// <summary>Once every mod before this one has started: PeakOptimizer is on, but none of its hooks is in.</summary>
    internal static void FinishStart()
    {
        try
        {
            if (!Present || Harmony.HasAnyPatches(Guid) || !Setting("MasterEnabled"))
            {
                return;
            }
            Harmony harmony = new Harmony(Guid);
            int parts = 0;
            int failed = 0;
            foreach (Type part in AccessTools.GetTypesFromAssembly(Theirs).Where(t => t.IsDefined(typeof(HarmonyPatch), inherit: false)))
            {
                try
                {
                    Hook(harmony, part);
                    parts++;
                }
                catch (Exception ex)
                {
                    failed++;
                    Plugin.Log.LogWarning($"PeakOptimizer's {part.Name} could not be started: {ex.GetBaseException().Message}");
                }
            }
            foreach (string part in new[] { "ShadowOptimizationPatch", "TerrainAndScalingOptimizationPatch", "SmallRockCullingPatch", "AmbientParticleDistanceCullerPatch", "LavaAndGloomVisualOptimizationPatch" })
            {
                Method("Patches." + part, "Initialize")?.Invoke(null, null);
            }
            foreach ((string helper, string setting) in new[]
            {
                ("Core.Physics.BatchPhysicsDispatcher", "EnableBatchedPhysicsJobs"), ("Core.Lighting.AsyncLightVolumeCache", "EnableAsyncLightSampling"),
                ("Core.Spatial.BurstSimdSpatialEngine", "EnableSpatialVoxelCulling"), ("Core.Rendering.HiZOcclusionCuller", "EnableHiZOcclusionCulling"),
                ("Core.Diagnostics.PeakTelemetryHUD", "EnableTelemetryHUD"),
            })
            {
                if (Setting(setting))
                {
                    Method(helper, "EnsureInitialized")?.Invoke(null, null);
                }
            }
            Started = parts;
            Plugin.Log.LogInfo($"PeakOptimizer {Chainloader.PluginInfos[Guid].Metadata.Version} had given up at its start (it hooks a function this PEAK no longer has); started it: {parts} parts"
                + (failed > 0 ? $", {failed} failed." : "."));
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning("PeakOptimizer had given up at its start and could not be started: " + ex.GetBaseException().Message);
        }
    }

    /// <summary>
    /// One of its parts. If a hook of it is on a function the game no longer has, Harmony would refuse the whole part: then
    /// hook by hook, the camera's on the function the camera still has (each frame too), any other missing one left out.
    /// </summary>
    private static void Hook(Harmony harmony, Type part)
    {
        (MethodInfo hook, HarmonyMethod at)[] hooks = AccessTools.GetDeclaredMethods(part)
            .Where(m => m.IsDefined(typeof(HarmonyPrefix), inherit: false) || m.IsDefined(typeof(HarmonyPostfix), inherit: false))
            .Select(m => (m, HarmonyMethod.Merge(HarmonyMethodExtensions.GetFromType(part).Concat(HarmonyMethodExtensions.GetFromMethod(m)).ToList())))
            .ToArray();
        if (hooks.All(h => Has(h.at.declaringType, h.at.methodName)))
        {
            harmony.CreateClassProcessor(part).Patch();
            return;
        }
        foreach ((MethodInfo hook, HarmonyMethod at) in hooks)
        {
            string name = !Has(at.declaringType, at.methodName) && at.declaringType == typeof(MainCamera) ? nameof(MainCamera.Update) : at.methodName;
            if (!Has(at.declaringType, name))
            {
                Plugin.Log.LogWarning($"PeakOptimizer's {part.Name}.{hook.Name} is left out: the game has no {at.declaringType?.Name}.{at.methodName}.");
                continue;
            }
            bool before = hook.IsDefined(typeof(HarmonyPrefix), inherit: false);
            harmony.Patch(AccessTools.Method(at.declaringType, name, at.argumentTypes), before ? new HarmonyMethod(hook) : null, before ? null : new HarmonyMethod(hook));
        }
    }

    private static bool Has(Type type, string method) => type != null && type.GetMethods(AccessTools.all).Any(m => m.Name == method);

    /// <summary>It changes the picture's settings through the volume's private profile: that is the shared one now, where the game's switch is.</summary>
    [HarmonyPatch]
    private static class GameSwitchStillWorks
    {
        private static MethodBase TargetMethod() => Method("Patches.HBAOOptimizationPatch", "Start_Postfix");

        private static bool Prepare() => TargetMethod() != null;

        private static void Prefix(Volume __1)
        {
            if (__1 != null && __1.sharedProfile != null)
            {
                __1.profile = __1.sharedProfile;
            }
        }
    }

    /// <summary>With the game's Voice Effects off its own code runs (it looks for no walls then either).</summary>
    [HarmonyPatch]
    private static class VoiceEffectsOff
    {
        private static MethodBase TargetMethod() => Method("Patches.VoiceObscurancePatch", "Update_Prefix");

        private static bool Prepare() => TargetMethod() != null;

        private static bool Prefix(VoiceObscuranceFilter __0, ref bool __result)
        {
            if (__0._voiceFxSetting == null || __0.VoiceFxEnabled)
            {
                return true;
            }
            __result = true;
            return false;
        }
    }

    /// <summary>Only small effects that stay where they are are put on its list of what sleeps beyond 50 m.</summary>
    [HarmonyPatch]
    private static class SeenParticlesStay
    {
        private static MethodBase TargetMethod() => Method("Patches.AmbientParticleDistanceCullerPatch", "RegisterParticleSystem");

        private static bool Prepare() => TargetMethod() != null;

        private static bool Prefix(ParticleSystem __0) => __0 == null || !__0.main.loop || !Travels(__0) && Reach(__0) <= SmallEffect;
    }

    /// <summary>It goes along with the player: a storm's, or one the game keeps around them.</summary>
    internal static bool Travels(ParticleSystem particles) =>
        particles.GetComponentInParent<StormVisual>(true) != null || particles.GetComponentInParent<PlayerTrackParticles>(true) != null;

    /// <summary>How far from its own place an effect can be seen, about: where its particles begin, how far they fly, and how big one is.</summary>
    internal static float Reach(ParticleSystem particles)
    {
        float Largest(Vector3 of) => Mathf.Max(Mathf.Abs(of.x), Mathf.Abs(of.y), Mathf.Abs(of.z));
        ParticleSystem.MainModule main = particles.main;
        ParticleSystem.ShapeModule shape = particles.shape;
        float from = 0f;
        if (shape.enabled)
        {
            Mesh mesh = shape.shapeType switch
            {
                ParticleSystemShapeType.Mesh => shape.mesh,
                ParticleSystemShapeType.MeshRenderer => shape.meshRenderer != null && shape.meshRenderer.TryGetComponent(out MeshFilter filter) ? filter.sharedMesh : null,
                _ => null,
            };
            from = shape.position.magnitude + shape.shapeType switch
            {
                ParticleSystemShapeType.Box or ParticleSystemShapeType.BoxShell or ParticleSystemShapeType.BoxEdge or ParticleSystemShapeType.Rectangle => shape.scale.magnitude / 2f,
                ParticleSystemShapeType.Mesh or ParticleSystemShapeType.MeshRenderer => mesh != null ? Vector3.Scale(mesh.bounds.extents, shape.scale).magnitude : 0f,
                _ => shape.radius * Largest(shape.scale),
            };
        }
        float life = main.startLifetimeMultiplier;
        float speed = Mathf.Abs(main.startSpeedMultiplier);
        ParticleSystem.VelocityOverLifetimeModule drift = particles.velocityOverLifetime;
        if (drift.enabled)
        {
            speed += new Vector3(drift.xMultiplier, drift.yMultiplier, drift.zMultiplier).magnitude;
        }
        float big = main.startSize3D ? Largest(new Vector3(main.startSizeXMultiplier, main.startSizeYMultiplier, main.startSizeZMultiplier)) : main.startSizeMultiplier;
        float fall = Mathf.Abs(main.gravityModifierMultiplier) * Physics.gravity.magnitude * life * life / 2f;
        return (from + speed * life + big / 2f) * Largest(particles.transform.lossyScale) + fall;
    }

    /// <summary>A trap sleeps only while no scout is within its reach.</summary>
    [HarmonyPatch]
    private static class TrapsWakeInReach
    {
        private static MethodBase TargetMethod() => Method("Patches.CitadelTrapsOptimizationPatch", "IsAnyPlayerNear");

        private static bool Prepare() => TargetMethod() != null;

        private static void Prefix(ref float maxDistSqr) => maxDistSqr = Mathf.Max(maxDistSqr, TrapReach * TrapReach);
    }
}
