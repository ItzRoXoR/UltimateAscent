using System;
using System.Diagnostics;
using HarmonyLib;
using UltimateAscent.Core;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Scripting;

namespace UltimateAscent.Features;

/// <summary>
/// The engine cleans up the game's memory in one go: everything stands still for an eighth to a fifth of a second, and it begins by
/// itself about once a minute, in the middle of whatever is going on (the game is built so that it cannot be done in slices).
/// With "Smoother Game" on it no longer begins by itself while a scout is about: the cleanup comes before the climb is to be
/// seen, in the pause menu, while the scout is passed out, or while it stands still and nobody touches anything (best of all in
/// the fog round a campfire just lit; not right before a chest just opened, whose items are still tumbling out). Only when the
/// memory that is set aside for it is nearly full does it come in the middle of things, as it always did. The logos at the game's
/// start, behind which much is got ready, have it once nothing of them moves any more.
/// </summary>
internal static class QuietCleanup
{
    /// <summary>So much has to have gathered (MB) for a cleanup while nothing moves, and while others can still be watched.</summary>
    private const float Worthwhile = 24f, WorthwhileWatching = 60f;

    /// <summary>
    /// At least so much may gather (MB) before one comes in the middle of things; and what is set aside for the game's memory
    /// may grow by this much at most in the meantime.
    /// </summary>
    private const float RoomAtLeast = 96f, GrowthAtMost = 64f;

    /// <summary>What is set aside may grow by this much (MB) while the logos move: a climb needs more anyway.</summary>
    private const float LogosAtMost = 192f;

    private const float LookEvery = 0.25f, StillFor = 1.2f, StillForWhenFull = 0.35f;

    /// <summary>So long after a chest was opened this near the scout (s, m) standing still is watching.</summary>
    private const float ChestSettles = 4f, ChestNear = 12f;

    private static float chestAt = -100f;

    /// <summary>With the next part of the map all there the fog round the campfire goes, and is as good as closed so long still (s).</summary>
    private const float FogStays = 3f;

    /// <summary>The engine has been told to leave the cleaning to this mod; and this mod is at it.</summary>
    private static bool ours, cleaning;

    private static float nextLook, used, usedWhenClean, reserved, reservedWhenClean;
    private static int cleanups = -1;
    private static float stillSince = -1f, hiddenSince = -1f;

    /// <summary>The loading screen's opening that was cleaned up for (see <see cref="WarmUp.ClosedUntil"/>), and how long before one that is done (s).</summary>
    private static float cleanedBefore = -1f;
    private const float BeforeItOpens = 0.4f;

    /// <summary>For the tests: how many cleanups this mod has made, when the last one came and what it took.</summary>
    internal static int Made { get; private set; }
    internal static string LastMoment { get; private set; } = "";
    internal static double LastMilliseconds { get; private set; }

    /// <summary>For the tests: cleanups that began by themselves, or by somebody else, since the scout came.</summary>
    internal static int Others { get; private set; }

    internal static void Tick()
    {
        try
        {
            if (!Plugin.SmootherGame.Value || !Look())
            {
                GiveBack();
            }
        }
        catch (Exception)
        {
            // Never leave the memory without anyone who cleans it up.
            GiveBack();
            throw;
        }
    }

    /// <summary>The engine cleans up by itself again.</summary>
    internal static void GiveBack()
    {
        if (ours)
        {
            ours = false;
            GarbageCollector.GCMode = GarbageCollector.Mode.Enabled;
        }
    }

    /// <summary>One look at the moment and the memory; false if the engine is to see to it (no scout yet, or a scene is being loaded).</summary>
    private static bool Look()
    {
        if (Logos.On)
        {
            return Logos.Move && WhileTheLogosMove();
        }
        Character me = Character.localCharacter;
        float now = Time.unscaledTime, unseen = WarmUp.UnseenFor;
        if (LoadingScreenHandler.loading || unseen > 0f)
        {
            // Loading makes most of the garbage there is; for a while after the scout has come there is still nothing to be seen:
            // right before the screen opens, or, if there was no time for it then, before the scout's eyes do.
            stillSince = hiddenSince = -1f;
            float closed = WarmUp.ClosedFor;
            if (cleanedBefore != WarmUp.ClosedUntil && (closed > 0f ? closed < BeforeItOpens : unseen > 0f && unseen < BeforeItOpens))
            {
                cleanedBefore = WarmUp.ClosedUntil;
                Clean("before the climb is to be seen");
            }
            return false;
        }
        if (me == null)
        {
            return false;
        }
        if (!ours && !Take())
        {
            return false;
        }
        stillSince = !Still(me) ? -1f : stillSince < 0f ? now : stillSince;
        hiddenSince = !Hidden(me) ? -1f : hiddenSince < 0f ? now : hiddenSince;
        if (now < nextLook)
        {
            return true;
        }
        nextLook = now + LookEvery;
        if (GarbageCollector.GCMode != GarbageCollector.Mode.Disabled)
        {
            // Somebody has taken it over: it is theirs.
            ours = false;
            return true;
        }
        Measure();
        // (What was set aside at the last cleanup counts: without one it goes on growing as the memory fills up.)
        float gathered = used - usedWhenClean, room = Mathf.Max(RoomAtLeast, reservedWhenClean - 16f - usedWhenClean);
        float over = Mathf.Max(gathered - room, reserved - reservedWhenClean - GrowthAtMost);
        if (gathered < Worthwhile)
        {
            return true;
        }
        if (SmoothArrival.Coming && over <= 0f)
        {
            // (The next part's items leave the most there is to clean up, and they are seconds away.)
            return true;
        }
        bool inTheFog = now - SmoothArrival.ThereAt < FogStays;
        if (hiddenSince >= 0f && now - hiddenSince > 0.3f && (gathered > WorthwhileWatching || Time.timeScale == 0f || !Application.isFocused))
        {
            Clean(Time.timeScale == 0f ? "in the pause menu" : !Application.isFocused ? "in the background" : "passed out");
        }
        else if (stillSince >= 0f && now - chestAt > ChestSettles && (inTheFog || gathered > room * 0.3f) && now - stillSince > (inTheFog || over > 0f || gathered > room * 0.7f ? StillForWhenFull : StillFor))
        {
            Clean(inTheFog ? "standing still in the fog round a campfire" : "standing still");
        }
        else if (over > 0f && (!InTheAir(me) || over > 32f))
        {
            Clean("the memory is full");
        }
        return true;
    }

