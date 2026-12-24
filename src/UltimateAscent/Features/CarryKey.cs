using HarmonyLib;
using UltimateAscent.Core;
using UltimateAscent.Features.Fixes;
using UnityEngine;
using UnityEngine.InputSystem;

namespace UltimateAscent.Features;

/// <summary>
/// An unconscious scout is taken up on the back, and put down again, with X instead of E: a setting, on by default, each
/// player's own.
/// <para>In the game E does both, and an unconscious scout's body is in the way of what is stuck in it: with the crosshair
/// right on a needle E picked the scout up instead in 44% of looks, 15 cm beside it in some 70% (live, 32 needles one by
/// one). Now their body is no more in E's way than that of one who is awake: E finds the needle as easily as in them and
/// never picks the scout up, and X takes the scout up, also with the crosshair on a needle.</para>
/// <para>X does what E did there (the game's own carrying, by its rules and by those other mods add), so nothing changes for
/// the other players. A gamepad has no such key and no free button: on one everything is as in the game.</para>
/// </summary>
internal static class CarryKey
{
    internal const Key Button = Key.X;

    /// <summary>How far off a scout is still worth looking for (the game reaches some 3 m; True Final Ascent's giants farther).</summary>
    private const float LookWithin = 10f;

    private static readonly KeyPrompt takeUp = new KeyPrompt(Button, gui => (gui.interactPromptPrimary, gui.interactPromptText, gui.interactPromptSecondary));
    private static readonly KeyPrompt putDown = new KeyPrompt(Button, gui => (gui.itemPromptSecondary.gameObject, gui.itemPromptSecondary, gui.itemPromptDrop.gameObject));

    /// <summary>The unconscious scout X would take up now.</summary>
    private static CharacterInteractible aimed;

    /// <summary>Whom the prompts are about.</summary>
    private static CharacterInteractible offered, onBack;

    /// <summary>What the crosshair is on is being looked for: for E as every frame; as the game would, for X; for E once more, past the body.</summary>
    private static bool looking, asGame, past;

    /// <summary>X is doing what E did.</summary>
    private static bool pressed;

    private static bool On => Plugin.CarryByKey.Value && DeployKey.HasKey;

    /// <summary>E would take this scout up, or put them down: that is X's.</summary>
    private static bool Ours(CharacterInteractible body)
    {
        return On && (body.CarriedByLocalCharacter() || (!body.IsCannibal() && body.CanBeCarried()));
    }

    /// <summary>...and may be taken up now, also by the rules of other mods (asked as the game asks for E).</summary>
    private static bool CanTakeUp(CharacterInteractible body)
    {
        return Ours(body) && body.IsPrimaryInteractible(Character.localCharacter);
    }

    /// <summary>The key, read where and when the game reads its own (never while typing, in a menu or with a wheel open).</summary>
    [HarmonyPatch(typeof(CharacterInput), nameof(CharacterInput.Sample))]
    private static class ReadsKey
    {
        private static void Postfix(bool playerMovementActive)
        {
            if (playerMovementActive && Keyboard.current != null && Keyboard.current[Button].wasPressedThisFrame)
            {
                Press(Character.localCharacter);
            }
        }
    }

    private static void Press(Character scout)
    {
        if (scout == null || !scout.data.fullyConscious || Compat.Tfa.HandsTied)
        {
            return;
        }
        Character carried = scout.data.carriedPlayer;
        CharacterInteractible whom = carried != null ? carried.refs.interactible : aimed;
        if (whom == null || !Ours(whom))
        {
            return;
        }
        pressed = true;
        try
        {
            whom.Interact(scout);
        }
        finally
        {
            pressed = false;
        }
    }

    /// <summary>For E an unconscious scout is what one who is awake is: nothing to take up (and no prompt for it).</summary>
    [HarmonyPatch(typeof(CharacterInteractible), nameof(CharacterInteractible.IsPrimaryInteractible))]
    private static class NotForE
    {
        private static void Postfix(CharacterInteractible __instance, ref bool __result)
        {
            __result = __result && (asGame || !Ours(__instance));
        }
    }

    [HarmonyPatch(typeof(CharacterInteractible), nameof(CharacterInteractible.IsInteractible))]
    private static class LookedPast
    {
        private static void Postfix(CharacterInteractible __instance, ref bool __result)
        {
            __result = __result && !(past && Ours(__instance));
        }
    }

    /// <summary>E can still be on them, with something in the hands for them: it does nothing then.</summary>
    [HarmonyPatch(typeof(CharacterInteractible), nameof(CharacterInteractible.Interact))]
    private static class OnlyWithTheKey
    {
        private static bool Prefix(CharacterInteractible __instance, Character interactor)
        {
            return pressed || interactor == null || !interactor.IsLocal || !Ours(__instance);
        }
    }

