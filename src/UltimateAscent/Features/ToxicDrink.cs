using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Peak.Afflictions;
using UltimateAscent.Core;
using UnityEngine;

namespace UltimateAscent.Features;

/// <summary>
/// The Toxic Drink: the Energy Drink's can in the player's own purple label. Drunk, it makes you
/// walk and climb 4 times as fast for 10 s (with ascent 15's rule, for 7 s: walking 3 times and climbing
/// 3.5 times as fast); when the boost is over it poisons you for 4 a second for 5 s (7 a second with ascent
/// 15's rule, as it lands from ascent 14 on). It or an Energy Drink drunk while the boost of either one runs
/// ends that boost (whose after-effect lands then: the Energy Drink's crash, the Toxic Drink's poison), and
/// its own runs in full (<see cref="SecondHelpings"/>). It weighs 2.5 on every ascent.
/// Its can looks the way a cooked Energy Drink's does (the game's first cooking tint). Cooked,
/// it works like a cooked Energy Drink: it bursts when drunk (a knock-down and a push, never knocking you
/// out or making you drowsy, as ascent 17's explosions would), and the poison is gone. Its drinking sound
/// is the Energy Drink's, 1.5 times as fast. It cools you by 60 heat (the Energy Drink: 30; from ascent 15, as every
/// cure, 60% of it: 36) and wakes you up as the Energy Drink does; from ascent 15 it takes off at most 80 of the
/// drowsiness you had when you drank it (its boost drains drowsiness while it lasts, as the Energy Drink's does).
/// <para>It turns up only in Ancient Luggage and in the Ancient Statues (the pools the Ritual Dagger
/// comes from), as rarely as the Faerie Lantern (Legendary): from ascent 9 with the config's "New Items"
/// on; in custom runs it has its own switch.</para>
/// </summary>
internal static class ToxicDrink
{
    internal const string EnergyDrinkPrefab = "Energy Drink";
    internal const string PrefabName = "UA_ToxicDrink";
    internal const string ItemName = "Toxic Drink";
    internal const string NameKey = "NAME_TOXIC DRINK";
    internal const ushort ItemId = 9005;

    /// <summary>Ancient Luggage's pool and the Ancient Statues', at the Faerie Lantern's rarity.</summary>
    internal const SpawnPool Pools = SpawnPool.LuggageCursed | SpawnPool.RespawnCoffin;
    internal const Rarity SpawnRarity = Rarity.Legendary;

    /// <summary>How fast you walk and climb (times the normal speed), and for how long...</summary>
    internal const float Speed = 4f;
    internal const float Seconds = 10f;

    /// <summary>...and with ascent 15's rule (walking, climbing).</summary>
    internal const float SpeedWorse = 3f;
    internal const float ClimbSpeedWorse = 3.5f;
    internal const float SecondsWorse = 7f;

    /// <summary>The poison a second once the boost is over, for 5 s (with ascent 15's rule: as it lands from ascent 14 on).</summary>
    internal const float PoisonPerSecond = 0.04f;
    internal const float PoisonPerSecondWorse = 0.07f;
    internal const float PoisonSeconds = 5f;

    /// <summary>The heat it takes off (the Energy Drink: 30); from ascent 15 the cure share of it, as every cure.</summary>
    internal const float Cooling = 0.6f;

    /// <summary>From ascent 15: at most this much of the drowsiness you had when you drank it comes off.</summary>
    internal const float WakesWorse = 0.8f;

    /// <summary>The drowsiness a speed boost takes off as it starts (the game's number, in <see cref="Affliction_FasterBoi.OnApplied"/>).</summary>
    internal const float BoostWakes = 0.5f;

    /// <summary>What it weighs, in the game's steps of 2.5.</summary>
    internal const int Weight = 1;

    /// <summary>From ascent 15, while a Toxic Drink's boost runs: drowsiness goes no lower than this (the local scout's).</summary>
    private static float drowsyFloor = -1f;

    /// <summary>Its drinking sound: the Energy Drink's, played this much faster (and higher).</summary>
    internal const float SoundSpeed = 1.5f;

    /// <summary>The burst when it is drunk cooked: the cooked Energy Drink's, under its own name (no explosion for ascent 17).</summary>
    internal const string BurstName = "VFX_ToxicDrinkBurst";

