using System;
using HarmonyLib;
using UltimateAscent.Core;
using UnityEngine;
using GhostBall = global::Peak.GhostBall;
using GhostBallSpawner = global::Peak.GhostBallSpawner;
using GloomSafeZone = global::Peak.GloomSafeZone;

namespace UltimateAscent.Features;

/// <summary>
/// Ascent 17: the Gloom's big ghost. It comes 45 s after the last one has gone (the user, 2026-12-29; the game: 60-180 s) for the scout who
/// leads, alone or in a group (the game: only someone alone), lives 50 s (the game: 30 s) and
/// explodes 1.5 s after it arms (the game: 2.1 s); getting away from it stops that only in the first
/// 0.9 s (the game: 1.5 s). Its burst chills for 60 and blinds for 50 s (see <see cref="A17_Hazards"/>).
/// Lit bell towers push it back out of blast range of the scouts they protect, and no longer burn it.
/// Its burst reaches 9 m, and below ascent 17 only 8 m (the game: 10 m). The ghosts True Final Ascent's weathers conjure stay TFA's.
/// </summary>
internal static class A17_GloomGhost
{
    private static bool On => Rules.Enabled(Lvl.Hazards);

    /// <summary>On for this ghost: not one of True Final Ascent's weathers (its Wisp Swarm's, its Crimson Hunt's).</summary>
    private static bool OnFor(GhostBall ghost) => On && !Compat.Tfa.Tagged(ghost.photonView);

    private const float SpawnSeconds = 45f;
    private const float Lifetime = 50f;
    private const float ArmSeconds = 1.5f;

    /// <summary>How long after it arms the ghost can still be stopped by getting away from it.</summary>
    private const float NoGoingBackSeconds = 0.9f;

    /// <summary>How far the ghost's burst reaches below ascent 17 and in custom runs, and from 17 on (the game: 10 m; the user, 2026-12-25).</summary>
    internal const float BurstReach = 8f;
    internal const float BurstReachFrom17 = 9f;

    /// <summary>How far beyond their reach lit bell towers push the ghost back: clear of its burst.</summary>
    private const float PushedBeyond = 10f;

    /// <summary>Anyone fully awake below the ghost's ceiling can be its target, whoever is around.</summary>
    [HarmonyPatch(typeof(GhostBallSpawner), nameof(GhostBallSpawner.IsValidTarget))]
    private static class NotOnlyLoners
    {
        private static bool Prefix(GhostBallSpawner __instance, Character c, ref bool __result)
        {
            if (!On)
            {
                return true;
            }
            __result = c != null && c.data.fullyConscious && c.Center.y <= __instance.maxHeightTransform.position.y &&
                       c.Center.z <= __instance.spawnMaxDepthTransform.position.z - __instance.spawnOffset - __instance.spawnOffsetRandomization;
            return false;
        }
    }

    [HarmonyPatch(typeof(GhostBallSpawner), nameof(GhostBallSpawner.UpdateSpawning))]
    private static class MoreOften
    {
        private static void Prefix(GhostBallSpawner __instance)
        {
            if (!On)
            {
                return;
            }
            Overrides.Set(__instance, nameof(GhostBallSpawner.timeBetweenSpawns), new Vector2(SpawnSeconds, SpawnSeconds));
            if (__instance.currentSpawnTime > SpawnSeconds)
            {
                __instance.currentSpawnTime = SpawnSeconds;
            }
        }
    }

    private static float aboutAt = float.NegativeInfinity;

    /// <summary>For how long no big ghost has been about anywhere in the Gloom (seconds; next to nothing while there is one).</summary>
    internal static float GoneFor => Time.time - aboutAt;

    [HarmonyPatch(typeof(GhostBall), nameof(GhostBall.Update))]
    private static class Timing
    {
        private static void Prefix(GhostBall __instance)
        {
            aboutAt = Time.time;
            if (!OnFor(__instance))
            {
                return;
            }
            Overrides.Set(__instance, nameof(GhostBall.lifetime), Lifetime);
            Overrides.Set(__instance, nameof(GhostBall.timeBeforeExplosion), ArmSeconds);
            Overrides.Set(__instance, nameof(GhostBall.timeBeforeNoGoingBackImGonnaExplode), NoGoingBackSeconds);
        }
    }

    /// <summary>
    /// The ghost's burst reaches 9 m from ascent 17, and 8 m below it and in custom runs, for scouts and loose items alike (each
    /// game sets off its own copy of it). Its shockwave is every explosion's and grows far past either reach, so it stays.
    /// </summary>
    [HarmonyPatch(typeof(AOE), nameof(AOE.Explode))]
    private static class ShorterBurst
    {
        private static void Prefix(AOE __instance)
        {
            if (A17_Hazards.IsGhostBlast(__instance) && !Compat.Tfa.Spawned(__instance) && !Compat.Tfa.Causing)
            {
                __instance.range = On ? BurstReachFrom17 : BurstReach;
            }
        }
    }

    /// <summary>
    /// A ghost hunting a scout under a lit bell tower is pushed back until it is out of blast range
    /// of everyone the tower protects. While it is pushed it cannot arm (the game's own rule while a
    /// tower burns it), but it takes no damage.
    /// </summary>
    [HarmonyPatch(typeof(GhostBall), nameof(GhostBall.UpdateMovement))]
    private static class RepelOutOfReach
    {
        private static void Postfix(GhostBall __instance)
        {
            if (!OnFor(__instance) || __instance.risingFromSpawn || __instance.target == null ||
                !GloomSafeZone.CharacterProtectedFromStatus(__instance.target, out GloomSafeZone zone, out _) || zone == null)
            {
                return;
            }
            Vector3 away = __instance.transform.position - zone.transform.position;
            float distance = away.magnitude;
            // The game itself repels inside 1.6x the tower's radius.
            if (distance <= zone.statusProtectionRadius * 1.6f || distance >= zone.statusProtectionRadius + PushedBeyond)
            {
                return;
            }
            __instance.burnTick = 0.5f;
            __instance.rig.AddForce(away.normalized * __instance.repelForce * Time.deltaTime);
        }
    }

    [HarmonyPatch(typeof(GhostBall), nameof(GhostBall.UpdateLifetime))]
    private static class NoBurning
    {
        private static void Prefix(GhostBall __instance, out float? __state)
        {
            __state = OnFor(__instance) ? __instance.burnHealth : (float?)null;
        }

        private static void Postfix(GhostBall __instance, float? __state)
        {
            if (!__state.HasValue)
            {
                return;
            }
            __instance.burnHealth = __state.Value;
            if (__instance.flame != null && __instance.flame.isPlaying)
            {
                __instance.flame.Stop(withChildren: true, ParticleSystemStopBehavior.StopEmitting);
            }
        }
    }

    [HarmonyPatch(typeof(GhostBall), nameof(GhostBall.UpdateAnimations))]
    private static class NoBurningLook
    {
        private static void Postfix(GhostBall __instance)
        {
            if (OnFor(__instance) && __instance.anim != null)
            {
                __instance.anim.SetBool(__instance.AN_BURNING, __instance._playedBurnDeath);
            }
        }
    }
}
