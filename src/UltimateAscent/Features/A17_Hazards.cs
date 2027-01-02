using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Peak.Afflictions;
using Photon.Pun;
using UltimateAscent.Core;
using UnityEngine;

namespace UltimateAscent.Features;

/// <summary>
/// Ascent 17 (13DDA): hazards are more dangerous. Every hazard is worse; some are uniquely worse.
/// Jellyfish, urchins, bees, beetles, cacti, dynamite, spiders, ticks, tumbleweeds, mushroom
/// zombies, explosions, banana peels, rickety bridges, lava, eruptions, hazardous rocks, poison
/// clouds and spore emitters. Burned items burn the hands holding them (<see cref="BurnedItems"/>).
/// Ticks and bee ambushes (<see cref="A17_BeeAmbush"/>) only happen in the Tropics.
/// </summary>
internal static class A17_Hazards
{
    private static bool On => Rules.Enabled(Lvl.Hazards);

    /// <summary>On for this hazard: not one True Final Ascent's events spawned (its blood moon, cactus rain, mines), which keep TFA's numbers.</summary>
    private static bool OnFor(Component hazard) => On && !Compat.Tfa.Spawned(hazard);

    private const CharacterAfflictions.STATUSTYPE Poison = CharacterAfflictions.STATUSTYPE.Poison;

    // Targets: what lands on the bar from this ascent on, ascent 14's boost included (see A15_StrongerAilments.Raw).

    /// <summary>A jellyfish sting: 20 poison (the game: 5).</summary>
    private const float JellyfishPoison = 0.2f;

    /// <summary>A sea urchin: 40 poison per touch (the game: 10).</summary>
    private const float UrchinPoison = 0.4f;

    /// <summary>Thorny vines: 60 poison per touch (the game: 10).</summary>
    private const float VinePoison = 0.6f;

    /// <summary>Urchins and thorny vines push you away 1.5 times as hard.</summary>
    private const float SpikyKnockback = 1.5f;

    /// <summary>A bounce on a Roots mushroom gives back 5 stamina, on a purple (spore) one 2.5 (the game: 10 on both).</summary>
    private const float RedBounceStamina = 0.05f;
    private const float PurpleBounceStamina = 0.025f;

    /// <summary>A beetle's bonk also deals 10 injury (the game: none).</summary>
    private const float BeetleInjury = 0.1f;

    /// <summary>The Gloom's spiked fences: 15 injury per touch (the game: 2.5).</summary>
    private const float FenceInjury = 0.15f;

    /// <summary>Lava streams: 50 injury and 100 heat per touch (the game: 20 and 50).</summary>
    private const float StreamInjury = 0.5f;
    private const float StreamHeat = 1f;

    /// <summary>Falling into lava: 100 injury and 200 heat (the game: 25 and 25).</summary>
    private const float LavaInjury = 1f;
    private const float LavaHeat = 2f;

    private static void Slip(Character character, float fallMultiplier, float hipMultiplier)
    {
        Rigidbody footR = character.GetBodypartRig(BodypartType.Foot_R);
        Rigidbody footL = character.GetBodypartRig(BodypartType.Foot_L);
        Rigidbody hip = character.GetBodypartRig(BodypartType.Hip);
        Rigidbody head = character.GetBodypartRig(BodypartType.Head);
        character.RPCA_Fall(2f * fallMultiplier, 0f);
        footR.AddForce((character.data.lookDirection_Flat + Vector3.up) * 200f, ForceMode.Impulse);
        footL.AddForce((character.data.lookDirection_Flat + Vector3.up) * 200f, ForceMode.Impulse);
        hip.AddForce(Vector3.up * 1500f * hipMultiplier, ForceMode.Impulse);
        head.AddForce(character.data.lookDirection_Flat * -300f, ForceMode.Impulse);
    }

    // Several of the rules below do a whole method of the game's themselves. They come after other mods' patches of it and
    // do nothing when one of those has dealt with it (True Final Ascent: its Spike Boots keep a scout on their feet, its
    // Flash Freeze stills a trap, its sizes change what a hit does).

    /// <summary>Jellyfish: a much harder slip (5x longer, 3x higher) and 20 poison.</summary>
    [HarmonyPatch(typeof(SlipperyJellyfish), nameof(SlipperyJellyfish.Trigger))]
    private static class Jellyfish
    {
        [HarmonyPriority(Priority.Last)]
        private static bool Prefix(SlipperyJellyfish __instance, int targetID, bool __runOriginal)
        {
            if (!On || !__runOriginal)
            {
                return __runOriginal;
            }
            PhotonView view = PhotonView.Find(targetID);
            Character character = view != null ? view.GetComponent<Character>() : null;
            if (character == null)
            {
                return false;
            }
            Slip(character, 5f, 3f);
            character.refs.afflictions.AddStatus(Poison, A15_StrongerAilments.Raw(Poison, JellyfishPoison), fromRPC: true);
            foreach (SFX_Instance sfx in __instance.slipSFX)
            {
                sfx.Play(__instance.transform.position);
            }
            return false;
        }
    }

    /// <summary>
    /// Banana peels: a much harder slip (5x longer, 3x higher), and 3 seconds later the screen darkens like
    /// when the Scoutmaster comes for you and the sound is muffled, for 20 seconds (see <see cref="A17_BananaDarkness"/>).
    /// </summary>
    [HarmonyPatch(typeof(BananaPeel), nameof(BananaPeel.RPCA_TriggerBanana))]
    private static class Banana
    {
        [HarmonyPriority(Priority.Last)]
        private static bool Prefix(BananaPeel __instance, int viewID, bool __runOriginal)
        {
            if (!On || !__runOriginal)
            {
                return __runOriginal;
            }
            PhotonView view = PhotonView.Find(viewID);
            Character character = view != null ? view.GetComponent<Character>() : null;
            if (character == null)
            {
                return false;
            }
            __instance.GetComponent<Rigidbody>().AddForce((character.data.lookDirection_Flat * 0.5f + Vector3.up) * 40f, ForceMode.Impulse);
            Slip(character, 5f, 3f);
            foreach (SFX_Instance sfx in __instance.slipSFX)
            {
                sfx.Play(__instance.transform.position);
            }
            if (character.IsLocal)
            {
                A17_BananaDarkness.Begin();
            }
            return false;
        }
    }

    private sealed class Kind
    {
        internal bool urchin;
        internal bool fence;
    }

    private static readonly ConditionalWeakTable<CollisionModifier, Kind> kinds = new ConditionalWeakTable<CollisionModifier, Kind>();

    private static Kind KindOf(CollisionModifier modifier)
    {
        if (!kinds.TryGetValue(modifier, out Kind kind))
        {
            kind = new Kind();
            for (Transform parent = modifier.transform.parent; parent != null; parent = parent.parent)
            {
                if (parent.name == "Urch" || parent.name.StartsWith("Urch (", StringComparison.Ordinal))
                {
                    kind.urchin = true;
                    break;
                }
                if (parent.name.StartsWith("Fence", StringComparison.Ordinal))
                {
                    kind.fence = true;
                    break;
                }
            }
            kinds.Add(modifier, kind);
        }
        return kind;
    }

    /// <summary>A lava stream: injury on touch plus heat (the lava pillars' "Lava" has no injury of its own).</summary>
    private static CollisionMod StreamHeatMod(CollisionModifier modifier)
    {
        if (modifier.statusType != CharacterAfflictions.STATUSTYPE.Injury || modifier.additionalMods == null)
        {
            return null;
        }
        foreach (CollisionMod mod in modifier.additionalMods)
        {
            if (mod != null && mod.statusType == CharacterAfflictions.STATUSTYPE.Hot)
            {
                return mod;
            }
        }
        return null;
    }

    /// <summary>
    /// Touch hazards: sea urchins land 40 poison and thorny vines 60, both pushing 1.5 times as hard;
    /// the Gloom's spiked fences 15 injury; lava streams 50 injury and 100 heat; petrifying stones 4
    /// petrification (only while you are not climbing them, see <see cref="HazardousRocks"/>). The Kiln's
    /// hot rock gives its heat by the second instead (<see cref="A17_HotRock"/>). Everything else that
    /// hurts on touch does twice as much (cold at least 2). The Roots'
    /// bouncy mushrooms give back 5 stamina per bounce, the purple (spore) ones 2.5.
    /// </summary>
    [HarmonyPatch(typeof(CollisionModifier), nameof(CollisionModifier.Collide))]
    private static class TouchHazards
    {
        // First: True Final Ascent takes the poison out for its small scouts, for the touch only.
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(CollisionModifier __instance, Character character)
        {
            if (!On || __instance.name == "HangBridge")
            {
                return true;
            }
            float original = Overrides.Original(__instance, "damage", __instance.damage);
            if (Compat.Tfa.TurnedCold(__instance))
            {
                AsInTheGame(__instance, original);
                return true;
            }
            if (__instance.useBounceCoroutine && __instance.name.StartsWith("Flat Top Mush", StringComparison.Ordinal))
            {
                bool purple = __instance.statusType == CharacterAfflictions.STATUSTYPE.Spores && original > 0f;
                Overrides.Set(__instance, nameof(CollisionModifier.staminaBackOnBounce), purple ? PurpleBounceStamina : RedBounceStamina);
            }
            if (__instance.applyPetrify)
            {
                if (character != null && character.IsLocal && character.data.isClimbing && character.data.climbMod != null && character.data.climbMod.applyPetrify)
                {
                    // Climbing a stone petrifies through its climbing effect instead.
                    return false;
                }
                Overrides.Set(__instance, nameof(CollisionModifier.damage), original * 2f);
                return true;
            }
            if (A17_HotRock.Touches(__instance, character))
            {
                return false;
            }
            if (original <= 0f)
            {
                return true;
            }
            Kind kind = KindOf(__instance);
            switch (__instance.statusType)
            {
                case CharacterAfflictions.STATUSTYPE.Poison:
                    Overrides.Set(__instance, nameof(CollisionModifier.damage), A15_StrongerAilments.Raw(Poison, kind.urchin ? UrchinPoison : VinePoison));
                    Overrides.Set(__instance, nameof(CollisionModifier.knockback), Overrides.Original(__instance, "knockback", __instance.knockback) * SpikyKnockback);
                    Overrides.Set(__instance, nameof(CollisionModifier.ragdolledKnockback), Overrides.Original(__instance, "ragdolled", __instance.ragdolledKnockback) * SpikyKnockback);
                    break;
                case CharacterAfflictions.STATUSTYPE.Cold:
                    Overrides.Set(__instance, nameof(CollisionModifier.damage), Mathf.Max(original * 2f, 0.02f));
                    break;
                case CharacterAfflictions.STATUSTYPE.Injury when kind.fence:
                    Overrides.Set(__instance, nameof(CollisionModifier.damage), FenceInjury);
                    break;
                case CharacterAfflictions.STATUSTYPE.Injury when StreamHeatMod(__instance) is CollisionMod heat:
                    Overrides.Original(heat, "amount", heat.amount);
                    Overrides.Set(__instance, nameof(CollisionModifier.damage), StreamInjury);
                    Overrides.Set(heat, nameof(CollisionMod.amount), A15_StrongerAilments.Raw(CharacterAfflictions.STATUSTYPE.Hot, StreamHeat));
                    break;
                default:
                    Overrides.Set(__instance, nameof(CollisionModifier.damage), original * 2f);
                    break;
            }
            return true;
        }
    }

    /// <summary>Hot rock or a lava stream that True Final Ascent's Flash Freeze has turned cold: the game's own amounts again, which are TFA's to change.</summary>
    private static void AsInTheGame(CollisionModifier modifier, float damage)
    {
        Overrides.Set(modifier, nameof(CollisionModifier.damage), damage);
        if (modifier.additionalMods == null)
        {
            return;
        }
        foreach (CollisionMod mod in modifier.additionalMods)
        {
            if (mod != null)
            {
                Overrides.Set(mod, nameof(CollisionMod.amount), Overrides.Original(mod, "amount", mod.amount));
            }
        }
    }

    /// <summary>Poison clouds and other status triggers hit harder and poison for much longer.</summary>
    [HarmonyPatch(typeof(StatusTrigger), nameof(StatusTrigger.OnTriggerEnter))]
    private static class StatusTriggers
    {
        private static void Prefix(StatusTrigger __instance)
        {
            if (!On)
            {
                return;
            }
            Overrides.Set(__instance, nameof(StatusTrigger.poisonOverTimeDuration), 999f);
            Overrides.Set(__instance, nameof(StatusTrigger.statusAmount), Mathf.Max(Overrides.Original(__instance, "statusAmount", __instance.statusAmount), 0.15f));
            Overrides.Set(__instance, nameof(StatusTrigger.poisonOverTimeAmountPerSecond), Mathf.Max(Overrides.Original(__instance, "pot", __instance.poisonOverTimeAmountPerSecond), 0.1f));
        }
    }

