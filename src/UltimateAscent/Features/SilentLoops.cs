using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UltimateAscent.Compat;
using UltimateAscent.Core;
using UnityEngine;
using EnvironmentLoopHelper = global::Peak.EnvironmentLoopHelper;

namespace UltimateAscent.Features;

/// <summary>
/// "Smoother Game", sounds that nobody hears. Every scout and every zombie carries sounds that go on for ever: falling, sliding, vines, chains, an item about to be
/// thrown; the scout's own ears have the wind, the rain, the night and a dozen others with them, and all over the mountain there are waterfalls, fires and traps. Most
/// of the time nearly all of them are turned all the way down or too far off, and the engine goes through them all the same, in every frame and in every step of the
/// physics: a third to a half of what sound costs. So one that has been silent for a while is stopped, and goes on where it would be by then as soon as it is turned up
/// again or somebody comes near. (The game itself only pauses the Citadel's saws and fires far off: the engine goes through what is paused too.)
/// </summary>
internal static class SilentLoops
{
    private sealed class Loop
    {
        internal AudioSource Sound;

        /// <summary>How far off it falls silent (m; 0: nowhere).</summary>
        internal float Reach;

        /// <summary>Well out of reach: looked at in turns.</summary>
        internal bool Far;

        internal bool Stopped;

        /// <summary>Since when it has been silent, or stopped; and where it was then (s).</summary>
        internal float Since, At;
    }

    /// <summary>Turned down this far nobody hears it (66 dB down).</summary>
    private const float Silence = 0.0005f;

    /// <summary>For so long one has been silent as it is stopped. (The tests change that.)</summary>
    internal static float SilentSeconds = 3f;

    /// <summary>One that is far off goes on this much (m) before it could be heard.</summary>
    private const float Margin = 10f;

    private static readonly List<Loop> loops = new List<Loop>();
    private static int stopped;

    /// <summary>For the tests: they all go on, as in the game.</summary>
    internal static bool Off;

    /// <summary>For the tests: all that are looked after, and which of them are stopped.</summary>
    internal static IEnumerable<(AudioSource sound, bool stopped)> All => loops.Where(l => l.Sound != null).Select(l => (l.Sound, l.Stopped));

    private static void Add(AudioSource sound)
    {
        // (What a script starts and stops by itself doesn't begin with the thing it is on.)
        if (sound != null && sound.loop && sound.playOnAwake && sound.clip != null && !loops.Exists(l => l.Sound == sound))
        {
            loops.Add(new Loop { Sound = sound, Reach = ReachOf(sound), Since = Time.time });
        }
    }

    /// <summary>(Without a curve of its own a sound never falls quite silent. In its own climbs True Final Ascent looks after what is far off itself.)</summary>
    private static float ReachOf(AudioSource sound)
    {
        if (sound.spatialBlend < 1f || sound.rolloffMode != AudioRolloffMode.Custom || Tfa.FinalAscentActive || Tfa.BuilderActive)
        {
            return 0f;
        }
        AnimationCurve curve = sound.GetCustomCurve(AudioSourceCurveType.CustomRolloff);
        return curve != null && curve.length > 0 && curve.Evaluate(1f) < Silence ? sound.maxDistance : 0f;
    }

    /// <summary>What sounds on the mountain itself (behind the loading screen). What the game's own helper starts and stops is left to it.</summary>
    internal static void OfTheMap()
    {
        if (Tfa.FinalAscentActive || Tfa.BuilderActive)
        {
            return;
        }
        HashSet<AudioSource> helped = new HashSet<AudioSource>(WholeMap.All<EnvironmentLoopHelper>().Where(h => h != null && h.loops != null).SelectMany(h => h.loops));
        foreach (AudioSource sound in WholeMap.All<AudioLoop>().Where(l => l != null).Select(l => l.loop)
            .Concat(WholeMap.All<Campfire>().Where(f => f != null).Select(f => f.loop))
            .Concat(WholeMap.All<AntlionSandRumbleSFX>().Where(a => a != null).Select(a => a.GetComponent<AudioSource>())))
        {
            if (!helped.Contains(sound))
            {
                Add(sound);
            }
        }
    }

    internal static void Reset()
    {
        loops.RemoveAll(l => l.Sound == null);
        stopped = loops.Count(l => l.Stopped);
    }

