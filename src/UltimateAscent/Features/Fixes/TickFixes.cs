using System.Collections.Generic;
using HarmonyLib;
using UltimateAscent.Core;
using UnityEngine;

namespace UltimateAscent.Features.Fixes;

/// <summary>
/// Ticks are easy to take hold of, on every ascent. The game lets a tick be pulled off only with the crosshair within 2
/// degrees of its middle (3.5 cm at arm's length, however big it is; 17 degrees with nobody else in the run), and its
/// wide look-around for things near the crosshair misses whatever is within half a metre of the eyes: a tick on the
/// scout's own chest or arm had to be hit dead on, one on their back could not be aimed at at all.
/// <para>Now the crosshair only has to pass near the tick (<see cref="Reach"/> on another scout, <see cref="OwnReach"/> on
/// oneself), and looking steeply down (or up, for the ones above the waist) finds any tick on oneself, as the game does
/// with a cactus stuck to one. Other things keep their place: an item (but for a tick pulled off before) or a knocked-out
/// scout to pick up gives way only to a tick right under the crosshair (<see cref="Core"/>), and a scout can be fed or
/// healed with a tick in the way. (A knocked-out scout who is picked up with a key of their own, <see cref="CarryKey"/>, is
/// in no tick's way.)</para>
/// </summary>
internal static class TickFixes
{
    /// <summary>How far past a tick's middle the crosshair may pass, in metres: on another scout, and on oneself.</summary>
    internal const float Reach = 0.3f;
    internal const float OwnReach = 0.45f;

    /// <summary>
    /// This near the crosshair the tick comes before what else is there; never farther off than the angle, and no more for a
    /// grown one (a knocked-out scout covered in them could hardly be picked up).
    /// </summary>
    internal const float Core = 0.15f;
    private const float CoreAngle = 15f;

    /// <summary>One's own tick is looked for at most this far off the crosshair...</summary>
    private const float OwnAngle = 60f;

    /// <summary>...unless one looks down or up, within this of straight: then any is found (looking up, the ones above the waist).</summary>
    private const float SteepDown = 40f;
    private const float SteepUp = 25f;

    /// <summary>The biggest a tick counts as (its half width, in metres).</summary>
    private const float MostSize = 0.35f;

    /// <summary>A tick pulled off is gone once its owner's game has heard of it: until then it cannot be pulled off again (that gave a second one).</summary>
    private const float PulledSeconds = 2f;

    /// <summary>Off: the game's own way (for the tests, to compare).</summary>
    internal static bool Wide = true;

    private enum Aim { Core, Near, Steep }

    private static readonly Dictionary<Bugfix, float> pulled = new Dictionary<Bugfix, float>();

    /// <summary>
    /// The scout the crosshair is on as well, with something in the hands for them, while what is stuck in them is what it
    /// picks: a tick, or a needle in an unconscious one (<see cref="CarryKey"/>).
    /// </summary>
    internal static CharacterInteractible behind;
    private static CharacterInteractible shownBehind;

    internal static void Reset()
    {
        pulled.Clear();
        behind = shownBehind = null;
    }

    private static bool On => Plugin.Ready && Wide;

    private static bool Pulled(Bugfix tick) => pulled.TryGetValue(tick, out float at) && Time.time - at < PulledSeconds;

    /// <summary>Half the tick's width as it is now (it grows).</summary>
    private static float Size(Bugfix tick)
    {
        Collider body = tick.GetComponentInChildren<Collider>();
        if (body == null)
        {
            return 0f;
        }
        Vector3 half = body.bounds.extents;
        return Mathf.Min(Mathf.Max(half.x, half.y, half.z), MostSize);
    }

    /// <summary>The tick the crosshair means, if any (others' within the scout's reach); with one given, only whether it can still mean that one.</summary>
    private static Bugfix Aimed(float reach, Character local, Bugfix only, out Aim best, out float bestAngle)
    {
        best = Aim.Steep;
        bestAngle = float.MaxValue;
        Bugfix aimed = null;
        Transform camera = MainCamera.instance.transform;
        Vector3 eye = camera.position;
        Vector3 forward = camera.forward;
        bool down = Vector3.Angle(forward, Vector3.down) <= SteepDown;
        bool up = Vector3.Angle(forward, Vector3.up) <= SteepUp;
        foreach (KeyValuePair<Bugfix, Character> pair in Bugfix.AllAttachedBugs)
        {
            Bugfix tick = pair.Key;
            Character scout = pair.Value;
            if (tick == null || scout == null || scout.data.dead || Pulled(tick) || (only != null && tick != only))
            {
                continue;
            }
            bool mine = scout == local;
            Vector3 at = tick.transform.position;
            Vector3 to = at - eye;
            float size = Size(tick);
            float angle = Vector3.Angle(to, forward);
            if (!mine && (angle >= 90f || to.magnitude > reach + size))
            {
                continue;
            }
            float past = Vector3.Cross(forward, to).magnitude;
            Aim aim;
            if (past <= Core && angle <= CoreAngle)
            {
                aim = Aim.Core;
            }
            else if (past <= Mathf.Max(mine ? OwnReach : Reach, size + Core) && (!mine || angle <= OwnAngle))
            {
                aim = Aim.Near;
            }
            else if (mine && (down || (up && at.y >= local.Center.y)))
            {
                aim = Aim.Steep;
            }
            else
            {
                continue;
            }
            if (aimed != null && (aim > best || (aim == best && angle >= bestAngle)))
            {
                continue;
            }
            // On another scout it must be in sight: the tick, or the part it sits on (pressed against a wall the tick is in it).
            if (!mine && Blocked(eye, at) && (tick.leg == null || Blocked(eye, tick.leg.position)))
            {
                continue;
            }
            aimed = tick;
            best = aim;
            bestAngle = angle;
        }
        return aimed;
    }

