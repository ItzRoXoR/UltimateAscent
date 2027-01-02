using HarmonyLib;
using UnityEngine;

namespace UltimateAscent.Features;

/// <summary>
/// Calm bees notice a scout who comes within 6 m of them (the user's, 2026-12-28; the game: 5 m), on every ascent, custom
/// runs included: a hive's, the swarms that wait on the peak's hill (see <see cref="ScatteredBees"/>), an ambush that has
/// calmed down. They lose interest a metre farther out than they notice, as in the game (7 m; the game: 6 m): else they
/// would forget a scout they have only just noticed. Angry bees keep the game's 7 m for both.
/// <para>
/// The game measures from the middle of the swarm, and a burning Torch holds that 6.25 m off (see <see cref="TorchBees"/>).
/// So whoever has one is noticed there too; they could walk right up to a hive otherwise.
/// </para>
/// </summary>
internal static class CalmBees
{
    internal const float Notices = 6f;

    /// <summary>A scout with a burning Torch: a little farther than it holds the bees off.</summary>
    internal const float NoticesTorch = TorchBees.Middle + 0.25f;

    /// <summary>For the tests: swarms that appear now notice as in the game, and no Torch from farther off.</summary>
    internal static bool Off;

    /// <summary>From how far off this swarm notices this scout now.</summary>
    internal static float Reach(BeeSwarm swarm, Character scout)
    {
        float reach = swarm.beesAngry ? swarm.hiveAggroDistance : swarm.defaultAggroDistance;
        return !Off && reach < NoticesTorch && TorchBees.HeldBy(scout) ? NoticesTorch : reach;
    }

    [HarmonyPatch(typeof(BeeSwarm), nameof(BeeSwarm.Awake))]
    private static class NoticeFromFartherOff
    {
        // (Swarms another mod gives a wider reach keep that: True Final Ascent's Pollen Storm.)
        private static void Postfix(BeeSwarm __instance)
        {
            if (!Off && __instance.defaultAggroDistance < Notices)
            {
                __instance.deAggroDistance += Notices - __instance.defaultAggroDistance;
                __instance.defaultAggroDistance = Notices;
            }
        }
    }

    /// <summary>The game has just looked for somebody and found nobody: is there a burning Torch it stopped short of?</summary>
    [HarmonyPatch(typeof(BeeSwarm), nameof(BeeSwarm.UpdateAggro))]
    private static class NoticeTorches
    {
        [HarmonyPriority(Priority.First)]
        private static void Postfix(BeeSwarm __instance, bool __runOriginal)
        {
            // (Bees that have come to the end of their range look for nobody, as in the game.)
            if (!__runOriginal || !__instance.photonView.IsMine || __instance.currentAggroCharacter != null || !TorchBees.AnyHeld
                || (__instance.beehive != null && __instance.currentLastSawHiveDistance > __instance.maxHiveDistance - __instance.hiveAggroDistance))
            {
                return;
            }
            __instance.currentAggroCharacter = Nearest(__instance);
        }
    }

    /// <summary>The scout this swarm would go for now, or null: the nearest it notices.</summary>
    internal static Character Nearest(BeeSwarm swarm)
    {
        float nearest = float.PositiveInfinity;
        Character found = null;
        foreach (Character scout in Character.AllCharacters)
        {
            if (scout == null || !scout.data.fullyConscious || FastForwardHold.Hidden(scout))
            {
                continue;
            }
            float away = Vector3.Distance(scout.Center, swarm.transform.position);
            if (away < nearest && away < Reach(swarm, scout))
            {
                nearest = away;
                found = scout;
            }
        }
        return found;
    }
}
