using System;
using System.Linq;
using HarmonyLib;
using Peak.Network;
using Portningsbolaget.Platforms;
using UltimateAscent.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace UltimateAscent.Features;

/// <summary>
/// The logos at the game's start. The title is ready behind them long before they are over, but it had to wait until the last echo
/// of their sound had died away, three seconds after the last of them had gone; and only then the game began to connect, with the
/// title's menu kept back for four seconds more. With "Faster Loading" on the title comes as soon as nothing is to be seen or heard
/// of the logos, and the connection is made while they are on. So is what the mod has to get ready anyway (see
/// <see cref="LatePatches"/>, <see cref="WarmUp"/>).
/// </summary>
internal static class Logos
{
    /// <summary>From here on (s) their sound is an echo too faint to be heard: 60 dB below its loudest and less.</summary>
    private const float SoundEnds = 8.75f;

    /// <summary>Until then (s) their film is black, and there is no sound yet.</summary>
    private const float FilmBegins = 0.35f;

    /// <summary>So much of a frame (ms) may be taken: before there is anything to be seen, while something moves, and afterwards.</summary>
    internal const double Before = 30.0, Moving = 7.0, Afterwards = 60.0;

    private static Pretitle pretitle;
    private static Animator film;
    private static AudioSource sound;

    /// <summary>The connection was tried while they were on; it was begun, and the title's own attempt is still to come.</summary>
    private static bool tried, connecting;

    /// <summary>The title may come, as far as they are concerned: they are over, or were skipped.</summary>
    private static bool done;

    internal static bool On => pretitle != null;

    /// <summary>Something is still to be seen of them.</summary>
    internal static bool Move => On && !FilmOver;

    /// <summary>What of a frame (ms) may be taken now.</summary>
    internal static double Share => FilmOver ? Afterwards : film != null && FilmAt < FilmBegins ? Before : Moving;

    /// <summary>So long (s) nothing moves any more, until the title comes. 0 while something does.</summary>
    internal static float StillFor => FilmOver && sound != null && sound.isPlaying ? Mathf.Max(0f, SoundEnds - sound.time) : 0f;

    private static float FilmAt
    {
        get
        {
            AnimatorStateInfo now = film.GetCurrentAnimatorStateInfo(0);
            return now.normalizedTime * now.length;
        }
    }

    private static bool FilmOver => film != null && film.GetCurrentAnimatorStateInfo(0).normalizedTime >= 1f;

    /// <summary>Nothing to be seen or heard of them any more. (If they are not what they were, the game's own time counts.)</summary>
    private static bool Over => FilmOver && sound != null && (!sound.isPlaying || sound.time >= SoundEnds);

    [HarmonyPatch(typeof(Pretitle), nameof(Pretitle.Start))]
    private static class Begin
    {
        private static void Prefix(Pretitle __instance)
        {
            pretitle = __instance;
            done = false;
            film = __instance.GetComponentsInChildren<Animator>().FirstOrDefault(each => each.isActiveAndEnabled && each.runtimeAnimatorController != null);
            sound = __instance.GetComponentsInChildren<AudioSource>(true).FirstOrDefault(each => each.clip != null);
            if (Plugin.SkipIntro.Value)
            {
                __instance.loadWait = 0f;
            }
        }
    }

    /// <summary>The game looks each frame whether the title may come. (Its steps are hooked: the function they come from is so short that it may be written into the one that calls it.)</summary>
    [HarmonyPatch(typeof(Pretitle), nameof(Pretitle.PreloadScene), MethodType.Enumerator)]
    private static class End
    {
        private static void Prefix()
        {
            if (pretitle == null)
            {
                return;
            }
            if (!tried && pretitle.platformInitialised && !SigningIn)
            {
                tried = true;
                Connect();
            }
            if (Plugin.FasterLoading.Value)
            {
                done |= Over || pretitle.allowedToSwitch;
                if (done && LatePatches.Busy && !FilmOver)
                {
                    Skip();
                }
                // (What is left of the mod's own work comes first, but in many frames: without them the connection stands still too.)
                pretitle.allowedToSwitch = done && !LatePatches.Busy;
            }
            if (pretitle.allowedToSwitch && pretitle.platformInitialised)
            {
                LatePatches.Finish();
            }
        }

        /// <summary>To where nothing is to be seen or heard of them any more: the empty page they end with.</summary>
        private static void Skip()
        {
            if (film != null)
            {
                film.Play(film.GetCurrentAnimatorStateInfo(0).fullPathHash, 0, 1f);
            }
            if (sound != null)
            {
                sound.mute = true;
            }
        }
    }

    /// <summary>
    /// The game signs in to its accounts as it starts, and once more as it connects: for that it asks Steam for a ticket each time.
    /// Until the first one has come it must not ask for the second, or neither of them comes.
    /// </summary>
    private static bool SigningIn => UserManager.s_platformIdentityProvider is SteamIdentityProvider steam && steam.m_tokenTask != null && !steam.m_tokenTask.Task.IsCompleted;

    /// <summary>
    /// (Not if the game was started by an invitation: the title takes that up as soon as the game is connected, and has to be there
    /// for it.)
    /// </summary>
    private static void Connect()
    {
        if (!Plugin.FasterLoading.Value || NetworkingUtilities.IsConnectedToNetwork || NetworkingUtilities.ConnectingToNetwork
            || Environment.GetCommandLineArgs().Any(word => word.Equals("+connect_lobby", StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }
        try
        {
            connecting = NetworkingUtilities.ConnectToNetwork();
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"Connecting while the logos are on failed, the title does it: {ex.Message}");
        }
    }

    /// <summary>The title connects, too: only if that has not worked out.</summary>
    [HarmonyPatch(typeof(NetworkingUtilities), nameof(NetworkingUtilities.ConnectToNetwork))]
    private static class NotTwice
    {
        private static bool Prefix(ref bool __result)
        {
            if (!connecting)
            {
                return true;
            }
            connecting = false;
            if (NetworkingUtilities.IsConnectedToNetwork || NetworkingUtilities.ConnectingToNetwork)
            {
                __result = true;
                return false;
            }
            // (Or the title would say at once that it had failed, before it has tried itself.)
            NetworkingUtilities.FailedToAuth = false;
            return true;
        }
    }

    /// <summary>An invitation that comes while the logos are on waits for the title, as ever: it looks for one as it comes.</summary>
    [HarmonyPatch(typeof(GameBooter), nameof(GameBooter.CheckForInviteAndJoinWhenReady))]
    private static class InvitedMeanwhile
    {
        private static bool Prefix() => SceneManager.GetActiveScene().name != MainMenu.BootSceneName || !NetCode.Session.IsConnectedAndReady;
    }
}
