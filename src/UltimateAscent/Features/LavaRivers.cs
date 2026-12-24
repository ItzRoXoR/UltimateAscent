using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Splines;

namespace UltimateAscent.Features;

/// <summary>
/// "Smoother Game": the lava rivers of the Caldera and the Kiln are laid along a line, and the engine works out their shape anew
/// each time one wakes: as the level loads, and again as the scouts get there (a seventh of a second for the longest, in one
/// frame, for the very same shape). What was made behind the loading screen is kept while the part of the map sleeps.
/// </summary>
internal static class LavaRivers
{
    private struct River
    {
        internal Mesh shape;
        internal int line;
    }

    /// <summary>The game is switching the parts of a new map off.</summary>
    private static bool goingToSleep;

    private static readonly Dictionary<SplineExtrude, River> kept = new Dictionary<SplineExtrude, River>();

    /// <summary>For the tests: how many were kept and how many woke as they were, and the game's own way whatever the option says.</summary>
    internal static int Kept, AsTheyWere;
    internal static bool Off;

    /// <summary>What was kept for rivers that are no more (nobody got there).</summary>
    internal static void Reset()
    {
        foreach (KeyValuePair<SplineExtrude, River> river in kept.Where(river => river.Key == null).ToList())
        {
            kept.Remove(river.Key);
            if (river.Value.shape != null)
            {
                UnityEngine.Object.Destroy(river.Value.shape);
            }
        }
    }

    /// <summary>All that its shape is made from (in its own space: where it lies does not matter).</summary>
    private static int LineOf(SplineExtrude river)
    {
        unchecked
        {
            int line = river.m_Radius.GetHashCode() * 31 + river.m_Range.GetHashCode();
            line = line * 31 + river.m_SegmentsPerUnit.GetHashCode();
            line = line * 31 + river.m_Sides;
            line = line * 31 + (river.m_Capped ? 1 : 0) + (river.m_FlipNormals ? 2 : 0);
            foreach (Spline spline in river.Splines)
            {
                line = line * 31 + spline.Count + (spline.Closed ? 1 << 20 : 0);
                foreach (BezierKnot knot in spline)
                {
                    line = line * 31 + knot.GetHashCode();
                }
            }
            return line;
        }
    }

    [HarmonyPatch(typeof(MapHandler), nameof(MapHandler.InitializeMap))]
    private static class PartsGoToSleep
    {
        private static void Prefix()
        {
            Reset();
            goingToSleep = Plugin.SmootherGame.Value && !Off;
        }

        private static void Finalizer() => goingToSleep = false;
    }

    /// <summary>A river going to sleep throws its shape away.</summary>
    [HarmonyPatch(typeof(SplineExtrude), "CleanupMesh")]
    private static class KeepsItsShape
    {
        private static bool Prefix(SplineExtrude __instance)
        {
            if (!goingToSleep)
            {
                return true;
            }
            try
            {
                Mesh shape = __instance.m_Mesh;
                // (One made into a mesh of its own from the map's file may be shared with another.)
                if (shape == null || shape == __instance.m_TargetMesh || __instance.m_RebuildRequested || __instance.IsNullOrEmptyContainer())
                {
                    return true;
                }
                kept[__instance] = new River { shape = shape, line = LineOf(__instance) };
                Kept++;
                return false;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"Keeping a lava river's shape failed: {ex.Message}");
                return true;
            }
        }
    }

    /// <summary>As it wakes it has it still: nothing to work out, unless it is another line now.</summary>
    [HarmonyPatch(typeof(SplineExtrude), nameof(SplineExtrude.Rebuild))]
    private static class HasItStill
    {
        private static bool Prefix(SplineExtrude __instance)
        {
            if (kept.Count == 0 || !kept.TryGetValue(__instance, out River river))
            {
                return true;
            }
            kept.Remove(__instance);
            if (river.shape == null || river.shape != __instance.m_Mesh || river.line != LineOf(__instance))
            {
                return true;
            }
            AsTheyWere++;
            return false;
        }
    }
}
