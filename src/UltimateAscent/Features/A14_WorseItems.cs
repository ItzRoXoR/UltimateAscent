using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Peak.Afflictions;
using Photon.Pun;
using UltimateAscent.Core;
using UnityEngine;

namespace UltimateAscent.Features;

/// <summary>
/// Ascent 15 (13DDA): items are worse.
/// Food restores half its hunger, extra stamina from items is half, healing gives 60% (the Green Clusterberry's poison cure half), cure-alls only partly cure, consumables
/// lose two uses at a time, ropes are shorter, chain/balloons weaker, energy drinks slower,
/// the lollipop's crash is 85 drowsiness, cooking no longer removes poison or spores, eating a scorpion
/// poisons you, the Parasol wears out after 20 s of gliding, gliders drain more stamina, letting go of a rescue
/// hook makes you fall, the cannon burns and is thrown with half the force, tied balloons pop 30 s after they are
/// tied however high they rise, skeletons are fragile and invincibility only blocks 75%. Nothing shot in the Gloom's
/// sleepy fog gets out of it (<see cref="SleepyFogShots"/>). The gems
/// (<see cref="A14_Gems"/>) and Shroomberries (<see cref="A14_Shroomberries"/>) are worse too;
/// poisonous food gets far worse from ascent 14 on (<see cref="A15_FoodPoison"/>).
/// </summary>
internal static class A14_WorseItems
{
    private static bool On => Rules.Enabled(Lvl.WorseItems);

    /// <summary>The share of hunger food restores (however the item restores it), and of the extra stamina items give.</summary>
    internal const float FoodShare = 0.5f;
    internal const float ExtraStaminaShare = 0.5f;

    /// <summary>The share of a status an item cures; the Gloom's Early Worm wakes you only half as much.</summary>
    internal const float CureShare = 0.6f;
    internal const float EarlyWormShare = 0.5f;

    /// <summary>A cure-all removes at most this much of each status up to webs (Arrow, Petrify and FlyTrap: all of it).</summary>
    internal const float CureAllCap = 0.5f;

    /// <summary>What a cure-all takes off of one status (the game: 5, i.e. all of it).</summary>
    internal static float CureAllAmount(CharacterAfflictions.STATUSTYPE type)
    {
        return type <= CharacterAfflictions.STATUSTYPE.Web ? CureAllCap : 5f;
    }

    /// <summary>
    /// How much of what an item's status change takes off lands, from ascent 15 (1 for what it adds, and for
    /// petrification); hunger taken off is food, restored at food's share.
    /// </summary>
    internal static float CureScale(Action_ModifyStatus action)
    {
        if (!On || action == null || action.changeAmount >= 0f || action.statusType == CharacterAfflictions.STATUSTYPE.Petrify)
        {
            return 1f;
        }
        bool earlyWorm = action.statusType == CharacterAfflictions.STATUSTYPE.Drowsy && action.item != null &&
                         action.item.GetComponent<global::Peak.EarlyWorm>() != null;
        if (earlyWorm && Compat.Tfa.Weather == "sleepfog")
        {
            // True Final Ascent hands the worms out as its Sleep Fog's cure; they work as TFA meant.
            return 1f;
        }
        if (action.statusType == CharacterAfflictions.STATUSTYPE.Poison && WildFoods.IsGreenClusterberry(action.item))
        {
            // The Green Clusterberry takes off 15 poison (the game: 30).
            return Mathf.Min(1f, WildFoods.GreenClusterberryCureWorse / -action.changeAmount);
        }
        if (action.statusType == CharacterAfflictions.STATUSTYPE.Hunger)
        {
            return FoodShare;
        }
        return earlyWorm ? EarlyWormShare : CureShare;
    }

    /// <summary>
    /// What the scout's food has restored below the bar's step (2.5 hunger, which the game drops), carried to their next
    /// food: half of 7.5 is 2.5 one time and 5 the next, so every food restores half in the end.
    /// </summary>
    private static float foodOwed;

    /// <summary>For the tests: what is carried to the next food.</summary>
    internal static float FoodOwed => foodOwed;

    internal static void Reset()
    {
        foodOwed = 0f;
    }

