using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UltimateAscent.Features;
using UnityEngine;

namespace UltimateAscent.SmokeTest;

/// <summary>"Smoother Game"'s sounds that nobody hears: stopped while they are silent, and heard again the moment they are turned up.</summary>
internal sealed partial class Runner
{
    /// <summary>
    /// Every sound the mod looks after, frame by frame: one that is turned up and in reach must be playing (from the second frame on; those far off are looked at in
    /// turns, and take up to eight as the scout is put somewhere else).
    /// </summary>
    private IEnumerator EveryLoopHeard(string where, Func<bool> goesOn)
    {
        Dictionary<AudioSource, int> mute = new Dictionary<AudioSource, int>();
        HashSet<AudioSource> up = new HashSet<AudioSource>(), stoppedOnce = new HashSet<AudioSource>();
        int frames = 0, begun = 0, worst = 0, late = 0, rest = 0, all = 0;
        string who = "none";
        while (goesOn())
        {
            yield return new WaitForEndOfFrame();
            frames++;
            Vector3 ears = MainCamera.instance.transform.position;
            foreach ((AudioSource sound, bool stopped) in SilentLoops.All)
            {
                all++;
                rest += stopped ? 1 : 0;
                if (stopped)
                {
                    stoppedOnce.Add(sound);
                }
                if (sound.volume < 0.001f || !sound.isActiveAndEnabled || Loudness(sound, ears) < 0.0005f)
                {
                    mute.Remove(sound);
                    up.Remove(sound);
                    continue;
                }
                if (sound.isPlaying)
                {
                    mute.Remove(sound);
                    begun += up.Add(sound) && stoppedOnce.Remove(sound) ? 1 : 0;
                    continue;
                }
                mute.TryGetValue(sound, out int already);
                mute[sound] = ++already;
                late += already == 2 ? 1 : 0;
                if (already > worst)
                {
                    worst = already;
                    who = $"'{sound.name}' at {sound.volume:0.000}, {Vector3.Distance(sound.transform.position, ears):0} m off";
                }
            }
        }
        Check($"every sound that is turned up is heard: {where}", all > 0 && worst <= 9 && late <= 2 + begun / 5, $"{all / Mathf.Max(1, frames)} looked after, {rest / Mathf.Max(1, frames)} of them stopped; {begun} times one that was stopped was turned up; {late} times one was so for more than a frame without playing, at most for {worst} ({who}); {frames} frames");
    }

    private static Func<bool> For(float seconds)
    {
        float until = Time.time + seconds;
        return () => Time.time < until;
    }

