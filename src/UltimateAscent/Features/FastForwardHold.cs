using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Peak;
using Peak.Afflictions;
using UltimateAscent.Core;
using UnityEngine;

namespace UltimateAscent.Features;

/// <summary>
/// The scouts while time is fast-forwarded at their campfire (<see cref="FastForward"/>). From the moment it is asked for nobody can walk, use, take, put away or
/// drop anything; looking around, talking and the pause menu stay. Once it runs the bodies are held still, on every game.
/// <para>Held like that they can neither flee nor help themselves, so nothing around them does them any harm: no creature notices them, nothing makes them ill,
/// knocks them down or pushes them, and the sun does not burn what they hold. What is in a scout already goes on as if they had waited: poison eaten
/// before works, heat, poison, spores and drowsiness pass. Nobody passes out by that: with the bar nearly full it ends.</para>
/// </summary>
internal static class FastForwardHold
{
    /// <summary>With so much on the bar a scout is about to pass out.</summary>
    internal const float AlmostOut = 0.95f;

    /// <summary>So many times as fast as usual the world's single sounds are only a rattle.</summary>
    private const float Rattles = 3f;

    /// <summary>The scouts held still right now.</summary>
    private static readonly List<Character> held = new List<Character>();

    /// <summary>Everybody else on the game's list of scouts: what the creatures see of it.</summary>
    private static readonly List<Character> others = new List<Character>();

    private static int depth, within, frame;
    private static float step, barBefore;
    private static bool told;

    internal static bool Any => held.Count > 0;

