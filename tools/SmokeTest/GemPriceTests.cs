using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using HarmonyLib;
using Peak;
using Peak.Afflictions;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.SmokeTest;

/// <summary>What Scout's Tenacity (the blue gem) heals and what it costs for each ailment, used for real (gemprice, 15).</summary>
internal sealed partial class Runner
{
    private static readonly Status[] GemHeals = { Status.Injury, Status.Spores, Status.Poison, Status.Cold, Status.Hot, Status.Drowsy };

    /// <summary>The ailments and the petrification right before and right after a use, with nothing in between.</summary>
    [HarmonyPatch(typeof(Action_HealingGem), nameof(Action_HealingGem.RunAction))]
    internal static class GemRecorder
    {
        internal static float[] Before, After;
        internal static int PetrifiedBefore, PetrifiedAfter;

        [HarmonyPriority(Priority.First)]
        private static void Prefix(Action_HealingGem __instance)
        {
            Before = GemHeals.Select(a => __instance.character.refs.afflictions.GetCurrentStatus(a)).ToArray();
            PetrifiedBefore = __instance.character.data.petrifyAmount;
        }

        [HarmonyPriority(Priority.Last)]
        private static void Postfix(Action_HealingGem __instance)
        {
            After = GemHeals.Select(a => __instance.character.refs.afflictions.GetCurrentStatus(a)).ToArray();
            PetrifiedAfter = __instance.character.data.petrifyAmount;
        }
    }

    private static string Bar(float[] amounts)
    {
        string bar = string.Join(", ", GemHeals.Select((a, i) => (a, amounts[i])).Where(p => p.Item2 > 0.0005f).Select(p => $"{p.a.ToString().ToLowerInvariant()} {p.Item2 * 100f:0.#}"));
        return bar.Length > 0 ? bar : "nothing";
    }

    private IEnumerator GemPriceCheck()
    {
        Character local = Local;
        Item prefab = ItemByName("Amulet_Healing");
        ConfigEntry<bool> rule = UltimateAscent.Plugin.AscentSwitches[Lvl.WorseItems];
        bool saved = rule.Value;
        ConfigFile file = UltimateAscent.Plugin.Instance.Config;
        bool saves = file.SaveOnConfigSet;
        file.SaveOnConfigSet = false;
        StandIn other = new StandIn();
        Protect(false);
        try
        {
            // ---- below ascent 15: the game's own (the rule off in memory)
            rule.Value = false;
            HostOptions.Invalidate();
            yield return SpawnIntoHand(prefab);
            Item gem = held;
            if (gem == null)
            {
                yield break;
            }
            Action_HealingGem action = gem.GetComponent<Action_HealingGem>();
            yield return GemUse(gem, "below ascent 15 (the game's own price)", 40f, 20, (Status.Injury, 40f));
            yield return GemUse(gem, "below ascent 15 (the game's own price)", 40f, 20, (Status.Drowsy, 40f));
            yield return GemUse(gem, "below ascent 15 (the game's own price)", 60f, 30, (Status.Injury, 25f), (Status.Poison, 45f));

            // ---- from ascent 15: by the ailment. A gem taken in the hand under the rule, as on a climb: what Effect
            // Preview shows is read off it at that moment, before its first use.
            rule.Value = true;
            HostOptions.Invalidate();
            yield return SpawnIntoHand(prefab);
            gem = held;
            if (gem == null)
            {
                yield break;
            }
            action = gem.GetComponent<Action_HealingGem>();
            yield return new WaitForSeconds(0.3f);
            const string from15 = "from ascent 15";
            yield return GemUse(gem, from15, 40f, 20, (Status.Drowsy, 40f));
            Check("the gem's own numbers from ascent 15: it heals up to 40 and costs 20 to 50",
                Mathf.Abs(action.healingAffliction.maxHealing - 0.4f) < 0.001f && Mathf.FloorToInt(action.minPetrify * 100f) == 20 && Mathf.FloorToInt(action.maxPetrify * 100f) == 50
                && Mathf.Abs(action.invincibilityAffliction.totalTime - A14_Gems.TenacitySeconds) < 0.01f,
                $"up to {action.healingAffliction.maxHealing * 100f:0.#}, {action.minPetrify * 100f:0.##} to {action.maxPetrify * 100f:0.##}, invincible {action.invincibilityAffliction.totalTime:0.#} s");
            yield return GemUse(gem, from15, 40f, 26, (Status.Cold, 40f));
            yield return GemUse(gem, from15, 37.5f, 25, (Status.Hot, 37.5f));
            yield return GemUse(gem, from15, 40f, 40, (Status.Spores, 40f));
            yield return GemUse(gem, from15, 30f, 30, (Status.Poison, 30f));
            yield return GemUse(gem, from15, 15f, 30, (Status.Injury, 15f));
            yield return GemUse(gem, from15, 22.5f, 45, (Status.Injury, 22.5f));
            yield return GemUse(gem, from15 + ", at most 50", 40f, 50, (Status.Injury, 40f));
            yield return GemUse(gem, from15 + ", at least 20", 20f, 20, (Status.Drowsy, 20f));
            yield return GemUse(gem, from15 + ", at least 20", 0f, 20);
            // Several at once: each at its own price, in the order the gem heals them, up to 40 in all.
            yield return GemUse(gem, from15 + ", several at once", 35f, 40, (Status.Injury, 10f), (Status.Poison, 10f), (Status.Cold, 15f));
            yield return GemUse(gem, from15 + ", several at once and more than it heals", 40f, 35, (Status.Injury, 10f), (Status.Drowsy, 60f));
            yield return GemUse(gem, from15 + ", more than it heals", 40f, 40, (Status.Poison, 60f));

            // ---- used on a teammate: the user pays, for the teammate's ailments (the step the game takes on the user's game)
            yield return MakeStandIn(other, local.Center + Vector3.right * 4f);
            foreach ((Status ailment, float amount, int price) in new[] { (Status.Drowsy, 0.4f, 20), (Status.Hot, 0.375f, 25), (Status.Injury, 0.4f, 50) })
            {
                Array.Clear(other.Scout.refs.afflictions.currentStatuses, 0, other.Scout.refs.afflictions.currentStatuses.Length);
                other.Scout.refs.afflictions.currentStatuses[(int)ailment] = amount;
                ClearStatuses(Afflictions);
                local.data.SetPetrify(0);
                action.FeederAction(local, other.Scout);
                Check($"used on a teammate with {ailment.ToString().ToLowerInvariant()} {amount * 100f:0.#}, the gem costs its user {price} petrification (15)", local.data.petrifyAmount == price, $"+{local.data.petrifyAmount}");
            }
        }
        finally
        {
            other.Remove();
            rule.Value = saved;
            HostOptions.Invalidate();
            file.SaveOnConfigSet = saves;
            DropShield();
            local.data.SetPetrify(0);
            ClearStatuses(Afflictions);
            Protect(true);
        }
    }

