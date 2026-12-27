using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using UltimateAscent.Core;
using UnityEngine;
using Zorro.Core;

namespace UltimateAscent.Features;

/// <summary>
/// The long sounds in the game's own files: the surf, the winds and the birds of all places, which every scout brings along, the
/// music, a tornado's wind, and what the items are heard with. The engine unpacks each as a whole before it is heard, on the one
/// thread everything waits for: 1.8 seconds of them as the scout comes to the airport, and nearly 3 seconds more on the way to an
/// island. It has a thread of its own for that, but uses it only for a sound that is marked so (see <see cref="MapStream"/> for
/// those of the maps). So as the game starts a second description of each is made, in memory, with the mark on it; it points at
/// the same sound in the same file. The scouts to come, the items and what else comes along in a climb get these. No sound is
/// copied, and the files stay as they are.
/// </summary>
internal static class LongSounds
{
    private const string BundleName = "ultimate-ascent-sounds";

    private const string Scout = "Character";

    /// <summary>One of the game's sounds, everything that plays it, and its second description.</summary>
    private sealed class Sound
    {
        internal AudioClip games, ours;
        internal readonly List<Action<AudioClip>> places = new List<Action<AudioClip>>();

        /// <summary>Every scout needs it: it is unpacked at once, for the first one. (The others are as they are needed, see <see cref="WarmUp"/>.)</summary>
        internal bool now;
    }

    private static Task<List<SoundDescription>> looking;
    private static AssetBundle bundle;
    private static AssetBundleRequest coming;
    private static Dictionary<AudioClip, Sound> sounds;

    /// <summary>The search for everything that plays them (it goes on over some frames).</summary>
    private static IEnumerator searching;
    private static readonly Stopwatch frame = new Stopwatch();

    /// <summary>They are still to be exchanged.</summary>
    internal static bool Busy => coming != null;

    /// <summary>For the tests: how many were exchanged, and which are the longest.</summary>
    internal static int Exchanged { get; private set; }
    internal static IEnumerable<string> Said => sounds == null ? Enumerable.Empty<string>() : sounds.Values.Where(sound => sound.games.length >= MapStream.LongSound).Select(sound => $"{sound.games.name} {sound.games.length:0} s x{sound.places.Count}{(sound.now ? " now" : "")}");

    internal static IEnumerable<AudioClip> Sounds => sounds == null ? Enumerable.Empty<AudioClip>() : sounds.Values.Select(sound => sound.ours);

    /// <summary>One of those the scouts to come do without.</summary>
    internal static bool Replaces(AudioClip clip) => sounds != null && clip != null && sounds.ContainsKey(clip);

    /// <summary>As the mod starts: what the game's file says of its long sounds.</summary>
    internal static void LookAhead()
    {
        if (Plugin.FasterLoading.Value)
        {
            string path = Path.Combine(Application.dataPath, "resources.assets");
            looking = Task.Run(() => LongOnes(path));
        }
    }

    private static List<SoundDescription> LongOnes(string path)
    {
        List<SoundDescription> found = new List<SoundDescription>();
        using GameFile file = new GameFile(path);
        if (!file.LaidOut(GameFile.AudioClipClass, SoundDescription.Layout))
        {
            return found;
        }
        for (int i = 0; i < file.Count; i++)
        {
            if (file.Class(i) == GameFile.AudioClipClass)
            {
                SoundDescription sound = SoundDescription.Read(file.Read(file.Start(i), file.Size(i)));
                if (sound != null && sound.HoldsUp && sound.Length >= WarmUp.LongEffect)
                {
                    found.Add(sound);
                }
            }
        }
        return found;
    }

    /// <summary>The mod has started. (Later it would be too late: the game asks for its title then, and the engine does one after the other.)</summary>
    internal static void AskFor()
    {
        if (looking == null)
        {
            return;
        }
        try
        {
            List<SoundDescription> found = looking.GetAwaiter().GetResult();
            if (found.Count == 0)
            {
                Plugin.Log.LogInfo("The game's file describes its sounds in a way this version does not know; the long ones are unpacked as before.");
                return;
            }
            bundle = AssetBundle.LoadFromMemory(OwnBundle.Holding(BundleName, found.Select(Marked).ToList())) ?? throw new InvalidDataException("the engine did not take their descriptions");
            coming = bundle.LoadAllAssetsAsync<AudioClip>();
        }
        catch (Exception ex)
        {
            GiveUp(ex);
        }
    }

    private static byte[] Marked(SoundDescription sound)
    {
        byte[] marked = (byte[])sound.Bytes.Clone();
        marked[sound.Mark] = 1;
        return marked;
    }

    private static void GiveUp(Exception ex)
    {
        coming = null;
        searching = null;
        sounds = null;
        Plugin.Log.LogWarning($"The game's long sounds are unpacked as before: {ex.GetBaseException().Message}");
    }

