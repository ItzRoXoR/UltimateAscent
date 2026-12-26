using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using VoiceThief = global::Peak.Island.VoiceThief;

namespace UltimateAscent.Features;

/// <summary>
/// "Smoother Game", the mountain's own animations: its chests, the pitons in its walls, the Lookers, the Gloom's worms and ravens. The game works every one of them out in every
/// frame, however far off and most of them long over: 240 in the Alps with their geysers' (see <see cref="FarGeysers"/>), for up to 1.8 ms a frame.
/// <list type="bullet">
/// <item>One that is over (a chest lying there shut, a piton sitting in the rock) is left alone until something is done with it.</item>
/// <item>One farther off than <see cref="From"/> is worked out as often as it would be drawn a dot of the picture further on, for all the time since
/// its last: 60 m off in every third frame, 200 m off ten times a second. Out of view, twice a second.</item>
/// </list>
/// </summary>
internal static class FarAnimations
{
    /// <summary>Nearer than this (m) they run in every frame, as in the game.</summary>
    private const float From = 40f;

    /// <summary>About as big as the biggest of them (m), to tell whether it is in view.</summary>
    private const float Size = 2f;

    /// <summary>Another frame for every so many metres, but none in view waits longer than this (s), and none out of view longer than that.</summary>
    private const float Per = 16f, Longest = 0.1f, Unseen = 0.5f;

    private sealed class One
    {
        internal Animator anim;
        internal Transform at;
        internal readonly int place = Turns.Place();

        /// <summary>The frame in which it is looked at next; when it was last worked out here; and until when it is not left alone.</summary>
        internal int next;
        internal float last, busyUntil;

        /// <summary>The engine doesn't work it out: it takes turns here, or (over) nobody does.</summary>
        internal bool here, over;
    }

    private static readonly List<One> all = new List<One>();
    private static readonly Dictionary<Animator, One> known = new Dictionary<Animator, One>();
    private static bool taken;

    /// <summary>For the tests: all as the game does it; and how many are over, and take turns.</summary>
    internal static bool Off;
    internal static int Over => all.Count(o => o.over);
    internal static int InTurns => all.Count(o => o.here && !o.over);
    internal static int Known => all.Count;

    /// <summary>For the tests: how often any was worked out here.</summary>
    internal static int Worked;

    /// <summary>(The new map's may be here already: only what is gone goes.)</summary>
    internal static void Reset()
    {
        foreach (One gone in all.Where(o => o.anim == null).ToList())
        {
            all.Remove(gone);
            known.Remove(gone.anim);
        }
    }

    private static void Add(Animator anim)
    {
        if (anim == null || anim.runtimeAnimatorController == null || anim.updateMode != AnimatorUpdateMode.Normal || known.ContainsKey(anim))
        {
            return;
        }
        One one = new One { anim = anim, at = anim.transform, busyUntil = Time.time + 2f };
        all.Add(one);
        known[anim] = one;
    }

    /// <summary>Something is done with it: it runs in every frame again, for so long (s) at least.</summary>
    private static void Wake(Animator anim, float seconds)
    {
        if (anim == null || !known.TryGetValue(anim, out One one))
        {
            return;
        }
        one.busyUntil = Time.time + seconds;
        one.next = 0;
        GiveBack(one);
    }

    private static void GiveBack(One one)
    {
        if (one.here && one.anim != null)
        {
            one.anim.enabled = true;
        }
        one.here = one.over = false;
    }

    /// <summary>All of them run in every frame again, as in the game.</summary>
    internal static void GiveBack()
    {
        if (!taken)
        {
            return;
        }
        taken = false;
        foreach (One one in all)
        {
            GiveBack(one);
            one.next = 0;
        }
    }

    /// <summary>Every frame.</summary>
    internal static void Tick()
    {
        if (!Plugin.SmootherGame.Value || Off)
        {
            GiveBack();
            return;
        }
        int now = Time.frameCount;
        for (int i = all.Count - 1; i >= 0; i--)
        {
            One one = all[i];
            if (now < one.next)
            {
                continue;
            }
            if (one.anim == null)
            {
                known.Remove(one.anim);
                all[i] = all[all.Count - 1];
                all.RemoveAt(all.Count - 1);
                continue;
            }
            Look(one, now);
        }
    }

    private static void Look(One one, int now)
    {
        Animator anim = one.anim;
        if (!anim.gameObject.activeInHierarchy || (!one.here && !anim.enabled))
        {
            // (Not there now, or stopped by somebody else.)
            one.next = now + 30 + one.place;
            one.last = Time.time;
            return;
        }
        bool inView = Snake.InView(one.at.position, Size, out float distance);
        if (Time.time >= one.busyUntil && IsOver(anim))
        {
            Take(one);
            one.over = true;
            one.next = int.MaxValue;
            return;
        }
        if (distance < From || Time.time < one.busyUntil)
        {
            if (one.here)
            {
                anim.Update(Mathf.Max(0f, Time.time - one.last - Time.deltaTime));
                GiveBack(one);
            }
            one.next = now + 10 + one.place % 10;
            return;
        }
        if (!one.here)
        {
            Take(one);
            one.last = Time.time - Time.deltaTime;
        }
        if (!inView && Time.time - one.last < Unseen)
        {
            // (Whether it has come into view is looked at more often.)
            one.next = Turns.Next(one.place, false, distance);
            return;
        }
        anim.Update(Time.time - one.last);
        Worked++;
        one.last = Time.time;
        float frame = Mathf.Max(Time.deltaTime, 0.001f);
        one.next = Turns.Next(one.place, Mathf.Clamp(Turns.Frames((int)(distance / Per)), 1, Mathf.Max(2, (int)(Longest / frame))));
    }

