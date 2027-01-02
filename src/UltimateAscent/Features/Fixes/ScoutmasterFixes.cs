using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Photon.Pun;
using UnityEngine;

namespace UltimateAscent.Features.Fixes;

/// <summary>
/// The Scoutmaster's bugs, fixed on every ascent (the user's list of 2026-11-04).
/// <list type="bullet">
/// <item>A scout on a piton, a rope or a vine could not be pulled off: his grab holds them, but the piton, rope or vine
/// pulls them back every physics step (the shaking), and nothing in his grab made them let go. Now a scout he grabs
/// lets go of it (as the game does when a frog's tongue or a Rescue Claw takes them) and cannot take hold of one while
/// he holds them (while his grip on them is there); his throw then goes as on a wall.</item>
/// <item>His throw could break off for good, and every grab after it held a scout with no throw and no harm: the throw
/// looks to his target all through it, and a target let go of meanwhile (or a scout let go of) broke it with him still
/// "throwing". It now ends cleanly, letting go of whoever he holds.</item>
/// <item>He turned round and round: looking nearly straight up (a scout above him), his facing went any way, and the
/// facing other players see went the long way round each time it passed north. His facing is now kept on the turn it
/// is on, and kept as it was while the scout is right above him.</item>
/// <item>After a throw he was dragged after the scout by his own hand, off a ledge too. The game draws his right hand to his target,
/// however far off, while his reaching is played; when he got hold of a scout in the middle of it, nothing ever said it was over (about
/// every second throw; his next hunts went on with it). Now it is over when he lets go of them, until he reaches for somebody again.
/// </item>
/// <item>The Scoutmaster's Bugle blown by the scout he was after already did nothing (the game sends no call for the
/// target he has), so he still gave up with other scouts near. It now makes that hunt the Bugle's: for its whole time,
/// whoever is near.</item>
/// <item>The darkness he brings stayed on a scout's screen (the user, 2027-01-02). A hunt somebody called for (the Bugle, a Looker) went
/// on for its whole time though its scout had died of something else, and the darkness with it, past their revival. And a player who is
/// not the host could be left with it for good: until a hunt's time is over by its own clock, each game lets nothing change whom he is
/// after, so the host's word that he had given up counted for nothing if it came a moment before that, and there was no other. (Of giving
/// up on a scout long out of his sight, one time in ten, the host's game said nothing at all.) Now every hunt is over with the death of
/// its scout, and once he is after nobody any more, every game is told so that it counts.</item>
/// <item>...and for everybody but the host it was at its darkest from the first moment of a hunt, however far off he was (the user, the same
/// day): the nearer he is the darker it gets, but only the host's game worked out how near that is. Now each game does.</item>
/// </list>
/// </summary>
internal static class ScoutmasterFixes
{
    /// <summary>A scout this near across (whatever the height) leaves his facing as it was.</summary>
    private const float AboveHim = 1f;

    /// <summary>For the tests: scouts pulled off a hold, throws that ended cleanly, holds refused while he holds the scout.</summary>
    internal static int PulledOff;
    internal static int ThrowsEnded;
    internal static int HoldsRefused;

    /// <summary>For the tests: his hunts end, and darken the screen, as in the game.</summary>
    internal static bool HuntsAsInTheGame;

    /// <summary>
    /// He holds the scout: his grip on them is there. (When he stops reaching, as on a wall, the game takes his grip away
    /// but leaves the scout marked as held by him, a bot whom no jump gets free of; a scout so marked is free.)
    /// </summary>
    private static bool HeldByHim(Character scout)
    {
        Character him = scout != null ? scout.data.grabbingPlayer : null;
        return him != null && him.data.isScoutmaster && him.data.grabbedPlayer == scout && him.data.grabJoint != null;
    }

    private static bool MayHold(Character scout)
    {
        if (!HeldByHim(scout))
        {
            return true;
        }
        HoldsRefused++;
        return false;
    }

    /// <summary>A call with a time (the Bugle, a cooked one, a Looker) for the scout he is after: for that time, unless he is on it longer anyway.</summary>
    [HarmonyPatch(typeof(Scoutmaster), nameof(Scoutmaster.SetCurrentTarget))]
    private static class CalledForTheSame
    {
        private static void Prefix(Scoutmaster __instance, Character setCurrentTarget, float forceForTime)
        {
            if (forceForTime > 0f && setCurrentTarget != null && setCurrentTarget == __instance.currentTarget && !__instance.preventSpawning
                && Time.time + forceForTime >= __instance.targetForcedUntil)
            {
                __instance.view.RPC("RPCA_SetCurrentTarget", RpcTarget.All, setCurrentTarget.photonView.ViewID, forceForTime);
            }
        }
    }