    private static bool Blocked(Vector3 from, Vector3 to) => Physics.Linecast(from, to, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore);

    /// <summary>What the crosshair is on (only as the game looks for it every frame; items with a range of their own ask for it too).</summary>
    [HarmonyPatch(typeof(Interaction), nameof(Interaction.DoInteractableRaycasts))]
    private static class NearTheCrosshair
    {
        /// <summary>First of all: True Final Ascent puts its own reach in here for a scout it has made smaller or bigger.</summary>
        [HarmonyPriority(Priority.First)]
        private static void Prefix(float overrideDistance, out bool __state)
        {
            __state = overrideDistance == -1f;
        }

        private static void Postfix(Interaction __instance, ref IInteractible interactableResult, float overrideDistance, bool ignoreInteractable, bool __state)
        {
            if (!__state || ignoreInteractable)
            {
                return;
            }
            behind = null;
            if (!On || Bugfix.AllAttachedBugs.Count == 0)
            {
                return;
            }
            if (interactableResult is Bugfix seen && Pulled(seen))
            {
                interactableResult = null;
            }
            Character local = Character.localCharacter;
            CharacterInteractible scout = interactableResult as CharacterInteractible;
            // Whom one carries, and what one is holding the key on, stay what they are.
            if ((scout != null && scout.character == local.data.carriedPlayer)
                || (interactableResult != null && interactableResult == __instance.currentHeldInteractible))
            {
                return;
            }
            float reach = (overrideDistance == -1f ? __instance.distance : overrideDistance) + __instance.area;
            // The tick the key is held on (from ascent 17 pulling one off takes a while) stays it for as long as the crosshair
            // can mean it: the scout sways, and the one next to it, or an item beyond it, would have the key held anew.
            Aim aim = Aim.Steep;
            float angle = 0f;
            Bugfix held = A17_TickPull.Held(__instance);
            Bugfix tick = held != null ? Aimed(reach, local, held, out aim, out angle) : null;
            bool holding = tick != null;
            if (!holding)
            {
                tick = Aimed(reach, local, null, out aim, out angle);
            }
            if (tick == null)
            {
                return;
            }
            if (scout != null)
            {
                // (Theirs only where the key would do something to them.)
                if (!holding && aim != Aim.Core && scout.IsPrimaryInteractible(local))
                {
                    return;
                }
                if (scout.IsSecondaryInteractible(local))
                {
                    behind = scout;
                }
            }
            // (A tick already pulled off lies at one's feet if there was no pocket for it: those still biting come first.)
            else if (!holding && interactableResult != null && !(interactableResult is Bugfix) && !A14_WorseItems.Ticks.IsTick(interactableResult as Item))
            {
                Transform camera = MainCamera.instance.transform;
                if (aim != Aim.Core || angle >= Vector3.Angle(interactableResult.Center() - camera.position, camera.forward))
                {
                    return;
                }
            }
            interactableResult = tick;
        }
    }

    private static bool InTheWay(IInteractible thing) => thing != null && !(thing is CharacterInteractible);

    /// <summary>Feeding and healing go by the scout the crosshair is on: the tick (or needle) in the way does not change that.</summary>
    [HarmonyPatch(typeof(Interaction), nameof(Interaction.LateUpdate))]
    private static class FeedPastTheTick
    {
        private static void Prefix()
        {
            behind = null;
        }

        private static void Postfix(Interaction __instance)
        {
            CharacterInteractible scout = InTheWay(__instance.bestInteractable) ? behind : null;
            if (scout != null)
            {
                __instance.bestCharacter = scout;
            }
            if (scout != shownBehind)
            {
                shownBehind = scout;
                GUIManager gui = GUIManager.instance;
                if (gui != null && InTheWay(gui.currentInteractable))
                {
                    gui.RefreshInteractablePrompt();
                }
            }
        }
    }

    /// <summary>...and both prompts show: the tick's (or needle's), and the one for what is in the hands.</summary>
    [HarmonyPatch(typeof(GUIManager), nameof(GUIManager.RefreshInteractablePrompt))]
    private static class BothPrompts
    {
        private static void Postfix(GUIManager __instance)
        {
            if (shownBehind != null && InTheWay(__instance.currentInteractable))
            {
                __instance.interactPromptSecondary.SetActive(true);
                __instance.secondaryInteractPromptText.text = shownBehind.GetSecondaryInteractionText();
            }
        }
    }

    [HarmonyPatch(typeof(Bugfix), nameof(Bugfix.Interact))]
    private static class PulledOnce
    {
        private static bool Prefix(Bugfix __instance)
        {
            if (Pulled(__instance))
            {
                return false;
            }
            pulled[__instance] = Time.time;
            return true;
        }
    }
}
