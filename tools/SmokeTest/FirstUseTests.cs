using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using Photon.Pun;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;

namespace UltimateAscent.SmokeTest;

/// <summary>What the game loads only as the first of its kind appears or is heard.</summary>
internal sealed partial class Runner
{
    private static string Told(AudioClip clip) => $"{clip.name} {clip.length:0.0} s x{clip.channels} {clip.samples * clip.channels * 2f / 1048576f:0.0} MB {clip.loadType} {clip.loadState}{(clip.loadInBackground ? " in the background" : "")}";

    /// <summary>The sounds a thing's scripts know (their fields: single ones, lists, effects).</summary>
    private static IEnumerable<AudioClip> KnownSounds(GameObject thing) => SoundsKnownTo(thing).Select(k => k.clip);

    /// <summary>Where on the map a script is, and whether it is on.</summary>
    private static string Whereabouts(Component it)
    {
        List<string> way = new List<string>();
        for (Transform t = it.transform; t != null && way.Count < 5; t = t.parent)
        {
            way.Insert(0, t.name);
        }
        return $"{it.GetType().Name}{(it is AudioSource source ? $"{(source.playOnAwake ? " at once" : "")}{(source.loop ? " over and over" : "")}{(source.isPlaying ? " PLAYING" : "")}" : "")} {(it.gameObject.activeInHierarchy ? "on" : "off")} {string.Join("/", way)}";
    }

    private static IEnumerable<(AudioClip clip, Component by)> SoundsKnownTo(GameObject thing)
    {
        foreach (Component component in thing.GetComponentsInChildren<Component>(true))
        {
            if (component is AudioSource source)
            {
                yield return (source.clip, component);
                continue;
            }
            if (!(component is MonoBehaviour))
            {
                continue;
            }
            for (Type type = component.GetType(); type != null && type != typeof(MonoBehaviour); type = type.BaseType)
            {
                foreach (FieldInfo field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (!typeof(UnityEngine.Object).IsAssignableFrom(field.FieldType) && !typeof(IEnumerable).IsAssignableFrom(field.FieldType))
                    {
                        continue;
                    }
                    object value = field.GetValue(component);
                    foreach (object one in value is IEnumerable many && !(value is string) && !(value is Transform) ? many.Cast<object>() : new[] { value })
                    {
                        if (one is AudioClip clip)
                        {
                            yield return (clip, component);
                        }
                        else if (one is SFX_Instance effect && effect != null)
                        {
                            foreach (AudioClip each in effect.clips ?? Array.Empty<AudioClip>())
                            {
                                yield return (each, component);
                            }
                        }
                    }
                }
            }
        }
    }

    private static bool WouldWait(AudioClip clip) => clip != null && clip.loadState == AudioDataLoadState.Unloaded && clip.loadType == AudioClipLoadType.DecompressOnLoad && !clip.loadInBackground;