    /// <summary>Restores this much hunger on the bar's steps, carrying the rest to the next food.</summary>
    private static void Feed(Character character, float amount)
    {
        if (!character.IsLocal)
        {
            // Another scout's game: only their own game changes their bar.
            return;
        }
        float total = foodOwed + amount;
        int steps = Mathf.FloorToInt(total / CharacterAfflictions.STATUS_INCREMENT + 0.0001f);
        if (steps > 0)
        {
            character.refs.afflictions.SubtractStatus(CharacterAfflictions.STATUSTYPE.Hunger, steps * CharacterAfflictions.STATUS_INCREMENT);
        }
        foodOwed = Mathf.Max(0f, total - steps * CharacterAfflictions.STATUS_INCREMENT);
    }

    [HarmonyPatch(typeof(Action_RestoreHunger), nameof(Action_RestoreHunger.RunAction))]
    private static class LessFood
    {
        private static bool Prefix(Action_RestoreHunger __instance, bool __runOriginal)
        {
            // Another rule has already held this food back (ascent 22's nausea).
            if (!__runOriginal)
            {
                return false;
            }
            if (!On)
            {
                return true;
            }
            // Ticks are no food any more.
            if (!Ticks.IsTick(__instance.item) && __instance.character != null)
            {
                Feed(__instance.character, __instance.restorationAmount * FoodShare);
            }
            return false;
        }
    }

    /// <summary>
    /// The item you get by pulling a tick off. It is recognised by the game's own tick prefab
    /// ("BugfixOnYou" and the item it hands out), not by its name.
    /// </summary>
    internal static class Ticks
    {
        private static bool looked;
        private static bool found;
        private static ushort tickItemId;

        internal static bool IsTick(Item item)
        {
            if (item == null)
            {
                return false;
            }
            if (!looked)
            {
                looked = true;
                Bugfix bug = Resources.Load<GameObject>("BugfixOnYou")?.GetComponent<Bugfix>();
                if (bug != null && bug.bugItem != null)
                {
                    tickItemId = bug.bugItem.itemID;
                    found = true;
                }
                else
                {
                    Plugin.Log.LogWarning("Ascent 14: the tick item was not found; eaten ticks keep restoring hunger.");
                }
            }
            return found && item.itemID == tickItemId;
        }
    }

