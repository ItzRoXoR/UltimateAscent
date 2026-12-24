using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Peak;
using Peak.Afflictions;
using UnityEngine;

namespace UltimateAscent.Features;

/// <summary>
/// Ascent 17: what was charred (<see cref="A17_HotCampfires"/>, <see cref="A17_LavaAndBlastCooking"/>, or together with the
/// backpack it was in, <see cref="BurnedItems"/>) stays ruined.
/// <para>The game makes a thing anew whenever it is put away, taken out, dropped or picked up: from its prefab, and the data
/// it keeps. A rope stays ruined, as its prefab says that any cooking ruins it; the mod says so only of the copy being
/// charred, so the next one worked again. What the data does keep is the cook level, and from ascent 17 only charring
/// gets a thing this far (the sun stops at burnt): a copy with that level is ruined again, the game's own way.</para>
/// <para>Food and drink are not ruined: charred, they are the game's burnt food, still eaten, for no hunger and the game's
/// poison (<see cref="CharredFood"/>).</para>
/// <para>Worn things work from their data alone: a ruined Jetpack or Rocketpack does not fly, a ruined Auto-Parachute does
/// not open. Backpacks still hold things.</para>
/// <para>Spared, only turned black: what the game lets nobody cook (the gems, the Ancient Idol, the Checkpoint Flag; explosions
/// and a burning backpack char them all the same), the Strange Gem, and Scout's Honor, which the four gems make once a
/// climb and which alone opens the way to the Void.</para>
/// </summary>
internal static class A17_Ruined
{
    private const string ScoutsHonorTag = "ScoutsHonor";

    /// <summary>The poison in food cooked this far, as in the game (0.1 at each of the last two levels).</summary>
    private const float CharredPoison = 0.2f;