    /// <summary>
    /// "-Only firstuse": every item of the game is made once before the scout, as a chest makes it, and timed: the first of its
    /// kind loads what it needs then. Then what of its other sounds is still to be loaded, and how long that takes.
    /// </summary>
    private IEnumerator FirstUse()
    {
        Protect(true);
        Info("first use: what was got ready", string.Join("; ", WarmUp.Said));
        List<double> looks = new List<double>();
        int sources = 0;
        for (int i = 0; i < 6; i++)
        {
            Stopwatch look = Stopwatch.StartNew();
            sources = FindObjectsByType<AudioSource>(FindObjectsSortMode.None).Length;
            looks.Add(look.Elapsed.TotalMilliseconds);
            yield return null;
        }
        Info("first use: one look for every sound source that is on", $"{sources} of them; {string.Join("/", looks.Select(ms => $"{ms:0.00}"))} ms");
        List<Item> all = SingletonAsset<ItemDatabase>.Instance.itemLookup.Values.Where(i => i != null).OrderBy(i => i.gameObject.name).ToList();
        List<(string what, double ms)> times = new List<(string, double)>();
        double sum = 0.0;
        foreach (Item prefab in all)
        {
            List<AudioClip> waits = prefab.GetComponentsInChildren<AudioSource>(true).Where(s => s.playOnAwake && s.enabled && WouldWait(s.clip)).Select(s => s.clip).Distinct().ToList();
            Vector3 at = Local.Center + Local.data.lookDirection_Flat * 2.5f + Vector3.up;
            Stopwatch watch = Stopwatch.StartNew();
            GameObject made = null;
            try
            {
                made = PhotonNetwork.InstantiateItemRoom(prefab.gameObject.name, at, Quaternion.identity);
            }
            catch (Exception ex)
            {
                Info($"first use: {prefab.gameObject.name} cannot be made", ex.Message);
            }
            double ms = watch.Elapsed.TotalMilliseconds;
            yield return null;
            yield return null;
            float first = Time.unscaledDeltaTime * 1000f;
            yield return null;
            float second = Time.unscaledDeltaTime * 1000f;
            sum += ms;
            if (ms > 4.0 || first > 30f || second > 30f)
            {
                times.Add(($"{prefab.gameObject.name} {ms:0.0} ms, the frames after it {first:0} and {second:0}{(waits.Count > 0 ? $" ({string.Join(", ", waits.Select(Told))})" : "")}", Math.Max(ms, Math.Max(first, second) - 12f)));
            }
            if (made != null)
            {
                PhotonNetwork.Destroy(made);
            }
            yield return null;
        }
        Info("first use: every item made once", $"{all.Count} items, {sum:0} ms in all; the dearest: {string.Join("; ", times.OrderByDescending(t => t.ms).Take(60).Select(t => t.what))}");

        // Their other sounds: as they are used, thrown, broken, eaten.
        Dictionary<AudioClip, List<string>> users = new Dictionary<AudioClip, List<string>>();
        void Take(string who, GameObject thing)
        {
            foreach (AudioClip clip in KnownSounds(thing).Where(WouldWait).Distinct())
            {
                if (!users.TryGetValue(clip, out List<string> by))
                {
                    users[clip] = by = new List<string>();
                }
                by.Add(who);
            }
        }

        foreach (Item prefab in all)
        {
            Take(prefab.gameObject.name, prefab.gameObject);
        }
        yield return SoundsLoaded("the items' other sounds", users);
        users.Clear();
        foreach (KeyValuePair<string, GameObject> known in ModItemsPool())
        {
            Take(known.Key, known.Value);
        }
        yield return SoundsLoaded("what else the network makes", users);
        users.Clear();
        foreach (Luggage chest in FindObjectsByType<Luggage>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            Take(chest.name.Split('(')[0].Trim(), chest.gameObject);
        }
        yield return SoundsLoaded("the chests' sounds", users);
        users.Clear();
        Take("the scout", Local.gameObject);
        yield return SoundsLoaded("the scout's sounds", users);
        users.Clear();
        foreach (GameObject root in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects())
        {
            foreach ((AudioClip clip, Component by) in SoundsKnownTo(root).Where(k => WouldWait(k.clip)))
            {
                if (!users.TryGetValue(clip, out List<string> all2))
                {
                    users[clip] = all2 = new List<string>();
                }
                if (all2.Count < 4)
                {
                    all2.Add(Whereabouts(by));
                }
            }
            yield return null;
        }
        yield return SoundsLoaded("everything else on the map", users);
        users.Clear();
        foreach (SFX_Instance effect in Resources.FindObjectsOfTypeAll<SFX_Instance>())
        {
            foreach (AudioClip clip in (effect.clips ?? Array.Empty<AudioClip>()).Where(WouldWait))
            {
                users[clip] = new List<string> { effect.name };
            }
        }
        yield return SoundsLoaded("every other effect", users);
    }

    private static IEnumerable<KeyValuePair<string, GameObject>> ModItemsPool() => PhotonNetwork.PrefabPool is DefaultPool pool ? pool.ResourceCache.Where(k => k.Value != null).ToList() : new List<KeyValuePair<string, GameObject>>();

    private IEnumerator SoundsLoaded(string what, Dictionary<AudioClip, List<string>> users)
    {
        List<(AudioClip clip, double ms)> loaded = new List<(AudioClip, double)>();
        foreach (AudioClip clip in users.Keys.ToList())
        {
            Stopwatch watch = Stopwatch.StartNew();
            clip.LoadAudioData();
            loaded.Add((clip, watch.Elapsed.TotalMilliseconds));
            if ((loaded.Count & 3) == 0)
            {
                yield return null;
            }
        }
        float Size(AudioClip clip) => clip.samples * clip.channels * 2f / 1048576f;
        int[] over = { 4, 8, 16, 33 };
        Info($"first use: {what}", $"{loaded.Count} sounds still to be loaded: {loaded.Sum(l => l.clip.length):0} s, {loaded.Sum(l => Size(l.clip)):0} MB, {loaded.Sum(l => l.ms):0} ms in all; {string.Join(", ", over.Select(o => $"{loaded.Count(l => l.ms > o)} over {o} ms ({loaded.Where(l => l.ms > o).Sum(l => Size(l.clip)):0} MB)"))}; the dearest: "
            + string.Join("; ", loaded.OrderByDescending(l => l.ms).Take(40).Select(l => $"{l.clip.name} {l.clip.length:0.0} s {l.ms:0.0} ms ({string.Join(", ", users[l.clip].Distinct().Take(4))})")));
    }
}
