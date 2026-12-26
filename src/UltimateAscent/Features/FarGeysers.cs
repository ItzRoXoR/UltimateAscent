using System;
using System.Collections.Generic;
using System.Linq;
using UltimateAscent.Compat;
using UnityEngine;

namespace UltimateAscent.Features;

/// <summary>
/// "Smoother Game", the geysers of the Alps: 60 of them on every other map, 500 on one in thirty. Each is at work in every frame, however far off: its steam, 45 faint puffs, flies and is
/// drawn; an animation that does nothing but let it hiss every 8 to 31 s is worked out; and it asks how far off the scout is, to warm whoever stands on it. 500 of them took nearly half
/// of a frame.
/// <list type="bullet">
/// <item>The steam rests farther off than <see cref="Seen"/>, where nobody can make it out (with binoculars that is as much farther as they enlarge).</item>
/// <item>The hissing is set off from here, at the animation's own times, and the animation rests.</item>
/// <item>The warmth rests until the scout comes near.</item>
/// <item>Of the steam that is drawn the graphics card is told less: the middle and the turn of each puff come with every corner of it, for no more than from which side it is lit. All
/// clouds in view together have a megabyte (see <see cref="LeanPoints"/>), and the steam of 60 geysers alone took 0.6.</item>
/// </list>
/// In True Final Ascent's own climbs, which are put together from several maps, only the last.
/// </summary>
internal static class FarGeysers
{
    /// <summary>So far off steam is seen (m), looking about as the game shows it. (The tests change that.)</summary>
    internal static float Seen = 200f;

    /// <summary>Half the height of what the game shows, a metre away (70 degrees of view).</summary>
    private const float UsualView = 0.7f;

    /// <summary>The warmth, felt 2 or 3 m around, wakes up this far off the scout (m).</summary>
    private const float Near = 30f;

    /// <summary>Each is looked at in every eighth frame.</summary>
    private const int InTurns = 8;

    /// <summary>How far through its animation a geyser hisses (15.1 of 15.6 s).</summary>
    private const float HissesAt = 0.968f;

    private static readonly List<ParticleSystemVertexStream> enough = new List<ParticleSystemVertexStream>
    {
        ParticleSystemVertexStream.Position, ParticleSystemVertexStream.Normal, ParticleSystemVertexStream.Color, ParticleSystemVertexStream.UV,
    };

    private static readonly List<ParticleSystemVertexStream> everything = enough.Concat(new[] { ParticleSystemVertexStream.Center, ParticleSystemVertexStream.Rotation }).ToList();

    private sealed class One
    {
        internal Transform at;
        internal ParticleSystem steam;
        internal ParticleSystemRenderer looks;
        internal StatusEmitter warmth;
        internal Animator hissing;
        internal SFX_PlayOneShot hiss;

        /// <summary>From one hiss to the next (s), and when the next is due.</summary>
        internal float every, due;

        internal bool steamRests, warmthRests;
    }

    private static readonly List<One> all = new List<One>();
    private static bool resting, lean;

    /// <summary>For the tests: they are as in the game, or only all is told of their steam; how many there are, and how many steam.</summary>
    internal static bool Off, ToldAll;
    internal static int Count => all.Count;
    internal static int Steaming => all.Count(one => !one.steamRests);

    /// <summary>For the tests: how often one hissed.</summary>
    internal static int Hissed;

    /// <summary>One has woken up, and the animation it hisses by has got its own speed. (False: that isn't a geyser's.)</summary>
    internal static bool Add(Animator hissing)
    {
        Transform geyser = hissing != null && hissing.transform.parent != null ? hissing.transform.parent.parent : null;
        if (geyser == null || !geyser.name.StartsWith("Geyser", StringComparison.Ordinal))
        {
            return false;
        }
        SFX_PlayOneShot hiss = hissing.GetComponentInChildren<SFX_PlayOneShot>(true);
        AnimationClip[] clips = hissing.runtimeAnimatorController != null ? hissing.runtimeAnimatorController.animationClips : Array.Empty<AnimationClip>();
        if (hiss == null || clips.Length != 1 || hissing.speed <= 0f)
        {
            return false;
        }
        Transform steam = geyser.Find("Idle"), warmth = geyser.Find("Heat");
        One one = new One
        {
            at = geyser,
            steam = steam != null ? steam.GetComponent<ParticleSystem>() : null,
            looks = steam != null ? steam.GetComponent<ParticleSystemRenderer>() : null,
            warmth = warmth != null ? warmth.GetComponent<StatusEmitter>() : null,
            hissing = hissing,
            hiss = hiss,
            every = clips[0].length / hissing.speed,
        };
        if (lean)
        {
            Tell(one);
        }
        all.Add(one);
        return true;
    }