    /// <summary>Food that restores hunger through a status change: none from ticks either.</summary>
    [HarmonyPatch(typeof(Action_ModifyStatus), nameof(Action_ModifyStatus.RunAction))]
    private static class NoHungerFromTicks
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(Action_ModifyStatus __instance)
        {
            return !(On && __instance.statusType == CharacterAfflictions.STATUSTYPE.Hunger && __instance.changeAmount < 0f && Ticks.IsTick(__instance.item));
        }
    }

    [HarmonyPatch(typeof(Action_GiveExtraStamina), nameof(Action_GiveExtraStamina.RunAction))]
    private static class LessExtraStamina
    {
        private static bool Prefix(Action_GiveExtraStamina __instance)
        {
            if (!On)
            {
                return true;
            }
            __instance.character.AddExtraStamina(__instance.amount * ExtraStaminaShare);
            return false;
        }
    }

    /// <summary>
    /// What items cure works at 60%; the Gloom's Early Worm wakes you only half as much (50 of the
    /// game's 100 drowsiness). What items cost you (a Napberry's sleep, a Scorchberry's heat, the Book
    /// of Bones' curse) stays the game's, so ascent 15 is never easier than 13 there.
    /// </summary>
    [HarmonyPatch(typeof(Action_ModifyStatus), nameof(Action_ModifyStatus.RunAction))]
    private static class WeakerMedicine
    {
        private static void Prefix(Action_ModifyStatus __instance, out float? __state)
        {
            __state = null;
            float scale = CureScale(__instance);
            if (scale != 1f)
            {
                __state = __instance.changeAmount;
                __instance.changeAmount *= scale;
            }
        }

        private static Exception Finalizer(Action_ModifyStatus __instance, float? __state, Exception __exception)
        {
            if (__state.HasValue)
            {
                __instance.changeAmount = __state.Value;
            }
            return __exception;
        }
    }

    /// <summary>Cure-alls remove at most half a bar of each status.</summary>
    [HarmonyPatch(typeof(Action_ClearAllStatus), nameof(Action_ClearAllStatus.RunAction))]
    private static class PartialCureAll
    {
        private static bool Prefix(Action_ClearAllStatus __instance)
        {
            if (!On)
            {
                return true;
            }
            int count = Enum.GetNames(typeof(CharacterAfflictions.STATUSTYPE)).Length;
            for (int i = 0; i < count; i++)
            {
                CharacterAfflictions.STATUSTYPE type = (CharacterAfflictions.STATUSTYPE)i;
                if (__instance.defaultExclusions.Contains(type) || (__instance.excludeCurse && type == CharacterAfflictions.STATUSTYPE.Curse) || __instance.otherExclusions.Contains(type))
                {
                    continue;
                }
                __instance.character.refs.afflictions.SubtractStatus(type, CureAllAmount(type));
            }
            return false;
        }
    }

    /// <summary>A scorpion is poisonous to eat: 15 poison at once (the game: none).</summary>
    internal const float ScorpionPoison = 0.15f;


    [HarmonyPatch(typeof(Action_RestoreHunger), nameof(Action_RestoreHunger.RunAction))]
    private static class PoisonousScorpion
    {
        private static void Postfix(Action_RestoreHunger __instance)
        {
            Character character = __instance.character;
            if (On && character != null && character.IsLocal && __instance.item != null && __instance.item.GetComponent<Scorpion>() != null)
            {
                CharacterAfflictions.STATUSTYPE poison = CharacterAfflictions.STATUSTYPE.Poison;
                ExactStatus.Add(character.refs.afflictions, poison, A15_StrongerAilments.FromAscent15(poison, ScorpionPoison), "scorpion");
            }
        }
    }


    /// <summary>
    /// Cooking no longer removes poison or spores from food. Whatever else cooking switches off (a
    /// Mandrake's numbness, a Prickleberry's thorns, a lollipop's raw rush) stays off, as in the game.
    /// </summary>
    [HarmonyPatch(typeof(CookingBehavior_DisableScripts), nameof(CookingBehavior_DisableScripts.TriggerBehaviour))]
    private static class CookingKeepsPoison
    {
        private static void Postfix(CookingBehavior_DisableScripts __instance)
        {
            if (!On || __instance.scriptsToDisable == null)
            {
                return;
            }
            foreach (MonoBehaviour script in __instance.scriptsToDisable)
            {
                if (script != null && Poisonous(script))
                {
                    script.enabled = true;
                }
            }
        }
    }

    /// <summary>A script that poisons or gives spores: cooking leaves it on from ascent 15 (a cooked Toxic Drink brings no poison at all).</summary>
    internal static bool Poisonous(MonoBehaviour script)
    {
        return (script is Action_InflictPoison && !ToxicDrink.ShowsPoison(script)) ||
               (script is Action_ModifyStatus status && status.changeAmount > 0f &&
                (status.statusType == CharacterAfflictions.STATUSTYPE.Poison || status.statusType == CharacterAfflictions.STATUSTYPE.Spores));
    }

    /// <summary>
    /// The lollipop's crash: what <see cref="A14_Items"/> sets (85 over 12 s) lands exactly (ascent 14's boost is
    /// always on from 15, where this rule starts).
    /// </summary>
    [HarmonyPatch(typeof(Affliction_AdjustDrowsyOverTime), nameof(Affliction_AdjustDrowsyOverTime.UpdateEffect))]
    private static class SleepierLollipop
    {
        private static bool Prefix(Affliction_AdjustDrowsyOverTime __instance)
        {
            if (!On)
            {
                return true;
            }
            if (__instance.character != null && __instance.character.IsLocal && __instance.statusPerSecond > 0f)
            {
                CharacterAfflictions.STATUSTYPE drowsy = CharacterAfflictions.STATUSTYPE.Drowsy;
                ExactStatus.Add(__instance.character.refs.afflictions, drowsy, A15_StrongerAilments.FromAscent15(drowsy, __instance.statusPerSecond * Time.deltaTime), "lollipop");
            }
            return false;
        }
    }

    /// <summary>The most a speed boost adds to climbing, the two drinks' aside (13DDA's).</summary>
    private const float MostClimbing = 0.7f;

    /// <summary>What a speed boost adds to climbing once it is applied (<see cref="SlowerEnergyDrink"/>).</summary>
    internal static float ClimbingThatLands(Affliction_FasterBoi boost)
    {
        return On && !A14_Items.InEnergyDrink && !ToxicDrink.IsBoost(boost) ? Mathf.Min(boost.climbSpeedMod, MostClimbing) : boost.climbSpeedMod;
    }

    [HarmonyPatch(typeof(Affliction_FasterBoi), nameof(Affliction_FasterBoi.OnApplied))]
    private static class SlowerEnergyDrink
    {
        private static void Prefix(Affliction_FasterBoi __instance)
        {
            if (On && !ToxicDrink.IsBoost(__instance))
            {
                // The Energy Drink itself keeps the game's boosts (walking +50%, climbing +150%), and from ascent 14 its
                // crash is exactly 50 drowsiness. The Cherry Lollipop's boost walks +30% without a crash. Other speed
                // boosts keep at most 13DDA's +60% walking and +70% climbing.
                bool energyDrink = A14_Items.InEnergyDrink;
                bool cherry = A14_Items.InCherryLollipop;
                float walk = Overrides.Original(__instance, "walk", __instance.moveSpeedMod);
                float climb = Overrides.Original(__instance, "climb", __instance.climbSpeedMod);
                Overrides.Set(__instance, nameof(Affliction_FasterBoi.moveSpeedMod), energyDrink ? walk : cherry ? A14_Items.EnergyDrinkWalking : Mathf.Min(walk, 0.6f));
                Overrides.Set(__instance, nameof(Affliction_FasterBoi.climbSpeedMod), energyDrink ? climb : Mathf.Min(climb, MostClimbing));
                if (A14_Items.InEnergyDrink && Rules.Enabled(Lvl.StrongerAilments))
                {
                    Overrides.Set(__instance, nameof(Affliction_FasterBoi.drowsyOnEnd), A15_StrongerAilments.Raw(CharacterAfflictions.STATUSTYPE.Drowsy, A14_Items.EnergyDrinkCrash));
                }
            }
        }
    }

    /// <summary>A tied balloon pops this long after it is tied, however high it rises (the user's; the game: 120 s, or 100 m above where it was tied).</summary>
    internal const float BalloonSeconds = 30f;

    /// <summary>How hard a tied balloon pulls.</summary>
    internal const float BalloonLift = 5f;

    [HarmonyPatch(typeof(TiedBalloon), nameof(TiedBalloon.FixedUpdate))]
    private static class WeakerBalloon
    {
        private static void Prefix(TiedBalloon __instance)
        {
            if (On)
            {
                // In True Final Ascent's reversed gravity a balloon pulls the other way.
                Overrides.Set(__instance, nameof(TiedBalloon.floatForce), __instance.floatForce < 0f ? -BalloonLift : BalloonLift);
                Overrides.Set(__instance, nameof(TiedBalloon.popHeight), float.PositiveInfinity);
                Overrides.Set(__instance, nameof(TiedBalloon.popTime), BalloonSeconds);
            }
        }
    }

    [HarmonyPatch(typeof(VineShooter), nameof(VineShooter.Update))]
    private static class ShorterChain
    {
        private static void Prefix(VineShooter __instance)
        {
            if (On)
            {
                Overrides.Set(__instance, nameof(VineShooter.maxLength), 30f);
            }
        }
    }

    /// <summary>The Rope Cannon and the Anti-Rope Cannon reach 25 m (the game: 30).</summary>
    internal const float RopeCannonReach = 25f;

    [HarmonyPatch(typeof(RopeShooter), nameof(RopeShooter.Update))]
    private static class ShorterRopeCannonReach
    {
        private static void Prefix(RopeShooter __instance)
        {
            float reach = Overrides.Original(__instance, "maxLength", __instance.maxLength);
            Overrides.Set(__instance, nameof(RopeShooter.maxLength), On ? RopeCannonReach : reach);
        }
    }

    /// <summary>The Rescue Claw reaches 20 m aimed level or up, 30 m aimed down (the game: 30 and 40).</summary>
    internal const float RescueClawReach = 20f;
    internal const float RescueClawReachDown = 30f;

    /// <summary>
    /// Set before any other mod's change: True Final Ascent sizes the reach for Mini and Mega scouts from the first
    /// number it finds, while aiming or while pulling.
    /// </summary>
    [HarmonyPatch]
    private static class ShorterRescueClaw
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(RescueHook), nameof(RescueHook.GetHit));
            yield return AccessTools.Method(typeof(RescueHook), nameof(RescueHook.FixedUpdate));
        }

        [HarmonyPriority(Priority.First)]
        private static void Prefix(RescueHook __instance)
        {
            float reach = Overrides.Original(__instance, "range", __instance.range);
            float reachDown = Overrides.Original(__instance, "rangeDownward", __instance.rangeDownward);
            Overrides.Set(__instance, nameof(RescueHook.range), On ? RescueClawReach : reach);
            Overrides.Set(__instance, nameof(RescueHook.rangeDownward), On ? RescueClawReachDown : reachDown);
        }
    }

    [HarmonyPatch(typeof(RopeShooter), nameof(RopeShooter.OnPrimaryFinishedCast))]
    private static class ShorterRope
    {
        private static void Prefix(RopeShooter __instance, out float? __state)
        {
            __state = null;
            if (On)
            {
                __state = __instance.length;
                __instance.length = SleepyFogShots.RopeLength(__instance, __instance.length * 0.75f);
            }
        }

        private static Exception Finalizer(RopeShooter __instance, float? __state, Exception __exception)
        {
            if (__state.HasValue)
            {
                __instance.length = __state.Value;
            }
            return __exception;
        }
    }

    /// <summary>Items with several uses lose two uses per use (the Climbing Chalk's three leave two).</summary>
    [HarmonyPatch(typeof(Action_ReduceUses), nameof(Action_ReduceUses.ReduceUsesRPC))]
    private static class DoubleUseCost
    {
        private static bool Prefix(Action_ReduceUses __instance)
        {
            if (!On)
            {
                return true;
            }
            Item item = __instance.item;
            OptionableIntItemData data = item.GetData<OptionableIntItemData>(DataEntryKey.ItemUses);
            if (data.HasData && data.Value > 0)
            {
                if (data.Value >= 2)
                {
                    data.Value--;
                }
                data.Value--;
                if (item.totalUses > 0)
                {
                    item.SetUseRemainingPercentage((float)data.Value / item.totalUses);
                }
                Character character = __instance.character;
                if (data.Value == 0 && __instance.consumeOnFullyUsed && character != null && character.IsLocal && character.data.currentItem == item)
                {
                    item.StartCoroutine(item.ConsumeDelayed());
                }
            }
            return false;
        }
    }

    /// <summary>The Glider takes 1.5 times the stamina (innermost, as <see cref="A22_UniqueAilments"/> has it: True Final Ascent sizes it for Mini and Mega scouts).</summary>
    [HarmonyPatch(typeof(Glider), nameof(Glider.FixedUpdate))]
    private static class HungryGlider
    {
        [HarmonyPriority(Priority.Last)]
        private static void Prefix(Glider __instance, out float? __state)
        {
            __state = null;
            if (On)
            {
                __state = __instance.stamUse;
                __instance.stamUse *= 1.5f;
            }
        }

        [HarmonyPriority(Priority.First)]
        private static Exception Finalizer(Glider __instance, float? __state, Exception __exception)
        {
            if (__state.HasValue)
            {
                __instance.stamUse = __state.Value;
            }
            return __exception;
        }
    }

    /// <summary>How long the Parasol lasts gliding (open, in the air) before it is used up.</summary>
    internal const float ParasolSeconds = 20f;

    /// <summary>
    /// The Parasol wears out (not the Lightweight Parasol, see <see cref="A14_Items"/>): it slows your fall as in the
    /// game, but only for 20 s of gliding in all; its use bar shows what is left, and at the end it is used up (the
    /// game's own consuming, as when food is eaten). Counted by its owner's game; the time left travels with the item.
    /// </summary>
    [HarmonyPatch(typeof(Parasol), "FixedUpdate")]
    private static class WearingParasol
    {
        private static void Postfix(Parasol __instance)
        {
            Item item = __instance.item;
            if (!On || item == null || item.photonView == null || !item.photonView.IsMine || item.consuming || A14_Items.IsLightweightParasol(item))
            {
                return;
            }
            FloatItemData left = item.GetData(DataEntryKey.Fuel, () => new FloatItemData { Value = ParasolSeconds });
            Character holder = item.holderCharacter;
            if (holder != null && holder.IsLocal && __instance.isOpen && !holder.data.isGrounded && left.Value > 0f)
            {
                left.Value = Mathf.Max(0f, left.Value - Time.fixedDeltaTime);
                if (left.Value <= 0f)
                {
                    item.StartCoroutine(item.ConsumeDelayed(ignoreActions: true));
                }
            }
            item.SetUseRemainingPercentage(left.Value / ParasolSeconds);
        }
    }

    /// <summary>Letting go of a rescue hook makes you fall (you keep your items).</summary>
    [HarmonyPatch(typeof(RescueHook), nameof(RescueHook.RPCA_LetGo))]
    private static class RoughRescueHook
    {
        private static void Prefix(RescueHook __instance)
        {
            if (!On)
            {
                return;
            }
            Character victim = null;
            if (Rules.Owns(__instance.targetPlayer))
            {
                victim = __instance.targetPlayer;
            }
            else if (__instance.targetPlayer == null && Rules.Owns(__instance.playerHoldingItem))
            {
                victim = __instance.playerHoldingItem;
            }
            if (victim != null)
            {
                victim.Fall(2f);
            }
        }
    }

    private sealed class CannonShot
    {
        internal readonly HashSet<int> launched = new HashSet<int>();
        internal bool punished;
    }

    private static readonly ConditionalWeakTable<ScoutCannon, CannonShot> shots = new ConditionalWeakTable<ScoutCannon, CannonShot>();

    [HarmonyPatch(typeof(ScoutCannon), nameof(ScoutCannon.RPCA_Light))]
    private static class CannonLit
    {
        private static void Prefix(ScoutCannon __instance)
        {
            CannonShot shot = shots.GetOrCreateValue(__instance);
            shot.launched.Clear();
            shot.punished = false;
        }
    }

    /// <summary>Being shot out of the cannon burns (+50 heat).</summary>
    [HarmonyPatch(typeof(ScoutCannon), nameof(ScoutCannon.RPCA_LaunchTarget))]
    private static class HotCannon
    {
        private static void Postfix(ScoutCannon __instance, int targetID)
        {
            if (!On)
            {
                return;
            }
            PhotonView view = PhotonView.Find(targetID);
            Character character = view != null ? view.GetComponent<Character>() : null;
            if (character != null && shots.GetOrCreateValue(__instance).launched.Add(targetID) && Rules.Owns(character))
            {
                character.refs.afflictions.AddStatus(CharacterAfflictions.STATUSTYPE.Hot, 0.5f);
            }
        }
    }

    /// <summary>How much weaker a cactus ball is thrown (the throw's own push; the hand's movement stays).</summary>
    internal const float CactusThrowWeaker = 1.5f;

    /// <summary>How much of a throw's force the Scout Cannon gets (the hand's own movement stays; the user's).</summary>
    internal const float CannonThrowShare = 0.5f;

    /// <summary>The Scout Cannon is thrown (Q) with half the force: the host launches a thrown item by the thrower's throw force.</summary>
    [HarmonyPatch(typeof(CharacterItems), nameof(CharacterItems.DropItemRpc))]
    private static class HalfCannonThrow
    {
        // Innermost (see A22_UniqueAilments): True Final Ascent sizes the throws of Mini and Mega scouts.
        [HarmonyPriority(Priority.Last)]
        private static void Prefix(CharacterItems __instance, out Vector2? __state)
        {
            __state = null;
            Item held = __instance.character != null ? __instance.character.data.currentItem : null;
            if (!On || held == null || held.GetComponent<Action_ConstructableScoutCannonScroll>() == null)
            {
                return;
            }
            __state = new Vector2(__instance.minThrowForce, __instance.maxThrowForce);
            __instance.minThrowForce *= CannonThrowShare;
            __instance.maxThrowForce *= CannonThrowShare;
        }

        [HarmonyPriority(Priority.First)]
        private static Exception Finalizer(CharacterItems __instance, Vector2? __state, Exception __exception)
        {
            if (__state.HasValue)
            {
                __instance.minThrowForce = __state.Value.x;
                __instance.maxThrowForce = __state.Value.y;
            }
            return __exception;
        }
    }

    /// <summary>
    /// A cactus ball is thrown 1.5 times weaker: a throw spawns the ball anew on the host's game, which gives it the
    /// throw by its throw-force multiplier as it appears.
    /// </summary>
    [HarmonyPatch(typeof(StickyItemComponent), nameof(StickyItemComponent.Awake))]
    private static class WeakerCactusThrow
    {
        private static void Postfix(StickyItemComponent __instance)
        {
            if (On && __instance is CactusBall && __instance.TryGetComponent(out Item item))
            {
                Overrides.Set(item, nameof(Item.throwForceMultiplier), Overrides.Original(item, "throw", item.throwForceMultiplier) / CactusThrowWeaker);
            }
        }
    }

    /// <summary>The "cannon glitch" (an item launched in the same shot as a scout) knocks every scout out.</summary>
    [HarmonyPatch(typeof(ScoutCannon), nameof(ScoutCannon.RPCA_LaunchItem))]
    private static class CannonGlitch
    {
        private static void Postfix(ScoutCannon __instance, int targetID)
        {
            if (!On)
            {
                return;
            }
            CannonShot shot = shots.GetOrCreateValue(__instance);
            PhotonView view = PhotonView.Find(targetID);
            if (shot.punished || shot.launched.Count == 0 || view == null || view.GetComponent<Item>() == null)
            {
                return;
            }
            shot.punished = true;
            Character local = Character.localCharacter;
            if (local != null && !local.data.dead)
            {
                local.refs.afflictions.SetStatus(CharacterAfflictions.STATUSTYPE.Hot, 0f);
                local.refs.afflictions.AddStatus(CharacterAfflictions.STATUSTYPE.Crab, 200f);
                local.PassOutInstantly();
            }
        }
    }

    /// <summary>
    /// Reviving keeps 25% of the cleared statuses, the Cursed Skull's clear 10% (the skull's crab is
    /// left to <see cref="A14_Items"/>).
    /// </summary>
    [HarmonyPatch(typeof(CharacterAfflictions), nameof(CharacterAfflictions.ClearAllStatus))]
    private static class ClearLeavesResidue
    {
        private static void Prefix(CharacterAfflictions __instance, bool excludeCurse, bool excludePetrify, out float[] __state)
        {
            __state = null;
            if (!On || CheckpointScope.Depth > 0 || StatueRevive.Depth > 0 || !Rules.Owns(__instance.character) || Compat.Tfa.Causing)
            {
                return;
            }
            float share = A14_Items.InCursedSkull ? A14_Items.CursedSkullResidue : 0.25f;
            __state = new float[12];
            for (int i = 0; i < __state.Length; i++)
            {
                CharacterAfflictions.STATUSTYPE type = (CharacterAfflictions.STATUSTYPE)i;
                if (__instance.StatusIsCurable(type, !excludeCurse, !excludePetrify))
                {
                    __state[i] = __instance.GetCurrentStatus(type) * share;
                }
            }
        }

        private static void Postfix(CharacterAfflictions __instance, float[] __state)
        {
            if (__state == null)
            {
                return;
            }
            bool changed = false;
            for (int i = 0; i < __state.Length; i++)
            {
                if (__state[i] > 0f)
                {
                    __instance.SetStatus((CharacterAfflictions.STATUSTYPE)i, __state[i], pushStatus: false);
                    changed = true;
                }
            }
            if (changed)
            {
                __instance.PushStatuses();
            }
        }
    }

    /// <summary>How near a revive statue a revive lands when the statue did it (it puts the scouts around itself).</summary>
    private const float StatueReach = 20f;

    /// <summary>
    /// A revive statue revives as in the game: every status cleared, then the game's revive curse and hunger; keeping
    /// a share of the old statuses belongs to the other revives (and the flag puts back its own). Petrification it
    /// leaves as it was (the game takes 75 off). Its revive carries the statue's segment and lands around the statue.
    /// </summary>
    [HarmonyPatch(typeof(Character), nameof(Character.RPCA_ReviveAtPosition))]
    internal static class StatueRevive
    {
        [ThreadStatic] internal static int Depth;

        /// <summary>The scout's petrification before a statue's revive (-1: another revive).</summary>
        private static void Prefix(Character __instance, Vector3 position, int statueSegment, out int __state)
        {
            __state = statueSegment > -1 && NearAStatue(position) ? __instance.data.petrifyAmount : -1;
            if (__state >= 0)
            {
                Depth++;
            }
        }

        private static void Postfix(Character __instance, int __state)
        {
            KeepPetrification(__instance, __state);
        }

        private static Exception Finalizer(int __state, Exception __exception)
        {
            if (__state >= 0)
            {
                Depth--;
            }
            return __exception;
        }

        /// <summary>
        /// The statues themselves are looked for: the host's game takes an opened statue out of its luggage list before it
        /// revives anyone (a guest's keeps it), so on the host's game (always, solo) a statue's revive was not seen as one.
        /// </summary>
        private static bool NearAStatue(Vector3 position)
        {
            foreach (RespawnChest statue in WholeMap.Networked<RespawnChest>())
            {
                if (statue != null && Vector3.Distance(statue.transform.position, position) < StatueReach)
                {
                    return true;
                }
            }
            return false;
        }
    }

    /// <summary>
    /// A checkpoint flag restores its saved statuses exactly (no residue there); petrification it leaves as it was
    /// when more than when the flag was planted (the game sets it back to that).
    /// </summary>
    [HarmonyPatch(typeof(Character), nameof(Character.TryCheckpoint))]
    internal static class CheckpointScope
    {
        [ThreadStatic] internal static int Depth;

        private static void Prefix(Character __instance, out int __state)
        {
            Depth++;
            __state = __instance.data.petrifyAmount;
        }

        private static void Postfix(Character __instance, bool __result, int __state)
        {
            if (__result)
            {
                KeepPetrification(__instance, __state);
            }
        }

        private static Exception Finalizer(Exception __exception)
        {
            Depth--;
            return __exception;
        }
    }

    /// <summary>A revive statue's or a checkpoint flag's revive takes no petrification away: as much as before it.</summary>
    private static void KeepPetrification(Character scout, int before)
    {
        if (On && before > 0 && scout.IsLocal && scout.data.petrifyAmount < before)
        {
            scout.data.SetPetrify(before);
        }
    }

    /// <summary>Revives that would give no status give curse and hunger instead.</summary>
    [HarmonyPatch(typeof(Character), nameof(Character.ReviveCharacter))]
    private static class RevivalPenalty
    {
        private static void Prefix(Character __instance, out bool __state)
        {
            __state = On && Rules.Owns(__instance) && (__instance.data.dead || __instance.data.passedOut || __instance.data.fullyPassedOut);
        }

        private static void Postfix(Character __instance, bool applyStatus, bool __state)
        {
            if (__state && !applyStatus)
            {
                // From ascent 19 every revive already curses for 15.
                if (!Rules.Enabled(Lvl.NoReviveStatues))
                {
                    __instance.refs.afflictions.AddStatus(CharacterAfflictions.STATUSTYPE.Curse, 0.1f);
                }
                __instance.refs.afflictions.AddStatus(CharacterAfflictions.STATUSTYPE.Hunger, 0.2f);
            }
        }
    }

    /// <summary>
    /// Skeletons: statuses that normally skip skeletons apply at 25%, injuries outside the fog are
    /// lethal (x99). Invincibility only blocks 75% of a status (curse still goes through fully).
    /// </summary>
    [HarmonyPatch(typeof(CharacterAfflictions), nameof(CharacterAfflictions.AddStatus))]
    internal static class FragileSkeletonsAndInvincibility
    {
        [ThreadStatic] private static int skeletonScope;

        internal static bool InSkeletonScope => skeletonScope > 0;

        private static void Prefix(CharacterAfflictions __instance, CharacterAfflictions.STATUSTYPE statusType, ref float amount, ref bool ignoreInvincibility, out bool __state)
        {
            __state = false;
            if (!On || StatusReplication.Active || !Rules.Owns(__instance.character) || statusType > CharacterAfflictions.STATUSTYPE.Web || amount <= 0f)
            {
                return;
            }
            Character character = __instance.character;
            bool shielded = !ignoreInvincibility && character.data.isInvincible && statusType != CharacterAfflictions.STATUSTYPE.Curse;
            if ((!character.data.isSkeleton && !shielded) || Compat.Tfa.Causing)
            {
                // True Final Ascent's events keep its own rules for skeletons and invincibility.
                return;
            }
            if (character.data.isSkeleton)
            {
                if (!__instance.StatusAffectsSkeleton(statusType))
                {
                    amount *= 0.25f;
                }
                if (statusType == CharacterAfflictions.STATUSTYPE.Injury && !character.data.isInFog)
                {
                    amount *= 99f;
                }
                skeletonScope++;
                __state = true;
            }
            if (shielded)
            {
                amount *= 0.25f;
                ignoreInvincibility = true;
            }
        }

        private static Exception Finalizer(Exception __exception, bool __state)
        {
            if (__state)
            {
                skeletonScope--;
            }
            return __exception;
        }
    }

    [HarmonyPatch(typeof(CharacterAfflictions), nameof(CharacterAfflictions.StatusAffectsSkeleton))]
    private static class SkeletonFeelsEverything
    {
        private static void Postfix(CharacterAfflictions.STATUSTYPE type, ref bool __result)
        {
            if (FragileSkeletonsAndInvincibility.InSkeletonScope && type <= CharacterAfflictions.STATUSTYPE.Web)
            {
                __result = true;
            }
        }
    }
}