    private const string TextureResource = "UltimateAscent.ToxicDrink.png";
    private const string IconResource = "UltimateAscent.ToxicDrink_icon.png";
    private const string CanMaterial = "M_EnergyDrink";

    /// <summary>The item shader's first paint layer: on the Energy Drink's can a coarse checker "print" pattern.</summary>
    internal const string CheckerLayer = "_Texture1";

    /// <summary>What the poison lands as (one name for every drink: what is left of a 2.5-point step carries over to the next).</summary>
    private const string PoisonSource = "toxic drink";

    private sealed class Dose
    {
        internal float startsAt;
        internal float total;
        internal float given;
    }

    private static readonly List<Dose> doses = new List<Dose>();
    private static Item template;

    internal static Item Template => template;

    private static bool Worse => Rules.Enabled(Lvl.WorseItems);

    internal static float SpeedNow => Worse ? SpeedWorse : Speed;
    internal static float ClimbSpeedNow => Worse ? ClimbSpeedWorse : Speed;
    internal static float SecondsNow => Worse ? SecondsWorse : Seconds;

    /// <summary>All the poison after the boost, as it lands on the bar.</summary>
    internal static float PoisonNow => PoisonSeconds * (Worse ? A15_StrongerAilments.FromAscent15(CharacterAfflictions.STATUSTYPE.Poison, PoisonPerSecondWorse) : PoisonPerSecond);

    /// <summary>Poison doses still to come or running, on this game (for the tests).</summary>
    internal static int DosesPending => doses.Count;

    private static bool Allowed => NewItems.Available;

    internal static bool IsToxic(Item item) => item != null && template != null && item.itemID == template.itemID;

    /// <summary>The poison action the mods that show item effects read on it (it never runs itself).</summary>
    internal static bool ShowsPoison(MonoBehaviour script) => script is Action_InflictPoison && IsToxic(script.GetComponent<Item>());

    /// <summary>The cooked drink's burst (its knock-down and push are the cooked Energy Drink's; ascent 17's explosions leave it alone).</summary>
    internal static bool IsBurst(Component component) => component != null && component.gameObject.name.StartsWith(BurstName, StringComparison.Ordinal);

    /// <summary>The boost is this drink's: no other speed boost comes near it (the copy the game applies keeps only its numbers).</summary>
    internal static bool IsBoost(Affliction_FasterBoi boost) => boost != null && boost.moveSpeedMod >= 1.5f;

    internal static void Reset()
    {
        doses.Clear();
        drowsyFloor = -1f;
        boostFrom.Clear();
    }

    /// <summary>The drinks whose boosts override each other (<see cref="SecondHelpings"/>).</summary>
    internal enum SpeedDrink
    {
        None,
        Energy,
        Toxic,
    }

    /// <summary>The drink being drunk now (while its actions run), and which drink each running boost came from.</summary>
    private static SpeedDrink drinking;
    private static readonly Dictionary<Affliction_FasterBoi, SpeedDrink> boostFrom = new Dictionary<Affliction_FasterBoi, SpeedDrink>();

    internal static SpeedDrink Drinking => drinking;

    internal static SpeedDrink CanOf(Affliction_FasterBoi boost) => boostFrom.TryGetValue(boost, out SpeedDrink can) ? can : SpeedDrink.None;

    [HarmonyPatch(typeof(Action_ApplyAffliction), nameof(Action_ApplyAffliction.RunAction))]
    private static class WhichDrink
    {
        [HarmonyPriority(Priority.First)]
        private static void Prefix(Action_ApplyAffliction __instance, out SpeedDrink __state)
        {
            __state = drinking;
            drinking = IsToxic(__instance.item) ? SpeedDrink.Toxic : A14_Items.NameOf(__instance.item) == A14_Items.EnergyDrinkName ? SpeedDrink.Energy : SpeedDrink.None;
        }

        private static Exception Finalizer(SpeedDrink __state, Exception __exception)
        {
            drinking = __state;
            return __exception;
        }
    }

    [HarmonyPatch(typeof(Affliction_FasterBoi), nameof(Affliction_FasterBoi.OnApplied))]
    private static class BoostFrom
    {
        private static void Prefix(Affliction_FasterBoi __instance)
        {
            if (drinking != SpeedDrink.None)
            {
                boostFrom[__instance] = drinking;
            }
        }
    }

