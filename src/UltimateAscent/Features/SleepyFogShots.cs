using System.Collections.Generic;
using HarmonyLib;
using Peak;
using UltimateAscent.Core;
using UnityEngine;

namespace UltimateAscent.Features;

/// <summary>
/// Ascent 15 (the user's, 2026-12-23): nothing shot inside the Gloom's sleepy fog gets out of it. To a shot from below,
/// the fog's surface is the end of its reach.
/// <list type="bullet">
/// <item>The Rescue Claw, the Rope Cannon, the Anti-Rope Cannon and the Chain Launcher cannot be fired at anything over
/// the surface, just as at anything out of their reach, so nothing is used up.</item>
/// <item>The claw lets go of a scout at full speed, which would swing them almost 2 m out of the fog: they rise to its
/// surface and no further.</item>
/// <item>Ropes and chains end at least 1 m under the surface, so that a scout at their end still has their head in the
/// fog; the Anti-Rope Cannon's rope, which rises from where it is anchored, is cut to that.</item>
/// <item>The Anti-Zooka's bubble opens under the surface, and the Blowgun's dart ends at it.</item>
/// </list>
/// A shot from over the surface into the fog stays the game's: a scout up there can still pull one out of it. The
/// shooter's own game aims; everybody else sees what came of it.
/// </summary>
internal static class SleepyFogShots
{
    /// <summary>A rope or chain shot in the fog ends at least this far under its surface.</summary>
    internal const float LineEndsUnder = 1f;

    /// <summary>A scout the claw pulls stays this far under the surface, by their highest part.</summary>
    private const float BodyStaysUnder = 0.6f;

    private static bool On => Rules.Enabled(Lvl.WorseItems) && Map.InGloom && !Compat.Tfa.FreezeClearsFog;

    /// <summary>How far a shot from here gets this way before it would come out of the fog (without end: it is not in there, or never comes out).</summary>
    internal static float WayOut(Vector3 from, Vector3 way)
    {
        if (way.y <= 0f || !On)
        {
            return float.PositiveInfinity;
        }
        float under = GloomUpperFog.SleepyFogTop - from.y;
        return under > 0f ? under / way.y : float.PositiveInfinity;
    }

    private static bool InTheFog(Vector3 at) => On && at.y < GloomUpperFog.SleepyFogTop;

    [HarmonyPatch(typeof(RescueHook), "GetHit")]
    private static class RescueClaw
    {
        private static void Postfix(RescueHook __instance, ref RaycastHit __result, ref Vector3 endFire)
        {
            if (__instance.SOMETHING_BROKE || !On)
            {
                return;
            }
            Ray aim = __instance.GetMiddleScreenRay();
            float wayOut = WayOut(aim.origin, aim.direction);
            if (wayOut >= __instance.curRange)
            {
                return;
            }
            // (Shot at nothing, the claw flies this far.)
            endFire = aim.GetPoint(wayOut);
            if (__result.transform != null && __result.distance > wayOut)
            {
                __result = default;
                __instance.item.raycastingCharacter = false;
            }
        }
    }

    /// <summary>Fired at a wall, the claw pulls the one who fired it.</summary>
    [HarmonyPatch(typeof(RescueHook), nameof(RescueHook.RPCA_RescueWall))]
    private static class RescueClawToWall
    {
        private static void Postfix(RescueHook __instance)
        {
            KeepPulledIn(__instance, __instance.playerHoldingItem);
        }
    }

    /// <summary>Fired at a scout, it pulls that one.</summary>
    [HarmonyPatch(typeof(RescueHook), nameof(RescueHook.RPCA_RescueCharacter))]
    private static class RescueClawToScout
    {
        private static void Postfix(RescueHook __instance, bool __runOriginal)
        {
            // (True Final Ascent's Spike Boots hold a scout fast: the claw then pulls the one who fired it, as at a wall.)
            if (__runOriginal)
            {
                KeepPulledIn(__instance, __instance.targetPlayer);
            }
        }
    }

    private static void KeepPulledIn(RescueHook claw, Character pulled)
    {
        Character shooter = claw.playerHoldingItem;
        if (shooter == null || pulled == null || !pulled.photonView.IsMine)
        {
            return;
        }
        KeptInTheFog kept = pulled.GetComponent<KeptInTheFog>();
        if (InTheFog(shooter.IsLocal ? MainCamera.instance.transform.position : shooter.Head))
        {
            (kept != null ? kept : pulled.gameObject.AddComponent<KeptInTheFog>()).Claw = claw;
        }
        else if (kept != null)
        {
            // Pulled out by somebody over the fog.
            Object.Destroy(kept);
        }
    }

    /// <summary>
    /// On a scout pulled by a claw fired in the fog, from the shot until they stand or hold on to something again (or 2 s
    /// after it let go of them): no part of them rises out of the fog. Done by the game that moves them, after everything
    /// else that does.
    /// </summary>
    [DefaultExecutionOrder(30000)]
    private sealed class KeptInTheFog : MonoBehaviour
    {
        private const float SwingSeconds = 2f;

        internal RescueHook Claw;
        private Character scout;
        private float sinceLetGo;

        private void Awake()
        {
            scout = GetComponent<Character>();
        }

