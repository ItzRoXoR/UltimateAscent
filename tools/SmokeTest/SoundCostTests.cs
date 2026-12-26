using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace UltimateAscent.SmokeTest;

/// <summary>What the sounds cost: which of them the engine goes on with, heard or not, and what it saves to do so less often.</summary>
internal sealed partial class Runner
{
    /// <summary>How loud a sound is where the scout's ears are, as the engine reckons it (1: as loud as the clip).</summary>
    private static float Loudness(AudioSource source, Vector3 ears)
    {
        if (source.mute)
        {
            return 0f;
        }
        float away = Vector3.Distance(source.transform.position, ears), far = 1f;
        switch (source.rolloffMode)
        {
            case AudioRolloffMode.Linear:
                far = 1f - Mathf.InverseLerp(source.minDistance, source.maxDistance, away);
                break;
            case AudioRolloffMode.Custom:
                AnimationCurve curve = source.GetCustomCurve(AudioSourceCurveType.CustomRolloff);
                far = curve != null && curve.length > 0 ? Mathf.Clamp01(curve.Evaluate(Mathf.Clamp01(away / Mathf.Max(0.01f, source.maxDistance)))) : 1f;
                break;
            case AudioRolloffMode.Logarithmic:
                far = Mathf.Clamp01(source.minDistance / Mathf.Max(source.minDistance, Mathf.Min(away, source.maxDistance)));
                break;
        }
        return source.volume * Mathf.Lerp(1f, far, source.spatialBlend);
    }

    private static Vector3 Ears()
    {
        AudioListener listener = FindAnyObjectByType<AudioListener>();
        return listener != null ? listener.transform.position : MainCamera.instance.transform.position;
    }

