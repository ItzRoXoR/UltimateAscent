using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace UltimateAscent.Features.Fixes;

/// <summary>
/// Everyone hears the bees (every ascent). The game turns a swarm's two loops (hovering, and after somebody) up and down
/// only on the game that runs the swarm, the host's; for everyone else they stayed as they start. Now each game does it
/// for itself. Whom a swarm is after is not sent to the others, so they work it out by the game's own rules from what they
/// have: where the swarm, its hive and the scouts are, and whether the bees are angry.
/// </summary>
internal static class BeeFixes
{
    /// <summary>The game's own volume and pace for the loops.</summary>
    internal const float Loud = 0.75f;
    private const float Pace = 2f;

    private sealed class After
    {
        internal Character scout;
        internal bool known;
    }

    private static readonly ConditionalWeakTable<BeeSwarm, After> after = new ConditionalWeakTable<BeeSwarm, After>();

    [HarmonyPatch(typeof(BeeSwarm), nameof(BeeSwarm.UpdateBeehavior))]
    internal static class HeardByEveryone
    {
        private static void Postfix(BeeSwarm __instance)
        {
            if (__instance.photonView == null || __instance.photonView.IsMine)
            {
                return;
            }
            bool chasing = AfterSomebody(__instance);
            float step = Time.deltaTime * Pace;
            __instance.beeAngryLoop.volume = Mathf.Lerp(__instance.beeAngryLoop.volume, chasing ? Loud : 0f, step);
            __instance.beeIdleLoop.volume = Mathf.Lerp(__instance.beeIdleLoop.volume, chasing ? 0f : Loud, step);
        }
    }

    private static bool AfterSomebody(BeeSwarm swarm)
    {
        if (swarm.dispersing)
        {
            return false;
        }
        After now = after.GetOrCreateValue(swarm);
        if (!now.known)
        {
            now.known = true;
            now.scout = A17_BeeAmbush.SentAfter(swarm);
        }
        // A carried hive: after whoever carries it.
        Beehive hive = swarm.beehive;
        if (hive != null && hive.item != null && hive.item.holderCharacter != null && Vector3.Distance(hive.transform.position, swarm.transform.position) <= swarm.maxHiveDistance)
        {
            now.scout = hive.item.holderCharacter;
            return true;
        }
        if (now.scout == null || !now.scout.data.fullyConscious || Lost(swarm, now.scout))
        {
            now.scout = Nearest(swarm);
        }
        return now.scout != null;
    }

    private static bool Lost(BeeSwarm swarm, Character scout)
    {
        if (A17_BeeAmbush.IsSent(swarm))
        {
            return A17_BeeAmbush.Lost(swarm, scout);
        }
        Vector3 home = swarm.beehive != null ? swarm.beehive.transform.position : swarm.lastSawBeehivePosition;
        return (!swarm.hiveDestroyed && Vector3.Distance(home, swarm.transform.position) > swarm.maxHiveDistance)
            || Vector3.Distance(scout.Center, swarm.transform.position) > (swarm.beesAngry ? swarm.hiveAggroDistance : swarm.deAggroDistance);
    }

    private static Character Nearest(BeeSwarm swarm)
    {
        float nearest = swarm.beesAngry ? swarm.hiveAggroDistance : swarm.defaultAggroDistance;
        Character found = null;
        foreach (Character scout in Character.AllCharacters)
        {
            if (scout == null || !scout.data.fullyConscious)
            {
                continue;
            }
            float away = Vector3.Distance(scout.Center, swarm.transform.position);
            if (away < nearest)
            {
                nearest = away;
                found = scout;
            }
        }
        return found;
    }
}