    /// <summary>Calm bees sting for 8 poison a second, angry ones for 12 (the game: 3 and 6).</summary>
    internal const float CalmBeePoison = 0.08f;
    internal const float AngryBeePoison = 0.12f;

    /// <summary>Bees sting within 2 m (the game: 1.3 m).</summary>
    private const float StingRadius = 2f;

    /// <summary>Angry bees stay angry for 50 s (the game: 8 s after the hive is grabbed, 12 s after it is destroyed).</summary>
    internal const float BeeAngerSeconds = 50f;

    /// <summary>A swarm chases up to 120 m from its hive, or from its place on the peak's hill (the game: 20 m; ambush swarms: <see cref="A17_BeeAmbush.ChaseDistance"/>).</summary>
    internal const float BeeChaseDistance = 120f;

    private sealed class SwarmOf
    {
        internal BeeSwarm swarm;
    }

    /// <summary>The swarms' sting fields.</summary>
    private static readonly ConditionalWeakTable<global::Peak.StatusFieldBase, SwarmOf> stingers = new ConditionalWeakTable<global::Peak.StatusFieldBase, SwarmOf>();

    [HarmonyPatch(typeof(BeeSwarm), nameof(BeeSwarm.Awake))]
    private static class KnowStingers
    {
        private static void Postfix(BeeSwarm __instance)
        {
            if (__instance.stingerField != null)
            {
                stingers.GetValue(__instance.stingerField, _ => new SwarmOf()).swarm = __instance;
            }
        }
    }

    /// <summary>Bees: a wider sting, a gentle sting on entering, 50 s of anger and a chase up to 120 m from the hive.</summary>
    [HarmonyPatch(typeof(BeeSwarm), nameof(BeeSwarm.Update))]
    private static class Bees
    {
        private static void Postfix(BeeSwarm __instance)
        {
            if (__instance.stingerField == null || !OnFor(__instance))
            {
                return;
            }
            Overrides.Set(__instance, nameof(BeeSwarm.beesAngerTimeHiveStolen), BeeAngerSeconds);
            Overrides.Set(__instance, nameof(BeeSwarm.beesAngerTimeHiveDestroyed), BeeAngerSeconds);
            Overrides.Set(__instance, nameof(BeeSwarm.maxHiveDistance), BeeChaseDistance);
            // Entering a swarm stings for the game's 5 poison, which ascent 14 already makes 7.5.
            Overrides.Set(__instance.stingerField, nameof(StatusField.radius), StingRadius);
        }
    }

    /// <summary>A swarm's stings land exactly 8 (calm) or 12 (angry) poison a second.</summary>
    [HarmonyPatch(typeof(StatusField), nameof(StatusField.TickStatus))]
    private static class Stings
    {
        private static bool Prefix(StatusField __instance)
        {
            if (!On || Character.localCharacter == null || !stingers.TryGetValue(__instance, out SwarmOf owner) || owner.swarm == null || !OnFor(owner.swarm))
            {
                return true;
            }
            float perSecond = owner.swarm.beesAngry ? AngryBeePoison : CalmBeePoison;
            ExactStatus.Add(Character.localCharacter.refs.afflictions, Poison, perSecond * Time.deltaTime, "bees");
            return false;
        }
    }

    /// <summary>A frog's tongue pull poisons the pulled scout for 10 (the game: nothing).</summary>
    private const float FrogPoison = 0.1f;

    [HarmonyPatch(typeof(FrogTongue), nameof(FrogTongue.LetGo))]
    private static class PoisonousFrogs
    {
        private static void Prefix(FrogTongue __instance)
        {
            Character target = __instance._targetCharacter;
            if (OnFor(__instance) && target != null && target.IsLocal)
            {
                target.refs.afflictions.AddStatus(Poison, A15_StrongerAilments.Raw(Poison, FrogPoison));
            }
        }
    }

    /// <summary>Beetles hit 10x harder, from 2 m further, deal 10 injury and knock you down for 10 seconds.</summary>
    [HarmonyPatch(typeof(Beetle), nameof(Beetle.InflictAttack))]
    private static class Beetles
    {
        internal struct Stats
        {
            internal bool changed;
            internal float force;
            internal float range;
            internal float ragdoll;
        }

        private static void Prefix(Beetle __instance, out Stats __state)
        {
            __state = default;
            if (!OnFor(__instance))
            {
                return;
            }
            __state = new Stats { changed = true, force = __instance.bonkForce, range = __instance.bonkRange, ragdoll = __instance.ragdollTime };
            __instance.bonkForce *= 10f;
            __instance.bonkRange += 2f;
            __instance.ragdollTime = 10f;
        }

        private static void Postfix(Beetle __instance, Character character, bool __runOriginal)
        {
            if (__runOriginal && OnFor(__instance) && character != null && character.IsLocal)
            {
                character.refs.afflictions.AddStatus(CharacterAfflictions.STATUSTYPE.Injury, A15_StrongerAilments.Raw(CharacterAfflictions.STATUSTYPE.Injury, BeetleInjury));
            }
        }

        private static Exception Finalizer(Beetle __instance, Stats __state, Exception __exception)
        {
            if (__state.changed)
            {
                __instance.bonkForce = __state.force;
                __instance.bonkRange = __state.range;
                __instance.ragdollTime = __state.ragdoll;
            }
            return __exception;
        }
    }

    /// <summary>Cacti stick to every body part (head and torso too) and leave two thorns.</summary>
    [HarmonyPatch(typeof(StickyCactus), nameof(StickyCactus.OnCollide))]
    private static class Cacti
    {
        private static bool Prefix(StickyCactus __instance, Character character, Collision collision, Bodypart bodypart)
        {
            if (!OnFor(__instance))
            {
                return true;
            }
            if (character.IsLocal && RunSettings.GetValue(RunSettings.SETTINGTYPE.Hazard_Thorns) != 0 && !character.warping && !character.data.isInvincible && !character.data.isSkeleton &&
                character.TryStickBodypart(bodypart, collision.contacts[0].point, CharacterAfflictions.STATUSTYPE.Thorns, 0f) && __instance.applyThorn)
            {
                character.refs.afflictions.AddThorn(collision.contacts[0].point, 0);
                character.refs.afflictions.AddThorn(collision.contacts[0].point, 0);
            }
            return false;
        }
    }

    /// <summary>Dynamite lights when you come within 6 m (the game: 5 m).</summary>
    private const float DynamiteLightRadius = 6f;

    /// <summary>Its fuse burns for 3 s (the game: 5 s).</summary>
    private const float DynamiteFuseSeconds = 3f;

    /// <summary>Exploding in your hand it deals 100 injury (the game: 25), on top of the blast.</summary>
    private const float DynamiteInHandInjury = 1f;

    /// <summary>The game's own injury for dynamite exploding in your hand.</summary>
    private const float GameInHandInjury = 0.25f;

    private static void DynamiteSettings(Dynamite dynamite)
    {
        // The game squares the light radius when the stick wakes up.
        Overrides.Set(dynamite, nameof(Dynamite.lightFuseRadius), DynamiteLightRadius * DynamiteLightRadius);
        Overrides.Set(dynamite, nameof(Dynamite.startingFuseTime), DynamiteFuseSeconds);
    }

    private static bool HasDynamiteSettings(Dynamite dynamite) =>
        dynamite.lightFuseRadius == DynamiteLightRadius * DynamiteLightRadius && dynamite.startingFuseTime == DynamiteFuseSeconds;

    /// <summary>Dynamite: a shorter fuse, lit from further away, and 100 injury if it blows up in your hand.</summary>
    [HarmonyPatch(typeof(Dynamite), nameof(Dynamite.Update))]
    private static class Dynamites
    {
        private static void Prefix(Dynamite __instance)
        {
            if (!On)
            {
                return;
            }
            // The Mesa has hundreds of sticks (True Final Ascent's giant one over a thousand): one that has our
            // numbers and is in nobody's hand is done with.
            Character local = Character.localCharacter;
            bool held = local != null && local.data.currentItem == __instance.item;
            if (!held && HasDynamiteSettings(__instance) || !OnFor(__instance))
            {
                return;
            }
            DynamiteSettings(__instance);
            if (!held || !__instance.photonView.IsMine || !__instance.GetData<BoolItemData>(DataEntryKey.FlareActive).Value)
            {
                return;
            }
            float fuse = __instance.GetData(DataEntryKey.Fuel, __instance.SetupDefaultFuel).Value;
            if (fuse - Time.deltaTime <= 0f)
            {
                local.refs.afflictions.AddStatus(CharacterAfflictions.STATUSTYPE.Injury, DynamiteInHandInjury - GameInHandInjury);
            }
        }
    }

    /// <summary>The fuse a fresh stick starts with.</summary>
    [HarmonyPatch(typeof(Dynamite), nameof(Dynamite.SetupDefaultFuel))]
    private static class DynamiteFuse
    {
        private static void Prefix(Dynamite __instance)
        {
            if (OnFor(__instance))
            {
                DynamiteSettings(__instance);
            }
        }
    }

    /// <summary>Spiders (Roots): 12 poison per bite (the game: 5), a web of 40 (the game: 25) and a 50% longer knock-down.</summary>
    private const float SpiderPoison = 0.12f;
    private const float SpiderWeb = 0.4f;

    [HarmonyPatch(typeof(Spider), nameof(Spider.FixedUpdate))]
    private static class Spiders
    {
        private static void Prefix(Spider __instance)
        {
            if (!On)
            {
                return;
            }
            Overrides.Set(__instance, nameof(Spider.webDamage), SpiderWeb);
            Overrides.Set(__instance, nameof(Spider.fallTime), Overrides.Original(__instance, "fall", __instance.fallTime) * 1.5f);
        }
    }

    /// <summary>
    /// A spider bite: 12 poison is not a whole number of the bar's 2.5-point steps, so the bites land
    /// 10, 12.5, 12.5, 12.5, 12.5... (12 on average) instead of the game dropping the rest every time.
    /// </summary>
    [HarmonyPatch(typeof(Spider), nameof(Spider.UpdateAttack))]
    private static class SpiderBites
    {
        private static void Prefix(Spider __instance, out float? __state)
        {
            __state = null;
            if (On)
            {
                __state = __instance.poisonDamage;
                __instance.poisonDamage = 0f;
            }
        }

        private static void Postfix(Spider __instance, bool isLocal, float? __state)
        {
            // The bite resets the poison timer.
            if (__state.HasValue && isLocal && __instance.sincePoison == 0f && __instance.targetPlayer != null)
            {
                ExactStatus.Add(__instance.targetPlayer.refs.afflictions, Poison, SpiderPoison, "spider");
            }
        }

        private static Exception Finalizer(Spider __instance, float? __state, Exception __exception)
        {
            if (__state.HasValue)
            {
                __instance.poisonDamage = __state.Value;
            }
            return __exception;
        }
    }