    /// <summary>Those who were after somebody in the last frame, on the host's game.</summary>
    private static readonly HashSet<Scoutmaster> hunting = new HashSet<Scoutmaster>();

    /// <summary>
    /// He gives up at once, on every player's game. (While a hunt has its time the game lets nothing change whom he is after, so "nobody"
    /// alone does nothing until that is over: its time is ended first, by the game's own call with none left.)
    /// </summary>
    internal static void GiveUp(Scoutmaster scoutmaster)
    {
        scoutmaster.view.RPC("RPCA_SetCurrentTarget", RpcTarget.All, -1, A11_RuleZero.NoTime);
        scoutmaster.view.RPC("RPCA_SetCurrentTarget", RpcTarget.All, -1, 0f);
    }

    [HarmonyPatch(typeof(Scoutmaster), nameof(Scoutmaster.Update))]
    private static class HuntIsOver
    {
        private static void Postfix(Scoutmaster __instance)
        {
            Character target = __instance.currentTarget;
            if (target == null && !hunting.Contains(__instance))
            {
                return;
            }
            // (Sent by True Final Ascent's Blackout, Watch or Crimson Hunt, he is done when TFA says so.)
            if (HuntsAsInTheGame || !__instance.view.IsMine || Compat.Tfa.ScoutmasterEvent)
            {
                hunting.Remove(__instance);
                return;
            }
            // (A throw runs to its end first, as ever.)
            if (target != null && (!target.data.dead || __instance.isThrowing))
            {
                if (hunting.Add(__instance))
                {
                    hunting.RemoveWhere(gone => gone == null);
                }
                return;
            }
            hunting.Remove(__instance);
            GiveUp(__instance);
        }
    }

    /// <summary>
    /// "Nobody" before a hunt's time is over does nothing on any game, yet the host's sent it to every player in every frame of most hunts
    /// (whenever the scout is not the highest by far, or has company).
    /// </summary>
    [HarmonyPatch(typeof(Scoutmaster), nameof(Scoutmaster.SetCurrentTarget))]
    private static class NotSentInVain
    {
        private static bool Prefix(Scoutmaster __instance, Character setCurrentTarget, float forceForTime) =>
            HuntsAsInTheGame || setCurrentTarget != null || forceForTime > 0f || !__instance.targetForced;
    }

    /// <summary>How far he is from his target, as the host's game works it out (the others had it at 0: right beside them).</summary>
    [HarmonyPatch(typeof(Scoutmaster), nameof(Scoutmaster.DoVisuals))]
    private static class DarkerTheNearer
    {
        private static void Prefix(Scoutmaster __instance)
        {
            Character target = __instance.currentTarget;
            if (target != null && !__instance.view.IsMine && !HuntsAsInTheGame)
            {
                __instance.distanceToTarget = Vector3.Distance(__instance.character.Center, target.Center);
            }
        }
    }

    [HarmonyPatch(typeof(CharacterGrabbing), nameof(CharacterGrabbing.RPCA_GrabAttach))]
    private static class LetGoWhenGrabbed
    {
        private static void Postfix(Character ___character, PhotonView view)
        {
            Character scout = view != null ? view.GetComponent<Character>() : null;
            if (___character == null || !___character.data.isScoutmaster || scout == null || !scout.photonView.IsMine)
            {
                return;
            }
            bool held = false;
            if (scout.data.currentClimbHandle != null)
            {
                scout.refs.climbing.CancelHandle(grabWall: false);
                held = true;
            }
            if (scout.data.isRopeClimbing)
            {
                scout.refs.ropeHandling.Stop();
                held = true;
            }
            if (scout.data.isVineClimbing)
            {
                scout.refs.vineClimbing.Stop();
                held = true;
            }
            PulledOff += held ? 1 : 0;
        }
    }

    [HarmonyPatch(typeof(ClimbHandle), nameof(ClimbHandle.Interact))]
    private static class NoPitonInHisHand
    {
        private static bool Prefix(Character interactor) => MayHold(interactor);
    }