    [HarmonyPatch(typeof(Affliction_FasterBoi), nameof(Affliction_FasterBoi.OnRemoved))]
    private static class BoostGone
    {
        private static void Postfix(Affliction_FasterBoi __instance)
        {
            boostFrom.Remove(__instance);
        }
    }

    /// <summary>The poison after a Toxic Drink's boost begins now (that boost was ended early).</summary>
    internal static void PoisonFromNow()
    {
        foreach (Dose dose in doses)
        {
            if (dose.startsAt > Time.time)
            {
                dose.startsAt = Time.time;
            }
        }
    }

    /// <summary>
    /// From ascent 15 the Toxic Drink wakes you by at most 80: its own drowsiness cure lands only down to that, and
    /// its boost (which takes 50 off as it starts and drains the rest while it lasts) goes no lower either.
    /// </summary>
    [HarmonyPatch(typeof(Action_ModifyStatus), nameof(Action_ModifyStatus.RunAction))]
    private static class WakesAtMost80
    {
        [HarmonyPriority(Priority.Last)]
        private static bool Prefix(Action_ModifyStatus __instance)
        {
            Character drinker = __instance.item != null ? __instance.item.holderCharacter : null;
            if (!Worse || __instance.statusType != CharacterAfflictions.STATUSTYPE.Drowsy || __instance.changeAmount >= 0f || !IsToxic(__instance.item) || drinker == null || !drinker.IsLocal)
            {
                return true;
            }
            CharacterAfflictions afflictions = drinker.refs.afflictions;
            float drowsy = afflictions.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Drowsy);
            // Set once per drink: its boost may have started first and set it from before it woke you.
            if (drowsyFloor < 0f)
            {
                drowsyFloor = Mathf.Max(0f, drowsy - WakesWorse);
            }
            if (drowsy > drowsyFloor)
            {
                afflictions.SetStatus(CharacterAfflictions.STATUSTYPE.Drowsy, drowsyFloor);
            }
            return false;
        }
    }

    [HarmonyPatch(typeof(Affliction_FasterBoi), nameof(Affliction_FasterBoi.OnApplied))]
    private static class BoostWakesToTheFloor
    {
        private static void Prefix(Affliction_FasterBoi __instance, out float __state)
        {
            __state = -1f;
            Character drinker = __instance.character;
            if (Worse && IsBoost(__instance) && drinker != null && drinker.IsLocal)
            {
                float drowsy = drinker.refs.afflictions.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Drowsy);
                // The cure may already have set the floor (it runs first); otherwise it is set from here.
                if (drowsyFloor < 0f)
                {
                    drowsyFloor = Mathf.Max(0f, drowsy - WakesWorse);
                }
                __state = drowsyFloor;
            }
        }

        private static void Postfix(Affliction_FasterBoi __instance, float __state)
        {
            if (__state >= 0f && __instance.character != null && __instance.character.refs.afflictions.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Drowsy) < __state)
            {
                __instance.character.refs.afflictions.SetStatus(CharacterAfflictions.STATUSTYPE.Drowsy, __state);
            }
        }
    }

    [HarmonyPatch(typeof(Affliction_FasterBoi), "UpdateEffect")]
    private static class BoostDrainsToTheFloor
    {
        private static bool Prefix(Affliction_FasterBoi __instance)
        {
            Character drinker = __instance.character;
            if (!Worse || drowsyFloor < 0f || !IsBoost(__instance) || drinker == null || !drinker.IsLocal)
            {
                return true;
            }
            if (drinker.data.isClimbing)
            {
                __instance.climbDelay = 0f;
                __instance.bonusTime = 0f;
            }
            CharacterAfflictions afflictions = drinker.refs.afflictions;
            float drowsy = afflictions.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Drowsy);
            if (drowsy > drowsyFloor)
            {
                afflictions.SetStatus(CharacterAfflictions.STATUSTYPE.Drowsy, Mathf.Max(drowsyFloor, drowsy - Time.deltaTime));
            }
            return false;
        }
    }

    [HarmonyPatch(typeof(Affliction_FasterBoi), nameof(Affliction_FasterBoi.OnRemoved))]
    private static class FloorGoes
    {
        private static void Postfix(Affliction_FasterBoi __instance)
        {
            if (IsBoost(__instance) && __instance.character != null && __instance.character.IsLocal)
            {
                drowsyFloor = -1f;
            }
        }
    }

    /// <summary>A copy of the Energy Drink with the new label, its own name and icon, its boosts and its spawns.</summary>
    internal static void Build()
    {
        if (!ItemDatabase.TryGetItem(EnergyDrinkPrefab, out Item energy) || energy == null)
        {
            Plugin.Log.LogWarning("The Energy Drink is missing from the item database; the Toxic Drink is not added.");
            return;
        }
        Texture2D label = ModItems.LoadTexture(TextureResource, "ToxicDrink", TextureWrapMode.Repeat);
        if (label == null)
        {
            return;
        }
        Item drink = ModItems.Copy(energy, PrefabName);
        drink.carryWeight = Weight;
        // It cools by 60 (the game's Energy Drink: 30); the mods that show what an item does read this too.
        foreach (Action_ModifyStatus cools in drink.GetComponents<Action_ModifyStatus>().Where(a => a.statusType == CharacterAfflictions.STATUSTYPE.Hot && a.changeAmount < 0f))
        {
            cools.changeAmount = -Cooling;
        }
        Action_ApplyAffliction[] boosts = drink.GetComponents<Action_ApplyAffliction>();
        ItemCooking cooking = drink.GetComponent<ItemCooking>();
        Renderer can = drink.GetComponentsInChildren<Renderer>(true).FirstOrDefault(r => r.sharedMaterial != null && r.sharedMaterial.name.StartsWith(CanMaterial, StringComparison.Ordinal));
        if (boosts.Length != 2 || boosts.Any(b => !(b.affliction is Affliction_FasterBoi)) || cooking == null || can == null)
        {
            Plugin.Log.LogWarning("The Energy Drink is not built as expected (two boosts, cooking, its can); the Toxic Drink is not added.");
            UnityEngine.Object.Destroy(drink.gameObject);
            return;
        }
        Material look = new Material(can.sharedMaterial) { name = "M_ToxicDrink" };
        look.SetTexture("_BaseTexture", label);
        // The item shader lays a coarse checker "print" pattern over the label (its first paint layer); on this
        // detailed label it clashes with the label's own halftone and looks grainy, so that layer is plain. The
        // shader's two other paint layers stay.
        look.SetTexture(CheckerLayer, Texture2D.whiteTexture);
        // The purple label shone too bright: the can wears the tint the game gives a can cooked once, and
        // cooking darkens it from there.
        Color tint = look.GetColor("_Tint") * ItemCooking.GetCookColor(1);
        tint.a = look.GetColor("_Tint").a;
        look.SetColor("_Tint", tint);
        can.sharedMaterial = look;

        // Its own boosts (as drunk, and the cooked one cooking switches to); neither ends in drowsiness. They last
        // just their time: the Energy Drink's holds its clock for its first 3 s unless you climb (its climb delay).
        foreach (Action_ApplyAffliction boost in boosts)
        {
            boost.affliction = new Affliction_FasterBoi
            {
                moveSpeedMod = Speed - 1f,
                climbSpeedMod = Speed - 1f,
                totalTime = Seconds,
                drowsyOnEnd = 0f,
                climbDelay = 0f,
            };
            boost.extraAfflictions = new Affliction[0];
        }
        // Cooking switches the boosts and lets the burst out, on this can's own parts.
        cooking.additionalCookingBehaviors = cooking.additionalCookingBehaviors.Select(behavior => OwnParts(drink, behavior)).ToArray();
        // The poison after the boost runs on this mod's own timer (exact amounts). The mods that show what an item
        // does (Item Stats, Effect Preview) read the game's poison action, so the can carries one with that poison
        // that never runs itself (no trigger); cooking switches it off with the poison.
        Action_InflictPoison shown = drink.gameObject.AddComponent<Action_InflictPoison>();
        shown.inflictionTime = PoisonSeconds;
        shown.poisonPerSecond = PoisonPerSecond;
        shown.delay = Seconds;
        CookingBehavior_DisableScripts disable = cooking.additionalCookingBehaviors.OfType<CookingBehavior_DisableScripts>().FirstOrDefault();
        if (disable != null)
        {
            disable.scriptsToDisable = (disable.scriptsToDisable ?? new MonoBehaviour[0]).Concat(new MonoBehaviour[] { shown }).ToArray();
        }
        else
        {
            cooking.additionalCookingBehaviors = cooking.additionalCookingBehaviors
                .Concat(new AdditionalCookingBehavior[] { new CookingBehavior_DisableScripts { scriptsToDisable = new MonoBehaviour[] { shown }, cookedAmountToTrigger = 1 } }).ToArray();
        }
        // Its burst under its own name: ascent 17's explosions leave it alone (the cooked Energy Drink's pushes and knocks down as one).
        Action_Spawn burst = drink.GetComponent<Action_Spawn>();
        if (burst != null && burst.objectToSpawn != null)
        {
            burst.objectToSpawn = ModItems.Keep(burst.objectToSpawn, BurstName);
        }

        // The sound when it is drunk: the Energy Drink's, 1.5 times as fast.
        if (drink.TryGetComponent(out ItemUseFeedback feedback) && feedback.sfxUsed != null)
        {
            SFX_Instance sound = UnityEngine.Object.Instantiate(feedback.sfxUsed);
            sound.name = feedback.sfxUsed.name + " (Toxic Drink)";
            sound.hideFlags = HideFlags.HideAndDontSave;
            sound.settings.pitch *= SoundSpeed;
            feedback.sfxUsed = sound;
        }

        drink.UIData.itemName = ItemName;
        Texture2D icon = ModItems.HasResource(IconResource) ? ModItems.LoadTexture(IconResource, "ToxicDrink_icon", TextureWrapMode.Clamp) : null;
        if (icon != null)
        {
            drink.UIData.icon = icon;
        }
        if (drink.TryGetComponent(out LootData loot))
        {
            loot.spawnLocations = Pools;
            loot.Rarity = SpawnRarity;
        }
        if (ModItems.Register(drink, ItemId))
        {
            template = drink;
        }
    }

    /// <summary>A cooking behaviour of its own (never the Energy Drink's), switching this can's parts.</summary>
    private static AdditionalCookingBehavior OwnParts(Item drink, AdditionalCookingBehavior behavior)
    {
        switch (behavior)
        {
            case CookingBehavior_EnableScripts enable:
                return new CookingBehavior_EnableScripts { scriptsToEnable = Own(drink, enable.scriptsToEnable), cookedAmountToTrigger = enable.cookedAmountToTrigger, onlyOnce = enable.onlyOnce };
            case CookingBehavior_DisableScripts disable:
                return new CookingBehavior_DisableScripts { scriptsToDisable = Own(drink, disable.scriptsToDisable), cookedAmountToTrigger = disable.cookedAmountToTrigger, onlyOnce = disable.onlyOnce };
            default:
                return behavior;
        }
    }

    private static MonoBehaviour[] Own(Item drink, MonoBehaviour[] scripts)
    {
        return (scripts ?? new MonoBehaviour[0]).Select(script =>
        {
            if (script == null || script.gameObject == drink.gameObject)
            {
                return script;
            }
            int index = Array.IndexOf(script.GetComponents(script.GetType()), script);
            Component[] mine = drink.GetComponents(script.GetType());
            return index >= 0 && index < mine.Length ? (MonoBehaviour)mine[index] : null;
        }).ToArray();
    }

    /// <summary>Called every frame: the poison after each boost, exactly.</summary>
    internal static void Tick()
    {
        if (doses.Count == 0)
        {
            return;
        }
        Character local = Character.localCharacter;
        if (local == null || local.data.dead)
        {
            doses.Clear();
            return;
        }
        float now = Time.time;
        for (int i = doses.Count - 1; i >= 0; i--)
        {
            Dose dose = doses[i];
            float elapsed = now - dose.startsAt;
            if (elapsed <= 0f)
            {
                continue;
            }
            float due = dose.total * Mathf.Clamp01(elapsed / PoisonSeconds);
            if (due > dose.given)
            {
                FastForwardHold.FromWithin(local.refs.afflictions, CharacterAfflictions.STATUSTYPE.Poison, due - dose.given, PoisonSource);
                dose.given = due;
            }
            if (elapsed >= PoisonSeconds)
            {
                doses.RemoveAt(i);
            }
        }
    }

    /// <summary>Regular runs: only with the config's "New Items" on (on every ascent).</summary>
    [HarmonyPatch(typeof(Item), nameof(Item.IsValidToSpawn))]
    private static class OnlyWithNewItems
    {
        private static void Postfix(Item __instance, ref bool __result)
        {
            if (__result && !Allowed && IsToxic(__instance))
            {
                __result = false;
            }
        }
    }

    /// <summary>
    /// The boost for this ascent; drunk uncooked, the poison follows when the boost is over. (In True Final Ascent's extreme
    /// Food Frenzy, which gives a drink's boost itself and leaves out what harms, none does.)
    /// </summary>
    [HarmonyPatch(typeof(Action_ApplyAffliction), nameof(Action_ApplyAffliction.RunAction))]
    private static class Boost
    {
        [HarmonyPriority(Priority.First)]
        private static void Prefix(Action_ApplyAffliction __instance, out float[] __state)
        {
            __state = null;
            if (!IsToxic(__instance.item) || !(__instance.affliction is Affliction_FasterBoi boost))
            {
                return;
            }
            __state = new[] { boost.totalTime, boost.moveSpeedMod, boost.climbSpeedMod };
            boost.totalTime = SecondsNow;
            boost.moveSpeedMod = SpeedNow - 1f;
            boost.climbSpeedMod = ClimbSpeedNow - 1f;
        }

        /// <summary>Only now, with the boost in: drunk while another Toxic Drink's boost ran, it has just brought that one's poison forward, which must not catch its own.</summary>
        private static void Postfix(Action_ApplyAffliction __instance, float[] __state, bool __runOriginal)
        {
            if (__state == null || !__runOriginal)
            {
                return;
            }
            Character drinker = __instance.character;
            bool cooked = __instance.item.GetData<IntItemData>(DataEntryKey.CookedAmount).Value > 0;
            if (drinker != null && drinker.IsLocal && !cooked)
            {
                doses.Add(new Dose { startsAt = Time.time + Mathf.Max(SecondsNow, BoostLeft(drinker)), total = PoisonNow });
            }
        }

        private static Exception Finalizer(Action_ApplyAffliction __instance, float[] __state, Exception __exception)
        {
            if (__state != null && __instance.affliction is Affliction_FasterBoi boost)
            {
                boost.totalTime = __state[0];
                boost.moveSpeedMod = __state[1];
                boost.climbSpeedMod = __state[2];
            }
            return __exception;
        }

        /// <summary>How long the scout's Toxic Drink boost still runs (True Final Ascent's combo of two drinks makes it longer).</summary>
        private static float BoostLeft(Character drinker)
        {
            return drinker.refs.afflictions.HasAfflictionType(Affliction.AfflictionType.FasterBoi, out Affliction running) && running is Affliction_FasterBoi boost && IsBoost(boost)
                ? boost.totalTime - boost.timeElapsed
                : 0f;
        }
    }

    /// <summary>
    /// It weighs the same on every ascent (from ascent 3 on the game adds 2.5 to every item's weight); nothing in a
    /// custom run whose items weigh nothing.
    /// </summary>
    [HarmonyPatch(typeof(Item), "get_" + nameof(Item.CarryWeight))]
    private static class WeighsTheSame
    {
        private static void Postfix(Item __instance, ref int __result)
        {
            if (__result > 0 && IsToxic(__instance))
            {
                __result = Weight;
            }
        }
    }

    /// <summary>A cure that clears poison effects (an antidote and the like), or death, stops the poison to come; natural recovery does not.</summary>
    [HarmonyPatch(typeof(CharacterAfflictions), nameof(CharacterAfflictions.ClearPoisonAfflictions))]
    private static class Cured
    {
        private static void Postfix(CharacterAfflictions __instance)
        {
            if (!A15_FoodPoison.Recovering && __instance.character != null && __instance.character.IsLocal)
            {
                doses.Clear();
            }
        }
    }

    [HarmonyPatch(typeof(CharacterAfflictions), nameof(CharacterAfflictions.ClearAllAfflictions))]
    private static class AllCleared
    {
        private static void Postfix(CharacterAfflictions __instance)
        {
            if (__instance.character != null && __instance.character.IsLocal)
            {
                doses.Clear();
            }
        }
    }
}
