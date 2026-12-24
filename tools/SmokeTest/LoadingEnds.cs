using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;

namespace UltimateAscent.SmokeTest;

/// <summary>What the host had laid out on the beach as the loading screen went (-1: not told yet).</summary>
[HarmonyPatch(typeof(LoadingScreenHandler), nameof(LoadingScreenHandler.loading), MethodType.Setter)]
internal static class LoadingEnds
{
    internal static int CrabsThen = -1;
    internal static int StonesThen = -1;

    private static void Prefix(bool value)
    {
        if (!value && Map.Ready)
        {
            CrabsThen = Crabs.Spawned;
            StonesThen = GroundItems.Placed.Values.Sum(laid => laid.Count);
        }
    }
}

/// <summary>The ground each stone and stick was laid on, to tell how far it has moved since, and when that was.</summary>
[HarmonyPatch(typeof(GroundItems), nameof(GroundItems.Lay))]
internal static class LaidOn
{
    internal static readonly Dictionary<Item, (Vector3 ground, float when)> Places = new Dictionary<Item, (Vector3, float)>();

    private static void Postfix(RaycastHit ground, Item __result)
    {
        if (__result != null)
        {
            Places[__result] = (ground.point, Time.time);
        }
    }
}