    /// <summary>(The new map's may be here already: only what is gone goes.)</summary>
    internal static void Reset() => all.RemoveAll(one => one.at == null);

    /// <summary>Every frame.</summary>
    internal static void Tick()
    {
        bool wanted = Plugin.SmootherGame.Value && !Off;
        if (lean != (wanted && !ToldAll))
        {
            lean = !lean;
            all.ForEach(Tell);
        }
        if (all.Count == 0)
        {
            return;
        }
        MainCamera eyes = MainCamera.instance;
        if (!wanted || eyes == null || Tfa.FinalAscentActive || Tfa.BuilderActive)
        {
            GiveBack();
            return;
        }
        resting = true;
        Vector3 from = eyes.transform.position;
        Vector3 scout = Character.localCharacter != null ? Character.localCharacter.Center : from;
        float seen = Seen * Mathf.Max(1f, UsualView / Mathf.Tan(eyes.cam.fieldOfView * 0.5f * Mathf.Deg2Rad));
        for (int i = all.Count - 1 - Time.frameCount % InTurns; i >= 0; i -= InTurns)
        {
            One one = all[i];
            if (one.at == null)
            {
                all[i] = all[all.Count - 1];
                all.RemoveAt(all.Count - 1);
                continue;
            }
            Vector3 at = one.at.position;
            RestSteam(one, (at - from).sqrMagnitude > seen * seen);
            RestWarmth(one, (at - scout).sqrMagnitude > Near * Near);
            if (one.hissing.isActiveAndEnabled)
            {
                // (As far as it has come: from there on it is counted here.)
                one.due = Time.time + Mathf.Repeat(HissesAt - one.hissing.GetCurrentAnimatorStateInfo(0).normalizedTime, 1f) * one.every;
                one.hissing.enabled = false;
            }
            float late = Time.time - one.due;
            if (late >= 0f)
            {
                one.due = Time.time + one.every - late % one.every;
                if (one.at.gameObject.activeInHierarchy)
                {
                    one.hiss.Play();
                    Hissed++;
                }
            }
        }
    }

    private static void RestSteam(One one, bool rests)
    {
        if (one.steamRests == rests || one.looks == null)
        {
            return;
        }
        one.steamRests = rests;
        one.looks.forceRenderingOff = rests;
        if (rests)
        {
            one.steam.Pause(false);
        }
        else if (one.steam.isPaused)
        {
            one.steam.Play(false);
        }
    }

    private static void RestWarmth(One one, bool rests)
    {
        if (one.warmthRests != rests && one.warmth != null && !one.warmth.inZone)
        {
            one.warmthRests = rests;
            one.warmth.enabled = !rests;
        }
    }

    /// <summary>(Only what is told of it in the game's own way is changed.)</summary>
    private static void Tell(One one)
    {
        if (one.looks == null)
        {
            return;
        }
        List<ParticleSystemVertexStream> told = new List<ParticleSystemVertexStream>();
        one.looks.GetActiveVertexStreams(told);
        if (told.SequenceEqual(lean ? everything : enough))
        {
            one.looks.SetActiveVertexStreams(lean ? enough : everything);
        }
    }

    /// <summary>All of them are at work again, as in the game.</summary>
    internal static void GiveBack()
    {
        if (!resting)
        {
            return;
        }
        resting = false;
        foreach (One one in all.Where(one => one.at != null))
        {
            RestSteam(one, false);
            RestWarmth(one, false);
            one.hissing.enabled = true;
        }
    }
}