    private void DropShield()
    {
        foreach (Affliction shield in Afflictions.afflictionList.Where(a => a is Affliction_Invincibility).ToList())
        {
            Afflictions.RemoveAffliction(shield.GetAfflictionType());
        }
    }

    /// <summary>The gem in the hand used for real (held for its whole use) with these ailments on the bar: what it healed and what it cost.</summary>
    private IEnumerator GemUse(Item gem, string when, float heals, int costs, params (Status ailment, float amount)[] hurt)
    {
        Character local = Local;
        DropShield();
        ClearStatuses(Afflictions);
        local.data.SetPetrify(0);
        void Hurt()
        {
            foreach ((Status ailment, float amount) in hurt)
            {
                if (Mathf.Abs(Afflictions.GetCurrentStatus(ailment) - amount / 100f) > 0.0001f)
                {
                    Afflictions.SetStatus(ailment, amount / 100f);
                }
            }
            // Nothing else to heal: from 23 on the beach's sun would add its heat.
            foreach (Status other in GemHeals)
            {
                if (hurt.All(h => h.ailment != other) && Afflictions.GetCurrentStatus(other) > 0f)
                {
                    Afflictions.SetStatus(other, 0f);
                }
            }
        }
        Hurt();
        yield return new WaitForSeconds(0.3f);
        Hurt();
        int? shown = PreviewedPrice();
        GemRecorder.After = null;
        gem.StartUsePrimary();
        for (float until = Time.realtimeSinceStartup + 6f; Time.realtimeSinceStartup < until && !gem.finishedCast;)
        {
            // (The bar heals by itself meanwhile.)
            Hurt();
            gem.ContinueUsePrimary();
            yield return null;
        }
        gem.CancelUsePrimary();
        string what = hurt.Length > 0 ? string.Join(" and ", hurt.Select(h => $"{h.ailment.ToString().ToLowerInvariant()} {h.amount:0.#}")) : "nothing to heal";
        string name = $"Scout's Tenacity {when}: {what} costs {costs} petrification";
        if (GemRecorder.After == null)
        {
            Fail(name, "the gem was not used");
            yield break;
        }
        float healed = (GemRecorder.Before.Sum() - GemRecorder.After.Sum()) * 100f;
        int cost = GemRecorder.PetrifiedAfter - GemRecorder.PetrifiedBefore;
        Check(name, cost == costs && Mathf.Abs(healed - heals) < 0.05f && (shown == null || shown == cost),
            $"healed {healed:0.#}, +{cost}{(cost > 0 ? $" ({healed / cost:0.##} healed for each)" : "")}; on the bar before [{Bar(GemRecorder.Before)}], after [{Bar(GemRecorder.After)}]{(shown != null ? $"; Effect Preview showed {shown}" : "")}");
        yield return new WaitForSeconds(0.2f);
    }

    /// <summary>What Effect Preview draws as the held gem's price, if it is installed.</summary>
    private static int? PreviewedPrice()
    {
        if (!Chainloader.PluginInfos.ContainsKey(Compat.EffectPreview.Guid))
        {
            return null;
        }
        Type tracker = AccessTools.TypeByName("EffectPreview.Preview.HeldItemPreviewTracker");
        object instance = AccessTools.Property(tracker, "Instance").GetValue(null);
        object current = AccessTools.Property(tracker, "Current").GetValue(instance);
        MethodInfo compute = AccessTools.Method(AccessTools.TypeByName("EffectPreview.Preview.DynamicPetrifyPreview"), "Compute");
        return Mathf.RoundToInt((float)compute.Invoke(null, new object[] { current, Local }) * 100f);
    }
}
