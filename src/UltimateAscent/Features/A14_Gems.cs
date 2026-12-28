using HarmonyLib;
using Peak;
using Peak.Afflictions;
using UltimateAscent.Core;
using UnityEngine;

namespace UltimateAscent.Features;

/// <summary>
/// Ascent 15: the scout statues' gems (the game's "amulets") cost more petrification and do less.
/// <list type="bullet">
/// <item>Scout's Initiative (red): 15 petrification per use (the game: 7); the super jump reaches the
/// scouts within 6 m (8 m) and the low gravity after it lasts 2 s (3 s).</item>
/// <item>Scout's Ambition (yellow): 6 s of infinite stamina for the scouts around you (8 s), 35
/// petrification per use (30).</item>
/// <item>Scout's Tenacity (blue): heals up to 40 (60) and gives 8 s of invincibility (10 s); it costs
/// 20 to 50 petrification by what it heals (<see cref="HealedPerPetrification"/>; the game: half a point for
/// each point of anything, 10 to 30).</item>
/// <item>Scout's Generosity (green): cloning costs 35 petrification (25), 60 for a mystical item (45).</item>
/// </list>
/// On every ascent Scout's Tenacity and Scout's Generosity weigh 2.5 (<see cref="LightGems"/>).
/// </summary>
internal static class A14_Gems
{
    private static bool On => Rules.Enabled(Lvl.WorseItems);

    /// <summary>Scout's Tenacity's invincibility (the game: 10 s).</summary>
    internal const float TenacitySeconds = 8f;

    /// <summary>A petrification amount for the game's AddStatus, which drops anything short of a whole point.</summary>
    private static float Points(int points) => points / 100f + 0.0001f;

    /// <summary>
    /// Puts this ascent's numbers on a gem before it is used, for the mods that show what an item does
    /// (see Compat.ItemFigures). Using it would set the same; they hold until the climb ends either way.
    /// </summary>
    internal static void Prepare(Item item)
    {
        if (!On || item == null)
        {
            return;
        }
        foreach (Action_SuperJumpAmulet jump in item.GetComponents<Action_SuperJumpAmulet>())
        {
            TuneInitiative(jump);
        }
        foreach (Action_ApplyAffliction apply in item.GetComponents<Action_ApplyAffliction>())
        {
            TuneAmbition(apply);
        }
        foreach (Action_ModifyStatus status in item.GetComponents<Action_ModifyStatus>())
        {
            TuneAmbitionCost(status);
        }
        foreach (Action_HealingGem gem in item.GetComponents<Action_HealingGem>())
        {
            Tune(gem);
        }
        foreach (Action_CloneSelectedItem clone in item.GetComponents<Action_CloneSelectedItem>())
        {
            TuneGenerosity(clone);
        }
    }

    /// <summary>The weight of the two light gems, in the game's steps of 2.5.</summary>
    internal const int LightGemWeight = 1;

    private static bool IsLightGem(Item item) => (item.itemTags & Item.ItemTags.ScoutAmulet) != 0
        && (item.TryGetComponent<Action_HealingGem>(out _) || item.TryGetComponent<Action_CloneSelectedItem>(out _));

    /// <summary>
    /// Scout's Tenacity and Scout's Generosity weigh 2.5 on every ascent (the user's, 2026-12-28): what a gem weighs in the
    /// game before ascent 3, from where on it adds 2.5 to every item. Nothing in a custom run whose items weigh nothing.
    /// </summary>
    [HarmonyPatch(typeof(Item), "get_" + nameof(Item.CarryWeight))]
    private static class LightGems
    {
        private static void Postfix(Item __instance, ref int __result)
        {
            if (__result > LightGemWeight && IsLightGem(__instance))
            {
                __result = LightGemWeight;
            }
        }
    }

    [HarmonyPatch(typeof(Action_SuperJumpAmulet), nameof(Action_SuperJumpAmulet.RunAction))]
    private static class Initiative
    {
        private static void Prefix(Action_SuperJumpAmulet __instance)
        {
            TuneInitiative(__instance);
        }
    }

    private static void TuneInitiative(Action_SuperJumpAmulet amulet)
    {
        if (!On)
        {
            return;
        }
        Overrides.Set(amulet, nameof(Action_SuperJumpAmulet.petrifyPerUse), Points(15));
        if (amulet.affliction is Affliction_MassSuperJump jump)
        {
            Overrides.Set(jump, nameof(Affliction_MassSuperJump.radius), 6f);
            Overrides.Set(jump, nameof(Affliction_MassSuperJump.lowGravTime), 2f);
        }
    }

    [HarmonyPatch(typeof(Action_ApplyAffliction), nameof(Action_ApplyAffliction.RunAction))]
    private static class Ambition
    {
        private static void Prefix(Action_ApplyAffliction __instance)
        {
            TuneAmbition(__instance);
        }
    }