    private static void Take(One one)
    {
        if (!one.here)
        {
            one.anim.enabled = false;
            one.here = taken = true;
        }
    }

    /// <summary>What it plays has come to its end, on every one of its layers, and nothing follows by itself.</summary>
    private static bool IsOver(Animator anim)
    {
        for (int layer = 0; layer < anim.layerCount; layer++)
        {
            if (anim.IsInTransition(layer))
            {
                return false;
            }
            AnimatorStateInfo state = anim.GetCurrentAnimatorStateInfo(layer);
            if (state.loop || state.normalizedTime < 1f)
            {
                return false;
            }
        }
        return true;
    }

    [HarmonyPatch(typeof(Luggage), nameof(Luggage.Awake))]
    private static class Chests
    {
        private static void Postfix(Luggage __instance) => Add(__instance.anim);
    }

    [HarmonyPatch(typeof(Luggage), nameof(Luggage.Interact))]
    private static class Unclasped
    {
        private static void Prefix(Luggage __instance) => Wake(__instance.anim, 2f);
    }

    [HarmonyPatch(typeof(Luggage), nameof(Luggage.CancelCast))]
    private static class ClaspedAgain
    {
        private static void Prefix(Luggage __instance) => Wake(__instance.anim, 2f);
    }

    /// <summary>(For somebody who joins late, what is open already opens after the time it takes to.)</summary>
    [HarmonyPatch(typeof(Luggage), nameof(Luggage.OpenLuggageRPC))]
    private static class Opened
    {
        private static void Prefix(Luggage __instance) => Wake(__instance.anim, __instance.timeToOpen + 3f);
    }

    /// <summary>
    /// The guidebook: closed (left on the beach, mostly) or open, its pages were turned over again in every frame, and for each the engine put
    /// together anew what it draws the whole mountain by.
    /// </summary>
    [HarmonyPatch(typeof(Guidebook), nameof(Guidebook.OnEnable))]
    private static class Books
    {
        private static void Postfix(Guidebook __instance) => Add(__instance.anim);
    }

    [HarmonyPatch(typeof(Guidebook), nameof(Guidebook.ToggleGuidebook_RPC))]
    private static class OpenedOrClosed
    {
        private static void Prefix(Guidebook __instance) => Wake(__instance.anim, 2f);
    }

    [HarmonyPatch(typeof(Guidebook), nameof(Guidebook.FlipPage_RPC))]
    private static class Leafed
    {
        private static void Prefix(Guidebook __instance) => Wake(__instance.anim, 2f);
    }

    [HarmonyPatch(typeof(ShittyPiton), nameof(ShittyPiton.Start))]
    private static class Pitons
    {
        private static void Postfix(ShittyPiton __instance)
        {
            foreach (Animator anim in __instance.GetComponentsInChildren<Animator>(true))
            {
                Add(anim);
            }
        }
    }

    [HarmonyPatch(typeof(RandomAnimatorSpeed), nameof(RandomAnimatorSpeed.Start))]
    private static class AtTheirOwnSpeed
    {
        private static void Postfix(RandomAnimatorSpeed __instance)
        {
            if (!FarGeysers.Add(__instance.anim))
            {
                Add(__instance.anim);
            }
        }
    }

    [HarmonyPatch(typeof(global::Peak.EarlyWorm), nameof(global::Peak.EarlyWorm.Start))]
    private static class Worms
    {
        private static void Postfix(global::Peak.EarlyWorm __instance) => Add(__instance.anim);
    }

    /// <summary>The ravens on the Gloom's perches. (One that has taken a scout's voice moves its beak along with it: as in the game, until it is gone.)</summary>
    [HarmonyPatch(typeof(VoiceThief), nameof(VoiceThief.Start))]
    private static class Ravens
    {
        private static void Postfix(VoiceThief __instance)
        {
            Add(__instance.anim);
            if (__instance.IsAssigned)
            {
                Wake(__instance.anim, float.MaxValue);
            }
        }
    }

    [HarmonyPatch(typeof(VoiceThief), nameof(VoiceThief.RPCA_Assign))]
    private static class RavensWithAVoice
    {
        private static void Prefix(VoiceThief __instance) => Wake(__instance.anim, float.MaxValue);
    }

    [HarmonyPatch(typeof(VoiceThief), nameof(VoiceThief.RPCA_FlyAway))]
    private static class RavensFlyingOff
    {
        private static void Prefix(VoiceThief __instance) => Wake(__instance.anim, float.MaxValue);
    }

    [HarmonyPatch(typeof(Looker), nameof(Looker.Start))]
    private static class Lookers
    {
        private static void Postfix(Looker __instance) => Add(__instance.anim);
    }

    [HarmonyPatch(typeof(Looker), nameof(Looker.RPCA_Switch))]
    private static class PeeksOut
    {
        private static void Prefix(Looker __instance) => Wake(__instance.anim, 0f);
    }

    [HarmonyPatch(typeof(Looker), nameof(Looker.RPCA_CodeRed))]
    private static class Leaves
    {
        private static void Prefix(Looker __instance) => Wake(__instance.anim, 0f);
    }
}
