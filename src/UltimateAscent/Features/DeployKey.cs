using ExitGames.Client.Photon;
using HarmonyLib;
using Photon.Pun;
using Photon.Realtime;
using UltimateAscent.Core;
using UnityEngine;
using Zorro.ControllerSupport;
using Zorro.Core;

namespace UltimateAscent.Features;

/// <summary>
/// The Glider and the Auto-Parachute opened with a key, C unless the player changes it (<see cref="OwnKeys"/>), instead of
/// by themselves: a setting for each, the Glider's on by default and the Auto-Parachute's off, each player's own.
/// <para>The Glider: held, it is folded and does nothing at all in the air (no slower fall, no push forward, no
/// stamina used, the scout may sprint). Its key opens it, in the air or before stepping off, and it glides as in the game;
/// the key again folds it, and so do landing and putting it away. Every glide takes a press of its own.</para>
/// <para>The Auto-Parachute: it no longer opens by itself; its key in the air opens it, for the same charges
/// (see <see cref="AutoParachute"/>).</para>
/// <para>In True Final Ascent's water (its lagoon's, its flood's) neither opens, and going into it folds the Glider: TFA has
/// no gliding there.</para>
/// <para>While they share a key it is always the Glider's with the Glider in the hands, also with the parachute on the back.
/// With a key of its own the parachute opens then too, and folds the Glider: nobody glides under a canopy. C is free in the
/// game (F would be True Final Ascent's kick and flashlight). A gamepad has no such key and no free button: on one
/// both keep opening by themselves.</para>
/// </summary>
internal static class DeployKey
{
    /// <summary>
    /// Each player's own state, for the others: whether the Glider in their hands is open. Not there while theirs opens by
    /// itself (the setting off, a gamepad, an older version of the mod or none): then it glides as in the game.
    /// </summary>
    internal const string OpenKey = Net.Prefix + "glider";

    /// <summary>The prompt's word while it is open (before that the game's own "open").</summary>
    internal const string FoldPrompt = "FOLD";
    private const string OpenPrompt = "OPEN";

    /// <summary>
    /// After a flight, on the ground for this long is a landing and folds the Glider; a shorter touch (a ledge brushed in
    /// passing) does not. Opened on the ground, a flight is this long in the air: a bump on the way to the edge is none.
    /// </summary>
    internal const float LandingSeconds = 0.2f;
    internal const float FlightSeconds = 0.5f;

    /// <summary>The Glider in the local scout's hands that they opened, and whether they have flown with it since.</summary>
    private static Glider opened;
    private static bool flown;

    private static object shared;
    private static Room sharedIn;

    /// <summary>At the keyboard: a gamepad has none of the mod's own keys.</summary>
    internal static bool HasKey => InputHandler.GetCurrentUsedInputScheme() != InputScheme.Gamepad;

    /// <summary>The local scout's Glider waits for the key.</summary>
    internal static bool ForGlider => Plugin.GliderByKey.Value && HasKey;

    /// <summary>The local scout's Auto-Parachute waits for the key.</summary>
    internal static bool ForParachute => Plugin.ParachuteByKey.Value && HasKey;

    internal static Glider Held(Character scout)
    {
        Item item = scout != null ? scout.data.currentItem : null;
        return item != null && item.TryGetComponent(out Glider glider) ? glider : null;
    }

    /// <summary>This scout is gliding right now (as this game sees it).</summary>
    internal static bool Gliding(Character scout)
    {
        Glider glider = Held(scout);
        return glider != null && glider._gliding;
    }

    /// <summary>The key, read where and when the game reads its own (never while typing, in a menu or with a wheel open).</summary>
    [HarmonyPatch(typeof(CharacterInput), nameof(CharacterInput.Sample))]
    private static class ReadsKey
    {
        private static void Postfix(bool playerMovementActive)
        {
            bool glider = OwnKeys.Glider.Pressed, parachute = OwnKeys.Parachute.Pressed;
            if (playerMovementActive && (glider || parachute))
            {
                Press(Character.localCharacter, glider, parachute);
            }
        }
    }

    private static void Press(Character scout, bool forGlider, bool forParachute)
    {
        if (scout == null || !scout.data.fullyConscious || Compat.Tfa.HandsTied || Compat.Tfa.UnderWater(scout.Center))
        {
            return;
        }
        Glider glider = Held(scout);
        if (forGlider && glider != null && ForGlider)
        {
            if (glider == opened)
            {
                Fold();
            }
            else
            {
                opened = glider;
            }
            flown = !scout.data.isGrounded;
        }
        else if (forParachute && ForParachute && AutoParachute.OpenNow(scout) && opened != null)
        {
            Fold();
        }
    }

