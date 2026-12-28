using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Photon.Pun;
using UnityEngine;

namespace UltimateAscent.Features.Fixes;

/// <summary>
/// What the ground does to a scout ends where they leave it (the user's, 2026-12-28), on every ascent and whatever takes
/// them up: a rope, a vine, a gem, a balloon. Three of the game's effects went on in the air above it.
/// <list type="bullet">
/// <item>Rock near lava is hot because the game burns every scout less than 10 m above a lava's level (the Caldera's, the
/// Kiln's), the lower the more, and does not look what is between: on an Anti-Rope high above such a rock they burned like
/// on the rock itself. Now rock under a scout keeps the lava's heat from them once they are well off it. Standing on it or
/// climbing it burns as ever, and so does the air over open lava, as high up as in the game.</item>
/// <item>Water (the Gloom's swamp, the Roots, the sea) slows walking and weakens jumps, and the game let go only of
/// somebody who stands on dry ground: up a rope or thrown into the air by the Initiative gem they kept the swamp's drag,
/// down to a third of their speed in the air. Now it ends once they are out of it: holding on to something, or more than
/// 1 m above it. A plain jump out of the water does not get that high: it stays as slow as in the game.</item>
/// <item>A fly trap (the Gloom's; the clown chest's, 21, is a copy of it) held a scout wherever they went: caught, one could
/// climb a rope beside it and was still chewed on and poisoned 10 m up. Now it lets go of one whose chest is more than 2.5 m
/// above its mouth. Struggling lifts one 0.6 m, and the gem no higher: nobody gets away like that who did not before.</item>
/// </list>
/// Each player's game works them out for its own scout.
/// </summary>
internal static class OffTheGround
{
    /// <summary>
    /// A scout's chest is this high above the rock when its heat begins to fade, and so high when it is gone. (It is 0.9 m up
    /// when they stand and 1.8 m at the top of a jump: hopping is no way out of the heat.)
    /// </summary>
    internal const float Fades = 2f;
    internal const float Gone = 3f;

    /// <summary>So far out of the water nothing of it is left.</summary>
    internal const float Dry = 1f;

    /// <summary>A fly trap holds nobody whose chest is higher than this above its mouth.</summary>
    internal const float TrapReach = 2.5f;

    /// <summary>For the tests: all as in the game.</summary>
    internal static bool Off;

    /// <summary>What the game lets scouts stand on, players aside.</summary>
    private static int Solid => HelperFunctions.terrainMapMask | HelperFunctions.DefaultMask;

    /// <summary>Lava this much over a rock's highest point has it covered.</summary>
    private const float Covered = 0.2f;

    /// <summary>With no rock straight below, one this near to the side does as well (a rope sways).</summary>
    private const float Beside = 1f;

    private static readonly Vector3[] sides = { Vector3.forward * Beside, Vector3.right * Beside, Vector3.back * Beside, Vector3.left * Beside };
    private static readonly RaycastHit[] hits = new RaycastHit[32];

    private sealed class Kind
    {
        internal bool ground;
    }

    private static readonly ConditionalWeakTable<Collider, Kind> kinds = new ConditionalWeakTable<Collider, Kind>();

    /// <summary>A part of the map, not a vine or a chain, nor lava, nor what scouts have put there (a Shelf Fungus, a beanstalk, a stove).</summary>
    private static bool IsGround(Collider solid)
    {
        if (!kinds.TryGetValue(solid, out Kind kind))
        {
            PhotonView view = solid.GetComponentInParent<PhotonView>();
            kind = new Kind
            {
                ground = (view == null || !view.isRuntimeInstantiated) && solid.GetComponentInParent<JungleVine>() == null && solid.GetComponentInParent<Lava>() == null
            };
            kinds.Add(solid, kind);
        }
        return kind.ground;
    }

    /// <summary>The highest rock below this place that the lava does not cover, or minus infinity.</summary>
    private static float RockUnder(Vector3 at, float lava)
    {
        float highest = float.NegativeInfinity;
        int count = Physics.RaycastNonAlloc(at, Vector3.down, hits, at.y - lava, Solid, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            float top = hits[i].point.y;
            if (top > lava + Covered && top > highest && IsGround(hits[i].collider))
            {
                highest = top;
            }
        }
        return highest;
    }

