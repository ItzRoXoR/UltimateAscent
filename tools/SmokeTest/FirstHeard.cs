using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace UltimateAscent.SmokeTest;

/// <summary>Which sounds the game unpacks in the middle of a climb, as they are first heard (it stands still for each), and when.</summary>
internal sealed class FirstHeard : MonoBehaviour
{
    private static FirstHeard now;

    /// <summary>What has been unpacked since the watch began: the sound, the moment, and how long that frame took (ms).</summary>
    internal static readonly List<(string name, float seconds, float at, float ms)> Heard = new List<(string, float, float, float)>();

    private readonly List<AudioClip> waiting = new List<AudioClip>();
    private readonly HashSet<int> known = new HashSet<int>();
    private float nextLook;

    internal static void Begin()
    {
        End();
        Heard.Clear();
        now = new GameObject("UltimateAscent SmokeTest FirstHeard").AddComponent<FirstHeard>();
        DontDestroyOnLoad(now.gameObject);
        now.LookForMore();
    }

    internal static void End()
    {
        if (now != null)
        {
            Destroy(now.gameObject);
            now = null;
        }
    }

    /// <summary>The longest ones since the watch began.</summary>
    internal static string Told(int most) => $"{Heard.Count} sounds, {Heard.Sum(h => h.seconds):0} s in all; the longest: {string.Join("; ", Heard.OrderByDescending(h => h.seconds).Take(most).Select(h => $"{h.name} {h.seconds:0.0} s (at {h.at:0.0}, a frame of {h.ms:0} ms)"))}";

    private void LookForMore()
    {
        nextLook = Time.realtimeSinceStartup + 60f;
        foreach (AudioClip clip in Resources.FindObjectsOfTypeAll<AudioClip>())
        {
            if (known.Add(clip.GetInstanceID()) && clip.loadState == AudioDataLoadState.Unloaded && clip.loadType == AudioClipLoadType.DecompressOnLoad)
            {
                waiting.Add(clip);
            }
        }
    }

    private void LateUpdate()
    {
        for (int i = waiting.Count - 1; i >= 0; i--)
        {
            AudioClip clip = waiting[i];
            if (clip != null && clip.loadState == AudioDataLoadState.Unloaded)
            {
                continue;
            }
            if (clip != null)
            {
                Heard.Add((clip.name, clip.length, FrameBook.Now, Time.unscaledDeltaTime * 1000f));
            }
            waiting.RemoveAt(i);
        }
    }
}