    /// <summary>From now on this mod sees to it; false if somebody else does already.</summary>
    private static bool Take()
    {
        if (GarbageCollector.GCMode != GarbageCollector.Mode.Enabled || GarbageCollector.isIncremental)
        {
            return false;
        }
        // (Not "Manual": the engine then still begins by itself once some 500 things that need seeing off have gathered,
        // such as the coroutines of a part of the map that has just come: in the middle of the next flight or climb.)
        GarbageCollector.GCMode = GarbageCollector.Mode.Disabled;
        Measure();
        ours = true;
        reservedWhenClean = reserved;
        return true;
    }

    /// <summary>(Once they have gone the engine cleans up by itself again: there is enough to begin at once.)</summary>
    private static bool WhileTheLogosMove()
    {
        if (!ours)
        {
            return Take();
        }
        Measure();
        if (reserved - reservedWhenClean > LogosAtMost)
        {
            Clean("the memory is full");
        }
        return true;
    }

    [HarmonyPatch(typeof(Luggage), nameof(Luggage.OpenLuggageRPC))]
    private static class ChestOpens
    {
        private static void Prefix(Luggage __instance)
        {
            if (__instance.state != Luggage.LuggageState.Open && Character.localCharacter != null && Vector3.Distance(__instance.transform.position, Character.localCharacter.Center) < ChestNear)
            {
                chestAt = Time.unscaledTime;
            }
        }
    }

    /// <summary>Nothing of the climb is to be seen, or nothing in it moves, or the scout is only watching.</summary>
    private static bool Hidden(Character me) => Time.timeScale == 0f || !Application.isFocused || me.data.fullyPassedOut || me.data.dead;

    /// <summary>On its feet or hanging on, going nowhere, and no key, button, stick or mouse is touched.</summary>
    private static bool Still(Character me)
    {
        CharacterInput input = me.input;
        return input.movementInput == Vector2.zero && input.lookInput == Vector2.zero && !input.jumpIsPressed && !input.interactIsPressed
            && !input.usePrimaryIsPressed && !input.useSecondaryIsPressed && !input.dropIsPressed && !input.emoteIsPressed && input.scrollInput == 0f
            && !InTheAir(me) && !me.data.dead && me.data.fallSeconds <= 0f && me.data.avarageVelocity.sqrMagnitude < 0.25f;
    }

    private static bool InTheAir(Character me) => !me.data.isGrounded && !me.data.isClimbingAnything && !me.data.isCarried;

    private static void Measure()
    {
        used = Profiler.GetMonoUsedSizeLong() / 1048576f;
        reserved = Profiler.GetMonoHeapSizeLong() / 1048576f;
        int made = GC.CollectionCount(0);
        if (made != cleanups)
        {
            // Somebody has cleaned up since the last look.
            Others += ours && !cleaning && cleanups >= 0 ? made - cleanups : 0;
            cleanups = made;
            usedWhenClean = used;
            reservedWhenClean = reserved;
        }
        usedWhenClean = Mathf.Min(usedWhenClean, used);
    }

    private static void Clean(string moment)
    {
        Stopwatch watch = Stopwatch.StartNew();
        float before = Profiler.GetMonoUsedSizeLong() / 1048576f;
        GarbageCollector.Mode mode = GarbageCollector.GCMode;
        try
        {
            // (Switched off, it does not clean up when told to either.)
            GarbageCollector.GCMode = GarbageCollector.Mode.Enabled;
            GC.Collect();
        }
        finally
        {
            GarbageCollector.GCMode = mode;
        }
        cleaning = true;
        Measure();
        cleaning = false;
        Made++;
        LastMoment = moment;
        LastMilliseconds = watch.Elapsed.TotalMilliseconds;
        Plugin.Debug($"Memory cleaned up {moment}: {before:F0} -> {used:F0} MB in {LastMilliseconds:F0} ms.");
    }
}