    /// <summary>This scout is held still: to creatures and rules they are not there.</summary>
    internal static bool Hidden(Character scout)
    {
        for (int i = 0; i < held.Count; i++)
        {
            if (ReferenceEquals(held[i], scout))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>The scout of this game keeps their hands still.</summary>
    private static bool Bound(Character scout) => FastForward.On && scout != null && scout.IsLocal && !scout.data.dead;

    /// <summary>Whatever the scout of this game is doing with their hands ends.</summary>
    internal static void HandsOff()
    {
        Character scout = Character.localCharacter;
        if (scout == null || scout.data.dead)
        {
            return;
        }
        FastForwardPanel.Close();
        Interaction hands = Interaction.instance;
        if (hands != null)
        {
            hands.CancelHeldInteract(hands.currentHeldInteractible);
        }
        Item item = scout.data.currentItem;
        if (item != null)
        {
            item.CancelUsePrimary();
            item.CancelUseSecondary();
        }
        scout.refs.items.pressedDrop = false;
        scout.refs.items.throwChargeLevel = 0f;
        GUIManager screen = GUIManager.instance;
        if (screen != null && scout.data.usingBackpackWheel)
        {
            screen.CloseBackpackWheel();
        }
        if (screen != null && scout.data.usingEmoteWheel)
        {
            screen.emoteWheel.SetActive(false);
            scout.data.usingEmoteWheel = false;
        }
    }

    /// <summary>The scout stands still on the ground, on their own feet.</summary>
    internal static bool Standing(Character scout)
    {
        CharacterData data = scout.data;
        return data.isGrounded && data.groundedFor > 0.2f && !data.isClimbingAnything && !data.isCarried && data.carriedPlayer == null && data.fallSeconds <= 0f
            && data.currentRagdollControll > 0.9f && !scout.warping && !scout.refs.afflictions.isStruggling && data.avarageVelocity.magnitude < 0.6f;
    }

    /// <summary>The bodies are held still from now on, on this game.</summary>
    internal static void Hold()
    {
        LetGo();
        foreach (Character scout in PlayerHandler.GetAllPlayerCharacters())
        {
            if (scout == null || scout.data.dead)
            {
                continue;
            }
            held.Add(scout);
            scout.refs.ragdoll.HaltBodyVelocity();
            scout.refs.ragdoll.ToggleKinematic(true);
        }
        Character local = Character.localCharacter;
        barBefore = local != null ? local.refs.afflictions.statusSum : 0f;
        told = false;
    }

    /// <summary>Every frame while they are held.</summary>
    internal static void Tick()
    {
        Character local = Character.localCharacter;
        if (told || local == null || !Hidden(local))
        {
            return;
        }
        float bar = local.refs.afflictions.statusSum;
        if (bar >= AlmostOut && bar > barBefore + 0.001f)
        {
            told = true;
            FastForward.AlmostOut();
        }
    }

    internal static void LetGo()
    {
        foreach (Character scout in held)
        {
            if (scout != null && scout.refs.ragdoll != null)
            {
                scout.refs.ragdoll.ToggleKinematic(false);
                scout.refs.ragdoll.HaltBodyVelocity(resetFallDamage: true);
                scout.data.sinceGrounded = 0f;
            }
        }
        held.Clear();
    }

    /// <summary>An ailment from what is in the scout already (food they have eaten), not from around them.</summary>
    internal static void FromWithin(CharacterAfflictions afflictions, CharacterAfflictions.STATUSTYPE type, float amount, string source)
    {
        within++;
        try
        {
            ExactStatus.Add(afflictions, type, amount, source);
        }
        finally
        {
            within--;
        }
    }

    // ------------------------------------------------------------------ the hands

    /// <summary>The game asks this before a scout walks, climbs, drops, throws, uses or takes anything.</summary>
    [HarmonyPatch(typeof(Character), nameof(Character.CanDoInput))]
    private static class NoInput
    {
        private static void Postfix(Character __instance, ref bool __result)
        {
            __result = __result && !Bound(__instance);
        }
    }

    /// <summary>...but not before they look around or speak, which is left to them, nor before the wheel of gestures opens.</summary>
    [HarmonyPatch(typeof(CharacterInput), nameof(CharacterInput.Sample))]
    private static class EyesAndVoice
    {
        private static void Postfix(CharacterInput __instance, bool playerMovementActive)
        {
            if (playerMovementActive || !Bound(Character.localCharacter))
            {
                return;
            }
            __instance.emoteIsPressed = false;
            GUIManager screen = GUIManager.instance;
            if (screen != null && !screen.windowBlockingInput && !screen.wheelActive)
            {
                __instance.lookInput = __instance.GetLookInput();
                __instance.pushToTalkPressed = CharacterInput.push_to_talk.IsPressed();
            }
        }
    }

    /// <summary>Nor before another item is taken in hand.</summary>
    [HarmonyPatch(typeof(CharacterInput), nameof(CharacterInput.SelectSlotWasPressed))]
    private static class NoSwitching
    {
        private static bool Prefix(ref bool __result)
        {
            if (!Bound(Character.localCharacter))
            {
                return true;
            }
            __result = false;
            return false;
        }
    }

    /// <summary>What works in a pocket by itself (the gems, which they could switch off otherwise) rests too.</summary>
    [HarmonyPatch(typeof(CharacterItems), nameof(CharacterItems.UpdatePocketBehaviors))]
    private static class PocketsRest
    {
        private static bool Prefix(CharacterItems __instance) => held.Count == 0 || !Hidden(__instance.character);
    }

    // ------------------------------------------------------------------ the bodies

    /// <summary>
    /// Held scouts breathe and turn with the eyes once a frame, not in each of its twenty physics steps: they would breathe as many times as fast, and a third of
    /// the frame would go into it (a quarter more for every other scout).
    /// </summary>
    private static bool Again(Character scout)
    {
        if (held.Count == 0)
        {
            return false;
        }
        if (Time.frameCount != frame)
        {
            frame = Time.frameCount;
            step = Time.fixedTime;
        }
        return Time.fixedTime != step && Hidden(scout);
    }

    [HarmonyPatch(typeof(CharacterRagdoll), nameof(CharacterRagdoll.FixedUpdate))]
    private static class BodyOnceAFrame
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(CharacterRagdoll __instance) => !Again(__instance.character);
    }

    [HarmonyPatch(typeof(CharacterMovement), nameof(CharacterMovement.FixedUpdate))]
    private static class MovementOnceAFrame
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(CharacterMovement __instance) => !Again(__instance.character);
    }

