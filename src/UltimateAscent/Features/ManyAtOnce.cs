using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using HarmonyLib;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace UltimateAscent.Features;

/// <summary>
/// "Smoother Game", the mountain's rocks, trees and bushes: all of a kind are drawn at once. The engine does so with everything else that
/// stands about, but not with what changes from a finer to a coarser model by fading one into the other over time, and the game asks for
/// that with nearly every rock and plant it has: over a thousand of them in view, each drawn by itself, three or four times a picture.
/// It gets nothing for it: their looks don't know how to fade, so for half a second both models are simply drawn into each other. Without
/// the fade one model takes the other's place at once. (What can fade, the writing on the Mesa's signposts, still does.)
/// <para>And the list the engine draws them all by is made anew only when something in it has changed. The engine does it for any thing that
/// has, those that were never in it too: the pane the game draws its fog on gets new settings in every frame. The same goes for a changed model: it
/// looks through the whole mountain for things of that shape, also for one it has never drawn there, like the stamina bar's.</para>
/// </summary>
internal static class ManyAtOnce
{
    private static readonly List<LODGroup> groups = new List<LODGroup>(), found = new List<LODGroup>();
    private static readonly List<Material> looks = new List<Material>();
    private static readonly Dictionary<Shader, bool> fades = new Dictionary<Shader, bool>();
    private static bool on;

    /// <summary>For the tests: every rock drawn by itself, or the list made anew for everything, as in the game; and how often the list was left as it was.</summary>
    internal static bool Off, ListOff, SearchOff;
    internal static int ListKept, SearchSpared;

    /// <summary>For the tests: how many groups of models don't fade any more, and what it took (ms) to look through the last scene.</summary>
    internal static int Groups => groups.Count;
    internal static double Took { get; private set; }

    private static bool Wanted => Plugin.SmootherGame.Value && !Off;

    /// <summary>(A scene's things are awake as it is loaded, and first drawn at the end of that frame.)</summary>
    internal static void Listen() => SceneManager.sceneLoaded += (scene, _) =>
    {
        try
        {
            groups.RemoveAll(group => group == null);
            on = Wanted;
            if (on)
            {
                Look(scene, false);
            }
        }
        catch (Exception ex)
        {
            // (Others listen to the engine's word here too.)
            Plugin.Log.LogError($"Looking through '{scene.name}' for what can be drawn at once failed: {ex}");
        }
    };

    /// <summary>The option may be switched in the middle of a climb.</summary>
    internal static void Tick()
    {
        if (on == Wanted)
        {
            return;
        }
        if (on)
        {
            GiveBack();
            return;
        }
        on = true;
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            Look(SceneManager.GetSceneAt(i), true);
        }
    }

    internal static void GiveBack()
    {
        on = false;
        foreach (LODGroup group in groups)
        {
            if (group != null)
            {
                Fade(group, true, true);
            }
        }
        groups.Clear();
    }

    private static void Look(Scene scene, bool drawnAlready)
    {
        Stopwatch time = Stopwatch.StartNew();
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            root.GetComponentsInChildren(true, found);
            foreach (LODGroup group in found)
            {
                if (group.animateCrossFading && group.fadeMode == LODFadeMode.CrossFade && !CanFade(group))
                {
                    Fade(group, false, drawnAlready);
                    groups.Add(group);
                }
            }
        }
        found.Clear();
        Took = time.Elapsed.TotalMilliseconds;
        Plugin.Debug($"Drawn at once: {groups.Count} groups of models in '{scene.name}' ({Took:0} ms)");
    }

    /// <summary>(The engine decides how to draw a thing as it is switched on: what is there already is switched off and on.)</summary>
    private static void Fade(LODGroup group, bool overTime, bool drawnAlready)
    {
        group.animateCrossFading = overTime;
        if (!drawnAlready || !group.gameObject.activeInHierarchy)
        {
            return;
        }
        foreach (LOD model in group.GetLODs())
        {
            foreach (Renderer part in model.renderers)
            {
                if (part != null && part.enabled)
                {
                    part.enabled = false;
                    part.enabled = true;
                }
            }
        }
    }

    private static bool CanFade(LODGroup group)
    {
        foreach (LOD model in group.GetLODs())
        {
            foreach (Renderer part in model.renderers)
            {
                if (part == null)
                {
                    continue;
                }
                part.GetSharedMaterials(looks);
                foreach (Material look in looks)
                {
                    if (look != null && CanFade(look.shader))
                    {
                        return true;
                    }
                }
            }
        }
        return false;
    }

    private static bool CanFade(Shader shader)
    {
        if (!fades.TryGetValue(shader, out bool can))
        {
            fades[shader] = can = shader.keywordSpace.FindKeyword("LOD_FADE_CROSSFADE").isValid;
        }
        return can;
    }

    /// <summary>What has changed is taken out of the list, to be put in as it is now: nothing of the kind if none of it is in there.</summary>
    [HarmonyPatch]
    private static class List
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(CPUDrawInstanceData), nameof(CPUDrawInstanceData.DestroyDrawInstances));

        private static bool Prefix(NativeArray<InstanceHandle> destroyedInstances)
        {
            if (!Plugin.SmootherGame.Value || ListOff)
            {
                return true;
            }
            for (int i = 0; i < destroyedInstances.Length; i++)
            {
                if (destroyedInstances[i].valid)
                {
                    return true;
                }
            }
            ListKept++;
            return false;
        }
    }

    /// <summary>The interface's pictures are models too, and are made anew in every frame in which the stamina bar moves: nothing on the mountain looks like them.</summary>
    [HarmonyPatch(typeof(GPUResidentDrawer), nameof(GPUResidentDrawer.ProcessRendererMaterialAndMeshChanges))]
    private static class NobodysShape
    {
        private static void Prefix(GPUResidentDrawer __instance, ref NativeArray<EntityId> changedMeshes)
        {
            if (changedMeshes.Length == 0 || !Plugin.SmootherGame.Value || SearchOff)
            {
                return;
            }
            NativeParallelHashMap<EntityId, BatchMeshID> drawn = __instance.batcher.instanceCullingBatcher.m_BatchMeshHash;
            for (int i = 0; i < changedMeshes.Length; i++)
            {
                if (drawn.ContainsKey(changedMeshes[i]))
                {
                    return;
                }
            }
            changedMeshes = changedMeshes.GetSubArray(0, 0);
            SearchSpared++;
        }
    }
}