    private static void TuneAmbition(Action_ApplyAffliction apply)
    {
        if (On && apply.affliction is Affliction_RadiateInfiniteStam radiate)
        {
            Overrides.Set(radiate, nameof(Affliction.totalTime), 6f);
        }
    }

    /// <summary>The Ambition gem petrifies through a status action of its own.</summary>
    [HarmonyPatch(typeof(Action_ModifyStatus), nameof(Action_ModifyStatus.RunAction))]
    private static class AmbitionCost
    {
        private static void Prefix(Action_ModifyStatus __instance)
        {
            TuneAmbitionCost(__instance);
        }
    }

    private static void TuneAmbitionCost(Action_ModifyStatus status)
    {
        if (On && status.statusType == CharacterAfflictions.STATUSTYPE.Petrify && status.changeAmount > 0f && status.GetComponent<AmuletBase>() != null)
        {
            Overrides.Set(status, nameof(Action_ModifyStatus.changeAmount), Points(35));
        }
    }

    [HarmonyPatch(typeof(Action_HealingGem), nameof(Action_HealingGem.RunAction))]
    private static class Tenacity
    {
        private static void Prefix(Action_HealingGem __instance)
        {
            Tune(__instance);
        }
    }

    /// <summary>Used on a teammate, the gem charges its holder through this step alone.</summary>
    [HarmonyPatch(typeof(Action_HealingGem), nameof(Action_HealingGem.FeederAction))]
    private static class TenacityCost
    {
        private static void Prefix(Action_HealingGem __instance)
        {
            Tune(__instance);
        }
    }

    private static void Tune(Action_HealingGem gem)
    {
        if (!On)
        {
            return;
        }
        if (gem.healingAffliction != null)
        {
            Overrides.Set(gem.healingAffliction, nameof(Affliction_HealAll.maxHealing), 0.4f);
        }
        if (gem.invincibilityAffliction != null)
        {
            Overrides.Set(gem.invincibilityAffliction, nameof(Affliction.totalTime), TenacitySeconds);
        }
        // What it is multiplied with is the price already (see TenacityPrice).
        Overrides.Set(gem, nameof(Action_HealingGem.healingToPetrifyRatio), 1f);
        Overrides.Set(gem, nameof(Action_HealingGem.minPetrify), Points(20));
        Overrides.Set(gem, nameof(Action_HealingGem.maxPetrify), Points(50));
    }

    /// <summary>How much of an ailment Scout's Tenacity heals for 1 petrification.</summary>
    internal static float HealedPerPetrification(CharacterAfflictions.STATUSTYPE ailment) => ailment switch
    {
        CharacterAfflictions.STATUSTYPE.Drowsy => 2f,
        CharacterAfflictions.STATUSTYPE.Cold => 1.5f,
        CharacterAfflictions.STATUSTYPE.Hot => 1.5f,
        CharacterAfflictions.STATUSTYPE.Injury => 0.5f,
        // Spores and poison.
        _ => 1f,
    };

    /// <summary>
    /// The game charges one rate for everything the gem will heal. This sum is all it (and Effect Preview's picture of
    /// it) reckons the price from, so here each ailment goes into it at its own price, in the order the gem heals them.
    /// </summary>
    [HarmonyPatch(typeof(Affliction_HealAll), nameof(Affliction_HealAll.GetTotalPotentialHeal))]
    private static class TenacityPrice
    {
        private static void Postfix(Character targetCharacter, float maxHealing, ref float __result)
        {
            if (!On || __result <= 0f)
            {
                return;
            }
            float left = maxHealing, price = 0f;
            foreach (CharacterAfflictions.STATUSTYPE ailment in Affliction_HealAll.statusesToHeal)
            {
                float healed = Mathf.Min(targetCharacter.refs.afflictions.GetCurrentStatus(ailment), left);
                if (healed > 0f)
                {
                    left -= healed;
                    price += healed / HealedPerPetrification(ailment);
                }
            }
            // (Whole points are charged, rounded down: an exact one stays whole.)
            __result = price + 0.0001f;
        }
    }

    [HarmonyPatch(typeof(Action_CloneSelectedItem), nameof(Action_CloneSelectedItem.RunAction))]
    private static class Generosity
    {
        private static void Prefix(Action_CloneSelectedItem __instance)
        {
            TuneGenerosity(__instance);
        }
    }

    private static void TuneGenerosity(Action_CloneSelectedItem clone)
    {
        if (!On)
        {
            return;
        }
        Overrides.Set(clone, nameof(Action_CloneSelectedItem.petrify), 35);
        Overrides.Set(clone, nameof(Action_CloneSelectedItem.petrifyMystical), 60);
    }
}