    private static List<AudioSource> PlayingNow() => FindObjectsByType<AudioSource>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).Where(s => s.isPlaying).ToList();

    /// <summary>Those that were stopped halfway to go on later: silent, but the engine goes through them as through the others.</summary>
    private static List<AudioSource> Paused() => FindObjectsByType<AudioSource>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).Where(s => s.isActiveAndEnabled && !s.isPlaying && s.timeSamples > 0).ToList();

    private static bool OfAZombie(AudioSource source) => source.GetComponentInParent<MushroomZombie>() != null;

    /// <summary>The sounds that play now, those of a kind together: how many, how loud here, and whether they hang on a body (then each step of the physics brings them up to date).</summary>
    private void SoundsThatPlay(string where)
    {
        Vector3 ears = Ears();
        string Whose(AudioSource source)
        {
            Character body = source.GetComponentInParent<Character>();
            string on = body == null ? null : OfAZombie(source) ? "a zombie" : body == Local ? "the scout" : "another body";
            return on != null ? $"{on}: '{source.name}'" : $"'{WayTo(source.transform, 3)}'";
        }

        List<AudioSource> playing = PlayingNow(), paused = Paused();
        AudioConfiguration set = AudioSettings.GetConfiguration();
        HashSet<AudioSource> helped = new HashSet<AudioSource>(FindObjectsByType<global::Peak.EnvironmentLoopHelper>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).Where(h => h.loops != null).SelectMany(h => h.loops));
        Info($"sounds paused: {where}", $"{paused.Count}, {paused.Count(helped.Contains)} of them by the game's helper, which has {helped.Count} in all, {playing.Count(helped.Contains)} of them playing; "
            + string.Join("; ", paused.GroupBy(s => $"{(s.clip != null ? s.clip.name : "-")} of '{s.name}'{(helped.Contains(s) ? "" : " (not the helper's)")}").OrderByDescending(g => g.Count()).Take(20).Select(g => $"{g.Count()}x {g.Key}, {g.Min(s => Vector3.Distance(s.transform.position, ears)):0}-{g.Max(s => Vector3.Distance(s.transform.position, ears)):0} m off, heard up to {g.First().maxDistance:0}")));
        Info($"sounds playing: {where}", $"{playing.Count}, {playing.Count(s => Loudness(s, ears) < 0.0005f)} of them silent here, {playing.Count(s => s.isVirtual)} without a voice; {playing.Count(s => s.GetComponentInParent<Rigidbody>() != null)} on a body; "
            + $"{set.numRealVoices} voices, {set.dspBufferSize} samples at once at {set.sampleRate}");
        foreach (var kind in playing.GroupBy(s => (whose: Whose(s), clip: s.clip != null ? s.clip.name : "-")).OrderByDescending(g => g.Count()).Take(45))
        {
            List<float> loud = kind.Select(s => Loudness(s, ears)).ToList();
            AudioSource one = kind.First();
            string filters = string.Join(" ", one.GetComponents<Behaviour>().Where(b => b is AudioLowPassFilter || b is AudioHighPassFilter || b is AudioEchoFilter || b is AudioReverbFilter || b is AudioChorusFilter || b is AudioDistortionFilter)
                .Select(b => b.GetType().Name.Replace("Audio", "").Replace("Filter", "") + (b.enabled ? "" : " (off)")));
            Info($"sounds playing: {where}: {kind.Count()}x {kind.Key.whose}", $"{kind.Key.clip}{(one.loop ? ", over and over" : "")}, {(one.clip != null ? one.clip.length : 0f):0.0} s; set to {kind.Min(s => s.volume):0.000}-{kind.Max(s => s.volume):0.000}, here {loud.Min():0.0000}-{loud.Max():0.0000}, "
                + $"{kind.Min(s => Vector3.Distance(s.transform.position, ears)):0}-{kind.Max(s => Vector3.Distance(s.transform.position, ears)):0} m off, heard up to {one.maxDistance:0} ({one.rolloffMode}, {one.spatialBlend:0.0} of it in space, Doppler {one.dopplerLevel:0.0}); "
                + $"silent {loud.Count(l => l < 0.0005f)}, no voice {kind.Count(s => s.isVirtual)}; {one.velocityUpdateMode}, on a body {kind.Count(s => s.GetComponentInParent<Rigidbody>() != null)}{(filters.Length > 0 ? "; " + filters : "")}; known to: {DrivenBy(one)}");
        }
    }

    /// <summary>Whether there are fewer things than this below one, itself among them (the whole mountain isn't gone through to find out).</summary>
    private static bool FewerThan(Transform top, int most)
    {
        Stack<Transform> open = new Stack<Transform>();
        open.Push(top);
        for (int seen = 0; open.Count > 0;)
        {
            Transform next = open.Pop();
            if (++seen + open.Count + next.childCount >= most)
            {
                return false;
            }
            foreach (Transform child in next)
            {
                open.Push(child);
            }
        }
        return true;
    }

    /// <summary>The scripts near a sound that know it, and the animator over it: who may change it.</summary>
    private static string DrivenBy(AudioSource source)
    {
        Transform top = source.transform;
        for (int i = 0; i < 6 && top.parent != null && FewerThan(top.parent, 600); i++)
        {
            top = top.parent;
        }
        List<string> known = new List<string>();
        foreach (MonoBehaviour script in top.GetComponentsInChildren<MonoBehaviour>(true).Where(m => m != null))
        {
            foreach (FieldInfo field in script.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (typeof(AudioSource).IsAssignableFrom(field.FieldType) && ReferenceEquals(field.GetValue(script), source)
                    || field.FieldType == typeof(AudioSource[]) && field.GetValue(script) is AudioSource[] some && some.Contains(source))
                {
                    known.Add($"{script.GetType().Name}.{field.Name}");
                }
            }
        }
        Animator moves = source.GetComponentInParent<Animator>();
        return string.Join(", ", known.Distinct()) + (moves != null ? $"{(known.Count > 0 ? "; " : "")}under the animator of '{moves.name}'" : "");
    }

    /// <summary>
    /// These sounds as they are, with the silent ones among them at rest, with all of them at rest, and brought up to date in each step of the physics instead of
    /// each frame; and the silent ones that go on for ever stopped (one at rest is still gone through by the engine), and all of those.
    /// </summary>
    private List<(string name, Action begin, Action end)> SoundWays(Func<AudioSource, bool> which)
    {
        List<AudioSource> resting = new List<AudioSource>();
        List<(AudioSource source, float at)> stopped = new List<(AudioSource, float)>();
        List<(AudioSource source, AudioVelocityUpdateMode mode)> changed = new List<(AudioSource, AudioVelocityUpdateMode)>();
        HashSet<string> told = new HashSet<string>();
        void Rest(string what, Func<AudioSource, bool> those)
        {
            resting = PlayingNow().Where(s => which(s) && those(s)).ToList();
            resting.ForEach(s => s.Pause());
            if (told.Add(what))
            {
                Info($"sounds: {what}", $"{resting.Count}");
            }
        }

        void GoOn()
        {
            resting.Where(s => s != null).ToList().ForEach(s => s.UnPause());
            resting.Clear();
        }

        void Stop(string what, Func<AudioSource, bool> those)
        {
            stopped = PlayingNow().Where(s => s.loop && s.clip != null && which(s) && those(s)).Select(s => (s, s.time)).ToList();
            stopped.ForEach(s => s.source.Stop());
            if (told.Add(what))
            {
                Info($"sounds: {what}", $"{stopped.Count}");
            }
        }

        void PlayAgain()
        {
            foreach ((AudioSource source, float at) in stopped.Where(s => s.source != null))
            {
                source.time = at;
                source.Play();
            }
            stopped.Clear();
        }

        List<(AudioSource source, float at)> waiting = new List<(AudioSource, float)>();
        void StopPaused()
        {
            waiting = Paused().Where(which).Select(s => (s, s.time)).ToList();
            waiting.ForEach(s => s.source.Stop());
            if (told.Add("paused"))
            {
                Info("sounds: the paused ones stopped", $"{waiting.Count}");
            }
        }

        void PauseAgain()
        {
            foreach ((AudioSource source, float at) in waiting.Where(s => s.source != null && !s.source.isPlaying))
            {
                source.time = at;
                source.Play();
                source.Pause();
            }
            waiting.Clear();
        }

        return new List<(string, Action, Action)>
        {
            ("as it is", null, null),
            ("the paused ones stopped", StopPaused, PauseAgain),
            ("the paused and the silent ones stopped", () =>
            {
                StopPaused();
                Vector3 ears = Ears();
                Stop("silent ones stopped", s => Loudness(s, ears) < 0.0005f);
            }, () => { PlayAgain(); PauseAgain(); }),
            ("the silent ones stopped", () =>
            {
                Vector3 ears = Ears();
                Stop("silent ones stopped", s => Loudness(s, ears) < 0.0005f);
            }, PlayAgain),
            ("all that go on for ever stopped", () => Stop("all that go on for ever stopped", _ => true), PlayAgain),
            ("the silent ones at rest", () =>
            {
                Vector3 ears = Ears();
                Rest("silent ones at rest", s => Loudness(s, ears) < 0.0005f);
            }, GoOn),
            ("all at rest", () => Rest("all at rest", _ => true), GoOn),
            ("in each step instead of each frame", () =>
            {
                changed = PlayingNow().Where(s => which(s) && s.velocityUpdateMode != AudioVelocityUpdateMode.Fixed).Select(s => (s, s.velocityUpdateMode)).ToList();
                changed.ForEach(c => c.source.velocityUpdateMode = AudioVelocityUpdateMode.Fixed);
                if (told.Add("steps"))
                {
                    Info("sounds: in each step instead of each frame", $"{changed.Count}");
                }
            }, () => changed.Where(c => c.source != null).ToList().ForEach(c => c.source.velocityUpdateMode = c.mode)),
        };
    }
}
