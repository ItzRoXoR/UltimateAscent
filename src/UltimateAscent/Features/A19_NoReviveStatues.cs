using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UnityEngine;

namespace UltimateAscent.Features;

/// <summary>
/// Ascent 19 (More Ascents, extended): no more revive statues, revives come at a price, and the death timer runs faster.
/// <list type="bullet">
/// <item>The statues at the end of each part of the climb (they revive the dead, or hand out an
/// artifact if nobody died) are gone: they stay in the scene (the game still looks them up for
/// campfire bookkeeping) but are invisible, cannot be touched, never revive and never hand out
/// items.</item>
/// <item>Every other way back to life still works (scout effigies, skeletons, the Nadir...), but
/// every revive adds 15 curse, also the ones that give the game's no status at all, and no revive
/// takes petrification away any more (the game removes 75).</item>
/// <item>An unconscious scout's death timer runs twice as fast (the user's, 2027-01-02).</item>
/// </list>
/// </summary>
internal static class A19_NoReviveStatues
{
    private sealed class Hidden
    {
    }

    internal const float ReviveCurse = 0.15f;

    /// <summary>
    /// How many times as fast a scout's death timer runs, whatever pace the game gives it: 30 s instead of 60, 5 instead of
    /// 10 once nobody is left up and nothing on the bar heals, 1.5 instead of 3 with E held to give up. Carried by another
    /// scout it stands still, as in the game. A skeleton's runs twice as fast as that (<see cref="Fixes.SkeletonFixes"/>).
    /// </summary>
    internal const float DeathTimerPace = 2f;

    private static ConditionalWeakTable<RespawnChest, Hidden> hidden = new ConditionalWeakTable<RespawnChest, Hidden>();
    private static float nextScan;

    private static bool On => Rules.Enabled(Lvl.NoReviveStatues);

    internal static void Reset()
    {
        hidden = new ConditionalWeakTable<RespawnChest, Hidden>();
        nextScan = 0f;
        faintOfTfa = false;
    }

    /// <summary>Called every frame; hides newly loaded statues about once a second.</summary>
    internal static void Tick()
    {
        if (!On || Time.unscaledTime < nextScan)
        {
            return;
        }
        nextScan = Time.unscaledTime + 1f;
        List<Luggage> all = Luggage.ALL_LUGGAGE;
        for (int i = 0; i < all.Count; i++)
        {
            if (all[i] is RespawnChest statue && statue != null && !hidden.TryGetValue(statue, out _))
            {
                Hide(statue);
            }
        }
    }

    private static void Hide(RespawnChest statue)
    {
        hidden.Add(statue, new Hidden());
        foreach (Renderer renderer in statue.GetComponentsInChildren<Renderer>(includeInactive: true))
        {
            renderer.enabled = false;
        }
        foreach (Collider collider in statue.GetComponentsInChildren<Collider>(includeInactive: true))
        {
            collider.enabled = false;
        }
        Plugin.Debug("Ascent 19: hid a revive statue at " + statue.transform.position);
    }

    [HarmonyPatch(typeof(RespawnChest), nameof(RespawnChest.IsInteractible))]
    private static class NotInteractible
    {
        private static bool Prefix(ref bool __result)
        {
            if (!On)
            {
                return true;
            }
            __result = false;
            return false;
        }
    }

    [HarmonyPatch(typeof(Luggage), nameof(Luggage.IsConstantlyInteractable))]
    private static class NotConstantlyInteractible
    {
        private static bool Prefix(Luggage __instance, ref bool __result)
        {
            if (!On || !(__instance is RespawnChest))
            {
                return true;
            }
            __result = false;
            return false;
        }
    }

    [HarmonyPatch(typeof(RespawnChest), nameof(RespawnChest.Interact_CastFinished))]
    private static class NoTouch
    {
        private static bool Prefix()
        {
            return !On;
        }
    }

    [HarmonyPatch(typeof(RespawnChest), nameof(RespawnChest.SpawnItems))]
    private static class NoReviveNoItems
    {
        private static bool Prefix(ref List<PhotonView> __result)
        {
            if (!On)
            {
                return true;
            }
            __result = new List<PhotonView>();
            return false;
        }
    }

    [HarmonyPatch(typeof(Ascents), "get_" + nameof(Ascents.revivalCurse))]
    private static class Revival
    {
        private static void Postfix(ref float __result)
        {
            if (On)
            {
                __result = ReviveCurse;
            }
        }
    }

    /// <summary>
    /// True Final Ascent knocked the player's scout out on purpose: its sandstorm keeps them asleep for as long as it blows,
    /// counting on the game's own timer, so that timer stays as it is until they are up again.
    /// </summary>
    private static bool faintOfTfa;

    [HarmonyPatch(typeof(Character), nameof(Character.RPCA_PassOut))]
    private static class WhoseFaint
    {
        private static void Prefix(Character __instance)
        {
            if (__instance.IsLocal)
            {
                faintOfTfa = Compat.Tfa.Causing;
            }
        }
    }

    /// <summary>Each player's game runs its own scout's timer out; the others count along (the host keeps it for a scout who leaves).</summary>
    [HarmonyPatch(typeof(Character), "UpdateVariablesFixed")]
    private static class FasterDeathTimer
    {
        private static void Prefix(Character __instance, out float __state) => __state = __instance.data.deathTimer;

        private static void Postfix(Character __instance, float __state)
        {
            CharacterData data = __instance.data;
            float step = data.deathTimer - __state;
            if (step > 0f && data.fullyPassedOut && !data.dead && Rules.Enabled(Lvl.DeathTimer) && !(faintOfTfa && __instance.IsLocal))
            {
                data.deathTimer += step * (DeathTimerPace - 1f);
            }
        }
    }

    [HarmonyPatch(typeof(Character), nameof(Character.ReviveCharacter))]
    private static class CursedRevives
    {
        private static void Prefix(Character __instance, out int __state)
        {
            __state = __instance.data.petrifyAmount;
        }

        private static void Postfix(Character __instance, bool applyStatus, int __state)
        {
            if (!On || !__instance.IsLocal)
            {
                return;
            }
            if (__instance.data.petrifyAmount < __state)
            {
                __instance.data.SetPetrify(__state);
            }
            if (!applyStatus)
            {
                // Revives that give no status (scout effigies, the Nadir) still curse.
                __instance.refs.afflictions.AddStatus(CharacterAfflictions.STATUSTYPE.Curse, ReviveCurse);
            }
        }
    }
}