    /// <summary>
    /// "silentloops": the scout standing about, each of the sounds they carry turned up as the game's scripts do it, a real fall, and a crab that scuttles. (The mod's
    /// animals begin their sounds somewhere in the middle, and one that is silent isn't told so beforehand.)
    /// </summary>
    private IEnumerator SilentLoopsCheck()
    {
        Character local = Local;
        Protect(true);
        yield return UntilUp(local);
        yield return new WaitForSeconds(9f);
        List<AudioSource> all = SilentLoops.All.Select(l => l.sound).Where(s => s.GetComponentInParent<Character>(true) == local).ToList(), mine = all.Where(s => s.isActiveAndEnabled).ToList();
        Info("sounds the scout carries that are switched off with what they are on", string.Join(", ", all.Except(mine).Select(s => $"'{s.name}' under '{s.transform.parent.name}'")));
        Check("a scout who stands still: what is silent of the sounds they carry is stopped, and nothing that can be heard", mine.Count >= 5 && mine.All(s => s.isPlaying == s.volume > 0.0001f) && mine.Any(s => !s.isPlaying),
            string.Join("; ", mine.Select(s => $"'{s.name}' at {s.volume:0.0000} {(s.isPlaying ? "plays" : "stopped")} ({s.clip.loadType}, {s.clip.length:0.0} s)")));

        // Turned up, as the game does it: where it would be by now, and it goes on from there.
        foreach (AudioSource sound in mine.Where(s => !s.isPlaying))
        {
            sound.volume = 0.2f;
            int waited = 0;
            while (!sound.isPlaying && waited < 10)
            {
                waited++;
                yield return null;
            }
            float at = sound.time, since = Time.time;
            for (int i = 0; i < 12; i++)
            {
                sound.volume = 0.2f;
                yield return null;
            }
            float went = Mathf.Repeat(sound.time - at, sound.clip.length);
            Check($"'{sound.name}' turned up is heard at once", sound.isPlaying && waited <= 2 && went > 0.01f, $"after {waited} frames, from {at:0.00} s on; {went:0.000} s further {Time.time - since:0.000} s later; at {sound.volume:0.000}, pitch {sound.pitch:0.00}");
        }
        yield return new WaitForSeconds(9f);
        Check("silent again, they are stopped again", mine.All(s => s.isPlaying == s.volume > 0.0001f) && mine.Count(s => !s.isPlaying) >= 5, string.Join("; ", mine.Select(s => $"'{s.name}' at {s.volume:0.0000} {(s.isPlaying ? "plays" : "stopped")}")));

        // A real fall.
        FallAudio fall = local.GetComponentInChildren<FallAudio>(true);
        Vector3 stood = local.Center;
        float loudest = 0f;
        int silent = 0, fell = 0;
        local.photonView.RPC("WarpPlayerRPC", Photon.Pun.RpcTarget.All, stood + Vector3.up * 14f, false);
        for (float until = Time.time + 3f; Time.time < until;)
        {
            yield return new WaitForEndOfFrame();
            if (fall.au.volume > 0.005f)
            {
                fell++;
                loudest = Mathf.Max(loudest, fall.au.volume);
                silent += fall.au.isPlaying ? 0 : 1;
            }
        }
        Check("a fall is heard", fell > 10 && silent <= 1 && loudest > 0.02f, $"{fell} frames turned up, up to {loudest:0.000}, {silent} of them not playing");
        yield return UntilUp(local);

        // The mod's animals.
        AudioSource[] loops = FindObjectsByType<Snake>(FindObjectsSortMode.None).Cast<Component>().Concat(FindObjectsByType<Goat>(FindObjectsSortMode.None)).Concat(FindObjectsByType<CrabLook>(FindObjectsSortMode.None))
            .SelectMany(a => a.GetComponents<AudioSource>()).Where(s => s.loop && s.clip != null).ToArray();
        Check("the animals' sounds that don't play wait at their beginning, not halfway", loops.Length > 0 && loops.All(s => s.isPlaying || s.timeSamples == 0), $"{loops.Length}, {loops.Count(s => s.isPlaying)} playing, {loops.Count(s => !s.isPlaying && s.timeSamples > 0)} halfway");
        CrabLook[] crabs = FindObjectsByType<CrabLook>(FindObjectsSortMode.None).OrderBy(c => Vector3.Distance(c.transform.position, local.Center)).ToArray();
        if (crabs.Length == 0)
        {
            Info("no crab here", $"{UltimateAscent.Core.Map.CurrentPlace}");
            yield break;
        }
        local.photonView.RPC("WarpPlayerRPC", Photon.Pun.RpcTarget.All, crabs[0].transform.position + new Vector3(4f, 3f, 0f), false);
        List<float> beginnings = new List<float>();
        HashSet<AudioSource> heard = new HashSet<AudioSource>();
        int turnedUp = 0, unheard = 0, stopped = 0;
        bool gone = false;
        float came = Time.time;
        while (Time.time < came + 40f && (beginnings.Count < 2 || stopped < 1))
        {
            yield return new WaitForEndOfFrame();
            if (!gone && Time.time > came + 12f)
            {
                // Away again, high up: with nobody within fifty metres they calm down.
                gone = true;
                local.photonView.RPC("WarpPlayerRPC", Photon.Pun.RpcTarget.All, stood + Vector3.up * 76f, false);
                wings = local.gameObject.AddComponent<Wings>();
                wings.Scout = local;
                wings.Take(new List<Vector3> { stood + Vector3.up * 80f }, 5f);
            }
            foreach (CrabLook crab in crabs.Where(c => c != null))
            {
                AudioSource scuttle = crab.GetComponents<AudioSource>().FirstOrDefault(s => s.loop);
                if (scuttle == null)
                {
                    continue;
                }
                if (scuttle.volume > 0.002f)
                {
                    turnedUp++;
                    unheard += scuttle.isPlaying ? 0 : 1;
                    if (scuttle.isPlaying && heard.Add(scuttle))
                    {
                        beginnings.Add(scuttle.time);
                    }
                }
                else if (!scuttle.isPlaying && heard.Remove(scuttle))
                {
                    stopped++;
                }
            }
        }
        string scuttled = $"{beginnings.Count} began at {string.Join(", ", beginnings.Take(8).Select(b => $"{b:0.00}"))} s, {stopped} stopped; {turnedUp} looks at one turned up, {unheard} not playing";
        if (turnedUp == 0)
        {
            Info("no crab scuttled in that time: whether they are heard is not looked at", $"{crabs.Length} of them; {scuttled}");
        }
        else
        {
            Check("crabs that scuttle are heard, each from somewhere else in the sound, and stop as they stand", beginnings.Count >= 1 && unheard == 0 && stopped > 0 && beginnings.Distinct().Count() == beginnings.Count && loops.Where(s => s != null).All(s => s.isPlaying || s.timeSamples == 0), scuttled);
        }
        LandFlight();
        local.photonView.RPC("WarpPlayerRPC", Photon.Pun.RpcTarget.All, stood, false);
        yield return UntilUp(local);
        yield return EveryLoopHeard("at the start of the climb", For(5f));
    }
}