    /// <summary>A rescue grapple that catches a webbed scout pulls them out of the web (on every ascent).</summary>
    [HarmonyPatch(typeof(RescueHook), nameof(RescueHook.RPCA_RescueCharacter))]
    private static class GrappleOutOfWeb
    {
        private static void Postfix(RescueHook __instance, bool __runOriginal)
        {
            Character target = __instance.targetPlayer;
            if (__runOriginal && Plugin.Ready && Rules.InRun && target != null && target.IsLocal && target.refs.afflictions.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Web) > 0f)
            {
                target.refs.afflictions.SubtractStatus(CharacterAfflictions.STATUSTYPE.Web, 1f);
            }
        }
    }

    /// <summary>Venus fly traps (the Gloom's poisonous plants): 10 poison a second while held (the game: 5), a 50% stronger bite and knock-down.</summary>
    private const float FlyTrapPoison = 0.1f;

    [HarmonyPatch(typeof(VenusFlyTrap), nameof(VenusFlyTrap.FixedUpdate))]
    private static class FlyTraps
    {
        private static void Prefix(VenusFlyTrap __instance)
        {
            if (!OnFor(__instance))
            {
                return;
            }
            Overrides.Set(__instance, nameof(VenusFlyTrap.poisonDamage), A15_StrongerAilments.Raw(Poison, FlyTrapPoison * __instance.poisonFrequency));
            Overrides.Set(__instance, nameof(VenusFlyTrap.damage), Overrides.Original(__instance, "bite", __instance.damage) * 1.5f);
            Overrides.Set(__instance, nameof(VenusFlyTrap.fallTime), Overrides.Original(__instance, "fall", __instance.fallTime) * 1.5f);
        }
    }

    /// <summary>Fly traps can catch you by any body part, head and torso included.</summary>
    [HarmonyPatch(typeof(VenusFlyTrap), nameof(VenusFlyTrap.OnCollide))]
    private static class FlyTrapsBiteAnywhere
    {
        private static bool Prefix(VenusFlyTrap __instance, Character character)
        {
            if (!OnFor(__instance))
            {
                return true;
            }
            if (character.IsLocal && !character.warping && character.refs.afflictions.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.FlyTrap) <= 0.001f)
            {
                __instance.view.RPC("RPC_BitePlayer", RpcTarget.All, character.photonView);
            }
            return false;
        }
    }

    /// <summary>Scorpions sting within 1.7 m (the game: 1.5 m)...</summary>
    private const float ScorpionReach = 1.7f;

    /// <summary>...once a second: the 1 s wind-up with no rest after it (the game rests 2 s).</summary>
    private const float ScorpionRest = 0f;

    /// <summary>They crawl as fast as a scout walks, looking around and after a scout...</summary>
    internal const float ScorpionSpeed = 2.5f;

    /// <summary>(...the game's do 0.8 m/s: their walk, and when they fall off an edge, are made for that.)</summary>
    private const float GamesScorpionSpeed = 0.8f;

    /// <summary>...go for a scout they see this near (the game: 7 m)...</summary>
    internal const float ScorpionNotice = 10f;

    /// <summary>...and after them, seen or not, until they are this far away (the game: 7 m, or out of sight)...</summary>
    internal const float ScorpionGiveUp = 15f;

    /// <summary>...but for so many seconds at least, however far they get (the game: 5 s).</summary>
    internal const float ScorpionMinChase = 10f;

    [HarmonyPatch(typeof(Mob), nameof(Mob.Attacking))]
    private static class ScorpionPace
    {
        private static void Prefix(Mob __instance)
        {
            if (!(__instance is Scorpion) || !OnFor(__instance))
            {
                return;
            }
            Overrides.Set(__instance, nameof(Mob.attackDistance), ScorpionReach);
            Overrides.Set(__instance, nameof(Mob.attackStartDistance), Mathf.Max(Overrides.Original(__instance, "start", __instance.attackStartDistance), ScorpionReach + 0.4f));
            Overrides.Set(__instance, nameof(Mob.attackCooldown), ScorpionRest);
            Overrides.Set(__instance, nameof(Mob.movementSpeed), ScorpionSpeed);
            Overrides.Set(__instance, nameof(Mob.aggroDistance), ScorpionNotice);
        }
    }

    /// <summary>
    /// A scorpion stays after its scout (on the game that runs it). The game looks for the nearest scout in sight every 2 s
    /// and forgets the one it was after if it finds none; now it forgets them only once they have got away (and then at once,
    /// not at its next look), or for what else the game's lets go of them: they are out cold, or a sting's poison is at work in
    /// them already. A nearer scout in sight still draws it away, as in the game.
    /// </summary>
    [HarmonyPatch(typeof(Mob), nameof(Mob.Targeting))]
    private static class ScorpionPursuit
    {
        private static void Prefix(Mob __instance)
        {
            if (__instance is Scorpion && !__instance.attacking && __instance.targetChar != null && OnFor(__instance) && GotAway(__instance))
            {
                __instance.targetChar = null;
            }
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo choose = AccessTools.PropertySetter(typeof(Mob), nameof(Mob.targetChar));
            List<CodeInstruction> code = new List<CodeInstruction>(instructions);
            int at = code.FindIndex(instruction => instruction.Calls(choose));
            if (at < 0 || code.FindIndex(at + 1, instruction => instruction.Calls(choose)) >= 0)
            {
                throw new InvalidOperationException("The place where a scorpion chooses its scout was not found once; it gives up on them as in the game.");
            }
            // targetChar = found  ->  targetChar = StaysAfter(found, this)
            code.InsertRange(at, new[]
            {
                new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(code[at]),
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(ScorpionPursuit), nameof(StaysAfter))),
            });
            return code;
        }

        /// <summary>The scout its look has found; if it has found none, still the one it is after.</summary>
        private static Character StaysAfter(Character found, Mob mob)
        {
            Character after = mob.targetChar;
            return found == null && mob is Scorpion && after != null && OnFor(mob) && !GotAway(mob) && CouldGoFor(mob, after) ? after : found;
        }

        /// <summary>A scout the game's look could find, near enough and in sight.</summary>
        private static bool CouldGoFor(Mob mob, Character scout) =>
            Character.AllCharacters.Contains(scout) && scout.data.fullyConscious && mob.TargetValid(scout)
            && (mob.forcedCharacterTarget == null || mob.forcedCharacterTarget == scout)
            && !scout.refs.afflictions.HasAfflictionType(Affliction.AfflictionType.PoisonOverTime, out Affliction _);

        private static bool GotAway(Mob mob) =>
            Time.time - mob._timeLastSwitchedTarget >= ScorpionMinChase && Vector3.Distance(mob.transform.position, mob.targetChar.Center) > ScorpionGiveUp;
    }

    /// <summary>
    /// As fast as they are now, they would run round and round whatever they are going to once they are there (the game's slow
    /// ones turn about on the spot): a spot they look at, or right beneath a scout who is out of reach above them. They stop
    /// there, slowing down as the game has them do before a scout within their reach. And looking around they would soon have
    /// run off every ledge they live on (the game's seldom get to its edge before they look somewhere else): they stop at an
    /// edge, or a wall too steep for them, and look somewhere else. After a scout they go over it, as in the game.
    /// </summary>
    [HarmonyPatch(typeof(Mob), nameof(Mob.CalcVars))]
    private static class ScorpionStops
    {
        private const float SlowsFrom = 0.5f, StopsAt = 0.1f;

        /// <summary>So far ahead they look where they are going, and so long at most they stand at an edge.</summary>
        private const float LooksAhead = 0.5f, StandsThere = 1f;

        private static void Postfix(Mob __instance)
        {
            if (!(__instance is Scorpion) || !OnFor(__instance))
            {
                return;
            }
            // (On a slope, level too: a scout straight out from it is not above them, and they get to them by going on.)
            Vector3 to = __instance.targetPos - __instance.transform.position;
            float left = Mathf.Max(Vector3.ProjectOnPlane(to, __instance.normal).magnitude, new Vector2(to.x, to.z).magnitude);
            __instance.closeToTargetFactor = Mathf.Min(__instance.closeToTargetFactor, Mathf.InverseLerp(StopsAt, SlowsFrom, left));
            if (__instance.targetChar == null && __instance.mobState == Mob.MobState.Walking && !__instance.forceNoMovement && __instance.closeToTargetFactor > 0f && !CanGoOn(__instance))
            {
                __instance.closeToTargetFactor = 0f;
                __instance.untilNextPatrolPos = Mathf.Min(__instance.untilNextPatrolPos, StandsThere);
            }
        }

        /// <summary>Whether there is ground to stand on ahead, by the game's own measure of that: within 1 m under it, and no steeper than 70°.</summary>
        private static bool CanGoOn(Mob mob)
        {
            Vector3 from = mob.Center(), ahead = from + mob.transform.forward * LooksAhead;
            RaycastHit ground = HelperFunctions.LineCheck(from, ahead, HelperFunctions.LayerType.TerrainMap);
            if (ground.transform == null)
            {
                ground = HelperFunctions.LineCheck(ahead, ahead + (mob.Under() - from), HelperFunctions.LayerType.TerrainMap);
            }
            return ground.transform != null && Vector3.Angle(ground.normal, Vector3.up) < mob.maxStandingAngle;
        }
    }

    /// <summary>Over an edge after a scout they fall once they are as far beyond it as the game's (0.4 m), not half a second later, more than a metre out in the air.</summary>
    [HarmonyPatch(typeof(Mob), nameof(Mob.TestFalling))]
    private static class ScorpionFalls
    {
        private static void Prefix(Mob __instance)
        {
            if (!__instance.hitGround && __instance is Scorpion && __instance.groundCheckHitWalking.transform == null && OnFor(__instance))
            {
                __instance.fallTick += Time.fixedDeltaTime * (ScorpionSpeed / GamesScorpionSpeed - 1f);
            }
        }
    }

    /// <summary>
    /// Their legs keep pace with them: the game's walk is one pace, made for its slow ones, and they would slide over the
    /// ground. On every player's game, by how fast they really go there; stinging, held and dead they move as ever. And where
    /// they stop they stand: the ground pushes them up and the game puts them back on it, fifty times a second, and takes
    /// that for walking.
    /// </summary>
    [HarmonyPatch(typeof(Mob), nameof(Mob.UpdateAnimation))]
    private static class ScorpionLegs
    {
        private static readonly int walk = Animator.StringToHash("ScorpionMovement");

        /// <summary>Slower than so much of their speed they stand: they slow down towards a goal and never quite get there.</summary>
        private const float Stands = 0.1f;

        private static void Prefix(Mob __instance)
        {
            if (__instance is Scorpion && !__instance.forceNoMovement && __instance.closeToTargetFactor < Stands && OnFor(__instance))
            {
                __instance.lastPos = __instance.transform.position;
            }
        }

        private static void Postfix(Mob __instance)
        {
            if (!(__instance is Scorpion) || !OnFor(__instance))
            {
                return;
            }
            bool walks = __instance.mobState == Mob.MobState.Walking && !__instance.attacking && (__instance._mobItem == null || __instance._mobItem.itemState == ItemState.Ground)
                && __instance.anim.GetCurrentAnimatorStateInfo(0).shortNameHash == walk;
            __instance.anim.speed = walks ? Mathf.Clamp(__instance.lerpedWalkSpeed / GamesScorpionSpeed, 1f, ScorpionSpeed / GamesScorpionSpeed) : 1f;
        }
    }

    [HarmonyPatch(typeof(Mob), nameof(Mob.HandleDeath))]
    private static class ScorpionDies
    {
        private static void Postfix(Mob __instance)
        {
            if (__instance is Scorpion && OnFor(__instance))
            {
                __instance.anim.speed = 1f;
            }
        }
    }

    /// <summary>Scorpion stings (Mesa) pump their poison in twice as fast.</summary>
    [HarmonyPatch(typeof(Scorpion), nameof(Scorpion.InflictAttack))]
    private static class Scorpions
    {
        private static void Prefix(Scorpion __instance, out float? __state)
        {
            __state = null;
            if (OnFor(__instance))
            {
                __state = __instance.totalPoisonTime;
                __instance.totalPoisonTime *= 0.5f;
            }
        }

        private static Exception Finalizer(Scorpion __instance, float? __state, Exception __exception)
        {
            if (__state.HasValue)
            {
                __instance.totalPoisonTime = __state.Value;
            }
            return __exception;
        }
    }

    /// <summary>Cactus balls (Mesa) stick twice as many thorns into you: 40 on the bar instead of 20...</summary>
    [HarmonyPatch(typeof(CactusBall), nameof(CactusBall.StickToCharacterLocal))]
    private static class CactusBalls
    {
        private static void Prefix(CactusBall __instance)
        {
            DoubleThorns(__instance);
        }
    }

    /// <summary>...and so does one held in the hand (picked up): the game counts the held one's own thorns as well, which stayed 20.</summary>
    [HarmonyPatch(typeof(CharacterAfflictions), nameof(CharacterAfflictions.UpdateWeight))]
    private static class HeldCactusBalls
    {
        private static void Prefix(CharacterAfflictions __instance)
        {
            if (__instance.character != null && __instance.character.data.currentStickyItem is CactusBall ball)
            {
                DoubleThorns(ball);
            }
        }
    }

    private static void DoubleThorns(CactusBall ball)
    {
        if (OnFor(ball))
        {
            Overrides.Set(ball, nameof(StickyItemComponent.addThornsToStuckPlayer), (int)Overrides.Original(ball, "thorns", ball.addThornsToStuckPlayer) * 2);
        }
    }

    /// <summary>Arrow traps (Citadel) never run out and fire every 0.5 s (the game: 3 arrows, 8 s apart).</summary>
    private const float ArrowReloadSeconds = 0.5f;

    /// <summary>An arrow: 15 on the bar (the game: 7.5), in steps of 2.5.</summary>
    private const int ArrowSteps = 6;

    /// <summary>Pulling an arrow out: 25 injury (the game: 12.5).</summary>
    private const float ArrowPullInjury = 0.25f;

    /// <summary>Arrow traps (Citadel): endless arrows, fired every 0.5 s, knocking you back twice as hard.</summary>
    [HarmonyPatch(typeof(ArrowShooter), nameof(ArrowShooter.FixedUpdate))]
    private static class ArrowTraps
    {
        private static void Prefix(ArrowShooter __instance, out float? __state)
        {
            __state = null;
            if (!On)
            {
                return;
            }
            Overrides.Set(__instance, nameof(ArrowShooter.reloadTime), ArrowReloadSeconds);
            if (__instance.ammo <= 0)
            {
                __instance.ammo = 3;
            }
            __state = __instance.knockback;
            __instance.knockback *= 2f;
        }

        private static Exception Finalizer(ArrowShooter __instance, float? __state, Exception __exception)
        {
            if (__state.HasValue)
            {
                __instance.knockback = __state.Value;
            }
            return __exception;
        }
    }

    /// <summary>A trap never empties: every client refills it after each shot.</summary>
    [HarmonyPatch(typeof(ArrowShooter), nameof(ArrowShooter.FireArrowVisuals_RPC))]
    private static class EndlessArrows
    {
        private static void Postfix(ArrowShooter __instance)
        {
            if (On && __instance.ammo <= 0)
            {
                __instance.ammo = 3;
            }
        }
    }

    /// <summary>An arrow stuck in you counts 15 and costs 25 injury to pull out.</summary>
    [HarmonyPatch(typeof(ThornOnMe), nameof(ThornOnMe.GetThornDamage))]
    private static class ArrowDamage
    {
        private static bool Prefix(ThornOnMe __instance, ref int __result)
        {
            if (!On || !__instance.isArrow)
            {
                return true;
            }
            Overrides.Set(__instance, nameof(ThornOnMe.statusToAddOnRemoveAmt), ArrowPullInjury);
            __result = ArrowSteps;
            return false;
        }
    }

    /// <summary>Pulling an arrow out costs 25 injury even if it never counted towards the bar yet.</summary>
    [HarmonyPatch(typeof(ThornOnMe), nameof(ThornOnMe.OnPulledOut))]
    private static class ArrowPull
    {
        private static void Prefix(ThornOnMe __instance)
        {
            if (On && __instance.isArrow)
            {
                Overrides.Set(__instance, nameof(ThornOnMe.statusToAddOnRemoveAmt), ArrowPullInjury);
            }
        }
    }

    /// <summary>
    /// Thorns on the body stay until pulled out, alone or with others (the game: they pop out after 30 s alone, 120 s
    /// with others). Thorns in the face, which a scout cannot see to pull out, still pop out at the game's times.
    /// </summary>
    [HarmonyPatch(typeof(ThornOnMe), nameof(ThornOnMe.GetPopOutTime))]
    private static class StubbornThorns
    {
        private static bool Prefix(ThornOnMe __instance, ref float __result)
        {
            if (!On || !__instance.isThorn || InTheFace(__instance))
            {
                return true;
            }
            __result = float.PositiveInfinity;
            return false;
        }
    }

    /// <summary>The thorn sits in the face: it hangs on the head, or the head is the body part nearest to it.</summary>
    internal static bool InTheFace(ThornOnMe thorn)
    {
        for (Transform up = thorn.transform.parent; up != null; up = up.parent)
        {
            if (up.name.IndexOf("Head", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }
            if (up.GetComponent<Character>() != null)
            {
                break;
            }
        }
        Character character = thorn.character != null ? thorn.character : thorn.GetComponentInParent<Character>();
        if (character == null || character.refs.ragdoll == null)
        {
            return false;
        }
        Vector3 at = thorn.transform.position;
        Bodypart nearest = null;
        float best = float.MaxValue;
        foreach (Bodypart part in character.refs.ragdoll.partList)
        {
            float distance = part != null ? (part.transform.position - at).sqrMagnitude : float.MaxValue;
            if (distance < best)
            {
                best = distance;
                nearest = part;
            }
        }
        return nearest != null && nearest.partType == BodypartType.Head;
    }

    /// <summary>Share of the tick spots that hold a tick (the game: 1%).</summary>
    private const float TickChance = 0.35f;
    private const int MaxTicksPerScout = 5;

    /// <summary>Tick spots removed outside the Tropics in this climb.</summary>
    internal static int TickSpotsRemoved { get; private set; }

    private static readonly HashSet<Biome.BiomeType> tickBiomesLogged = new HashSet<Biome.BiomeType>();

    internal static void Reset()
    {
        TickSpotsRemoved = 0;
        tickBiomesLogged.Clear();
        latchingTicks.Clear();
        LastTickBite = -1000f;
        kilnEruptionAt = -1f;
        kilnEruptionMinute = -1;
        kilnEruptedMinute = -1;
        rivers.Clear();
        Emitters.Forget();
    }

    /// <summary>
    /// Ticks only live in the Tropics: tick spots in any other biome are removed. In the Tropics,
    /// 35% of the tick spots hold a tick when the area loads (the game: 1%).
    /// </summary>
    [HarmonyPatch(typeof(TickTrigger), nameof(TickTrigger.Start))]
    private static class MoreTicks
    {
        private static bool Prefix(TickTrigger __instance, out float? __state)
        {
            __state = null;
            if (!On)
            {
                return true;
            }
            if (Map.TryGetBiome(__instance, out Biome.BiomeType biome) && biome != Biome.BiomeType.Tropics)
            {
                TickSpotsRemoved++;
                if (tickBiomesLogged.Add(biome))
                {
                    Plugin.Log.LogInfo($"Ascent 17: ticks only live in the Tropics; tick spots in the {biome} are removed.");
                }
                UnityEngine.Object.Destroy(__instance.gameObject);
                return false;
            }
            __state = __instance.tickChance;
            __instance.tickChance = Mathf.Max(__instance.tickChance, TickChance);
            return true;
        }

        private static Exception Finalizer(TickTrigger __instance, float? __state, Exception __exception)
        {
            if (__state.HasValue && __instance != null)
            {
                __instance.tickChance = __state.Value;
            }
            return __exception;
        }
    }

    /// <summary>Ticks spawned by this client that have not latched on yet (they attach one frame later).</summary>
    private static readonly List<Bugfix> latchingTicks = new List<Bugfix>();

    internal const string TickMarker = "UltimateAscent.tick";

    /// <summary>A freshly latched tick starts at this size (the game grows it from nothing over five minutes).</summary>
    private const float FreshTickSize = 0.6f;

    /// <summary>...and swells to this size (three times the game's full-grown tick) within a minute.</summary>
    private const float GrownTickSize = 3f;
    private const float TickGrowSeconds = 60f;

    /// <summary>Ticks on one scout keep at least this far apart.</summary>
    private const float TickSpacing = 0.15f;

    /// <summary>
    /// Where a tick latches on: like a cactus, on the body part that brushed the tick spot, at its
    /// surface facing the spot. A tick never sits on top of another one: if that place is taken it
    /// goes round the same body part, then to the nearest other body parts. Sent along with the tick,
    /// so every player sees it in the same place.
    /// </summary>
    private static object[] TickAnchor(TickTrigger spot, Collider touched, Character character)
    {
        if (touched == null)
        {
            return null;
        }
        List<Vector3> taken = TickPositions(character);
        List<Collider> parts = new List<Collider> { touched };
        Vector3 touchedCenter = touched.bounds.center;
        foreach (KeyValuePair<Collider, Character> pair in CharacterRagdoll.COLLIDERS_TO_CHARACTERS)
        {
            if (pair.Value == character && pair.Key != null && pair.Key != touched)
            {
                parts.Add(pair.Key);
            }
        }
        parts.Sort(1, parts.Count - 1, Comparer<Collider>.Create((a, b) =>
            Vector3.Distance(a.bounds.center, touchedCenter).CompareTo(Vector3.Distance(b.bounds.center, touchedCenter))));
        foreach (Collider part in parts)
        {
            Bodypart bodypart = part.GetComponentInParent<Bodypart>();
            if (bodypart == null || bodypart.Rig == null)
            {
                continue;
            }
            Transform bone = bodypart.Rig.transform;
            Vector3 center = part.bounds.center;
            Vector3 toward = spot.transform.position - center;
            if (toward.sqrMagnitude < 0.0001f)
            {
                toward = UnityEngine.Random.onUnitSphere;
            }
            // Facing the spot first, then round the body part.
            for (int turn = 0; turn < 12; turn++)
            {
                Quaternion around = Quaternion.AngleAxis(turn % 6 * 60f, bone.up) * Quaternion.AngleAxis(turn < 6 ? 0f : 35f, bone.right);
                Vector3 surface = part.ClosestPoint(center + around * toward.normalized * 2f);
                if (taken.TrueForAll(other => Vector3.Distance(other, surface) >= TickSpacing))
                {
                    Vector3 local = bone.InverseTransformPoint(surface);
                    return new object[] { TickMarker, (int)bodypart.partType, local.x, local.y, local.z };
                }
            }
        }
        return null;
    }

    /// <summary>Where the ticks on a scout sit, the ones still latching on included.</summary>
    private static List<Vector3> TickPositions(Character character)
    {
        List<Vector3> positions = new List<Vector3>();
        foreach (KeyValuePair<Bugfix, Character> bug in Bugfix.AllAttachedBugs)
        {
            if (bug.Value == character && bug.Key != null)
            {
                positions.Add(bug.Key.transform.position);
            }
        }
        foreach (Bugfix bug in latchingTicks)
        {
            if (bug != null && bug.targetCharacterID == character.photonView.ViewID && TryGetAnchor(bug, character, out Rigidbody rig, out Vector3 local))
            {
                positions.Add(rig.transform.TransformPoint(local));
            }
        }
        return positions;
    }

    private static bool TryGetAnchor(Bugfix bug, Character character, out Rigidbody rig, out Vector3 local)
    {
        rig = null;
        local = Vector3.zero;
        PhotonView view = bug.GetComponent<PhotonView>();
        object[] data = view != null ? view.InstantiationData : null;
        if (data == null || data.Length < 5 || data[0] as string != TickMarker || !(data[1] is int part) || !(data[2] is float x) || !(data[3] is float y) || !(data[4] is float z))
        {
            return false;
        }
        rig = character.GetBodypartRig((BodypartType)part);
        local = new Vector3(x, y, z);
        return rig != null;
    }

    /// <summary>A scout can carry up to five ticks at once (the game allows one).</summary>
    [HarmonyPatch(typeof(TickTrigger), nameof(TickTrigger.OnTriggerEnter))]
    private static class SeveralTicks
    {
        [HarmonyPriority(Priority.Last)]
        private static bool Prefix(TickTrigger __instance, Collider other, bool __runOriginal)
        {
            if (!On || !__runOriginal)
            {
                return __runOriginal;
            }
            if (__instance.attachedBug || !CharacterRagdoll.TryGetCharacterFromCollider(other, out Character character) || !character.IsLocal)
            {
                return false;
            }
            int attached = 0;
            foreach (KeyValuePair<Bugfix, Character> bug in Bugfix.AllAttachedBugs)
            {
                if (bug.Value == character)
                {
                    attached++;
                }
            }
            // Two tick spots touched in the same frame must not slip past the limit.
            latchingTicks.RemoveAll(bug => bug == null || Bugfix.AllAttachedBugs.ContainsKey(bug));
            int viewId = character.photonView.ViewID;
            foreach (Bugfix bug in latchingTicks)
            {
                if (bug.targetCharacterID == viewId)
                {
                    attached++;
                }
            }
            if (attached >= MaxTicksPerScout)
            {
                return false;
            }
            Bugfix tick = PhotonNetwork.Instantiate("BugfixOnYou", Vector3.zero, Quaternion.identity, 0, TickAnchor(__instance, other, character)).GetComponent<Bugfix>();
            tick.AttachBug(viewId);
            latchingTicks.Add(tick);
            __instance.attachedBug = true;
            UnityEngine.Object.Destroy(__instance.gameObject);
            return false;
        }
    }

    /// <summary>The game always puts a tick on the right knee; ours sits where it touched (see <see cref="TickAnchor"/>).</summary>
    [HarmonyPatch(typeof(Bugfix), nameof(Bugfix.TryFindCharacterAndAttachBug))]
    private static class TickWhereItTouched
    {
        private static void Postfix(Bugfix __instance)
        {
            if (__instance.targetCharacter == null || !TryGetAnchor(__instance, __instance.targetCharacter, out Rigidbody rig, out Vector3 local))
            {
                return;
            }
            // Same pose relative to the body part as the game's knee tick.
            Transform bone = rig.transform;
            __instance.leg = bone;
            __instance.localPos = local;
            __instance.transform.SetPositionAndRotation(bone.TransformPoint(__instance.localPos), bone.rotation * Quaternion.Euler(0f, 55f, 0f));
            __instance.forward = bone.InverseTransformDirection(__instance.transform.forward);
            __instance.up = bone.InverseTransformDirection(__instance.transform.up);
        }
    }

    /// <summary>A tick bites every half second (the game: every 29 s)...</summary>
    private const float TickBiteSeconds = 0.5f;

    /// <summary>...for 2.5 poison (the game: 5), and keeps biting until it is pulled off (the game stops after 10 bites once your poison is 50).</summary>
    private const float TickBitePoison = 0.025f;

    /// <summary>After each bite your poison does not heal for 10 s (the game's own "no healing" effect never did anything).</summary>
    internal const float TickNoHealingSeconds = 10f;

    /// <summary>When a tick last bit the local scout.</summary>
    internal static float LastTickBite { get; private set; } = -1000f;

    internal static bool PoisonHealingBlocked => On && Time.time - LastTickBite < TickNoHealingSeconds;

    /// <summary>
    /// Ticks bite every half second for 2.5 poison until they are pulled off, and block poison
    /// recovery for 10 s after each bite. A tick that latched on is visible at once and swells to
    /// three times the game's full-grown size within a minute (the game grows it from nothing over
    /// five minutes).
    /// </summary>
    [HarmonyPatch(typeof(Bugfix), nameof(Bugfix.LateUpdate))]
    private static class Ticks
    {
        private static void Prefix(Bugfix __instance)
        {
            Character target = __instance.targetCharacter;
            if (!On || target == null || !target.IsLocal || target.data.dead || __instance.counter < TickBiteSeconds)
            {
                return;
            }
            // Our bite instead of the game's: its counter never gets near 29 s again.
            target.refs.afflictions.AddStatus(Poison, A15_StrongerAilments.Raw(Poison, TickBitePoison));
            LastTickBite = Time.time;
            __instance.counter = 0f;
        }

        private static void Postfix(Bugfix __instance)
        {
            if (On && __instance != null && __instance.targetCharacter != null && !__instance.targetCharacter.data.dead)
            {
                __instance.transform.localScale = Vector3.one * Mathf.Lerp(FreshTickSize, GrownTickSize, __instance.lifeTime / TickGrowSeconds);
            }
        }
    }

    /// <summary>Tumbleweeds roll 15% faster than in the game.</summary>
    private const float TumbleweedRollForce = 1.15f;

    /// <summary>A tumbleweed's hit is this much harder (the game's power per m/s times this).</summary>
    internal const float TumbleweedPower = 1.5f;

    /// <summary>
    /// The cone a tumbleweed steers for scouts in, around its fixed direction: drawn per tumbleweed between these (the
    /// game: 50-180 degrees), mostly near the narrow end as in the game; from 180 on it turns toward a scout anywhere.
    /// </summary>
    internal const float TumbleweedConeMin = 10f;
    internal const float TumbleweedConeMax = 240f;

    [HarmonyPatch(typeof(TumbleWeed), nameof(TumbleWeed.Start))]
    private static class TumbleweedSpawn
    {
        private static void Postfix(TumbleWeed __instance)
        {
            // 15% more rolling force than the game's (13DDA slowed them down by up to half instead).
            if (OnFor(__instance))
            {
                __instance.rollForce *= TumbleweedRollForce;
                __instance.powerMultiplier *= TumbleweedPower;
                __instance.maxAngle = Mathf.Lerp(TumbleweedConeMin, TumbleweedConeMax, Mathf.Pow(UnityEngine.Random.value, 5f));
            }
        }
    }

    /// <summary>Tumbleweeds hit 1.5 times as hard and always leave an extra thorn.</summary>
    [HarmonyPatch(typeof(TumbleWeed), nameof(TumbleWeed.OnCollisionEnter))]
    private static class TumbleweedHit
    {
        [HarmonyPriority(Priority.Last)]
        private static bool Prefix(TumbleWeed __instance, Collision collision, bool __runOriginal)
        {
            if (!__runOriginal || !OnFor(__instance))
            {
                return __runOriginal;
            }
            Character character = collision.gameObject.GetComponentInParent<Character>();
            if (!character || !character.IsLocal || __instance.ignored.Contains(character))
            {
                return false;
            }
            __instance.StartCoroutine(__instance.IgnoreTarget(character));
            float scale = __instance.originalScale == 0f ? 1f : Mathf.Clamp01(__instance.transform.localScale.x / __instance.originalScale);
            float power = __instance.testFullPower ? 1f : Mathf.Clamp01(__instance.rig.linearVelocity.magnitude * scale * __instance.powerMultiplier);
            if (power < 0.2f)
            {
                return false;
            }
            character.Fall(2f * power);
            character.AddForceAtPosition(__instance.rig.linearVelocity.normalized * __instance.collisionForce * power, collision.contacts[0].point, 2f);
            character.refs.afflictions.AddThorn(collision.contacts[0].point, 0);
            character.refs.afflictions.AddThorn(collision.contacts[0].point, 0);
            if (power > 0.6f)
            {
                character.refs.afflictions.AddThorn(collision.contacts[0].point, 0);
            }
            return false;
        }
    }

    /// <summary>Mushroom zombies wake from 30 m (the game: 20 m)...</summary>
    internal const float ZombieWakeDistance = 30f;

    /// <summary>...a bite knocks you down for 4 s (the game: 3 s)...</summary>
    internal const float ZombieStunSeconds = 4f;

    /// <summary>...and a zombie lasts 300 s (the game: 120 s): counted from when it was put there, and it dies as it next falls or lunges.</summary>
    internal const float ZombieLifetime = 300f;

    /// <summary>Up to 12 zombies are awake at once (the game: 1).</summary>
    private const int MaxZombies = 12;

    /// <summary>
    /// Mushroom zombies, the map's own and those on the peak (<see cref="PeakZombies"/>), wake from 30 m and
    /// last 300 s; they run (<see cref="ZombiesRun"/>), and their bite is <see cref="ZombieBite"/>.
    /// </summary>
    internal static void ZombieRules(MushroomZombie zombie)
    {
        if (!On || zombie == null)
        {
            return;
        }
        Overrides.Set(zombie, nameof(MushroomZombie.distanceBeforeWakeup), ZombieWakeDistance);
        Overrides.Set(zombie, nameof(MushroomZombie.distanceToEnable), Mathf.Max(Overrides.Original(zombie, "enable", zombie.distanceToEnable), ZombieWakeDistance));
        Overrides.Set(zombie, nameof(MushroomZombie.distanceBeforeChase), 0f);
        Overrides.Set(zombie, nameof(MushroomZombie.lifetime), ZombieLifetime);
    }

    [HarmonyPatch(typeof(MushroomZombieSpawner), nameof(MushroomZombieSpawner.Spawn))]
    private static class Zombies
    {
        private static void Postfix(MushroomZombieSpawner __instance) => ZombieRules(__instance.spawnedZombie);
    }

    /// <summary>
    /// A mushroom zombie's bite knocks you down for 4 s. The game reads the knock-down on the bitten
    /// scout's own game, from that game's copy of the zombie (the zombie is set up on the host's only),
    /// so it is set there for the bite. Zombies that rose from scouts and TFA's keep the game's 3 s.
    /// </summary>
    [HarmonyPatch(typeof(MushroomZombieBiteCollider), "OnTriggerEnter")]
    private static class ZombieBite
    {
        private static void Prefix(MushroomZombieBiteCollider __instance, out float? __state)
        {
            __state = null;
            MushroomZombie zombie = __instance.parentZombie;
            if (On && zombie != null && zombie.isNPCZombie && !Compat.Tfa.Tagged(zombie.photonView))
            {
                __state = zombie.biteStunTime;
                zombie.biteStunTime = ZombieStunSeconds;
            }
        }

        private static Exception Finalizer(MushroomZombieBiteCollider __instance, float? __state, Exception __exception)
        {
            if (__state.HasValue && __instance.parentZombie != null)
            {
                __instance.parentZombie.biteStunTime = __state.Value;
            }
            return __exception;
        }
    }

    /// <summary>
    /// A mushroom zombie runs wherever it goes, as it does when it lunges (the game: it walks until it has chased
    /// for 3 s, and runs only within 20 m of a scout it can see). Its own jump over a drop still stops the run for
    /// that jump. Zombies that rose from scouts and TFA's keep the game's pace.
    /// </summary>
    [HarmonyPatch(typeof(MushroomZombie), "WalkTowards")]
    private static class ZombiesRun
    {
        private static void Prefix(MushroomZombie __instance, ref bool forceSprint)
        {
            if (On && __instance.isNPCZombie && !Compat.Tfa.Tagged(__instance.photonView))
            {
                forceSprint = true;
            }
        }
    }

    [HarmonyPatch(typeof(ZombieManager), nameof(ZombieManager.Update))]
    private static class MoreZombies
    {
        private static void Prefix(ZombieManager __instance, bool __runOriginal)
        {
            if (__runOriginal && On)
            {
                Overrides.Set(__instance, nameof(ZombieManager.maxActiveZombies), Math.Max(MaxZombies, (int)Overrides.Original(__instance, "max", __instance.maxActiveZombies)));
            }
        }
    }

    /// <summary>A single scout is enough to break a rickety bridge.</summary>
    [HarmonyPatch(typeof(BreakableBridge), nameof(BreakableBridge.FixedUpdate))]
    private static class RicketyBridge
    {
        private static void Postfix(BreakableBridge __instance)
        {
            if (On && __instance.peopleOnBridge > 0)
            {
                __instance.peopleOnBridge *= 200;
            }
        }
    }

    /// <summary>Falling into lava (the Caldera's river, the Kiln's rising lava, lava pools): 100 injury and 200 heat.</summary>
    [HarmonyPatch(typeof(Lava), nameof(Lava.HitPlayer))]
    private static class LavaContact
    {
        private static bool Prefix(Character item)
        {
            if (!On || !Rules.Owns(item))
            {
                return true;
            }
            item.refs.afflictions.AddStatus(CharacterAfflictions.STATUSTYPE.Injury, LavaInjury);
            item.refs.afflictions.AddStatus(CharacterAfflictions.STATUSTYPE.Hot, A15_StrongerAilments.Raw(CharacterAfflictions.STATUSTYPE.Hot, LavaHeat));
            item.data.sinceGrounded = 0f;
            return false;
        }
    }

    /// <summary>
    /// The Kiln erupts too: the Caldera's eruption (a column of fire), near one of the scouts in it, once a minute, taking
    /// turns with the Kiln's ash (ascent 18) and never with it, at most 10 s apart: it breaks out 5.5-9.5 s after the ash has
    /// burned out and burns for 30 s (the Caldera's: 35 s), so it is out by 39.5 s, 5.5-9.5 s before the next ash comes at 45 s.
    /// Without ascent 18's ash, the same minutes.
    /// </summary>
    private const float KilnEruptionFrom = 5.5f;
    private const float KilnEruptionTo = 9.5f;
    internal const float KilnEruptionSeconds = 30f;

    /// <summary>A Kiln eruption is out by this far into the minute (the ash's warning starts at 45 s).</summary>
    internal const float KilnEruptionOutBy = 39.5f;

    /// <summary>How far from the scout a Kiln eruption breaks out (its heat reaches 15 m).</summary>
    private const float KilnEruptionNear = 18f;
    private const float KilnEruptionFar = 32f;

    private static float kilnEruptionAt = -1f;
    private static int kilnEruptionMinute = -1;
    private static int kilnEruptedMinute = -1;

    /// <summary>
    /// The Caldera erupts more often, on the surface where it breaks out (the game puts every eruption at the lava's
    /// lowest level, where its heat cannot reach the ground around it nor anyone at high tide), never within 20 m of the
    /// campfire that opens the Kiln or of the Caldera's statue, its last stretch is ablaze (see <see cref="CalderaPathEruptions"/>), and from the Kiln's start on the
    /// Kiln erupts as well (the host chooses where and sends the game's own eruption message, as for the Caldera's).
    /// In a custom run with the Custom Run screen's Eruptions switched off the volcano never erupts, the game's own
    /// eruptions included, on any ascent. A Caldera True Final Ascent's Builder made larger erupts as TFA has it erupt
    /// (along its whole length); its last stretch and the Kilns still erupt as above.
    /// </summary>
    [HarmonyPatch(typeof(EruptionSpawner), nameof(EruptionSpawner.Update))]
    private static class Eruptions
    {
        [HarmonyPriority(Priority.Last)]
        private static bool Prefix(EruptionSpawner __instance, bool __runOriginal)
        {
            if (!__runOriginal || !Rules.Hazard(CustomRunThreats.Eruptions))
            {
                return false;
            }
            if (!On)
            {
                return true;
            }
            if (PhotonNetwork.IsMasterClient && HelperFunctions.AnyPlayerInZRange(__instance.min.position.z, __instance.max.position.z))
            {
                __instance.counter -= Time.deltaTime;
                if (__instance.counter < 0f)
                {
                    __instance.counter = UnityEngine.Random.Range(-5f, 12f);
                    Vector3 position = __instance.transform.position;
                    position.x += UnityEngine.Random.Range(-155f, 155f);
                    position.z += UnityEngine.Random.Range(-140f, 140f);
                    position = OnTheSurface(__instance, position);
                    if (!CalderaPathEruptions.TooClose(position) && !CalderaPathEruptions.Held)
                    {
                        __instance.photonView.RPC("RPCA_SpawnEruption", RpcTarget.All, position);
                    }
                }
            }
            return false;
        }
    }

    /// <summary>
    /// The host, every frame: the Kiln's eruption of the minute, and the Caldera's last stretch ablaze. Not tied to the
    /// Caldera's eruption spawner, which True Final Ascent's Builder leaves out of a Kiln that does not follow its Caldera
    /// and runs its own way in a Caldera it made larger.
    /// </summary>
    internal static void Tick()
    {
        FreezePutsThemOut();
        // (True Final Ascent's Flash Freeze: no eruption while it holds.)
        if (!On || !Rules.Hazard(CustomRunThreats.Eruptions) || !PhotonNetwork.IsMasterClient || !Map.Ready || Compat.Tfa.FreezeHolds)
        {
            return;
        }
        int minute = KilnAsh.ClockMinute;
        if (Map.InVolcanoKiln && minute >= 0 && minute != kilnEruptedMinute)
        {
            if (minute != kilnEruptionMinute)
            {
                kilnEruptionMinute = minute;
                kilnEruptionAt = UnityEngine.Random.Range(KilnEruptionFrom, KilnEruptionTo);
            }
            float phase = KilnAsh.ClockPhase;
            if (phase >= kilnEruptionAt && phase <= KilnEruptionTo + 0.5f)
            {
                kilnEruptedMinute = minute;
                if (KilnEruptionSpot(out Vector3 spot))
                {
                    Erupt(spot);
                }
            }
        }
        CalderaPathEruptions.Tick();
    }

    /// <summary>An eruption put out burns down this long before it shrinks away.</summary>
    private const float EruptionDiesDown = 1f;

    private static int freezeLooks;
    private static float freezeLookedAt;

    /// <summary>
    /// True Final Ascent's Flash Freeze puts the map's fires out, but no eruption under way, which is no part of the map: it
    /// goes out too, on every scout's game, its heat at once. (Looked for a few times: one whose message was still on its
    /// way as the freeze took hold breaks out a moment later.)
    /// </summary>
    private static void FreezePutsThemOut()
    {
        if (!Compat.Tfa.FreezeHolds)
        {
            freezeLooks = 0;
            return;
        }
        if (!On && StrayEruptions.Burning.Count == 0 || freezeLooks > 3 || (freezeLooks > 0 && Time.time < freezeLookedAt + 1f))
        {
            return;
        }
        freezeLooks++;
        freezeLookedAt = Time.time;
        foreach (RemoveAfterSeconds eruption in UnityEngine.Object.FindObjectsByType<RemoveAfterSeconds>(FindObjectsSortMode.None))
        {
            if (!eruption.name.StartsWith("Eruption", StringComparison.Ordinal) || !Compat.Tfa.FrozenAt(eruption.transform.position))
            {
                continue;
            }
            EruptionHeat heat = HeatOf(eruption.gameObject);
            if (heat.putOut)
            {
                continue;
            }
            heat.putOut = true;
            foreach (StatusEmitter zone in heat.zones)
            {
                if (zone != null)
                {
                    // (Off altogether: TFA turns the hot ones it has seen into cold ones.)
                    zone.enabled = false;
                }
            }
            foreach (ParticleSystem flames in eruption.GetComponentsInChildren<ParticleSystem>())
            {
                flames.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            }
            foreach (AudioSource roar in eruption.GetComponentsInChildren<AudioSource>())
            {
                roar.mute = true;
            }
            foreach (Light glow in eruption.GetComponentsInChildren<Light>())
            {
                glow.enabled = false;
            }
            eruption.Config(setShrink: true, Mathf.Min(eruption.seconds, EruptionDiesDown));
        }
    }

    private const string EruptionMessage = "eruption";

    /// <summary>
    /// The host: an eruption breaks out here on every scout's game. Sent as the game's own eruption message by a running
    /// eruption spawner, or, where none runs (a Kiln of True Final Ascent's Builder that does not follow its Caldera), as
    /// this mod's message, on which each game breaks it out with a sleeping spawner's eruption.
    /// </summary>
    internal static void Erupt(Vector3 spot)
    {
        EruptionSpawner running = WholeMap.All<EruptionSpawner>().FirstOrDefault(s => s != null && s.isActiveAndEnabled && s.GetComponent<PhotonView>() != null);
        if (running != null)
        {
            running.GetComponent<PhotonView>().RPC("RPCA_SpawnEruption", RpcTarget.All, spot);
            return;
        }
        Net.SendAll(EruptionMessage, spot);
    }

    internal static void Listen()
    {
        Net.Handle(EruptionMessage, args =>
        {
            if (args.Length < 1 || !(args[0] is Vector3 spot))
            {
                return;
            }
            EruptionSpawner spawner = WholeMap.All<EruptionSpawner>().FirstOrDefault(s => s != null && s.eruption != null);
            if (spawner != null)
            {
                spawner.RPCA_SpawnEruption(spot);
            }
        });
    }

    private static readonly Dictionary<EruptionSpawner, Lava> rivers = new Dictionary<EruptionSpawner, Lava>();

    /// <summary>
    /// The ground under this spot, or the lava's surface where that is higher (the lava river as it is now: the one nearest
    /// the spawner, its own Caldera's where True Final Ascent's Builder has several).
    /// </summary>
    private static Vector3 OnTheSurface(EruptionSpawner spawner, Vector3 position)
    {
        if (!rivers.TryGetValue(spawner, out Lava river) || river == null)
        {
            // Asleep ones too: the game switches the river off when nobody is near it, and it keeps its level meanwhile.
            Vector3 at = spawner.transform.position;
            river = WholeMap.All<Lava>().Where(l => l != null && l.name == "River")
                .OrderBy(l => new Vector2(l.transform.position.x - at.x, l.transform.position.z - at.z).sqrMagnitude).FirstOrDefault();
            rivers[spawner] = river;
        }
        float lava = river != null ? river.transform.position.y : position.y;
        RaycastHit ground = HelperFunctions.LineCheck(position + Vector3.up * 150f, position + Vector3.down * 30f, HelperFunctions.LayerType.TerrainMap);
        position.y = ground.transform != null ? Mathf.Max(ground.point.y, lava) : lava;
        return position;
    }

    /// <summary>
    /// In a Caldera True Final Ascent's Builder made larger, the eruptions are its own (see <see cref="Eruptions"/>) and come
    /// at the lava's lowest level like the game's: they break out on the surface too, on every scout's game alike. The ones
    /// near the campfire and the statue stay down there, where they burn nobody.
    /// </summary>
    [HarmonyPatch(typeof(EruptionSpawner), nameof(EruptionSpawner.RPCA_SpawnEruption))]
    private static class LargerCalderasEruptions
    {
        private static void Prefix(EruptionSpawner __instance, ref Vector3 position)
        {
            if (!On || Mathf.Abs(position.y - __instance.transform.position.y) > 0.01f || KilnAsh.InKiln(position))
            {
                return;
            }
            if (Map.InVolcanoCaldera)
            {
                CalderaPathEruptions.Build();
            }
            if (!CalderaPathEruptions.TooClose(position))
            {
                position = OnTheSurface(__instance, position);
            }
        }
    }

    /// <summary>A Kiln eruption burns 30 s, out before the ash comes (on every scout's game: each makes its own copy).</summary>
    [HarmonyPatch(typeof(EruptionSpawner), nameof(EruptionSpawner.RPCA_SpawnEruption))]
    private static class ShortKilnEruptions
    {
        private static readonly List<GameObject> roots = new List<GameObject>();

        private static void Postfix(Vector3 position)
        {
            if (!On || !KilnAsh.InKiln(position))
            {
                return;
            }
            float phase = KilnAsh.ClockPhase;
            float seconds = phase >= 0f ? Mathf.Clamp(KilnEruptionOutBy - phase, 1f, KilnEruptionSeconds) : KilnEruptionSeconds;
            // (It has just been made, at the top of the scene: no need to go through all of the map for it.)
            UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects(roots);
            foreach (GameObject root in roots)
            {
                if (Vector3.Distance(root.transform.position, position) < 0.1f && root.TryGetComponent(out RemoveAfterSeconds made) && made.seconds > seconds)
                {
                    made.seconds = seconds;
                }
            }
        }
    }

    /// <summary>The Caldera's condors fly 1.35 times as fast: circling, diving at a scout, carrying them off and flying back.</summary>
    internal const float CondorSpeed = 1.35f;

    [HarmonyPatch(typeof(Condor), "FixedUpdate")]
    private static class FasterCondors
    {
        [HarmonyPriority(Priority.Last)]
        private static void Prefix(Condor __instance, Condor.CondorState ____state, ref float ____returnToLoopSpeed, bool __runOriginal)
        {
            float speed = On ? CondorSpeed : 1f;
            Overrides.Set(__instance, nameof(Condor.loopDuration), Overrides.Original(__instance, "loopDuration", __instance.loopDuration) / speed);
            Overrides.Set(__instance, nameof(Condor.swoopTime), Overrides.Original(__instance, "swoopTime", __instance.swoopTime) / speed);
            Overrides.Set(__instance, nameof(Condor.moveToNestSpeed), Overrides.Original(__instance, "moveToNestSpeed", __instance.moveToNestSpeed) * speed);
            if (__runOriginal && ____state == Condor.CondorState.ReturnToLoop)
            {
                // The game speeds the way back up by 0.25 a second; this adds the rest (not while True Final Ascent's Flash
                // Freeze holds the condor: it would shoot back to its place as it thaws).
                ____returnToLoopSpeed += Time.fixedDeltaTime * 0.25f * (speed - 1f);
            }
        }
    }

    /// <summary>A spot on the ground 18-32 m from one of the scouts in the Kiln (on its level, give or take 25 m), inside the Kiln.</summary>
    private static bool KilnEruptionSpot(out Vector3 spot)
    {
        spot = Vector3.zero;
        Character[] inKiln = Character.AllCharacters.Where(c => c != null && !c.data.dead && KilnAsh.InKiln(c.Center)).ToArray();
        if (inKiln.Length == 0)
        {
            return false;
        }
        Character scout = inKiln[UnityEngine.Random.Range(0, inKiln.Length)];
        for (int attempt = 0; attempt < 12; attempt++)
        {
            Vector3 offset = Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f) * Vector3.forward * UnityEngine.Random.Range(KilnEruptionNear, KilnEruptionFar);
            Vector3 above = scout.Center + offset + Vector3.up * 15f;
            RaycastHit ground = HelperFunctions.LineCheck(above, above + Vector3.down * 40f, HelperFunctions.LayerType.TerrainMap);
            if (ground.transform != null && ground.normal.y > 0.5f && KilnAsh.InKiln(ground.point) && Mathf.Abs(ground.point.y - scout.Center.y) < 25f)
            {
                spot = ground.point;
                return true;
            }
        }
        return false;
    }

    /// <summary>Climbing a petrifying stone: 8 petrification a second, twice its touch (the game: its climbing effect is off).</summary>
    private const float PetrifyClimbPoints = 8f;

    /// <summary>
    /// Climbable hazards apply twice as much (ice rocks: 2 cold every 0.3 s instead of 1). Climbing a
    /// petrifying stone petrifies like touching it, doubled. Hot rock has no climbing effect of its
    /// own; see <see cref="A17_HotRock"/>.
    /// </summary>
    [HarmonyPatch(typeof(ClimbModifierSurface), nameof(ClimbModifierSurface.OnClimb))]
    private static class HazardousRocks
    {
        internal struct Saved
        {
            internal bool changed;
            internal bool applyStatus;
            internal float amount;
        }

        private static void Prefix(ClimbModifierSurface __instance, out Saved __state)
        {
            __state = default;
            if (!On || Compat.Tfa.TurnedCold(__instance))
            {
                return;
            }
            if (__instance.applyPetrify)
            {
                __state = new Saved { changed = true, applyStatus = __instance.applyStatus, amount = __instance.statusAmount };
                __instance.applyStatus = true;
                __instance.statusAmount = PetrifyClimbPoints;
            }
            else if (__instance.applyStatus)
            {
                __state = new Saved { changed = true, applyStatus = true, amount = __instance.statusAmount };
                __instance.statusAmount *= 2f;
            }
        }

        private static Exception Finalizer(ClimbModifierSurface __instance, Saved __state, Exception __exception)
        {
            if (__state.changed)
            {
                __instance.applyStatus = __state.applyStatus;
                __instance.statusAmount = __state.amount;
            }
            return __exception;
        }
    }

    /// <summary>A geyser's warm spot reaches 2 m (the game: 3 m) and removes the game's 5 cold a second.</summary>
    private const float GeyserWarmRadius = 2f;

    /// <summary>A geyser erupts on 80% of the steps onto it (the game: 33%).</summary>
    private const float GeyserChance = 0.8f;

    [HarmonyPatch(typeof(TriggerEvent), nameof(TriggerEvent.TriggerEntered))]
    private static class Geysers
    {
        private static void Prefix(TriggerEvent __instance)
        {
            if (On && !__instance.onlyOnce && __instance.name.StartsWith("Geyser", StringComparison.Ordinal))
            {
                Overrides.Set(__instance, nameof(TriggerEvent.triggerChance), GeyserChance);
            }
        }
    }

    /// <summary>
    /// An eruption at its height (its strong heat zones, from about 21 s to 28 s) burns 20 heat a second on the bar,
    /// however many of them reach you; before that its mild zones burn 6 a second each (the game's, four times as
    /// strong), as they land from ascent 14 on.
    /// </summary>
    internal const float EruptionPeakHeat = 0.2f;

    /// <summary>The game's eruption zones: the strong ones burn 0.15 a second, the mild ones 0.01.</summary>
    private const float EruptionStrongZone = 0.1f;

    private sealed class EruptionHeat
    {
        internal StatusEmitter[] zones;
        internal int frame = -1;
        internal bool putOut;
    }

    private sealed class NotAnEruption
    {
    }

    private static ConditionalWeakTable<GameObject, EruptionHeat> eruptionHeat = new ConditionalWeakTable<GameObject, EruptionHeat>();
    private static ConditionalWeakTable<StatusEmitter, object> eruptionOf = new ConditionalWeakTable<StatusEmitter, object>();

    /// <summary>The eruption (the game's column of fire) this heat zone belongs to, or null.</summary>
    private static GameObject EruptionOf(StatusEmitter zone)
    {
        if (!eruptionOf.TryGetValue(zone, out object found))
        {
            Transform root = zone.transform.root;
            found = root.name.StartsWith("Eruption", StringComparison.Ordinal) && root.GetComponent<RemoveAfterSeconds>() != null ? root.gameObject : (object)new NotAnEruption();
            eruptionOf.Add(zone, found);
        }
        return found as GameObject;
    }

    private static EruptionHeat HeatOf(GameObject eruption) => eruptionHeat.GetValue(eruption, e => new EruptionHeat { zones = e.GetComponentsInChildren<StatusEmitter>(true) });

    /// <summary>
    /// What an eruption burns at this spot, in a second, as it lands on the bar: from the zones that reach it (with this
    /// ascent switched off by the host, as much as the game's do). <paramref name="asleep"/>: its zones are switched off, as
    /// ascent 25's are, whose heat is worked out there.
    /// </summary>
    internal static float HeatAt(GameObject eruption, Vector3 at, bool asleep = false)
    {
        const CharacterAfflictions.STATUSTYPE Hot = CharacterAfflictions.STATUSTYPE.Hot;
        EruptionHeat heat = HeatOf(eruption);
        if (heat.putOut)
        {
            return 0f;
        }
        bool strong = false;
        float mild = 0f, all = 0f;
        foreach (StatusEmitter zone in heat.zones)
        {
            if (zone == null || !(asleep ? zone.gameObject.activeInHierarchy : zone.isActiveAndEnabled) || zone.amount <= 0f || zone.statusType != Hot || Vector3.Distance(at, zone.transform.position) >= zone.radius + zone.outerFade)
            {
                continue;
            }
            all += zone.amount;
            if (zone.amount >= EruptionStrongZone)
            {
                strong = true;
            }
            else
            {
                mild += zone.amount * 4f;
            }
        }
        return strong && On ? A15_StrongerAilments.FromAscent15(Hot, EruptionPeakHeat) : (On ? mild : all) * A15_StrongerAilments.Factor(Hot);
    }

    /// <summary>Once a frame per eruption: its heat on the local scout, from the zones that reach them.</summary>
    private static void BurnFrom(GameObject eruption)
    {
        EruptionHeat heat = HeatOf(eruption);
        Character local = Character.localCharacter;
        if (heat.frame == Time.frameCount || local == null || local.data.dead)
        {
            return;
        }
        heat.frame = Time.frameCount;
        float landing = HeatAt(eruption, local.Center);
        if (landing > 0f)
        {
            ExactStatus.Add(local.refs.afflictions, CharacterAfflictions.STATUSTYPE.Hot, landing * Time.deltaTime, "eruption");
        }
    }

    /// <summary>Spore and gas emitters are four times as strong; geysers' warm spots are smaller; eruptions burn as above, the Kiln's hot rocks as <see cref="A17_HotRock"/> says.</summary>
    [HarmonyPatch(typeof(StatusEmitter), nameof(StatusEmitter.Update))]
    private static class Emitters
    {
        private static int lookedIn = -1;
        private static bool on;
        private static bool someone;
        private static Vector3 scout;

        /// <summary>The geysers' warm spots and the like (they take cold away) that were looked at whole once, near or far.</summary>
        private static readonly HashSet<StatusEmitter> known = new HashSet<StatusEmitter>();

        internal static void Forget() => known.Clear();

        private static bool OutOfReach(StatusEmitter zone)
        {
            float reach = zone.radius + zone.outerFade;
            return !someone || (zone.transform.position - scout).sqrMagnitude > reach * reach;
        }

        private static bool Prefix(StatusEmitter __instance, out float? __state)
        {
            __state = null;
            if (lookedIn != Time.frameCount)
            {
                lookedIn = Time.frameCount;
                on = On;
                Character local = Character.localCharacter;
                someone = local != null;
                scout = someone ? local.Center : Vector3.zero;
            }
            if (!on)
            {
                return true;
            }
            // Out of the local scout's reach first: a part of the map has hundreds of zones (True Final Ascent's giant blocks
            // thousands), and this runs for each of them every frame. All the game does there is to end a warning, or to start
            // the zone's half second anew: done here, it need not look at the zone again.
            if (OutOfReach(__instance) && (__instance.amount > 0f || !known.Add(__instance)) && !__instance.inZone)
            {
                if (!__instance.emitterDisabledByWind)
                {
                    __instance.timeSinceLastTick = 0f;
                }
                return false;
            }
            if (Compat.Tfa.Spawned(__instance) || Compat.Tfa.TurnedCold(__instance))
            {
                return true;
            }
            GameObject eruption = EruptionOf(__instance);
            if (eruption != null)
            {
                BurnFrom(eruption);
                return false;
            }
            if (A17_HotRock.Reaches(__instance))
            {
                return false;
            }
            if (__instance.amount < 0f && __instance.statusType == CharacterAfflictions.STATUSTYPE.Cold && __instance.transform.parent != null && __instance.transform.parent.name.StartsWith("Geyser", StringComparison.Ordinal))
            {
                Overrides.Set(__instance, nameof(StatusEmitter.radius), GeyserWarmRadius);
                Overrides.Set(__instance, nameof(StatusEmitter.outerFade), 0f);
            }
            else if (__instance.amount > 0f)
            {
                __state = __instance.amount;
                __instance.amount *= 4f;
            }
            return true;
        }

        private static Exception Finalizer(StatusEmitter __instance, float? __state, Exception __exception)
        {
            if (__state.HasValue)
            {
                __instance.amount = __state.Value;
            }
            return __exception;
        }
    }

    // ---- Explosions: double status, much stronger knockback (the Gloom ghost's only 1.5x), 3x longer knock-down; only
    // the explosions listed in KnockOutBlasts also knock you out. Some bursts land exact targets instead (amounts given
    // as they land on the bar, before falloff).

    /// <summary>
    /// The explosions (by their objects' names) whose knock-down also knocks you out: a cooked Lantern or Faerie Lantern
    /// bursting, and the Gloom ghost's burst. Every other explosion only knocks you down.
    /// </summary>
    internal static readonly string[] KnockOutBlasts = { "VFX_DynamiteExplosionSmall", "VFX_DynamiteExplosionFae", GhostBlastName };

    internal static bool KnocksOut(AOE aoe) => KnockOutBlasts.Any(name => aoe.name.StartsWith(name, StringComparison.Ordinal));

    /// <summary>Poison mines: up to 50 poison (the game: 20), then up to 5 every 0.5 s in their cloud for 11 s (the game: 2.5).</summary>
    private const float PoisonMineBurst = 0.5f;

    /// <summary>Spore mines: up to 45 spores (the game: 20), then up to 5 every 0.5 s in their cloud for 11 s.</summary>
    private const float SporeMineBurst = 0.45f;
    private const float MineCloudTick = 0.05f;

    /// <summary>Flash plants blind for up to 180 s, less with distance (the game: 45 s).</summary>
    private const float FlashBlindSeconds = 180f;

    /// <summary>The Gloom's ghost: 60 cold (the game: 35) and 50 s of blindness (the game: 20 s).</summary>
    private const float GhostCold = 0.6f;
    internal const float GhostBlindSeconds = 50f;

    /// <summary>An explosion pushes 3-4x as hard as the game's (its random share of the push, 0.7-1.3, made 2.1-5.2)...</summary>
    internal const float ExplosionPushMin = 3f;
    internal const float ExplosionPushMax = 4f;

    /// <summary>...the Gloom ghost's burst only 1.5x (1.05-1.95).</summary>
    internal const float GhostPush = 1.5f;

    internal const string GhostBlastName = "VFX_ExplosionGhost";

    internal static bool IsGhostBlast(AOE aoe) => aoe.name.StartsWith(GhostBlastName, StringComparison.Ordinal);

    /// <summary>
    /// A Mandrake's scream: up to 75 drowsiness per scream, falloff included (the game: 5 a hit, 40 up close).
    /// Each hit gives an eighth of it, and a scream gives no more than 75 in all: how many hits a 3 s scream lands
    /// depends on the frame rate (its 0.25 s timer; 8 hits measured once, 11 at 120 frames a second).
    /// </summary>
    internal const float MandrakeScream = 0.75f;
    private const float MandrakeScreamTicks = 8f;

    /// <summary>What each Mandrake's scream under way has given this player's scout so far.</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Mandrake, System.Runtime.CompilerServices.StrongBox<float>> screamGiven =
        new System.Runtime.CompilerServices.ConditionalWeakTable<Mandrake, System.Runtime.CompilerServices.StrongBox<float>>();

    /// <summary>A new scream starts from nothing (every player's game hears it start).</summary>
    [HarmonyPatch(typeof(Mandrake), nameof(Mandrake.RPC_Scream))]
    private static class NewScream
    {
        private static void Prefix(Mandrake __instance)
        {
            screamGiven.GetValue(__instance, _ => new System.Runtime.CompilerServices.StrongBox<float>()).Value = 0f;
        }
    }

    /// <summary>When each Mandrake was last heard screaming, by the data all its copies share (the game makes a new one whenever it is dropped, picked up or packed).</summary>
    private static readonly ConditionalWeakTable<ItemInstanceData, StrongBox<float>> lastHeard = new ConditionalWeakTable<ItemInstanceData, StrongBox<float>>();

    /// <summary>
    /// Noted in every frame it screams, not when the game calls a scream over: a new copy starts its last scream once more and
    /// ends it in the same moment, so that each would seem to have only just fallen quiet.
    /// </summary>
    [HarmonyPatch(typeof(Mandrake), nameof(Mandrake.Update))]
    private static class StillScreams
    {
        private static void Postfix(Mandrake __instance)
        {
            if (__instance.screaming && __instance.item != null && __instance.item.data != null)
            {
                lastHeard.GetValue(__instance.item.data, _ => new StrongBox<float>()).Value = Time.time;
            }
        }
    }

    /// <summary>
    /// A Mandrake just pulled out of the ground screams at once (the game: after 2 s), and between its screams it is quiet for
    /// no longer than 1 s (the game: 0.75 to 2 s, picked at random). Picked here from 0.75 s to this: the frames until the
    /// scream begins, and until a new copy of it is there, come on top. The host's game counts both.
    /// </summary>
    internal const float MandrakePause = 0.95f;

    [HarmonyPatch(typeof(Mandrake), nameof(Mandrake.Start))]
    private static class ScreamsAtOnce
    {
        private static void Postfix(Mandrake __instance, ref IEnumerator __result)
        {
            __result = Sooner(__instance, __result);
        }

        private static IEnumerator Sooner(Mandrake mandrake, IEnumerator start)
        {
            while (true)
            {
                // The game's own start picks the first wait, and marks one just pulled out as used, in its last step.
                bool pulledOut = !mandrake.HasData(DataEntryKey.Used);
                if (OnFor(mandrake))
                {
                    Overrides.Set(mandrake, nameof(Mandrake.screamWaitMax), MandrakePause);
                }
                if (!start.MoveNext())
                {
                    if (OnFor(mandrake))
                    {
                        mandrake.waitBeforeScreamTime = pulledOut ? 0f : LeftOf(mandrake, mandrake.waitBeforeScreamTime);
                    }
                    yield break;
                }
                yield return start.Current;
            }
        }

        /// <summary>What is left of a pause for a copy made in the middle of it: starting it over, a Mandrake passed around would stay quiet.</summary>
        private static float LeftOf(Mandrake mandrake, float pause)
        {
            // (One still screaming, begun by the copy before it, has its whole pause ahead.)
            return !mandrake.screaming && mandrake.item.data != null && lastHeard.TryGetValue(mandrake.item.data, out StrongBox<float> heard)
                ? Mathf.Clamp(heard.Value + pause - Time.time, 0f, pause)
                : pause;
        }
    }

    /// <summary>A scream's drowsiness, kept within its whole (75; 37.5 for a player who cannot hear it).</summary>
    private static float WithinScream(Mandrake mandrake, float amount)
    {
        System.Runtime.CompilerServices.StrongBox<float> given = screamGiven.GetValue(mandrake, _ => new System.Runtime.CompilerServices.StrongBox<float>());
        float whole = HearsMandrakes() ? MandrakeScream : MandrakeScream * MutedScreamShare;
        float allowed = Mathf.Clamp(whole - given.Value, 0f, amount);
        given.Value += allowed;
        return allowed;
    }

    /// <summary>A player who cannot hear the scream still gets this share of it (the game: nothing).</summary>
    internal const float MutedScreamShare = 0.5f;

    /// <summary>The game counts a volume at or below this as switched off.</summary>
    private const float MutedVolume = 0.01f;

    /// <summary>
    /// Whether this player hears a Mandrake: both their sound-effects and their master volume above 1%,
    /// the game's own test (in the game a player who does not hear it gets no drowsiness). Read
    /// afresh for every tick of the scream.
    /// </summary>
    internal static bool HearsMandrakes()
    {
        SettingsHandler settings = GameHandler.Instance != null ? GameHandler.Instance.SettingsHandler : null;
        SFXVolumeSetting effects = settings?.GetSetting<SFXVolumeSetting>();
        MasterVolumeSetting master = settings?.GetSetting<MasterVolumeSetting>();
        return effects == null || master == null || (effects.Value > MutedVolume && master.Value > MutedVolume);
    }

    /// <summary>
    /// The game runs a scream's drowsiness ticks only for players who hear it: every frame
    /// <see cref="Mandrake.CheckScream"/> switches them on while the Mandrake screams and the player's
    /// sound is on. From ascent 17 that one switch keeps them running for muted players too, who get
    /// <see cref="MutedScreamShare"/> of the scream (see <see cref="Retune"/>).
    /// </summary>
    [HarmonyPatch(typeof(Mandrake), nameof(Mandrake.CheckScream))]
    private static class MutedScream
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo setEnabled = AccessTools.PropertySetter(typeof(Behaviour), nameof(Behaviour.enabled));
            List<CodeInstruction> code = new List<CodeInstruction>(instructions);
            int at = code.FindIndex(instruction => instruction.Calls(setEnabled));
            if (at < 0 || code.FindIndex(at + 1, instruction => instruction.Calls(setEnabled)) >= 0)
            {
                throw new InvalidOperationException("The Mandrake's scream switch was not found once; muted players get no scream.");
            }
            // timeEvent.enabled = heard  ->  SwitchScreamTicks(timeEvent, heard, this)
            CodeInstruction self = new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(code[at]);
            code[at].opcode = OpCodes.Call;
            code[at].operand = AccessTools.Method(typeof(A17_Hazards), nameof(SwitchScreamTicks));
            code.Insert(at, self);
            return code;
        }
    }

    private static void SwitchScreamTicks(Behaviour ticks, bool heard, Mandrake mandrake)
    {
        ticks.enabled = heard || (mandrake.screaming && OnFor(mandrake));
    }

    private static bool IsMineBurst(AOE aoe) =>
        aoe.name.StartsWith("VFX_PoisonExplo", StringComparison.Ordinal) ||
        (aoe.name.StartsWith("VFX_SporeExplo", StringComparison.Ordinal) && !aoe.name.StartsWith("VFX_SporeExploExplo", StringComparison.Ordinal));

    private static bool IsMineCloud(AOE aoe) => aoe.name.StartsWith("VFX_SporePoisonExplo", StringComparison.Ordinal);

    /// <summary>Sets an explosion's amounts; returns true when its statuses are exact targets.</summary>
    private static bool Retune(AOE aoe)
    {
        bool blind = string.Equals(aoe.illegalStatus, "BLIND", StringComparison.OrdinalIgnoreCase);
        int cold = aoe.addtlStatus != null ? Array.IndexOf(aoe.addtlStatus, CharacterAfflictions.STATUSTYPE.Cold) : -1;
        if (blind && cold >= 0)
        {
            aoe.statusAmount = GhostBlindSeconds;
            if (aoe.addlStatusAmountOverrides == null)
            {
                aoe.addlStatusAmountOverrides = new System.Collections.Generic.List<float>();
            }
            while (aoe.addlStatusAmountOverrides.Count <= cold)
            {
                aoe.addlStatusAmountOverrides.Add(GhostCold);
            }
            aoe.addlStatusAmountOverrides[cold] = GhostCold;
            return true;
        }
        if (blind)
        {
            aoe.statusAmount = FlashBlindSeconds;
            return false;
        }
        if (IsMineCloud(aoe))
        {
            aoe.statusAmount = MineCloudTick;
            return true;
        }
        if (IsMineBurst(aoe))
        {
            aoe.statusAmount = aoe.statusType == CharacterAfflictions.STATUSTYPE.Spores ? SporeMineBurst : PoisonMineBurst;
            return true;
        }
        if (aoe.statusType == CharacterAfflictions.STATUSTYPE.Drowsy && aoe.GetComponentInParent<Mandrake>() != null)
        {
            // Only the local scout can be made drowsy here: in full if this player hears the scream, else half.
            aoe.statusAmount = (HearsMandrakes() ? MandrakeScream : MandrakeScream * MutedScreamShare) / MandrakeScreamTicks;
            return true;
        }
        return false;
    }

    /// <summary>The burst a cooked Energy Drink lets out when drunk: its own copy of the game's (see <see cref="OwnEnergyDrinkBurst"/>).</summary>
    internal const string EnergyDrinkBurstName = "VFX_EnergyDrinkBurst";

    /// <summary>A cooked Energy Drink's burst: an explosion, but one that knocks nobody out.</summary>
    internal static bool IsEnergyDrinkBurst(AOE aoe) => aoe.name.StartsWith(EnergyDrinkBurstName, StringComparison.Ordinal);

    /// <summary>
    /// Gives the Energy Drink its own copy of the burst it lets out cooked (the game's balloon pop with
    /// knockback), so its burst can be told from the explosions that knock you out.
    /// </summary>
    internal static void OwnEnergyDrinkBurst()
    {
        if (!ItemDatabase.TryGetItem(ToxicDrink.EnergyDrinkPrefab, out Item energy) || energy == null || !energy.TryGetComponent(out Action_Spawn burst) || burst.objectToSpawn == null)
        {
            Plugin.Log.LogWarning("The Energy Drink's burst was not found; from ascent 17 it knocks the drinker out like an explosion.");
            return;
        }
        burst.objectToSpawn = ModItems.Keep(burst.objectToSpawn, EnergyDrinkBurstName);
    }

    [HarmonyPatch(typeof(AOE), nameof(AOE.Explode))]
    private static class Explosions
    {
        [ThreadStatic] internal static int Depth;
        [ThreadStatic] internal static string ExactSource;
        [ThreadStatic] internal static bool KnocksNobodyOut;
        [ThreadStatic] internal static Mandrake Screaming;
        [ThreadStatic] internal static bool GhostBlast;

        internal struct Scope
        {
            internal bool entered;
            internal string previous;
            internal bool previousKnocksNobodyOut;
            internal Mandrake previousScreaming;
            internal bool previousGhostBlast;
        }

        private static void Prefix(AOE __instance, out Scope __state)
        {
            // A Shroomberry's spore burst has its own numbers (ascent 15), not an explosion's, and a cooked Toxic
            // Drink's burst is no explosion; True Final Ascent's blasts (its mines, its cactus rain's dynamite)
            // keep TFA's. A cooked Energy Drink's burst is an explosion that knocks nobody out.
            __state = new Scope
            {
                entered = OnFor(__instance) && !A14_Shroomberries.IsSporeBurst(__instance) && !ToxicDrink.IsBurst(__instance) && !Compat.Tfa.Causing,
                previous = ExactSource,
                previousKnocksNobodyOut = KnocksNobodyOut,
                previousScreaming = Screaming,
                previousGhostBlast = GhostBlast,
            };
            if (__state.entered)
            {
                Depth++;
                ExactSource = Retune(__instance) ? "aoe:" + __instance.name : null;
                KnocksNobodyOut = IsEnergyDrinkBurst(__instance) || !KnocksOut(__instance);
                Screaming = __instance.statusType == CharacterAfflictions.STATUSTYPE.Drowsy ? __instance.GetComponentInParent<Mandrake>() : null;
                GhostBlast = IsGhostBlast(__instance);
            }
        }

        private static Exception Finalizer(Exception __exception, Scope __state)
        {
            if (__state.entered)
            {
                Depth--;
                ExactSource = __state.previous;
                KnocksNobodyOut = __state.previousKnocksNobodyOut;
                Screaming = __state.previousScreaming;
                GhostBlast = __state.previousGhostBlast;
            }
            return __exception;
        }
    }

    [HarmonyPatch(typeof(CharacterAfflictions), nameof(CharacterAfflictions.AdjustStatus))]
    private static class ExplosionStatus
    {
        private static bool Prefix(CharacterAfflictions __instance, CharacterAfflictions.STATUSTYPE statusType, ref float amount)
        {
            if (Explosions.Depth <= 0 || amount <= 0f)
            {
                return true;
            }
            if (Explosions.ExactSource == null)
            {
                amount *= 2f;
                return true;
            }
            // An exact target: lands as given (falloff included), carrying what the bar's steps drop.
            if (__instance.character != null && __instance.character.IsLocal)
            {
                if (Explosions.Screaming != null && statusType == CharacterAfflictions.STATUSTYPE.Drowsy)
                {
                    amount = WithinScream(Explosions.Screaming, amount);
                }
                ExactStatus.Add(__instance, statusType, amount, Explosions.ExactSource);
            }
            return false;
        }
    }

    [HarmonyPatch(typeof(Character), nameof(Character.AddForce), typeof(Vector3), typeof(float), typeof(float))]
    private static class ExplosionKnockback
    {
        private static void Prefix(ref float minRandomMultiplier, ref float maxRandomMultiplier)
        {
            if (Explosions.Depth > 0)
            {
                minRandomMultiplier *= Explosions.GhostBlast ? GhostPush : ExplosionPushMin;
                maxRandomMultiplier *= Explosions.GhostBlast ? GhostPush : ExplosionPushMax;
            }
        }
    }

    [HarmonyPatch(typeof(Character), nameof(Character.Fall))]
    private static class ExplosionKnockdown
    {
        [HarmonyPriority(Priority.Last)]
        private static void Prefix(Character __instance, ref float seconds, bool __runOriginal)
        {
            if (!__runOriginal || Explosions.Depth <= 0 || !Rules.Owns(__instance))
            {
                return;
            }
            seconds *= 3f;
            if (!Explosions.KnocksNobodyOut)
            {
                KnockOut(__instance);
            }
        }
    }

    /// <summary>Tops drowsiness up until the scout passes out.</summary>
    private static void KnockOut(Character character)
    {
        CharacterAfflictions afflictions = character.refs.afflictions;
        for (int i = 0; i < 4096; i++)
        {
            if (A12_Drowsy.AilmentSum(afflictions) >= 1.02f || afflictions.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Drowsy) >= afflictions.GetStatusCap(CharacterAfflictions.STATUSTYPE.Drowsy))
            {
                break;
            }
            if (!afflictions.AddStatus(CharacterAfflictions.STATUSTYPE.Drowsy, 0.025f))
            {
                break;
            }
        }
    }
}