    /// <summary>Every frame.</summary>
    internal static void Tick()
    {
        bool wanted = Plugin.SmootherGame.Value && !Off && MainCamera.instance != null;
        if (!wanted)
        {
            GiveBack();
            return;
        }
        float now = Time.time;
        Vector3 ears = MainCamera.instance.transform.position;
        for (int i = loops.Count - 1; i >= 0; i--)
        {
            Loop loop = loops[i];
            int turn = Time.frameCount + i;
            if (loop.Far && (turn & 7) != 0)
            {
                continue;
            }
            AudioSource sound = loop.Sound;
            if (sound == null)
            {
                stopped -= loop.Stopped ? 1 : 0;
                loops.RemoveAt(i);
                continue;
            }
            bool heard = sound.volume > Silence;
            loop.Far = false;
            if (heard && loop.Reach > 0f)
            {
                float beyond = (sound.transform.position - ears).magnitude - loop.Reach;
                heard = beyond < Margin;
                loop.Far = beyond > 3f * Margin;
            }
            if (loop.Stopped)
            {
                // (Switched off and on with what it is on, it begins by itself.)
                if (heard || (turn & 63) == 0 && sound.isPlaying)
                {
                    GoOn(loop, now);
                }
            }
            else if (heard)
            {
                loop.Since = now;
            }
            else if (now > loop.Since + SilentSeconds)
            {
                loop.At = sound.time;
                loop.Since = now;
                loop.Stopped = true;
                stopped++;
                sound.Stop();
            }
        }
    }

    private static void GoOn(Loop loop, float now)
    {
        AudioSource sound = loop.Sound;
        if (!sound.isPlaying && sound.isActiveAndEnabled && sound.clip != null)
        {
            float length = sound.clip.length;
            sound.Play();
            sound.time = Mathf.Min(Mathf.Repeat(loop.At + (now - loop.Since) * sound.pitch, length), length * 0.99f);
        }
        loop.Stopped = false;
        loop.Since = now;
        stopped--;
    }

    /// <summary>They all go on again.</summary>
    internal static void GiveBack()
    {
        for (int i = 0; i < loops.Count && stopped > 0; i++)
        {
            if (loops[i].Stopped && loops[i].Sound != null)
            {
                GoOn(loops[i], Time.time);
            }
        }
    }

    /// <summary>A sound of one of the mod's animals begins, somewhere in the middle: they don't all sound alike. (One that is told where to begin before it plays, the engine goes through from then on.)</summary>
    internal static void Begin(AudioSource sound)
    {
        sound.Play();
        sound.time = Random.Range(0f, sound.clip.length * 0.95f);
    }

    [HarmonyPatch(typeof(Character), nameof(Character.Start))]
    private static class Bodies
    {
        private static void Postfix(Character __instance)
        {
            foreach (AudioSource sound in __instance.GetComponentsInChildren<AudioLoop>(true).Select(l => l.loop)
                .Concat(__instance.GetComponentsInChildren<CoverageToVolume>(true).Select(c => c.sound))
                .Concat(__instance.GetComponentsInChildren<FallAudio>(true).Select(f => f.au))
                .Concat(__instance.GetComponentsInChildren<ItemAudioManager>(true).Select(m => m.throwCharge)))
            {
                Add(sound);
            }
        }
    }

    [HarmonyPatch(typeof(BeeSwarm), nameof(BeeSwarm.Start))]
    private static class Bees
    {
        private static void Postfix(BeeSwarm __instance)
        {
            Add(__instance.beeIdleLoop);
            Add(__instance.beeAngryLoop);
        }
    }

    [HarmonyPatch(typeof(EnvironmentLoopHelper), nameof(EnvironmentLoopHelper.Update))]
    private static class StoppedNotPaused
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo pause = AccessTools.Method(typeof(AudioSource), nameof(AudioSource.Pause));
            return instructions.Select(i => i.Calls(pause) ? new CodeInstruction(i) { opcode = OpCodes.Call, operand = AccessTools.Method(typeof(SilentLoops), nameof(Rest)) } : i);
        }
    }

    private static void Rest(AudioSource sound)
    {
        if (Plugin.SmootherGame.Value && !Off)
        {
            sound.Stop();
        }
        else
        {
            sound.Pause();
        }
    }
}