    internal static void Tick()
    {
        if (coming == null || !coming.isDone)
        {
            return;
        }
        try
        {
            if (sounds == null)
            {
                Dictionary<string, GameObject> prefabs = new Dictionary<string, GameObject>();
                foreach (string name in WarmUp.Prefabs)
                {
                    if (!QuickStart.Fetched(name, out GameObject prefab))
                    {
                        return;
                    }
                    prefabs[name] = prefab;
                }
                sounds = new Dictionary<AudioClip, Sound>();
                searching = Search(prefabs);
            }
            if (searching != null)
            {
                for (frame.Restart(); frame.Elapsed.TotalMilliseconds < Logos.Share;)
                {
                    if (!searching.MoveNext())
                    {
                        searching = null;
                        break;
                    }
                }
                return;
            }
            // (All of them, once those needed first have shown that it works.)
            if (sounds.Values.Any(sound => sound.now && sound.ours.loadState == AudioDataLoadState.Failed))
            {
                throw new InvalidDataException("the engine did not find a sound by its second description");
            }
            if (sounds.Values.Any(sound => sound.now && sound.ours.loadState != AudioDataLoadState.Loaded))
            {
                return;
            }
            foreach (Sound sound in sounds.Values)
            {
                sound.places.ForEach(place => place(sound.ours));
                Exchanged++;
            }
            coming = null;
            bundle.UnloadAsync(unloadAllLoadedObjects: false);
            Plugin.Debug($"{Exchanged} of the game's long sounds are unpacked in the background from now on.");
        }
        catch (Exception ex)
        {
            GiveUp(ex);
        }
    }

    /// <summary>What comes along in a climb, the items, and what those make: all that <see cref="WarmUp"/> gets the sounds of ready too.</summary>
    private static IEnumerator Search(Dictionary<string, GameObject> prefabs)
    {
        // (An effect is an asset of its own, which many things play.)
        HashSet<AudioClip[]> seen = new HashSet<AudioClip[]>();
        foreach (KeyValuePair<string, GameObject> prefab in prefabs)
        {
            Take(prefab.Value, prefab.Key == Scout, seen);
            yield return null;
        }
        foreach (Item item in SingletonAsset<ItemDatabase>.Instance.itemLookup.Values.Where(item => item != null))
        {
            Take(item.gameObject, false, seen);
            yield return null;
        }

        ILookup<(string, int, int, int), AudioClip> described = coming.allAssets.OfType<AudioClip>().Where(clip => clip.loadInBackground).ToLookup(Kind);
        yield return null;
        foreach (Sound sound in sounds.Values.ToList())
        {
            // (Two of the same name and length: nobody knows which is which.)
            List<AudioClip> same = described[Kind(sound.games)].ToList();
            sound.ours = same.Count == 1 ? same[0] : null;
            if (sound.ours == null || sound.now && !sound.ours.LoadAudioData())
            {
                sounds.Remove(sound.games);
            }
        }
    }

    private static void Take(GameObject thing, bool scout, HashSet<AudioClip[]> seen)
    {
        foreach (AudioSource source in thing.GetComponentsInChildren<AudioSource>(true))
        {
            Take(source.clip, scout && (source.playOnAwake || Effect(source.clip)), clip => source.clip = clip);
        }
        foreach (MonoBehaviour script in thing.GetComponentsInChildren<MonoBehaviour>(true).Where(script => script != null))
        {
            bool now = scout && !(script is AmbienceAudio);
            foreach (FieldInfo field in WarmUp.SoundFields(script.GetType()))
            {
                switch (field.GetValue(script))
                {
                    case AudioClip clip:
                        Take(clip, now && Effect(clip), ours => field.SetValue(script, ours));
                        break;
                    case AudioClip[] several:
                        Take(several, now, seen);
                        break;
                    case SFX_Instance effect when effect != null:
                        Take(effect.clips, now, seen);
                        break;
                    case IEnumerable<SFX_Instance> effects:
                        foreach (SFX_Instance effect in effects.Where(effect => effect != null))
                        {
                            Take(effect.clips, now, seen);
                        }
                        break;
                }
            }
            foreach (AudioSource source in WarmUp.Made(script))
            {
                Take(source.clip, false, clip => source.clip = clip);
            }
        }
    }

    private static void Take(AudioClip[] several, bool now, HashSet<AudioClip[]> seen)
    {
        for (int i = 0; several != null && (i > 0 || seen.Add(several)) && i < several.Length; i++)
        {
            int at = i;
            Take(several[at], now && Effect(several[at]), ours => several[at] = ours);
        }
    }

    private static void Take(AudioClip clip, bool now, Action<AudioClip> place)
    {
        if (clip == null || clip.length < WarmUp.LongEffect || clip.loadType != AudioClipLoadType.DecompressOnLoad || clip.loadInBackground)
        {
            return;
        }
        if (!sounds.TryGetValue(clip, out Sound sound))
        {
            sounds[clip] = sound = new Sound { games = clip };
        }
        sound.places.Add(place);
        // (The shorter ones too are told to be unpacked while the logos are on, but each in its turn, as far as the memory for them goes.)
        sound.now |= now && clip.length >= MapStream.LongSound;
    }

    private static bool Effect(AudioClip clip) => clip != null && clip.length <= WarmUp.LongestEffect;

    private static (string, int, int, int) Kind(AudioClip clip) => (clip.name, clip.samples, clip.channels, clip.frequency);
}