    private static void Fold()
    {
        // Opened again in the same flight, it takes the extra stamina the game takes for one put away and pulled out in the air.
        opened._usedExtraOpeningCost = false;
        opened = null;
    }

    internal static void Tick()
    {
        Character scout = Character.localCharacter;
        if (opened != null)
        {
            CharacterData data = scout != null ? scout.data : null;
            flown |= data != null && !data.isGrounded && data.sinceGrounded >= FlightSeconds;
            if (data == null || !ForGlider || Held(scout) != opened || !data.fullyConscious || (flown && data.isGrounded && data.groundedFor >= LandingSeconds)
                || Compat.Tfa.UnderWater(scout.Center))
            {
                opened = null;
            }
        }
        Share();
        ShowPrompt(scout);
    }

    /// <summary>
    /// Tells the others when it changes. Kept here and not compared with the player's property, which holds the old state
    /// until the server has answered: a Glider opened and folded faster than that would stay open for them.
    /// </summary>
    private static void Share()
    {
        Room room = PhotonNetwork.InRoom ? PhotonNetwork.CurrentRoom : null;
        if (room == null || PhotonNetwork.LocalPlayer == null)
        {
            return;
        }
        object state = ForGlider ? opened != null : null;
        if (room == sharedIn && Equals(state, shared))
        {
            return;
        }
        sharedIn = room;
        shared = state;
        if (state != null || PhotonNetwork.LocalPlayer.CustomProperties.ContainsKey(OpenKey))
        {
            PhotonNetwork.LocalPlayer.SetCustomProperties(new Hashtable { [OpenKey] = state });
        }
    }

    /// <summary>Whether this player's Glider waits folded for their key, by what their game told the others.</summary>
    internal static bool ToldFolded(Photon.Realtime.Player player)
    {
        return player != null && player.CustomProperties.TryGetValue(OpenKey, out object state) && state is bool open && !open;
    }

    private static bool Folded(Glider glider, Character holder)
    {
        return holder.IsLocal ? ForGlider && glider != opened : holder.photonView != null && ToldFolded(holder.photonView.Owner);
    }

    /// <summary>
    /// A folded Glider in the air: none of the game's gliding, for its holder's game and for everyone who sees them (each
    /// game moves every gliding scout itself, and plays their trails and wind). On the ground the game's step runs as it is.
    /// </summary>
    [HarmonyPatch(typeof(Glider), nameof(Glider.FixedUpdate))]
    private static class FoldedInTheAir
    {
        private static bool Prefix(Glider __instance)
        {
            Item item = __instance.item;
            Character holder = item != null ? item.holderCharacter : null;
            if (holder == null || !holder.data.fullyConscious || holder.data.isGrounded || !Folded(__instance, holder))
            {
                return true;
            }
            __instance._gliding = false;
            item.blocksSprint = false;
            // The fall is no part of the distance glided (the game's badge).
            __instance.previousPosition = __instance.transform.position;
            __instance.sfxLoop.SetActive(false);
            return false;
        }
    }

    /// <summary>
    /// Falling with a folded Glider, it is held nose down: the game's own way to hold one that does not carry its scout
    /// (out of stamina). Not in a mere hop.
    /// </summary>
    [HarmonyPatch(typeof(CharacterRagdoll), nameof(CharacterRagdoll.SaveAdditionalTransformPositions))]
    private static class HeldNoseDown
    {
        private static void Postfix(CharacterRagdoll __instance)
        {
            Character holder = __instance.character;
            if (holder == null || holder.data.isGrounded || holder.data.sinceGrounded < FlightSeconds || !holder.data.fullyConscious)
            {
                return;
            }
            Glider glider = Held(holder);
            if (glider != null && Folded(glider, holder))
            {
                Vector3 forward = holder.data.lookDirection;
                forward.y = 0f;
                forward = forward.normalized;
                forward.y = -1.5f;
                holder.refs.animationItemTransform.rotation = Quaternion.LookRotation(forward);
            }
        }
    }

    /// <summary>With the Glider in the hands its prompts tell the key too: "open", and once it is open "fold".</summary>
    private static readonly KeyPrompt prompt = new KeyPrompt(OwnKeys.Glider, gui => (gui.itemPromptSecondary.gameObject, gui.itemPromptSecondary, gui.itemPromptDrop.gameObject));

    private static void ShowPrompt(Character scout)
    {
        bool shown = scout != null && scout == Character.observedCharacter && Held(scout) != null && ForGlider && !Compat.Tfa.UnderWater(scout.Center);
        prompt.Show(shown ? LocalizedText.GetText(opened != null ? FoldPrompt : OpenPrompt) : null);
    }
}