    [HarmonyPatch(typeof(Interaction), nameof(Interaction.DoInteractableRaycasts))]
    private static class UnderTheCrosshair
    {
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(Interaction __instance, ref IInteractible interactableResult, float overrideDistance)
        {
            CharacterInteractible body = interactableResult as CharacterInteractible;
            if (asGame)
            {
                interactableResult = body != null && CanTakeUp(body) ? body : Near(__instance, overrideDistance);
            }
            else if (looking && !past && body != null && Ours(body))
            {
                interactableResult = PastTheBody(__instance, body);
            }
        }
    }

    /// <summary>
    /// What E gets where the game gives it an unconscious scout all the same. With something in the hands for them: what is
    /// stuck in them, if the crosshair is near it (they can still be fed or healed), or else them, for the feeding. With
    /// slot 4 chosen while carrying them (the game looks no further then): whatever it would get with another slot.
    /// </summary>
    private static IInteractible PastTheBody(Interaction interaction, CharacterInteractible body)
    {
        CharacterData mine = Character.localCharacter.data;
        Character carried = mine.carriedPlayer;
        bool onMyBack = body.CarriedByLocalCharacter();
        IInteractible other;
        past = true;
        if (onMyBack)
        {
            mine.carriedPlayer = null;
        }
        try
        {
            interaction.DoInteractableRaycasts(out other);
        }
        finally
        {
            past = false;
            mine.carriedPlayer = carried;
        }
        if (onMyBack)
        {
            return other;
        }
        if (other == null || !StuckIn(other, body.character))
        {
            return body;
        }
        TickFixes.behind = body;
        return other;
    }

    private static bool StuckIn(IInteractible thing, Character scout)
    {
        return thing switch
        {
            ThornOnMe thorn => thorn.character == scout,
            Bugfix tick => Bugfix.AllAttachedBugs.TryGetValue(tick, out Character host) && host == scout,
            Item item => item.TryGetComponent(out StickyItemComponent sticky) && sticky.stuckToCharacter == scout,
            _ => false,
        };
    }

    /// <summary>
    /// The unconscious scout nearest the crosshair within the game's look-around, where the game has something else there: a
    /// needle in them, or a thing lying by them.
    /// </summary>
    private static CharacterInteractible Near(Interaction interaction, float reach)
    {
        Transform camera = MainCamera.instance.transform;
        Vector3 eye = camera.position, forward = camera.forward;
        RaycastHit[] hits = interaction.sphereCastResults;
        int count = Physics.SphereCastNonAlloc(eye + forward * (interaction.area / 2f), interaction.area, forward, hits, reach == -1f ? interaction.distance : reach,
            HelperFunctions.AllPhysical, QueryTriggerInteraction.Collide);
        CharacterInteractible nearest = null;
        float least = float.MaxValue;
        for (int i = 0; i < count; i++)
        {
            CharacterInteractible body = hits[i].collider.GetComponentInParent<CharacterInteractible>();
            if (body == null || !CanTakeUp(body))
            {
                continue;
            }
            // (One it starts in has no point of its own.)
            Vector3 at = hits[i].distance > 0f ? hits[i].point : hits[i].collider.bounds.center;
            float angle = Vector3.Angle(at - eye, forward);
            if (angle < least && !Physics.Linecast(eye, at, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore))
            {
                least = angle;
                nearest = body;
            }
        }
        return nearest;
    }

    private static CharacterInteractible Aimed(Interaction interaction, Character local)
    {
        if (!On || local.data.carriedPlayer != null || !interaction.canInteract || !AnyoneDown(local))
        {
            return null;
        }
        asGame = true;
        try
        {
            interaction.DoInteractableRaycasts(out IInteractible found);
            return found as CharacterInteractible;
        }
        finally
        {
            asGame = false;
        }
    }

    private static bool AnyoneDown(Character local)
    {
        foreach (Character scout in Character.AllCharacters)
        {
            if (scout != null && scout != local && scout.data.fullyPassedOut && !scout.data.dead && Vector3.Distance(scout.Center, local.Center) < LookWithin)
            {
                return true;
            }
        }
        return false;
    }

    [HarmonyPatch(typeof(Interaction), nameof(Interaction.LateUpdate))]
    private static class EveryFrame
    {
        private static void Prefix()
        {
            looking = true;
        }

        [HarmonyPriority(Priority.Last)]
        private static void Postfix(Interaction __instance)
        {
            looking = false;
            Character local = Character.localCharacter;
            aimed = local != null ? Aimed(__instance, local) : null;
            Character carried = On && local != null ? local.data.carriedPlayer : null;
            Show(takeUp, aimed, ref offered);
            Show(putDown, carried != null ? carried.refs.interactible : null, ref onBack);
        }
    }

    /// <summary>In the game's own words ("carry" or "drop" with the scout's name), asked for only when it is another scout.</summary>
    private static void Show(KeyPrompt prompt, CharacterInteractible whom, ref CharacterInteractible shown)
    {
        // (The very same: one who has left the game is no longer there, which Unity's own comparison takes for nobody.)
        if (!ReferenceEquals(whom, shown) || (whom != null && !prompt.Shown))
        {
            shown = whom;
            prompt.Show(whom != null ? whom.GetInteractionText() : null);
        }
    }
}