    [HarmonyPatch(typeof(CharacterItems), nameof(CharacterItems.FixedUpdate))]
    private static class ItemOnceAFrame
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(CharacterItems __instance) => !Again(__instance.character);
    }

    /// <summary>They stand, whatever they stand on: a body held still does not feel it.</summary>
    [HarmonyPatch(typeof(CharacterMovement), nameof(CharacterMovement.EvaluateGroundChecks))]
    private static class OnTheGround
    {
        private static void Postfix(CharacterMovement __instance)
        {
            if (held.Count > 0 && Hidden(__instance.character))
            {
                __instance.character.data.isGrounded = true;
                __instance.character.data.sinceGrounded = 0f;
            }
        }
    }

    [HarmonyPatch(typeof(Character), nameof(Character.Fall))]
    private static class NoFall
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(Character __instance) => held.Count == 0 || !Hidden(__instance);
    }

    [HarmonyPatch(typeof(Character), nameof(Character.RPCA_Fall))]
    private static class NoFallFromOthers
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(Character __instance) => held.Count == 0 || !Hidden(__instance);
    }

    // ------------------------------------------------------------------ the ailments

    /// <summary>The afflictions in a scout, hunger, and what passes by itself.</summary>
    [HarmonyPatch(typeof(CharacterAfflictions), nameof(CharacterAfflictions.Update))]
    private static class Within
    {
        [HarmonyPriority(Priority.First)]
        private static void Prefix() => within++;

        private static Exception Finalizer(Exception __exception)
        {
            within--;
            return __exception;
        }
    }

    /// <summary>Not so a tick stuck in them, which they would have pulled out: it keeps still, and begins again afterwards.</summary>
    [HarmonyPatch(typeof(Bugfix), nameof(Bugfix.LateUpdate))]
    private static class TicksRest
    {
        [HarmonyPriority(Priority.First)]
        private static void Prefix(Bugfix __instance)
        {
            if (held.Count > 0 && __instance.targetCharacter != null && Hidden(__instance.targetCharacter))
            {
                __instance.counter = -Time.deltaTime;
            }
        }
    }

    /// <summary>Everybody's ailments are counted on their own game; the others copy them from there.</summary>
    private static bool Spared(Character scout) => held.Count > 0 && scout != null && scout.IsLocal && Hidden(scout);

    /// <summary>(The curse for a teammate who has just died comes a few seconds after it: that one always lands.)</summary>
    [HarmonyPatch(typeof(CharacterAfflictions), nameof(CharacterAfflictions.AddStatus))]
    private static class NoHarm
    {
        [HarmonyPriority(Priority.Last)]
        private static bool Prefix(CharacterAfflictions __instance, CharacterAfflictions.STATUSTYPE statusType, ref bool __result)
        {
            if (!Spared(__instance.character) || statusType == CharacterAfflictions.STATUSTYPE.Curse || (within > 0 && __instance.statusSum < AlmostOut))
            {
                return true;
            }
            __result = false;
            return false;
        }
    }

    /// <summary>Thorns and arrows are counted one by one where they stick, not as an ailment that is added.</summary>
    [HarmonyPatch(typeof(CharacterAfflictions), nameof(CharacterAfflictions.AddThorn), typeof(int), typeof(ushort), typeof(bool))]
    private static class NoThorns
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(CharacterAfflictions __instance) => !Spared(__instance.character);
    }

    /// <summary>(The campfire keeps hunger off.)</summary>
    [HarmonyPatch(typeof(CharacterAfflictions), nameof(CharacterAfflictions.AddAffliction))]
    private static class NoAffliction
    {
        [HarmonyPriority(Priority.Last)]
        private static bool Prefix(CharacterAfflictions __instance, Affliction affliction)
        {
            return !Spared(__instance.character) || within > 0 || affliction == null || affliction.GetAfflictionType() == Affliction.AfflictionType.NoHunger;
        }
    }

    [HarmonyPatch(typeof(CharacterAfflictions), nameof(CharacterAfflictions.AddPetrify), typeof(int))]
    private static class NoPetrifying
    {
        private static bool Prefix(CharacterAfflictions __instance, int petrify) => petrify <= 0 || !Spared(__instance.character);
    }

    // ------------------------------------------------------------------ what is around them

    /// <summary>The creatures look for somebody among all scouts there are: the held ones are not among them meanwhile.</summary>
    [HarmonyPatch]
    private static class Unnoticed
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(Antlion), nameof(Antlion.GetClosestTarget));
            yield return AccessTools.Method(typeof(BeeSwarm), nameof(BeeSwarm.UpdateAggro));
            yield return AccessTools.Method(typeof(Condor), nameof(Condor.Scan));
            yield return AccessTools.Method(typeof(FrogTongue), nameof(FrogTongue.CheckAllCharacters));
            yield return AccessTools.Method(typeof(MushroomZombie), nameof(MushroomZombie.DoSleeping));
            yield return AccessTools.Method(typeof(MushroomZombie), nameof(MushroomZombie.GetClosestCharacter));
            yield return AccessTools.Method(typeof(Mob), nameof(Mob.Targeting));
            yield return AccessTools.Method(typeof(TumbleWeed), nameof(TumbleWeed.GetTarget));
            yield return AccessTools.Method(typeof(Mandrake), nameof(Mandrake.CheckNearby));
            yield return AccessTools.Method(typeof(Tornado), nameof(Tornado.AttractCharacters));
            yield return AccessTools.Method(typeof(GhostBall), nameof(GhostBall.UpdateTarget));
            yield return AccessTools.Method(typeof(GhostBall), nameof(GhostBall.UpdateExplosion_Host));
        }

        [HarmonyPriority(Priority.First)]
        private static void Prefix(out List<Character> __state)
        {
            __state = null;
            if (held.Count == 0)
            {
                return;
            }
            __state = Character.AllCharacters;
            if (depth++ == 0)
            {
                others.Clear();
                foreach (Character scout in Character.AllCharacters)
                {
                    if (!Hidden(scout))
                    {
                        others.Add(scout);
                    }
                }
            }
            Character.AllCharacters = others;
        }

        private static Exception Finalizer(List<Character> __state, Exception __exception)
        {
            if (__state != null)
            {
                depth--;
                Character.AllCharacters = __state;
            }
            return __exception;
        }
    }

    /// <summary>Bees that were after one of them, or whose hive one of them holds, give up.</summary>
    [HarmonyPatch(typeof(BeeSwarm), nameof(BeeSwarm.UpdateAggro))]
    private static class BeesForget
    {
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(BeeSwarm __instance)
        {
            if (held.Count > 0 && __instance.currentAggroCharacter != null && Hidden(__instance.currentAggroCharacter))
            {
                __instance.currentAggroCharacter = null;
            }
        }
    }

    /// <summary>...and so does a scorpion or a beetle, also in the middle of its sting.</summary>
    [HarmonyPatch(typeof(Mob), nameof(Mob.Targeting))]
    private static class MobsForget
    {
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(Mob __instance)
        {
            if (held.Count > 0 && __instance.targetChar != null && Hidden(__instance.targetChar))
            {
                __instance.targetChar = null;
            }
        }
    }

    [HarmonyPatch]
    private static class NoTargets
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(MushroomZombie), nameof(MushroomZombie.TargetIsValid));
            yield return AccessTools.Method(typeof(GhostBall), nameof(GhostBall.TargetValid));
            yield return AccessTools.Method(typeof(GhostBallSpawner), nameof(GhostBallSpawner.IsValidTarget));
        }

        private static void Postfix(Character __0, ref bool __result)
        {
            __result = __result && (held.Count == 0 || !Hidden(__0));
        }
    }

    [HarmonyPatch(typeof(Scoutmaster), nameof(Scoutmaster.LookForTarget))]
    private static class NoScoutmaster
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix() => held.Count == 0;
    }

    /// <summary>A spider feels whoever stands below it. (It still falls asleep with nobody near.)</summary>
    [HarmonyPatch(typeof(Spider), nameof(Spider.Scan))]
    private static class NoSpider
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(Spider __instance)
        {
            if (held.Count == 0)
            {
                return true;
            }
            __instance.UpdateCulled();
            return false;
        }
    }

    /// <summary>A storm blows nothing away that they have laid down by the fire: they could not hold on to it.</summary>
    [HarmonyPatch(typeof(WindChillZone), nameof(WindChillZone.AddWindForceToItem))]
    private static class NothingBlownAway
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix() => held.Count == 0;
    }

    // ------------------------------------------------------------------ what long frames would upset

    /// <summary>A frame is up to a third of a second of the world's time then. The game's springs (the shaken view, buttons) swing out of bounds by such steps.</summary>
    [HarmonyPatch]
    private static class SpringsRest
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(RotationSpring), nameof(RotationSpring.Update));
            yield return AccessTools.Method(typeof(RotationSprings), nameof(RotationSprings.Update));
            yield return AccessTools.Method(typeof(ButtonHoverFeedback), nameof(ButtonHoverFeedback.Update));
        }

        private static bool Prefix() => held.Count == 0;
    }

    /// <summary>...and a scorpion's body sways after its legs by one.</summary>
    [HarmonyPatch(typeof(Mob), nameof(Mob.JiggleViewTowardsTransform))]
    private static class MobsStiff
    {
        private static bool Prefix(Mob __instance)
        {
            if (held.Count == 0)
            {
                return true;
            }
            Transform body = __instance.transform;
            __instance.juicedViewForward = body.forward;
            __instance.juicedViewUp = body.up;
            __instance.viewForwardSpringVelocity = __instance.viewUpSpringVelocity = Vector3.zero;
            __instance.mesh.rotation = body.rotation;
            return false;
        }
    }

    /// <summary>
    /// An ailment reaches the bar in steps of 2.5, and the game drops what is over a step. That is next to nothing in a frame of usual length, but here a quarter of
    /// the drowsiness that passes. What is over is kept for the next step.
    /// </summary>
    private static (float bar, float owed)? Before(CharacterAfflictions afflictions, CharacterAfflictions.STATUSTYPE type, float[] owed)
    {
        return FastForward.Speed > 1f && Spared(afflictions.character) ? (afflictions.currentStatuses[(int)type], owed[(int)type]) : null;
    }

    private static void KeepRest(CharacterAfflictions afflictions, CharacterAfflictions.STATUSTYPE type, float amount, float[] owed, (float bar, float owed)? before)
    {
        // (Only when a step has just reached the bar: that is when the game drops the rest.)
        if (before != null && afflictions.currentStatuses[(int)type] != before.Value.bar && owed[(int)type] == 0f)
        {
            float all = before.Value.owed + amount;
            owed[(int)type] = Mathf.Max(0f, all - Mathf.Floor(all / A15_StrongerAilments.Step) * A15_StrongerAilments.Step);
        }
    }

    [HarmonyPatch(typeof(CharacterAfflictions), nameof(CharacterAfflictions.SubtractStatus))]
    private static class RestOfWhatPasses
    {
        [HarmonyPriority(Priority.Last)]
        private static void Prefix(CharacterAfflictions __instance, CharacterAfflictions.STATUSTYPE statusType, out (float bar, float owed)? __state)
        {
            __state = Before(__instance, statusType, __instance.currentDecrementalStatuses);
        }

        private static void Postfix(CharacterAfflictions __instance, CharacterAfflictions.STATUSTYPE statusType, float amount, (float bar, float owed)? __state)
        {
            KeepRest(__instance, statusType, amount, __instance.currentDecrementalStatuses, __state);
        }
    }

    [HarmonyPatch(typeof(CharacterAfflictions), nameof(CharacterAfflictions.AddStatus))]
    private static class RestOfWhatComes
    {
        [HarmonyPriority(Priority.Last)]
        private static void Prefix(CharacterAfflictions __instance, CharacterAfflictions.STATUSTYPE statusType, out (float bar, float owed)? __state)
        {
            __state = Before(__instance, statusType, __instance.currentIncrementalStatuses);
        }

        private static void Postfix(CharacterAfflictions __instance, CharacterAfflictions.STATUSTYPE statusType, float amount, (float bar, float owed)? __state)
        {
            KeepRest(__instance, statusType, amount, __instance.currentIncrementalStatuses, __state);
        }
    }

    /// <summary>
    /// The world's single sounds (steps, bumps, splashes) rest while it runs fast: they would come twenty times as often, and the game cuts each off after its
    /// length in the world's own time. A scorpion by the fire rattled forty times a second. The fire, the wind, the music, the voices and the menus go on.
    /// </summary>
    [HarmonyPatch(typeof(SFX_Player), nameof(SFX_Player.PlaySFX))]
    private static class NoRattling
    {
        private static bool Prefix(SFX_Instance SFX, ref SFX_Player.SoundEffectHandle __result)
        {
            if (FastForward.Speed < Rattles || SFX == null || SFX.settings.spatialBlend <= 0f)
            {
                return true;
            }
            __result = null;
            return false;
        }
    }
}