    [HarmonyPatch(typeof(RopeSegment), nameof(RopeSegment.Interact))]
    private static class NoRopeInHisHand
    {
        private static bool Prefix(Character interactor) => MayHold(interactor);
    }

    [HarmonyPatch(typeof(JungleVine), nameof(JungleVine.Interact))]
    private static class NoVineInHisHand
    {
        private static bool Prefix(Character interactor) => MayHold(interactor);
    }

    [HarmonyPatch]
    private static class ThrowEndsCleanly
    {
        private static FieldInfo owner;

        private static MethodBase TargetMethod()
        {
            MethodInfo moveNext = AccessTools.EnumeratorMoveNext(AccessTools.Method(typeof(Scoutmaster), "IThrow"));
            owner = moveNext != null ? AccessTools.Field(moveNext.DeclaringType, "<>4__this") : null;
            return owner != null ? moveNext : null;
        }

        private static bool Prepare() => TargetMethod() != null;

        /// <summary>His throw over: not throwing, a breather, and whoever he holds let go (as his throw's end does).</summary>
        private static void End(Scoutmaster scoutmaster)
        {
            scoutmaster.isThrowing = false;
            scoutmaster.chillForSeconds = 2f;
            Character him = scoutmaster.character;
            if (him != null && him.data.grabbedPlayer != null)
            {
                him.refs.grabbing.RPCA_GrabUnattach();
            }
            ThrowsEnded++;
        }

        private static bool Prefix(object __instance, ref bool __result)
        {
            if (!(owner.GetValue(__instance) is Scoutmaster scoutmaster) || scoutmaster == null || (scoutmaster.currentTarget != null && scoutmaster.character.data.grabbedPlayer != null))
            {
                return true;
            }
            // Nobody to throw (his target let go of, or the scout he held): the throw ends here.
            End(scoutmaster);
            __result = false;
            return false;
        }

        private static Exception Finalizer(object __instance, Exception __exception)
        {
            if (__exception != null && owner.GetValue(__instance) is Scoutmaster scoutmaster && scoutmaster != null)
            {
                End(scoutmaster);
                return null;
            }
            return __exception;
        }
    }

    /// <summary>Those who have let go of a scout and not reached for anybody since. (Taking back the sign itself does nothing: his movements write it anew in every step.)</summary>
    private static readonly HashSet<Scoutmaster> hasLetGo = new HashSet<Scoutmaster>();

    [HarmonyPatch(typeof(CharacterGrabbing), nameof(CharacterGrabbing.RPCA_GrabUnattach))]
    private static class HisReachIsOver
    {
        private static void Postfix(Character ___character)
        {
            if (___character != null && ___character.data.isScoutmaster && ___character.TryGetComponent(out Scoutmaster scoutmaster))
            {
                hasLetGo.RemoveWhere(gone => gone == null);
                hasLetGo.Add(scoutmaster);
            }
        }
    }

    [HarmonyPatch(typeof(CharacterGrabbing), nameof(CharacterGrabbing.RPCA_StartReaching))]
    private static class HeReachesAgain
    {
        private static void Postfix(Character ___character)
        {
            if (hasLetGo.Count > 0 && ___character != null && ___character.TryGetComponent(out Scoutmaster scoutmaster))
            {
                hasLetGo.Remove(scoutmaster);
            }
        }
    }

    /// <summary>(The pull is all the game does in this step.)</summary>
    [HarmonyPatch(typeof(Scoutmaster), nameof(Scoutmaster.FixedUpdate))]
    private static class NotDrawnAfterThem
    {
        private static bool Prefix(Scoutmaster __instance) => hasLetGo.Count == 0 || !hasLetGo.Contains(__instance);
    }

    [HarmonyPatch(typeof(Scoutmaster), "LookAt")]
    private static class SteadyFacing
    {
        private static void Prefix(Scoutmaster __instance, out float __state) => __state = __instance.character.data.lookValues.x;

        private static void Postfix(Scoutmaster __instance, Vector3 lookAtPos, float __state)
        {
            CharacterData data = __instance.character.data;
            Vector2 look = data.lookValues;
            bool rightAbove = HelperFunctions.FlatDistance(__instance.character.Head, lookAtPos) < AboveHim;
            // On the turn it is on (no long way round for others), and as it was with the scout right above him.
            look.x = rightAbove ? __state : __state + Mathf.DeltaAngle(__state, look.x);
            data.lookValues = look;
        }
    }
}
