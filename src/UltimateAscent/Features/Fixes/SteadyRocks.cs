using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace UltimateAscent.Features.Fixes;

/// <summary>
/// A flaw of the game's, on every ascent: the engine gives each rock a finer or a coarser model by how big the rock is on the screen, and
/// the game widens the view by up to 50 degrees while a scout holds on to a wall. Everything counts as half as big or less then, the very rock
/// in the scout's hands too: it gets a coarser model, whose edges are not the ones one can stand on. Whoever climbs the fast way, letting go and
/// grabbing again higher up, has the view swing with every grab (at 100 + 45 degrees between 112 and 133, two or three times a second), and the
/// rocks with it: over a hundred changes a second in view were counted, each of them two models drawn into each other for half a second.
/// <list type="bullet">
/// <item>The models are chosen by the view the scout walks with, also while they climb. (A narrower one, as through binoculars, counts as it is.)</item>
/// <item>They are chosen from a place that follows the camera in steps of half a metre: a rock just between two models doesn't change them
/// with every breath of whoever hangs on the wall.</item>
/// <item>Whatever can be climbed or stood on within <see cref="Near"/> has its finest model, whatever the World Quality is, or another mod
/// (PeakOptimizer) makes of it.</item>
/// </list>
/// </summary>
internal static class SteadyRocks
{
    /// <summary>So far from the camera (m) rocks have their finest model; they keep it until they are <see cref="Further"/> further off.</summary>
    internal const float Near = 35f;

    private const float Further = 8f, Sway = 0.5f;

    /// <summary>It looks around again once the camera has moved so far (m), at most so often, and now and then where it stays (s).</summary>
    private const float Moved = 3f, AtMostEvery = 0.25f, AtLeastEvery = 2f;

    private static readonly Dictionary<Collider, LODGroup[]> modelsOf = new Dictionary<Collider, LODGroup[]>();
    private static readonly List<LODGroup> some = new List<LODGroup>();
    private static readonly LODGroup[] none = new LODGroup[0];
    private static HashSet<LODGroup> fine = new HashSet<LODGroup>(), found = new HashSet<LODGroup>();
    private static Collider[] around = new Collider[1024];
    private static Vector3 lookedFrom, chosenFrom;
    private static float notBefore, atLast;
    private static FovSetting view;

    /// <summary>For the tests: all of it, the near rocks, or the choice of the models as in the game.</summary>
    internal static bool Off, NearOff, ViewOff;

    /// <summary>For the tests: how many rocks have their finest model now, and how often one was given it or let go again.</summary>
    internal static int Fine => fine.Count;
    internal static int Changes;

    internal static void Tick()
    {
        if (Off || NearOff || MainCamera.instance == null)
        {
            GiveBack();
            return;
        }
        float time = Time.unscaledTime;
        if (time < notBefore)
        {
            return;
        }
        Vector3 eye = MainCamera.instance.transform.position;
        if (time < atLast && (eye - lookedFrom).sqrMagnitude < Moved * Moved)
        {
            return;
        }
        lookedFrom = eye;
        notBefore = time + AtMostEvery;
        atLast = time + AtLeastEvery;
        LookAround(eye);
    }

    private static void LookAround(Vector3 eye)
    {
        int many;
        while ((many = Physics.OverlapSphereNonAlloc(eye, Near + Further, around, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore)) == around.Length)
        {
            around = new Collider[around.Length * 2];
        }
        found.Clear();
        for (int i = 0; i < many; i++)
        {
            Collider solid = around[i];
            LODGroup[] rocks = ModelsOf(solid);
            if (rocks.Length == 0)
            {
                continue;
            }
            // (Also what the camera may come near to before the next look.)
            bool near = solid.bounds.SqrDistance(eye) <= (Near + Moved) * (Near + Moved);
            foreach (LODGroup rock in rocks)
            {
                if (rock != null && (near || fine.Contains(rock)))
                {
                    found.Add(rock);
                }
            }
        }
        foreach (LODGroup rock in fine)
        {
            if (rock != null && !found.Contains(rock))
            {
                rock.ForceLOD(-1);
                Changes++;
            }
        }
        foreach (LODGroup rock in found)
        {
            if (!fine.Contains(rock))
            {
                rock.ForceLOD(0);
                Changes++;
            }
        }
        (fine, found) = (found, fine);
    }

    /// <summary>
    /// The models of a solid shape. A rock of PEAK's is its shape, and right below that hangs the group of its models; trees and mushrooms
    /// have shape and models side by side, or both a step apart. (What is under one roof with many others belongs to none of them.)
    /// </summary>
    internal static LODGroup[] ModelsOf(Collider solid)
    {
        if (modelsOf.TryGetValue(solid, out LODGroup[] models))
        {
            return models;
        }
        some.Clear();
        Transform at = solid.transform;
        for (int up = 0; up < 3 && at != null && some.Count == 0; up++, at = at.parent)
        {
            if (at.TryGetComponent(out LODGroup own))
            {
                some.Add(own);
                break;
            }
            int below = at.childCount;
            for (int i = 0; i < below && below <= 12; i++)
            {
                if (at.GetChild(i).TryGetComponent(out LODGroup one))
                {
                    some.Add(one);
                }
            }
        }
        return modelsOf[solid] = some.Count == 0 ? none : some.ToArray();
    }

    /// <summary>A new scene: nothing of the old one is left.</summary>
    internal static void Reset()
    {
        modelsOf.Clear();
        fine.Clear();
        found.Clear();
        notBefore = atLast = 0f;
    }

    internal static void GiveBack()
    {
        if (fine.Count == 0)
        {
            return;
        }
        foreach (LODGroup rock in fine)
        {
            if (rock != null)
            {
                rock.ForceLOD(-1);
            }
        }
        fine.Clear();
        notBefore = atLast = 0f;
    }

    /// <summary>The view the scout walks with, as the game reads it from its setting.</summary>
    internal static float WalkingView
    {
        get
        {
            view ??= GameHandler.Instance.SettingsHandler.GetSetting<FovSetting>();
            return view.Value < 60f ? 70f : view.Value;
        }
    }

    [HarmonyPatch(typeof(UniversalRenderer), nameof(UniversalRenderer.SetupCullingParameters))]
    private static class ChosenAsIfStanding
    {
        private static void Postfix(ref ScriptableCullingParameters cullingParameters, ref CameraData cameraData)
        {
            if (Off || ViewOff || MainCamera.instance == null || cameraData.camera != MainCamera.instance.cam)
            {
                return;
            }
            LODParameters by = cullingParameters.lodParameters;
            if ((by.cameraPosition - chosenFrom).sqrMagnitude > Sway * Sway)
            {
                chosenFrom = by.cameraPosition;
            }
            by.cameraPosition = chosenFrom;
            by.fieldOfView = Mathf.Min(by.fieldOfView, WalkingView);
            cullingParameters.lodParameters = by;
        }
    }
}
