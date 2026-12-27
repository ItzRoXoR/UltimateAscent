using HarmonyLib;
using UltimateAscent.Core;
using UnityEngine;

namespace UltimateAscent.Features;

/// <summary>
/// Ascent 17: a tick, one's own or a teammate's, is pulled off as a thorn is, by holding the key (the game: a press), and
/// each time the key was held to the end it comes off only every other time, by chance. If it does not, the key has to be let
/// go and held again. The game's own way of holding a key on something does the rest: its ring fills, and letting go or
/// looking away starts it over (<see cref="Fixes.TickFixes"/> keeps to the tick it was begun on).
/// </summary>
internal static class A17_TickPull
{
    internal const float HoldSeconds = 2f;

    /// <summary>How often a tick comes off once the key was held to the end.</summary>
    internal const float Chance = 0.5f;

    /// <summary>The tick the key is held on, if it is one.</summary>
    internal static Bugfix Held(Interaction hand) => hand.currentHeldInteractible is Grip grip && grip.Tick != null ? grip.Tick : null;

    private static bool ComesOff() => Random.value < Chance;

    /// <summary>
    /// A tick as something to hold the key on. Only the key itself deals with this: for the prompt, for what the crosshair is
    /// on and for other mods it stays the tick.
    /// </summary>
    private sealed class Grip : IInteractibleConstant
    {
        internal readonly Bugfix Tick;

        internal Grip(Bugfix tick)
        {
            Tick = tick;
        }

        public bool holdOnFinish => false;

        public bool IsConstantlyInteractable(Character interactor) => true;

        public float GetInteractTime(Character interactor) => HoldSeconds;

        public void Interact_CastFinished(Character interactor)
        {
            if (Tick != null && ComesOff())
            {
                Tick.Interact(interactor);
            }
        }

        // The key pressed, let go, or taken off it.
        public void Interact(Character interactor)
        {
        }

        public void CancelCast(Character interactor)
        {
        }

        public void ReleaseInteract(Character interactor)
        {
        }

        public void HoverEnter()
        {
        }

        public void HoverExit()
        {
        }

        public bool IsInteractible(Character interactor) => Tick != null && Tick.IsInteractible(interactor);

        public Vector3 Center() => Tick.Center();

        public Transform GetTransform() => Tick.GetTransform();

        public string GetInteractionText() => Tick.GetInteractionText();

        public string GetName() => Tick.GetName();
    }

    [HarmonyPatch(typeof(Interaction), nameof(Interaction.DoInteraction))]
    private static class HeldNotPressed
    {
        private static void Prefix(Interaction __instance, ref IInteractible interactable)
        {
            if (interactable is Bugfix tick && Rules.Enabled(Lvl.Hazards))
            {
                interactable = __instance.currentHeldInteractible is Grip held && held.Tick == tick ? held : new Grip(tick);
            }
        }
    }

    /// <summary>
    /// Knocked out with the key held (the ticks go on biting meanwhile), the scout lets go. The game would leave the ring on
    /// the screen as if it had to be held on, and an unconscious scout who holds this key gives up: dead within 3 s.
    /// </summary>
    [HarmonyPatch(typeof(Interaction), nameof(Interaction.LateUpdate))]
    private static class LetsGo
    {
        private static void Postfix(Interaction __instance)
        {
            if (__instance.bestInteractable == null && __instance.currentHeldInteractible is Grip grip)
            {
                __instance.CancelHeldInteract(grip);
            }
        }
    }
}