    /// <summary>The game's words for using up food and drink.</summary>
    private static readonly HashSet<string> EatingWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "eat", "drink", "lick" };

    /// <summary>A thing with this data was charred to ruin.</summary>
    internal static bool Is(ItemInstanceData data)
    {
        return BurnedItems.CookedLevel(data) >= BurnedItems.RuinedCookLevel && A17_HotCampfires.On;
    }

    /// <summary>What the scout wears in the backpack slot was charred to ruin.</summary>
    internal static bool Worn(Character scout)
    {
        BackpackSlot worn = scout != null && scout.player != null ? scout.player.backpackSlot : null;
        return worn != null && !worn.IsEmpty() && Is(worn.data);
    }

    /// <summary>What a scout eats or drinks: it fills hunger, or (an Energy Drink, a Napberry) eating or drinking uses it up.</summary>
    internal static bool IsFood(Item item)
    {
        return item != null && (item.TryGetComponent(out Action_RestoreHunger _)
            || (item.TryGetComponent(out Action_Consume _) && item.UIData?.mainInteractPrompt is string use && EatingWords.Contains(use)));
    }

    /// <summary>
    /// Food stays food, as in the game: the game's own numbers for food cooked this far, 20 poison and no extra stamina,
    /// and no hunger either (the game leaves a big meal some of it). So is what the game's cooking never changes (Fortified
    /// Milk, a Sports Drink; <see cref="RuinedAgain"/>), and a Medicinal Root, which would still take poison away. What else
    /// a food does stays as the game's cooking leaves it.
    /// </summary>
    [HarmonyPatch(typeof(ItemCooking), nameof(ItemCooking.ChangeStatsCooked))]
    private static class CharredFood
    {
        private static void Prefix(ItemCooking __instance)
        {
            if (__instance.wreckWhenCooked && IsFood(__instance.item))
            {
                __instance.wreckWhenCooked = false;
            }
        }

        private static void Postfix(ItemCooking __instance, int totalCooked)
        {
            if (totalCooked < BurnedItems.RuinedCookLevel || !A17_HotCampfires.On || !IsFood(__instance.item))
            {
                return;
            }
            foreach (Action_RestoreHunger filling in __instance.GetComponents<Action_RestoreHunger>())
            {
                filling.restorationAmount = 0f;
            }
            foreach (Action_GiveExtraStamina giving in __instance.GetComponents<Action_GiveExtraStamina>())
            {
                giving.amount = 0f;
            }
            // (The game puts its poison into the first; a root has a second, for what a cooked one cures.)
            float poison = CharredPoison;
            foreach (Action_ModifyStatus status in __instance.GetComponents<Action_ModifyStatus>())
            {
                if (status.statusType == CharacterAfflictions.STATUSTYPE.Poison)
                {
                    status.changeAmount = Mathf.Max(status.changeAmount, poison);
                    poison = 0f;
                }
            }
        }
    }

    /// <summary>Fortified Milk makes its drinker invincible, to its own poison too: a charred one's comes just before.</summary>
    [HarmonyPatch(typeof(Action_ApplyAffliction), nameof(Action_ApplyAffliction.RunAction))]
    private static class PoisonBeforeInvincibility
    {
        private static void Prefix(Action_ApplyAffliction __instance)
        {
            if (!(__instance.affliction is Affliction_Invincibility) || __instance.item == null || !Is(__instance.item.data) || !IsFood(__instance.item))
            {
                return;
            }
            foreach (Action_ModifyStatus status in __instance.GetComponents<Action_ModifyStatus>())
            {
                if (status.statusType == CharacterAfflictions.STATUSTYPE.Poison)
                {
                    status.RunAction();
                    // (Its own turn is still to come.)
                    status.changeAmount = 0f;
                }
            }
        }
    }

    [HarmonyPatch(typeof(ItemCooking), nameof(ItemCooking.UpdateCookedBehavior))]
    private static class RuinedAgain
    {
        private static void Prefix(ItemCooking __instance)
        {
            if (__instance.item == null || !Is(__instance.item.data))
            {
                return;
            }
            if (IsFood(__instance.item))
            {
                __instance.ignoreDefaultCookBehavior = false;
            }
            else
            {
                __instance.wreckWhenCooked = true;
            }
        }
    }

    [HarmonyPatch(typeof(ItemCooking), nameof(ItemCooking.Wreck))]
    private static class Ruin
    {
        private static bool Prefix(ItemCooking __instance)
        {
            if (Spared(__instance))
            {
                return false;
            }
            PutOut(__instance);
            __instance.item.canUseOnFriend = false;
            return true;
        }
    }

    private static bool Spared(ItemCooking cooking)
    {
        if (cooking.canBeCooked && !cooking.TryGetComponent(out AmuletBase _) && !cooking.CompareTag(ScoutsHonorTag))
        {
            return false;
        }
        // (Not what any cooking ruins in the game itself.)
        return !(cooking.item != null && ItemDatabase.TryGetItem(cooking.item.itemID, out Item prefab) && prefab.TryGetComponent(out ItemCooking original) && original.wreckWhenCooked);
    }

    /// <summary>
    /// A ruined light goes out. The part that burns its fuel goes with the ruin, and its flame would stay: a Torch or a Candle
    /// charred while lit would burn for ever, the Candle keeping the Gloom's ghosts away.
    /// </summary>
    private static void PutOut(ItemCooking cooking)
    {
        if (cooking.TryGetComponent(out Lantern lantern))
        {
            lantern.LightLantern(false);
            lantern.lanternLight.gameObject.SetActive(false);
            lantern.fireParticle.Stop(false, ParticleSystemStopBehavior.StopEmitting);
            lantern.lightParticle.Stop(false, ParticleSystemStopBehavior.StopEmitting);
        }
        if (cooking.TryGetComponent(out Candle candle))
        {
            candle.LightCandle(false);
            candle.awakeField.SetActive(false);
            candle.fireParticle.Stop(false, ParticleSystemStopBehavior.StopEmitting);
            candle.fireParticle2.Stop(false, ParticleSystemStopBehavior.StopEmitting);
        }
    }

    [HarmonyPatch(typeof(CharacterMovement), "TryJetpack")]
    private static class JetpackGivesNothing
    {
        private static bool Prefix(Character ___character, ref bool __result)
        {
            if (!Worn(___character))
            {
                return true;
            }
            __result = false;
            return false;
        }
    }

    /// <summary>A ruined Jetpack takes no fuel: its wheel does not offer it (one on the ground has lost the part that takes it).</summary>
    [HarmonyPatch(typeof(BackpackWheel), nameof(BackpackWheel.InitWheel))]
    private static class NoFuelOffered
    {
        private static void Postfix(BackpackWheel __instance, BackpackReference bp)
        {
            if (__instance.jetpackSlice.gameObject.activeSelf && Is(bp.GetItemInstanceData()))
            {
                __instance.jetpackSlice.gameObject.SetActive(false);
                __instance.fuelGauge.SetActive(false);
            }
        }
    }

    /// <summary>(Nor does one ruined while its wheel was open.)</summary>
    [HarmonyPatch(typeof(BackpackWheel), "TryFuel")]
    private static class NoFuelTaken
    {
        private static bool Prefix(BackpackWheel __instance) => !Is(__instance.backpack.GetItemInstanceData());
    }

    /// <summary>The fuse of a ruined Rocketpack on a scout's back cannot be lit (one on the ground has lost its rocket).</summary>
    [HarmonyPatch]
    private static class RocketStaysOut
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(RocketFuse), nameof(RocketFuse.IsInteractible));
            yield return AccessTools.Method(typeof(RocketFuse), nameof(RocketFuse.IsConstantlyInteractable));
        }

        private static void Postfix(RocketFuse __instance, ref bool __result)
        {
            if (__result && __instance.rocketPackOnBack != null && Worn(__instance.rocketPackOnBack.character))
            {
                __result = false;
            }
        }
    }
}
