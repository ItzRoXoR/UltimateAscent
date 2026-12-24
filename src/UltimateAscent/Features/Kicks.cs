using System.Collections;
using System.Linq;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UnityEngine;

namespace UltimateAscent.Features;

/// <summary>
/// The game's kick (the reach button with empty hands, in a run with Helping Hand set to Kick) lands on the mod's small
/// mobs too: a snake is knocked back and stunned (as by a Stick, see <see cref="Snakes"/>), a crab goes flying and
/// tumbles before it gets back on its legs (see <see cref="BeachCrab.RPC_CrabKicked"/>).
/// </summary>
internal static class Kicks
{
    /// <summary>A little further than the kick reaches a scout, whose middle it is measured to: a small mob lies on the ground, lower than that.</summary>
    private const float ExtraReach = 0.5f;

    /// <summary>A mob this near on the level lies at the kicker's feet, whichever way they look; one this far above their middle is out of a foot's reach.</summary>
    private const float AtFeet = 0.3f;
    private const float FootHigh = 0.5f;

    [HarmonyPatch(typeof(CharacterGrabbing), nameof(CharacterGrabbing.KickCast))]
    private static class Kicked
    {
        private static void Postfix(CharacterGrabbing __instance)
        {
            Character kicker = __instance.character;
            if (kicker != null && kicker.IsLocal)
            {
                __instance.StartCoroutine(Land(__instance, kicker));
            }
        }
    }

    /// <summary>The kick landing, on the kicker's own game, when the game's does.</summary>
    private static IEnumerator Land(CharacterGrabbing kick, Character kicker)
    {
        yield return new WaitForSeconds(kick.kickDelay);
        if (kicker == null || kicker.data.dead)
        {
            yield break;
        }
        Vector3 from = kicker.Center;
        Vector3 look = kicker.data.lookDirection;
        foreach (Snake snake in Snakes.All.ToList())
        {
            // Any part of it: the head, or a point along its body.
            if (snake != null && snake.Parts().Any(part => Reaches(kick, from, look, part)))
            {
                Snakes.Hit(snake, kick.kickRagdollTime, look, kicker);
            }
        }
        foreach (BeachCrab crab in WholeMap.Networked<BeachCrab>())
        {
            if (crab.Kickable && Reaches(kick, from, look, crab.transform.position))
            {
                Vector3 away = Vector3.ProjectOnPlane(look, Vector3.up).normalized;
                crab.photonView.RPC(nameof(BeachCrab.RPC_CrabKicked), RpcTarget.All, away);
            }
        }
    }

    /// <summary>
    /// Whether a kick reaches something on the ground: within its reach, and its aim on the level (up or down does not
    /// count: a small mob right before the kicker lies far below where they look).
    /// </summary>
    internal static bool Reaches(CharacterGrabbing kick, Vector3 from, Vector3 look, Vector3 at)
    {
        Vector3 to = at - from;
        Vector3 level = Vector3.ProjectOnPlane(to, Vector3.up);
        return to.magnitude <= kick.kickDistance + ExtraReach && to.y <= FootHigh
            && (level.magnitude <= AtFeet || Vector3.Angle(Vector3.ProjectOnPlane(look, Vector3.up), level) <= kick.kickAngle);
    }
}
