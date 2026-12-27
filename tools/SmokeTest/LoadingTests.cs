using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;

namespace UltimateAscent.SmokeTest;

/// <summary>What "Faster Loading" has done on the way here, from the start of the game on (loading).</summary>
internal sealed partial class Runner
{
    /// <summary>Each of its shortcuts falls back to the game's own way without a word if the game has changed: here it is said.</summary>
    private IEnumerator LoadingShortcuts()
    {
        if (!UltimateAscent.Plugin.FasterLoading.Value)
        {
            Info("the loading check is skipped", "Faster Loading is off");
            yield break;
        }
        Check("loading: the mod's changes to the game were built while the logos were on", !LatePatches.Busy && LatePatches.Built > 400 && LatePatches.Frames > 20,
            $"{LatePatches.Built} of them in {LatePatches.Frames} frames, {LatePatches.Milliseconds:0} ms{(LatePatches.Busy ? ", and some are still to come" : "")}");
        // (True Final Ascent builds its own climbs on the game's old island, which is no map of the rotation: that one is read as ever.)
        Check("loading: the airport and the island were read while their screens still closed", QuickLoading.Ahead >= (QuickLoading.Level(Rules.ActiveScene) ? 2 : 1), $"{QuickLoading.Ahead} scenes; now in {Rules.ActiveScene}");
        Check("loading: the long sounds of the maps' file are unpacked in the background", QuickLoading.Said.Count > 0, string.Join("; ", QuickLoading.Said));

        List<AudioClip> Held(IEnumerable<GameObject> things, float from) => things.SelectMany(thing => thing.GetComponentsInChildren<AudioSource>(true).Select(source => source.clip)
                .Concat(thing.GetComponentsInChildren<MonoBehaviour>(true).Where(script => script != null).SelectMany(OwnClips)))
            .Where(clip => clip != null && clip.length >= from && clip.loadType == AudioClipLoadType.DecompressOnLoad && !clip.loadInBackground).Distinct().OrderByDescending(clip => clip.length).ToList();
        string Named(List<AudioClip> clips) => clips.Count == 0 ? "none" : string.Join(", ", clips.Select(clip => $"{clip.name} {clip.length:0.0} s"));
        List<AudioClip> scouts = Held(new[] { Local.gameObject }, MapStream.LongSound);
        Check("loading: and so are those every scout brings along", LongSounds.Exchanged > 100 && scouts.Count == 0, $"{LongSounds.Exchanged} exchanged; still unpacked at once: {Named(scouts)}");
        List<AudioClip> items = Held(SingletonAsset<ItemDatabase>.Instance.itemLookup.Values.Where(item => item != null).Select(item => item.gameObject), WarmUp.LongEffect);
        Check("loading: and those of the items", items.Sum(clip => clip.length) < 20f, $"still unpacked at once: {Named(items)}");
        Check("loading: and none of them is missing", LongSounds.Sounds.All(clip => clip != null && clip.loadState != AudioDataLoadState.Failed),
            string.Join(", ", LongSounds.Sounds.Where(clip => clip == null || clip.loadState == AudioDataLoadState.Failed).Select(clip => clip == null ? "(gone)" : clip.name)));
        Info("loading: got ready before the title and on the way", $"{WarmUp.Early} sounds in {WarmUp.EarlyMilliseconds:0} ms; {string.Join("; ", WarmUp.Said)}");
    }

    /// <summary>The sounds a script has in fields of its own.</summary>
    private static IEnumerable<AudioClip> OwnClips(MonoBehaviour script)
    {
        const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        foreach (System.Reflection.FieldInfo field in script.GetType().GetFields(all))
        {
            switch (field.GetValue(script))
            {
                case AudioClip clip:
                    yield return clip;
                    break;
                case AudioClip[] several:
                    foreach (AudioClip clip in several)
                    {
                        yield return clip;
                    }
                    break;
                case SFX_Instance effect when effect != null && effect.clips != null:
                    foreach (AudioClip clip in effect.clips)
                    {
                        yield return clip;
                    }
                    break;
                case IEnumerable<SFX_Instance> effects:
                    foreach (AudioClip clip in effects.Where(effect => effect != null && effect.clips != null).SelectMany(effect => effect.clips))
                    {
                        yield return clip;
                    }
                    break;
            }
        }
    }
}