        private void FixedUpdate()
        {
            bool pulled = Claw != null && Claw.isPulling && (Claw.targetPlayer != null ? Claw.targetPlayer : Claw.playerHoldingItem) == scout;
            float step = Time.fixedDeltaTime;
            sinceLetGo = pulled ? 0f : sinceLetGo + step;
            CharacterData now = scout.data;
            if (!On || (!pulled && now.fallSeconds <= 0f && (now.isGrounded || now.isClimbingAnything || sinceLetGo > SwingSeconds)))
            {
                Destroy(this);
                return;
            }
            List<Bodypart> parts = scout.refs.ragdoll.partList;
            float highest = float.MinValue;
            foreach (Bodypart part in parts)
            {
                highest = Mathf.Max(highest, part.Rig.position.y);
            }
            float most = Mathf.Max(0f, GloomUpperFog.SleepyFogTop - BodyStaysUnder - highest) / step;
            foreach (Bodypart part in parts)
            {
                Rigidbody rig = part.Rig;
                // Its speed upwards after this step, with all that pushes it.
                float rises = rig.linearVelocity.y + (rig.GetAccumulatedForce(step).y / rig.mass + (rig.useGravity ? Physics.gravity.y : 0f)) * step;
                if (rises > most && !rig.isKinematic)
                {
                    rig.AddForce(Vector3.up * (most - rises), ForceMode.VelocityChange);
                }
            }
        }
    }

    /// <summary>The Rope Cannon and the Anti-Rope Cannon.</summary>
    [HarmonyPatch(typeof(RopeShooter), nameof(RopeShooter.WillAttach))]
    private static class RopeCannons
    {
        private static void Postfix(ref bool __result, ref RaycastHit hit)
        {
            KeepIn(ref __result, ref hit);
        }
    }

    [HarmonyPatch(typeof(VineShooter), nameof(VineShooter.WillAttach))]
    private static class ChainLauncher
    {
        private static void Postfix(ref bool __result, ref RaycastHit hit)
        {
            KeepIn(ref __result, ref hit);
        }
    }

    private static void KeepIn(ref bool attaches, ref RaycastHit hit)
    {
        if (attaches && InTheFog(MainCamera.instance.transform.position) && hit.point.y > GloomUpperFog.SleepyFogTop - LineEndsUnder)
        {
            attaches = false;
            hit = default;
        }
    }

    /// <summary>How long a rope cannon's rope may be, in segments: an anti-rope shot in the fog stays in it (called from <see cref="A14_WorseItems"/>, which shortens ropes).</summary>
    internal static float RopeLength(RopeShooter cannon, float segments)
    {
        if (!InTheFog(MainCamera.instance.transform.position) || !cannon.WillAttach(out RaycastHit hit))
        {
            return segments;
        }
        Rope rope = cannon.ropeAnchorWithRopePref.GetComponent<RopeAnchorWithRope>().ropePrefab.GetComponent<Rope>();
        if (!rope.antigrav)
        {
            return segments;
        }
        // It starts at the anchor's tip, where its first two segments lie on top of each other; every other one adds what
        // its joint keeps between them (0.44 m, not the 0.75 m the game calls the spacing: a segment is scaled down).
        float tip = hit.point.y + hit.normal.y * cannon.ropeAnchorWithRopePref.GetComponent<RopeAnchor>().anchorPoint.localPosition.y;
        ConfigurableJoint joint = rope.ropeSegmentPrefab.GetComponent<ConfigurableJoint>();
        float each = (rope.spacing + joint.anchor.y) * joint.transform.localScale.y;
        return Mathf.Clamp(2f + (GloomUpperFog.SleepyFogTop - LineEndsUnder - tip) / each, 1f, segments);
    }

    /// <summary>The Anti-Zooka, which opens its bubble a little before what it hits, or at the end of its reach.</summary>
    [HarmonyPatch(typeof(Action_RaycastSpawnSomething), nameof(Action_RaycastSpawnSomething.RunAction))]
    private static class AntiZooka
    {
        private static void Prefix(Action_RaycastSpawnSomething __instance)
        {
            Vector3 from = __instance.rayOrigin.position, way = MainCamera.instance.transform.forward;
            if (!InTheFog(from))
            {
                return;
            }
            RaycastHit hit = __instance.raycastResult;
            Vector3 end = __instance.hitRecentRaycast ? hit.point : from + way * __instance.maxDistance;
            if (end.y > GloomUpperFog.SleepyFogTop)
            {
                end = from + way * WayOut(from, way);
            }
            Vector3 bubble = end - way * __instance.backOffFromHitDistance;
            // (It swells a little past its size as it opens: half a metre to spare.)
            float radius = __instance.prefabToSpawn.GetComponentInChildren<AntiSphere>(true) != null ? A14_Items.AntiZookaBubbleDiameter / 2f + 0.5f : 0f;
            bubble.y = Mathf.Min(bubble.y, GloomUpperFog.SleepyFogTop - radius);
            hit.point = bubble + way * __instance.backOffFromHitDistance;
            __instance.raycastResult = hit;
            __instance.hitRecentRaycast = true;
        }
    }

    [HarmonyPatch(typeof(Action_RaycastDart), nameof(Action_RaycastDart.FireDart))]
    private static class Blowgun
    {
        private static void Prefix(Action_RaycastDart __instance, out float? __state)
        {
            __state = null;
            float wayOut = WayOut(__instance.spawnTransform.position, MainCamera.instance.transform.forward);
            if (wayOut < __instance.maxDistance)
            {
                __state = __instance.maxDistance;
                __instance.maxDistance = wayOut;
            }
        }

        private static void Finalizer(Action_RaycastDart __instance, float? __state)
        {
            if (__state.HasValue)
            {
                __instance.maxDistance = __state.Value;
            }
        }
    }
}