    /// <summary>How much of the heat of a lava at this level gets to a scout above it: all of it, or less where there is rock below them.</summary>
    internal static float Share(Character scout, float lava)
    {
        CharacterData data = scout.data;
        if (data.currentClimbHandle != null || (data.isClimbing && (data.climbHit.collider == null || IsGround(data.climbHit.collider))))
        {
            return 1f;
        }
        Vector3 at = scout.Center;
        if (data.isGrounded)
        {
            // (On an edge the chest may be beyond it.)
            at = new Vector3(data.groundPos.x, at.y, data.groundPos.z);
        }
        float rock = RockUnder(at, lava);
        if (float.IsNegativeInfinity(rock))
        {
            foreach (Vector3 side in sides)
            {
                if (!Physics.Linecast(at, at + side, Solid, QueryTriggerInteraction.Ignore))
                {
                    rock = Mathf.Max(rock, RockUnder(at + side, lava));
                }
            }
        }
        return float.IsNegativeInfinity(rock) ? 1f : Mathf.InverseLerp(Gone, Fades, at.y - rock);
    }

    [HarmonyPatch(typeof(Lava), nameof(Lava.Heat))]
    private static class HotRock
    {
        private static bool Prefix(Lava __instance, out float? __state)
        {
            __state = null;
            Character scout = Character.localCharacter;
            // (It burns ten times a second at most: only then it matters.)
            if (Off || scout == null || __instance.counter + Time.deltaTime < __instance.heatRate)
            {
                return true;
            }
            float above = scout.Center.y - __instance.transform.position.y;
            if (above <= 0f || above >= __instance.height || __instance.OutsideBounds(scout.Center))
            {
                return true;
            }
            float share = Share(scout, __instance.transform.position.y);
            if (share <= 0f)
            {
                __instance.counter = 0f;
                return false;
            }
            if (share < 1f)
            {
                __state = __instance.heat;
                __instance.heat *= share;
            }
            return true;
        }

        private static void Finalizer(Lava __instance, float? __state)
        {
            if (__state.HasValue)
            {
                __instance.heat = __state.Value;
            }
        }
    }

    [HarmonyPatch(typeof(WaterZone), nameof(WaterZone.FixedUpdate))]
    private static class OutOfTheWater
    {
        private static void Prefix(WaterZone __instance)
        {
            if (!Off)
            {
                LetGo(__instance, Character.AllCharacters);
                LetGo(__instance, Character.AllBotCharacters);
            }
        }
    }

    [HarmonyPatch(typeof(VenusFlyTrap), nameof(VenusFlyTrap.FixedUpdate))]
    private static class OutOfTheTrap
    {
        // (Its own game lets a scout go, as when they have struggled free.)
        private static void Prefix(VenusFlyTrap __instance)
        {
            Character held = __instance._targetPlayer;
            if (!Off && held != null && held.IsLocal && held.Center.y - __instance.dragToPoint.position.y > TrapReach)
            {
                __instance.view.RPC("RPC_LetGo", RpcTarget.All);
            }
        }
    }

    private static void LetGo(WaterZone water, List<Character> scouts)
    {
        foreach (Character scout in scouts)
        {
            if (scout == null || !water.trackedCharacters.TryGetValue(scout, out WaterZone.InWaterState state) || state == WaterZone.InWaterState.NONE || scout.data.isGrounded)
            {
                continue;
            }
            float away = Mathf.Min(water.zoneBounds.SqrDistance(scout.Center),
                Mathf.Min(water.zoneBounds.SqrDistance(scout.GetBodypart(BodypartType.Foot_L).transform.position), water.zoneBounds.SqrDistance(scout.GetBodypart(BodypartType.Foot_R).transform.position)));
            if (away > Dry * Dry || (away > 0f && (scout.data.isClimbingAnything || scout.data.currentClimbHandle != null || scout.data.isCarried)))
            {
                water.trackedCharacters[scout] = WaterZone.InWaterState.NONE;
            }
        }
    }
}
