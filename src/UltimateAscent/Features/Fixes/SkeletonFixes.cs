using System.Runtime.CompilerServices;
using HarmonyLib;
using Photon.Pun;
using UnityEngine;

namespace UltimateAscent.Features.Fixes;

/// <summary>
/// A skeleton (the Book of Bones) is knocked out like any scout when their stamina runs out, instead of dying on the
/// spot as the game has it, where even the weight of an item picked up could kill one. Knocked out, their death timer
/// runs twice as fast as a scout's. If health damage is what ran their stamina out (an injury that empties the bar, or
/// one that lands while it is empty and they are still going down), they die at once, as in the game. On every ascent
/// (the user's).
/// <para>What emptied the bar is the status whose rise took it past the game's line for passing out (as it lands on
/// the bar, not as it is added: the game gathers small amounts and lands them in 2.5% steps), so the steady trickle
/// of hunger or cold a skeleton gets from ascent 15 (A14_WorseItems) does not hide the injury that did it.</para>
/// </summary>
internal static class SkeletonFixes
{
    /// <summary>How many times as fast a knocked-out skeleton's death timer runs as a scout's.</summary>
    internal const float DeathTimerPace = 2f;

    /// <summary>The game's line for passing out: the statuses fill more than this much of the bar.</summary>
    private const float PassOutLine = 0.99f;

    /// <summary>For the tests: skeletons knocked out here (the game would have killed them), and killed by health damage.</summary>
    internal static int KnockedOut;
    internal static int KilledByInjury;

    private sealed class Cause
    {
        internal bool injury;
    }

    /// <summary>Whether health damage emptied each skeleton's bar (on its own player's game).</summary>
    private static readonly ConditionalWeakTable<Character, Cause> causes = new ConditionalWeakTable<Character, Cause>();

    /// <summary>Health damage is what emptied this skeleton's bar.</summary>
    internal static bool EmptiedByInjury(Character character) => character != null && causes.TryGetValue(character, out Cause cause) && cause.injury;

    /// <summary>The bar before a status lands on it: watched only for the player's own skeleton.</summary>
    private static float Before(CharacterAfflictions afflictions)
    {
        Character character = afflictions.character;
        return character != null && character.data != null && character.data.isSkeleton && afflictions.photonView != null && afflictions.photonView.IsMine
            ? afflictions.statusSum
            : float.NaN;
    }

    private static void Landed(CharacterAfflictions afflictions, CharacterAfflictions.STATUSTYPE type, float before)
    {
        if (float.IsNaN(before))
        {
            return;
        }
        float after = afflictions.statusSum;
        if (after <= before + 0.0001f || after <= PassOutLine)
        {
            return;
        }
        bool injury = type == CharacterAfflictions.STATUSTYPE.Injury;
        Cause cause = causes.GetValue(afflictions.character, _ => new Cause());
        if (before <= PassOutLine)
        {
            // This one emptied the bar.
            cause.injury = injury;
        }
        else if (injury)
        {
            // Health damage on an empty bar, while still going down.
            cause.injury = true;
        }
    }

    [HarmonyPatch(typeof(CharacterAfflictions), nameof(CharacterAfflictions.AddStatus))]
    private static class StatusAdded
    {
        private static void Prefix(CharacterAfflictions __instance, out float __state) => __state = Before(__instance);

        private static void Postfix(CharacterAfflictions __instance, CharacterAfflictions.STATUSTYPE statusType, float __state) => Landed(__instance, statusType, __state);
    }

    /// <summary>Weight (and the arrows) land on the bar by being set, as the game counts what is carried.</summary>
    [HarmonyPatch(typeof(CharacterAfflictions), nameof(CharacterAfflictions.SetStatus))]
    private static class StatusSet
    {
        private static void Prefix(CharacterAfflictions __instance, out float __state) => __state = Before(__instance);

        private static void Postfix(CharacterAfflictions __instance, CharacterAfflictions.STATUSTYPE statusType, float __state) => Landed(__instance, statusType, __state);
    }

    /// <summary>
    /// A skeleton whose bar is empty goes down like any scout (the game's fade, then knocked out), unless health damage
    /// emptied it: then the game's own way, dying at once (a checkpoint flag still saves them). Turned to stone, the game's
    /// way too.
    /// </summary>
    [HarmonyPatch(typeof(Character), "HandleLife")]
    private static class KnockedOutNotKilled
    {
        // Last: who another mod keeps from going down stays up (a zombie of True Final Ascent's Spore Bloom).
        [HarmonyPriority(Priority.Last)]
        private static bool Prefix(Character __instance, bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return false;
            }
            CharacterData data = __instance.data;
            if (!data.isSkeleton || data.shouldPetrify)
            {
                return true;
            }
            if (!__instance.refs.afflictions.shouldPassOut)
            {
                if (causes.TryGetValue(__instance, out Cause cause))
                {
                    cause.injury = false;
                }
                return true;
            }
            if (EmptiedByInjury(__instance))
            {
                KilledByInjury++;
                Plugin.Debug($"{__instance.characterName}'s skeleton: health damage emptied the bar; it dies at once.");
                return true;
            }
            data.passOutValue = Mathf.MoveTowards(data.passOutValue, 1f, Time.deltaTime / 5f);
            if (data.passOutValue > 0.999f)
            {
                KnockedOut++;
                Plugin.Debug($"{__instance.characterName}'s skeleton is knocked out (the game would have killed it).");
                __instance.view.RPC("RPCA_PassOut", RpcTarget.All);
            }
            return false;
        }
    }

    /// <summary>A knocked-out skeleton's death timer runs twice as fast as a scout's (whatever pace that has then, ascent 19's doubling included).</summary>
    [HarmonyPatch(typeof(Character), "UpdateVariablesFixed")]
    private static class FasterDeathTimer
    {
        private static void Prefix(Character __instance, out float __state) => __state = __instance.data.deathTimer;

        private static void Postfix(Character __instance, float __state)
        {
            CharacterData data = __instance.data;
            float step = data.deathTimer - __state;
            if (step > 0f && data.isSkeleton && data.fullyPassedOut && !data.dead)
            {
                data.deathTimer += step * (DeathTimerPace - 1f);
            }
        }
    }
}
